#!/usr/bin/env bash
# Installs (or updates) the GNA Gears demo of Tracium Plant Digitalization at
#   https://demo.traciumtech.com/gna-gears/
# on Ubuntu 24.04, next to whatever else that server already hosts.
#
# Upload gna-demo-<date>.zip and this script to your home folder (RealFTP / SFTP), then:
#   sudo bash ~/install-gna-demo.sh                      # newest gna-demo-*.zip in your home folder
#   sudo bash ~/install-gna-demo.sh /path/to/gna-demo-<date>.zip
#
# What it sets up, all private to this demo:
#   /opt/gna-demo/app          the application (self-contained .NET 10, no runtime to install)
#   /etc/gna-demo/             generated secrets (root only) and the demo's own MQTT broker config
#   /var/lib/gna-demo, /var/log/gna-demo
#   PostgreSQL database gna_demo, role gnademo
#   systemd: gna-demo (the app on 127.0.0.1:5090) and gna-demo-mqtt (Mosquitto on 127.0.0.1:1884)
#   nginx: /etc/nginx/snippets/gna-demo.conf, included in the HTTPS server block of the domain
# Re-running it updates the application and keeps the database, secrets and history.
set -euo pipefail

DOMAIN=demo.traciumtech.com
# A second, separate instance on the same server: set these before running, e.g.
#   sudo PATHBASE=/gna-gears-v2 PORT=5091 MQTT_PORT=1885 SVC=gna-demo2 APPUSER=gnademo2 DBNAME=gna_demo2 bash install-gna-demo.sh <zip>
# (folders follow SVC). The defaults are the first instance.
PATHBASE=${PATHBASE:-/gna-gears}
PORT=${PORT:-5090}
MQTT_PORT=${MQTT_PORT:-1884}
SVC=${SVC:-gna-demo}
APPUSER=${APPUSER:-gnademo}
DBNAME=${DBNAME:-gna_demo}
DIR=/opt/$SVC
ETC=/etc/$SVC
DATA=/var/lib/$SVC
LOGS=/var/log/$SVC
SNIP=/etc/nginx/snippets/$SVC.conf
INCLUDE_LINE="    include snippets/$SVC.conf;"
STAMP=$(date +%F-%H%M%S)

[ "$(id -u)" -eq 0 ] || { echo "Run it with sudo:  sudo bash $0"; exit 1; }
USER_HOME=$(getent passwd "${SUDO_USER:-root}" | cut -d: -f6)
ZIP="${1:-$(ls -t "$USER_HOME"/gna-demo-*.zip 2>/dev/null | head -1 || true)}"
[ -n "$ZIP" ] && [ -f "$ZIP" ] || { echo "ERROR: no gna-demo-*.zip in $USER_HOME - upload it first or pass its path"; exit 1; }

echo "== 1/7 Packages (PostgreSQL, Mosquitto, ICU)"
export DEBIAN_FRONTEND=noninteractive
NEED=""
command -v psql >/dev/null || NEED="$NEED postgresql"
command -v mosquitto >/dev/null || [ -x /usr/sbin/mosquitto ] || NEED="$NEED mosquitto"
command -v unzip >/dev/null || NEED="$NEED unzip"
command -v openssl >/dev/null || NEED="$NEED openssl"
ldconfig -p | grep -q libicuuc || NEED="$NEED libicu74"
if [ -n "$NEED" ]; then apt-get update -qq && apt-get install -y -qq $NEED; fi
systemctl enable --now postgresql >/dev/null 2>&1 || true

echo "== 2/7 Service user and folders"
id -u $APPUSER >/dev/null 2>&1 || useradd --system --home "$DATA" --shell /usr/sbin/nologin $APPUSER
mkdir -p "$DIR" "$ETC" "$DATA/keys" "$LOGS"
chown -R $APPUSER:$APPUSER "$DATA" "$LOGS"
chmod 700 "$DATA/keys"

echo "== 3/7 Secrets and database"
if [ ! -f "$ETC/secrets.env" ]; then
  gen() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
  DBPW=$(gen 28); DEMOPW="Gna-$(gen 10)"; SAPW=$(gen 24); ADMINPW=$(gen 18)
  cat > "$ETC/secrets.env" <<EOF
ConnectionStrings__PlantDigitalization=Host=127.0.0.1;Port=5432;Database=$DBNAME;Username=$APPUSER;Password=$DBPW
Demo__UserPassword=$DEMOPW
Sap__Password=$SAPW
Bootstrap__SuperAdmin__UserName=superadmin
Bootstrap__SuperAdmin__Password=$ADMINPW
EOF
  chmod 600 "$ETC/secrets.env"
  cat > "$ETC/credentials.txt" <<EOF
GNA Gears demo - https://$DOMAIN$PATHBASE/
Demo users (all share one password): admin, supervisor, operator1, operator2
Password: $DEMOPW
Super admin: superadmin / $ADMINPW (must be changed at first sign-in)
EOF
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

echo "== 4/7 Application"
systemctl stop $SVC 2>/dev/null || true
rm -rf "$DIR/app.new" && mkdir -p "$DIR/app.new"
unzip -oq "$ZIP" -d "$DIR/app.new"
[ -f "$DIR/app.new/app/PlantDigitalization.Api" ] || { echo "ERROR: $ZIP has no app/PlantDigitalization.Api"; exit 1; }
rm -rf "$DIR/app.old"; [ -d "$DIR/app" ] && mv "$DIR/app" "$DIR/app.old"
mv "$DIR/app.new/app" "$DIR/app" && rm -rf "$DIR/app.new"
chmod +x "$DIR/app/PlantDigitalization.Api"
chown -R root:root "$DIR/app"

echo "== 5/7 Demo MQTT broker and services"
cat > "$ETC/mosquitto.conf" <<EOF
# The demo's own broker: local only, separate from any other broker on this server.
listener $MQTT_PORT 127.0.0.1
allow_anonymous true
persistence false
log_dest stdout
EOF
cat > /etc/systemd/system/$SVC-mqtt.service <<EOF
[Unit]
Description=GNA demo - MQTT broker (local only)
After=network.target

[Service]
User=$APPUSER
ExecStart=$(command -v mosquitto || echo /usr/sbin/mosquitto) -c $ETC/mosquitto.conf
Restart=always

[Install]
WantedBy=multi-user.target
EOF
cat > /etc/systemd/system/$SVC.service <<EOF
[Unit]
Description=GNA Gears demo - Tracium Plant Digitalization
After=network.target postgresql.service $SVC-mqtt.service
Wants=$SVC-mqtt.service

[Service]
User=$APPUSER
WorkingDirectory=$DIR/app
ExecStart=$DIR/app/PlantDigitalization.Api
Environment=ASPNETCORE_ENVIRONMENT=Demo
Environment=ASPNETCORE_URLS=http://127.0.0.1:$PORT
Environment=PathBase=$PATHBASE
Environment=Mqtt__Host=127.0.0.1
Environment=Mqtt__Port=$MQTT_PORT
Environment=Sap__BaseUrl=http://127.0.0.1:$PORT/sap-mock
Environment=DataProtection__KeysPath=$DATA/keys
Environment=Logging__Path=$LOGS
Environment=DOTNET_PRINT_TELEMETRY_MESSAGE=false
EnvironmentFile=$ETC/secrets.env
Restart=always
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full

[Install]
WantedBy=multi-user.target
EOF
systemctl daemon-reload
systemctl enable --now $SVC-mqtt >/dev/null
systemctl enable $SVC >/dev/null
systemctl restart $SVC

echo "== 6/7 nginx"
mkdir -p /etc/nginx/snippets
cat > "$SNIP" <<EOF
# GNA Gears demo (Tracium Plant Digitalization) - included in the HTTPS server block of $DOMAIN
location = $PATHBASE { return 301 $PATHBASE/; }
location ^~ $PATHBASE/ {
    proxy_pass http://127.0.0.1:$PORT;
    proxy_http_version 1.1;
    proxy_set_header Host \$host;
    proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
    proxy_set_header X-Forwarded-Proto \$scheme;
    # live updates (SignalR WebSockets)
    proxy_set_header Upgrade \$http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_read_timeout 120s;
    client_max_body_size 5m;
}
# the stand-in SAP system is for the application itself, never the internet
location ^~ $PATHBASE/sap-mock/ { return 404; }
EOF
FILES=""
if nginx -T 2>/dev/null | grep -q "include snippets/$SVC.conf"; then
  echo "   include already present"
else
  DOM_RE=$(printf '%s' "$DOMAIN" | sed 's/[.]/[.]/g')
  FILES=$( (grep -RlE "server_name[^;]*$DOM_RE" /etc/nginx/sites-enabled /etc/nginx/conf.d /etc/nginx/nginx.conf 2>/dev/null || true) | xargs -r -n1 readlink -f | sort -u)
  [ -n "$FILES" ] || { echo "ERROR: no nginx file has 'server_name ... $DOMAIN'. Add '$INCLUDE_LINE' to its HTTPS server block by hand, then run: sudo nginx -t && sudo systemctl reload nginx"; exit 1; }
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
  [ "$DONE" -eq 1 ] || { echo "ERROR: found $FILES but no 'listen 443' block for $DOMAIN. Add '$INCLUDE_LINE' inside the HTTPS server block by hand."; exit 1; }
fi
if ! nginx -t 2>/dev/null; then
  echo "ERROR: nginx test failed - restoring the backup"; nginx -t || true
  for F in $FILES; do [ -f "$BACKUP/$(basename "$F")" ] && cp -a "$BACKUP/$(basename "$F")" "$F"; done
  nginx -t && systemctl reload nginx; exit 1
fi
systemctl reload nginx

echo "== 7/7 Checks (the first start seeds 30 days of history; give it a minute)"
for i in $(seq 1 60); do curl -fs "http://127.0.0.1:$PORT$PATHBASE/api/branding" >/dev/null && break; sleep 2; done
if curl -fs "http://127.0.0.1:$PORT$PATHBASE/api/branding" | grep -q "GNA"; then echo "   application: OK"; else echo "   application: NOT answering - see: sudo journalctl -u $SVC -n 80"; fi
if curl -fsk "https://127.0.0.1$PATHBASE/api/branding" -H "Host: $DOMAIN" | grep -q "GNA"; then echo "   through nginx: OK"; else echo "   through nginx: NOT answering - see: sudo nginx -T | grep -n 'server_name\|listen \|include snippets'"; fi
echo
echo "Open https://$DOMAIN$PATHBASE/"
echo "Sign-in details: sudo cat $ETC/credentials.txt"
