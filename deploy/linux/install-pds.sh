#!/usr/bin/env bash
# Installs (or updates) the PDS demo of Tracium Plant Digitalization (portal: Machine Monitoring + Check Sheets) at
#   https://demo.traciumtech.com/pds/
# on Ubuntu 24.04, next to whatever else the server already hosts; nothing of the other applications is changed.
#
#   sudo bash install-pds.sh /root/pds-<date>.zip
#
# What it sets up, all private to this instance:
#   /opt/pds/app        the application (self-contained .NET 10)
#   /etc/pds/           generated secrets and sign-in details (root only), the instance's own MQTT broker config
#   /var/lib/pds        data-protection keys and uploaded photos;  /var/log/pds  logs
#   PostgreSQL database pds, role pds
#   systemd: pds (the app on 127.0.0.1:$PORT) and pds-mqtt (Mosquitto on 127.0.0.1:$MQTT_PORT)
#   nginx: /etc/nginx/snippets/pds.conf, included once in the HTTPS server block of the domain
# Re-running it updates the application and keeps the database, secrets, photos and history.
set -euo pipefail

DOMAIN=${DOMAIN:-demo.traciumtech.com}
PATHBASE=${PATHBASE:-/pds}
PORT=${PORT:-5092}
MQTT_PORT=${MQTT_PORT:-1886}
SVC=${SVC:-pds}
APPUSER=${APPUSER:-pds}
DBNAME=${DBNAME:-pds}
PLANT_NAME=${PLANT_NAME:-YKK India - Demo Plant}
DIR=/opt/$SVC; ETC=/etc/$SVC; DATA=/var/lib/$SVC; LOGS=/var/log/$SVC
SNIP=/etc/nginx/snippets/$SVC.conf
INCLUDE_LINE="    include snippets/$SVC.conf;"
STAMP=$(date +%F-%H%M%S)

[ "$(id -u)" -eq 0 ] || { echo "Run it with sudo:  sudo bash $0 <zip>"; exit 1; }
ZIP="${1:-}"; [ -n "$ZIP" ] && [ -f "$ZIP" ] || { echo "ERROR: pass the path of pds-<date>.zip"; exit 1; }

echo "== 1/7 Packages and free ports"
export DEBIAN_FRONTEND=noninteractive
NEED=""
command -v psql >/dev/null || NEED="$NEED postgresql"
command -v mosquitto >/dev/null || [ -x /usr/sbin/mosquitto ] || NEED="$NEED mosquitto"
command -v unzip >/dev/null || NEED="$NEED unzip"
command -v openssl >/dev/null || NEED="$NEED openssl"
ldconfig -p | grep -q libicuuc || NEED="$NEED libicu74"
if [ -n "$NEED" ]; then apt-get update -qq && apt-get install -y -qq $NEED; fi
systemctl enable --now postgresql >/dev/null 2>&1 || true
OURS=0; systemctl is-active --quiet $SVC && OURS=1; systemctl is-active --quiet $SVC-mqtt && OURS=1
for P in $PORT $MQTT_PORT; do
  if ss -ltn "( sport = :$P )" | grep -q LISTEN && [ "$OURS" -eq 0 ]; then echo "ERROR: port $P is already used by another program"; ss -ltnp "( sport = :$P )"; exit 1; fi
done

echo "== 2/7 Service user and folders"
id -u $APPUSER >/dev/null 2>&1 || useradd --system --home "$DATA" --shell /usr/sbin/nologin $APPUSER
mkdir -p "$DIR" "$ETC" "$DATA/keys" "$DATA/files" "$LOGS"
chown -R $APPUSER:$APPUSER "$DATA" "$LOGS"
chmod 700 "$DATA/keys" "$DATA/files"

echo "== 3/7 Secrets and database"
if [ ! -f "$ETC/secrets.env" ]; then
  gen() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
  DBPW=$(gen 28); DEMOPW="Pds-$(gen 12)"; ADMINPW="Adm-$(gen 16)"
  cat > "$ETC/secrets.env" <<EOT
ConnectionStrings__PlantDigitalization=Host=127.0.0.1;Port=5432;Database=$DBNAME;Username=$APPUSER;Password=$DBPW
Seed__Password=$DEMOPW
Bootstrap__SuperAdmin__UserName=superadmin
Bootstrap__SuperAdmin__Password=$ADMINPW
EOT
  chmod 600 "$ETC/secrets.env"
  cat > "$ETC/credentials.txt" <<EOT
PDS demo - https://$DOMAIN$PATHBASE/
Demo users (one password): checks.user (operator), checks.manager (manager), checks.admin (Check Sheets admin),
  dev.admin (super admin of the portal), single.module (Machine Monitoring supervisor)
Password: $DEMOPW
Super admin: superadmin / $ADMINPW (must be changed at first sign-in)
EOT
  chmod 600 "$ETC/credentials.txt"
  if ! sudo -u postgres psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='$APPUSER'" | grep -q 1; then
    sudo -u postgres psql -qc "CREATE ROLE $APPUSER LOGIN PASSWORD '$DBPW'"
  else
    sudo -u postgres psql -qc "ALTER ROLE $APPUSER PASSWORD '$DBPW'"
  fi
  sudo -u postgres psql -tAc "SELECT 1 FROM pg_database WHERE datname='$DBNAME'" | grep -q 1 || sudo -u postgres psql -qc "CREATE DATABASE $DBNAME OWNER $APPUSER"
  echo "   generated new secrets in $ETC (root only)"
else
  echo "   keeping existing secrets and database"
fi
# optional email secret (Microsoft Graph): add Email__OAuth__ClientSecret=... to $ETC/secrets.env and restart

echo "== 4/7 Application"
systemctl stop $SVC 2>/dev/null || true
rm -rf "$DIR/app.new" && mkdir -p "$DIR/app.new"
unzip -oq "$ZIP" -d "$DIR/app.new"
[ -f "$DIR/app.new/app/PlantDigitalization.Api" ] || { echo "ERROR: $ZIP has no app/PlantDigitalization.Api"; exit 1; }
rm -rf "$DIR/app.old"; [ -d "$DIR/app" ] && mv "$DIR/app" "$DIR/app.old"
mv "$DIR/app.new/app" "$DIR/app" && rm -rf "$DIR/app.new"
chmod +x "$DIR/app/PlantDigitalization.Api"
chown -R root:root "$DIR/app"
mkdir -p "$DIR/app/branding" && chown $APPUSER:$APPUSER "$DIR/app/branding"

echo "== 5/7 MQTT broker and services"
cat > "$ETC/mosquitto.conf" <<EOT
# This instance's own broker: local only, separate from any other broker on this server.
listener $MQTT_PORT 127.0.0.1
allow_anonymous true
persistence false
log_dest stdout
EOT
cat > /etc/systemd/system/$SVC-mqtt.service <<EOT
[Unit]
Description=PDS demo - MQTT broker (local only)
After=network.target

[Service]
User=$APPUSER
ExecStart=$(command -v mosquitto || echo /usr/sbin/mosquitto) -c $ETC/mosquitto.conf
Restart=always

[Install]
WantedBy=multi-user.target
EOT
cat > /etc/systemd/system/$SVC.service <<EOT
[Unit]
Description=PDS demo - Tracium Plant Digitalization (Machine Monitoring + Check Sheets)
After=network.target postgresql.service $SVC-mqtt.service
Wants=$SVC-mqtt.service

[Service]
User=$APPUSER
WorkingDirectory=$DIR/app
ExecStart=$DIR/app/PlantDigitalization.Api
Environment=ASPNETCORE_ENVIRONMENT=Demo
Environment=ASPNETCORE_URLS=http://127.0.0.1:$PORT
Environment=PathBase=$PATHBASE
Environment=ForwardedHeaders__Enabled=true
Environment=Database__MigrateOnStartup=true
Environment=Seed__TestUsers=true
Environment="Seed__PlantName=$PLANT_NAME"
Environment=Auth__CookieName=__Host-pds.session
Environment=Auth__AntiforgeryCookieName=.Pds.Antiforgery
Environment=Ingestion__RunInApi=true
Environment=Mqtt__Host=127.0.0.1
Environment=Mqtt__Port=$MQTT_PORT
Environment=DataProtection__KeysPath=$DATA/keys
Environment=Storage__Root=$DATA/files
Environment=Logging__Path=$LOGS
Environment=Email__Mode=Disabled
Environment=Email__PortalBaseUrl=https://$DOMAIN$PATHBASE/
Environment=Email__FromAddress=contact@traciumtech.com
Environment=Email__OAuth__TenantId=1d02561e-64b8-44c3-852a-96595bdd107f
Environment=Email__OAuth__ClientId=2abd1799-0b48-498e-a13c-0aff65e9b88b
Environment=DOTNET_PRINT_TELEMETRY_MESSAGE=false
EnvironmentFile=$ETC/secrets.env
Restart=always
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full

[Install]
WantedBy=multi-user.target
EOT
systemctl daemon-reload
systemctl enable --now $SVC-mqtt >/dev/null
systemctl enable $SVC >/dev/null
systemctl restart $SVC

echo "== 6/7 nginx"
mkdir -p /etc/nginx/snippets
cat > "$SNIP" <<EOT
# PDS demo (Tracium Plant Digitalization) - included in the HTTPS server block of $DOMAIN
location = $PATHBASE { return 301 $PATHBASE/; }
location = /PDS { return 301 $PATHBASE/; }
location ^~ /PDS/ { return 301 $PATHBASE/; }
location ^~ $PATHBASE/ {
    proxy_pass http://127.0.0.1:$PORT;
    proxy_http_version 1.1;
    proxy_set_header Host \$host;
    proxy_set_header X-Forwarded-For \$remote_addr;
    proxy_set_header X-Forwarded-Proto \$scheme;
    # live updates (SignalR WebSockets)
    proxy_set_header Upgrade \$http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_read_timeout 120s;
    # photos are up to 8 MB
    client_max_body_size 10m;
}
EOT
FILES=""
# Read the whole config first: "nginx -T | grep -q" fails under pipefail once grep stops early (SIGPIPE).
NGINX_ALL=$(nginx -T 2>/dev/null || true)
if grep -q "include snippets/$SVC.conf" <<<"$NGINX_ALL"; then
  echo "   include already present"
else
  DOM_RE=$(printf '%s' "$DOMAIN" | sed 's/[.]/[.]/g')
  FILES=$( (grep -RlE "server_name[^;]*$DOM_RE" /etc/nginx/sites-enabled /etc/nginx/conf.d /etc/nginx/nginx.conf 2>/dev/null || true) | xargs -r -n1 readlink -f | sort -u)
  [ -n "$FILES" ] || { echo "ERROR: no nginx file has 'server_name ... $DOMAIN'"; exit 1; }
  BACKUP=/root/nginx-backup-$SVC-$STAMP; mkdir -p "$BACKUP"
  DONE=0
  for F in $FILES; do
    cp -a "$F" "$BACKUP/"
    TMP=$(mktemp)
    DOM_RE="$DOM_RE" awk -v app="$SVC" -v inc="$INCLUDE_LINE" '
      BEGIN { dom = ENVIRON["DOM_RE"] }
      function flush(   i) {
        if (inblk) {
          if (has443 && hasdom && !hasinc && pos > 0) { for (i = 1; i <= n; i++) { print buf[i]; if (i == pos) print inc } ; added++ }
          else for (i = 1; i <= n; i++) print buf[i]
        }
        n = 0; inblk = 0; has443 = 0; hasdom = 0; hasinc = 0; pos = 0; sawsn = 0; depth = 0
      }
      {
        line = $0; code = line; sub(/#.*/, "", code)
        if (!inblk && code ~ /^[ \t]*server[ \t]*\{/) inblk = 1
        if (!inblk) { print; next }
        buf[++n] = line
        if (code ~ /listen[^;]*443/) has443 = 1
        if (code ~ /server_name/) sawsn = 1
        if (sawsn && code ~ dom) hasdom = 1
        if (sawsn && !pos && code ~ /;/ && depth == 1) pos = n
        if (index(code, "snippets/" app ".conf")) hasinc = 1
        o = gsub(/\{/, "{", code); c = gsub(/\}/, "}", code); depth += o - c
        if (depth <= 0) flush()
      }
      END { flush(); if (added) print "#__ADDED__" added > "/dev/stderr" }' "$F" > "$TMP" 2> "$TMP.log" || true
    if grep -q "__ADDED__" "$TMP.log"; then cat "$TMP" > "$F"; DONE=1; echo "   added the include to $F (backup in $BACKUP)"; fi
    rm -f "$TMP" "$TMP.log"
  done
  [ "$DONE" -eq 1 ] || { echo "ERROR: no 'listen 443' block for $DOMAIN found. Add '$INCLUDE_LINE' inside it by hand."; exit 1; }
fi
if ! nginx -t 2>/dev/null; then
  echo "ERROR: nginx test failed - restoring the backup"; nginx -t || true
  for F in $FILES; do [ -f "$BACKUP/$(basename "$F")" ] && cp -a "$BACKUP/$(basename "$F")" "$F"; done
  nginx -t && systemctl reload nginx; exit 1
fi
systemctl reload nginx

echo "== 7/7 Checks (the first start creates the database; give it a minute)"
for i in $(seq 1 90); do curl -fs "http://127.0.0.1:$PORT$PATHBASE/api/branding" >/dev/null && break; sleep 2; done
if curl -fs "http://127.0.0.1:$PORT$PATHBASE/api/branding" >/dev/null; then echo "   application: OK"; else echo "   application: NOT answering - see: sudo journalctl -u $SVC -n 80"; fi
if curl -fsk "https://127.0.0.1$PATHBASE/api/branding" -H "Host: $DOMAIN" >/dev/null; then echo "   through nginx: OK"; else echo "   through nginx: NOT answering"; fi
echo
echo "Open https://$DOMAIN$PATHBASE/"
echo "Sign-in details: sudo cat $ETC/credentials.txt"
