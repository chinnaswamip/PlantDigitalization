// Sets up the customer's monitored machines and the floor board through the portal's own admin API,
// so the same validation, audit trail and live-refresh apply as when an admin does it by hand.
// Safe to run again: existing machines (by number) are left as they are, and the board is updated in place.
//
//   BASE=https://demo.traciumtech.com/pds/ ADMIN_USER=dev.admin ADMIN_PW=... node deploy/setup/ykk-floor-setup.mjs
//
// Source: customer floor layout (VS Assembly), the 40 machines marked for Machine Monitoring.
// Lamp topics follow "ykk/<machine>/lampN/status"; change them in Admin → Machines once the
// controllers' real topics are known.

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080/';
const USER = process.env.ADMIN_USER ?? 'dev.admin';
const PW = process.env.ADMIN_PW;
if (!PW) { console.error('Set ADMIN_PW.'); process.exit(1); }

const BOARD = 'VS Assembly — Floor';

// Exact copy of the drawing: column 0 is the long left run, column 1 the top-middle block. null = empty cell.
const range = (a, b) => { const r = []; for (let i = a; a >= b ? i >= b : i <= b; a >= b ? i-- : i++) r.push(i); return r; };
const left = [...range(61, 57), null, ...range(56, 48), 'Aisle', ...range(15, 11), null, ...range(10, 6), null, ...range(5, 1)];
const middle = range(78, 68);
const name = (n) => `F-${String(n).padStart(2, '0')}`;
const topic = (n, lamp) => `ykk/${name(n).toLowerCase()}/lamp${lamp}/status`;

async function client() {
  const jar = {};
  const cookie = () => Object.entries(jar).map(([k, v]) => `${k}=${v}`).join('; ');
  const take = (r) => { for (const c of r.headers.getSetCookie?.() ?? []) { const [kv] = c.split(';'); const i = kv.indexOf('='); jar[kv.slice(0, i)] = kv.slice(i + 1); } };
  const xsrf = () => Object.entries(jar).find(([k]) => /XSRF/i.test(k))?.[1];
  const req = async (method, url, body) => {
    const h = { 'Content-Type': 'application/json', Cookie: cookie() };
    if (method !== 'GET' && xsrf()) h['X-XSRF-TOKEN'] = decodeURIComponent(xsrf());
    const r = await fetch(BASE + url, { method, headers: h, body: body ? JSON.stringify(body) : undefined, redirect: 'manual' }); take(r);
    const t = await r.text(); let j; try { j = t ? JSON.parse(t) : null; } catch { j = t; }
    return { status: r.status, body: j };
  };
  take(await fetch(BASE + 'api/auth/antiforgery?purpose=sign-in'));
  const l = await req('POST', 'api/auth/login', { userName: USER, password: PW });
  if (l.status !== 200) throw new Error(`Sign-in as ${USER} failed (${l.status}).`);
  take(await fetch(BASE + 'api/auth/antiforgery', { headers: { Cookie: cookie() } }));
  return req;
}

const api = await client();
const me = (await api('GET', 'api/portal/me')).body;
const plantId = (me.plants ?? [])[0]?.id;
if (!plantId) throw new Error('No plant for this user.');
const base = `api/monitoring/admin/plants/${plantId}`;

const numbers = [...left, ...middle].filter((x) => typeof x === 'number');
const existing = (await api('GET', `${base}/machines`)).body;
if (!Array.isArray(existing)) throw new Error('Cannot list machines (does this user have Machine Monitoring admin rights?).');
const byNumber = new Map(existing.map((m) => [m.machineNumber, m]));

let added = 0;
for (const [i, n] of numbers.entries()) {
  if (byNumber.has(n)) continue;
  const body = {
    id: null, plantId, lineId: null, machineNumber: n, displayName: name(n), sortOrder: i + 1, isActive: true, heartbeatTopic: null,
    lamps: [
      { color: 'red', signal: 'stopped', topic: topic(n, 1) },
      { color: 'amber', signal: 'warning', topic: topic(n, 2) },
      { color: 'green', signal: 'running', topic: topic(n, 3) },
    ],
  };
  const r = await api('POST', `${base}/machines`, body);
  if (r.status >= 300) throw new Error(`${name(n)}: ${r.status} ${JSON.stringify(r.body)}`);
  byNumber.set(n, r.body); added++;
}
console.log(`machines: ${added} added, ${numbers.length - added} already there`);

const cells = [];
const place = (col, list) => list.forEach((x, row) => {
  if (typeof x === 'number') cells.push({ row, column: col, machineId: byNumber.get(x).id, label: null });
  else if (typeof x === 'string') cells.push({ row, column: col, machineId: null, label: x });
});
place(0, left); place(1, middle);

const layouts = (await api('GET', `${base}/layouts`)).body;
const current = layouts.find((l) => l.name === BOARD);
const layout = { id: current?.id ?? null, plantId, name: BOARD, rows: left.length, columns: 2, sortOrder: 1, isDefault: true, version: current?.version ?? null, cells };
const r = current ? await api('PUT', `${base}/layouts/${current.id}`, layout) : await api('POST', `${base}/layouts`, layout);
if (r.status >= 300) throw new Error(`board: ${r.status} ${JSON.stringify(r.body)}`);
console.log(`board "${BOARD}": ${current ? 'updated' : 'created'} — ${left.length} rows × 2 columns, ${numbers.length} machines`);
