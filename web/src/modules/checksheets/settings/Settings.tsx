import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router';
import { api, ApiError } from '../../../api/client';
import { Permissions } from '../../../api/types';
import { useSession } from '../../../auth/Session';
import { useCs } from '../context';
import { CATEGORIES, P, fmtTs, type Tpl } from '../model';
import { usePage } from '../page';
import { FormsTab } from './Forms';

interface Profile { employeeId: string | null; designation: string; departmentId: string | null; shiftCode: string | null; engineerName: string | null; approverUserId: string | null; allSheets: boolean; receiveEmails: boolean; templateIds: string[] }
interface SUser { id: string; userName: string; displayName: string; isActive: boolean; hasEmail: boolean; role: 'admin' | 'manager' | 'operator'; profile: Profile | null }
interface Dept { id: string; code: string; name: string; headUserId: string | null; engineerName: string | null; isActive: boolean; templateIds: string[] }
interface Mc { id: string; code: string; machineType: string; serialNo: string; kind: string; isActive: boolean }
interface SettingsData { users: SUser[]; departments: Dept[]; shifts: { code: string; start: string; end: string; symbol: string }[]; machines: Mc[] }

type Tab = 'users' | 'shifts' | 'depts' | 'machines' | 'email' | 'forms';
const ROLE: Record<SUser['role'], string> = { admin: 'Admin', manager: 'Manager', operator: 'Operator' };
const errText = (e: unknown, f: string) => (e instanceof ApiError ? e.text : f);

/** Admin Settings, as approved: users & access, shifts, departments & check sheets — plus machines, email and forms. */
export function SettingsPage() {
  const cs = useCs();
  const [tab, setTab] = useState<Tab>('users');
  const [data, setData] = useState<SettingsData | null>(null);
  const load = useCallback(async () => {
    try { setData(await api.get<SettingsData>(`${cs.base}/settings`)); } catch (e) { cs.toast(errText(e, 'Could not load the settings.')); }
  }, [cs]);
  useEffect(() => { void load(); }, [load]);
  usePage({ title: 'Admin Settings', sub: 'Users, shifts, departments and check-sheet mapping, machines, email notifications and forms' }, []);

  const tabs: [Tab, string, number | null][] = [
    ['users', 'Users & access', data?.users.length ?? null], ['shifts', 'Shifts', data?.shifts.length ?? null], ['depts', 'Departments & check sheets', data?.departments.length ?? null],
    ['machines', 'Machines', data?.machines.length ?? null], ['email', 'Email notifications', null],
    ...(cs.can(P.FormDesign) ? [['forms', 'Forms', cs.boot.templates.length] as [Tab, string, number]] : []),
  ];
  if (!cs.can(P.Settings)) return <div className="empty">Only an admin can open Admin Settings.</div>;
  return (
    <>
      <div className="set-tabs">{tabs.map(([k, l, c]) => <button key={k} type="button" className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{l}{c != null ? <span className="c">{c}</span> : null}</button>)}</div>
      {tab === 'forms' ? <FormsTab /> : tab === 'email' ? <EmailTab /> : !data ? <div className="panel"><div className="empty">Loading…</div></div>
        : tab === 'users' ? <UsersTab data={data} reload={load} /> : tab === 'shifts' ? <ShiftsTab data={data} reload={load} />
          : tab === 'depts' ? <DeptsTab data={data} reload={load} /> : <MachinesTab data={data} reload={load} />}
    </>
  );
}

// ------------------------------------------------------------------ check-sheet picker (grouped by category, "select all" per group)

function SheetPicker({ value, set, sheets }: { value: string[]; set: (v: string[]) => void; sheets: Tpl[] }) {
  const groups = CATEGORIES.map((g) => ({ g, items: sheets.filter((t) => t.categoryCode === g) })).filter((x) => x.items.length);
  return (
    <div className="sheet-picker">{groups.map(({ g, items }) => {
      const all = items.every((t) => value.includes(t.id));
      return (
        <div key={g} className="grp"><div className="grp-hd">{g}<span className="n">{items.length}</span>
          <button type="button" onClick={() => set(all ? value.filter((v) => !items.some((t) => t.id === v)) : [...new Set([...value, ...items.map((t) => t.id)])])}>{all ? 'Clear' : 'Select all'}</button></div>
          <div className="opts">{items.map((t) => (
            <label key={t.id} className="o" title={`${t.docCode} — ${t.name}`}><input type="checkbox" checked={value.includes(t.id)} onChange={(e) => set(e.target.checked ? [...value, t.id] : value.filter((v) => v !== t.id))} /><b>{t.docCode}</b>&nbsp;{t.name.replace(/ — .*$/, '')}</label>
          ))}</div></div>
      );
    })}</div>
  );
}

const Err = ({ msg }: { msg: string }) => (msg ? <div className="inline-err">{msg}</div> : null);

// ------------------------------------------------------------------ users & access

function UsersTab({ data, reload }: { data: SettingsData; reload: () => Promise<void> }) {
  const cs = useCs();
  const { canAnywhere } = useSession();
  const navigate = useNavigate();
  const [editing, setEditing] = useState<SUser | null>(null);
  const ops = data.users.filter((u) => u.role === 'operator');
  const unmapped = ops.filter((u) => !u.profile || (!u.profile.allSheets && !u.profile.templateIds.length));
  const dept = (id: string | null | undefined) => data.departments.find((d) => d.id === id)?.name ?? '—';
  const name = (id: string | null | undefined) => data.users.find((u) => u.id === id)?.displayName ?? '—';
  if (editing) return <UserForm u={editing} data={data} onDone={async (saved) => { setEditing(null); if (saved) { await reload(); await cs.reload(); } }} />;
  return (
    <>
      <div className="grid4">
        <div className="kpi"><div className="v">{data.users.filter((u) => u.isActive).length}</div><div className="l">Active users</div></div>
        <div className="kpi"><div className="v">{data.users.filter((u) => u.role === 'manager').length}</div><div className="l">Managers (approvers)</div></div>
        <div className="kpi"><div className="v">{ops.length}</div><div className="l">Operators</div></div>
        <div className="kpi"><div className="v" style={{ color: unmapped.length ? 'var(--nok)' : 'var(--ok)' }}>{unmapped.length}</div><div className="l">Operators with no check sheet mapped</div></div>
      </div>
      <div className="panel">
        <div className="panel-hd"><div><div className="panel-title">Users</div><div className="panel-meta">Everyone with a Check Sheets role in this plant. Set their shift, department, approver and the check sheets each operator can fill. Logins, passwords and roles are managed in the portal&apos;s user administration.</div></div>
          {canAnywhere(Permissions.UsersManage) ? <button type="button" className="btn" onClick={() => navigate('/admin/users')}>+ New user</button> : null}</div>
        <div className="scroll-x"><table className="report x" data-name="Users"><thead><tr><th>Name</th><th>Username</th><th>Role</th><th>Department</th><th>Shift</th><th>Check sheets</th><th>Approver</th><th>Email</th><th>Status</th><th /></tr></thead>
          <tbody>{data.users.map((u) => {
            const p = u.profile;
            return (
              <tr key={u.id}><td><b>{u.displayName}</b><div className="nm" style={{ fontSize: 11, color: 'var(--ink-3)', fontWeight: 500 }}>{p?.designation ?? ''}{p?.employeeId ? ` · Emp ${p.employeeId}` : ''}</div></td>
                <td>{u.userName}</td><td><span className={`role-badge ${u.role}`}>{ROLE[u.role]}</span></td><td>{dept(p?.departmentId)}</td>
                <td><span className={`sh-pill ${p?.shiftCode ? '' : 'G'}`}>{p?.shiftCode ? p.shiftCode + '-shift' : 'General'}</span></td>
                <td>{u.role !== 'operator' || p?.allSheets ? <span style={{ color: 'var(--ink-3)' }}>All{p?.allSheets && u.role === 'operator' ? ' (department)' : ''}</span>
                  : p?.templateIds.length ? <><b>{p.templateIds.length}</b> <span style={{ color: 'var(--ink-3)' }}>of {cs.boot.templates.length}</span></> : <span style={{ color: '#B3261E', fontWeight: 700 }}>None mapped</span>}</td>
                <td>{u.role === 'operator' ? name(p?.approverUserId ?? data.departments.find((d) => d.id === p?.departmentId)?.headUserId) : '—'}</td>
                <td>{!u.hasEmail ? <span style={{ color: 'var(--ink-3)' }}>no address</span> : p && !p.receiveEmails ? 'off' : 'on'}</td>
                <td><span className={`st-pill ${u.isActive ? 'on' : 'off'}`}>{u.isActive ? 'Active' : 'Inactive'}</span></td>
                <td className="nw"><button type="button" className="btn ghost sm" onClick={() => setEditing(u)}>Edit</button></td></tr>
            );
          })}</tbody></table></div>
      </div>
    </>
  );
}

function UserForm({ u, data, onDone }: { u: SUser; data: SettingsData; onDone: (saved: boolean) => void }) {
  const cs = useCs();
  const p = u.profile;
  const firstDept = data.departments.find((d) => d.isActive);
  const [f, setF] = useState({
    employeeId: p?.employeeId ?? '', designation: p?.designation ?? '', departmentId: p?.departmentId ?? firstDept?.id ?? '', shiftCode: p?.shiftCode ?? (u.role === 'operator' ? 'A' : 'G'),
    engineerName: p?.engineerName ?? '', approverUserId: p?.approverUserId ?? '', allSheets: p?.allSheets ?? false, receiveEmails: p?.receiveEmails ?? true,
  });
  const [sheets, setSheets] = useState<string[]>(p?.templateIds ?? firstDept?.templateIds ?? []);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const op = u.role === 'operator';
  const approvers = data.users.filter((x) => x.role !== 'operator' && x.id !== u.id && x.isActive);
  const set = (k: keyof typeof f, v: string | boolean) => { setF({ ...f, [k]: v }); setErr(''); };
  const save = async () => {
    if (!f.designation.trim()) return setErr('Enter the title / designation.');
    if (!f.departmentId) return setErr('Choose the department.');
    if (op && !f.allSheets && !sheets.length) return setErr('Map at least one check sheet to this operator.');
    setBusy(true);
    try {
      await api.put(`${cs.base}/settings/users/${u.id}`, {
        employeeId: f.employeeId.trim() || null, designation: f.designation.trim(), departmentId: f.departmentId || null, shiftCode: f.shiftCode === 'G' ? null : f.shiftCode,
        engineerName: f.engineerName.trim() || null, approverUserId: f.approverUserId || null, allSheets: f.allSheets, templateIds: op ? sheets : [], receiveEmails: f.receiveEmails,
      });
      cs.toast('User updated — ' + u.displayName); onDone(true);
    } catch (e) { setErr(errText(e, 'Could not save.')); } finally { setBusy(false); }
  };
  const rq = <span className="req">*</span>;
  return (
    <div className="panel entry-form">
      <div className="panel-hd"><div><div className="panel-title">Edit user — {u.displayName}</div><div className="panel-meta">{u.userName} · {ROLE[u.role]} · shift, department, approver and the check sheets this person can fill</div></div></div>
      <div className="chart-card-title" style={{ marginBottom: 8 }}>Profile</div>
      <div className="entry-grid">
        <div className="f-field"><label htmlFor="us-emp">Employee ID</label><input id="us-emp" maxLength={20} value={f.employeeId} onChange={(e) => set('employeeId', e.target.value)} /></div>
        <div className="f-field"><label htmlFor="us-title">Title / designation {rq}</label><input id="us-title" maxLength={60} value={f.designation} placeholder="e.g. Shift Operator — VS Assembly" onChange={(e) => set('designation', e.target.value)} /></div>
        <div className="f-field"><label htmlFor="us-eng">Engineer auto-filled on sheets</label><input id="us-eng" maxLength={100} list="csPeople" value={f.engineerName} placeholder="Department default if empty" onChange={(e) => set('engineerName', e.target.value)} /></div>
      </div>
      <div className="chart-card-title" style={{ margin: '6px 0 8px' }}>Shift &amp; department</div>
      <div className="entry-grid">
        <div className="f-field"><label htmlFor="us-shift">Assigned shift {rq}</label><select id="us-shift" value={f.shiftCode} onChange={(e) => set('shiftCode', e.target.value)}>
          {data.shifts.map((s) => <option key={s.code} value={s.code}>{s.code}-shift ({s.start}–{s.end})</option>)}<option value="G">General (all shifts)</option></select>
          <div className="locked-note">The user fills sheets for this shift; operators cannot change it on the form.</div></div>
        <div className="f-field"><label htmlFor="us-dept">Department {rq}</label><select id="us-dept" value={f.departmentId} onChange={(e) => set('departmentId', e.target.value)}>
          <option value="">Choose…</option>{data.departments.filter((d) => d.isActive || d.id === f.departmentId).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}</select></div>
        {op ? <div className="f-field"><label htmlFor="us-rt">Check sheets approved by</label><select id="us-rt" value={f.approverUserId} onChange={(e) => set('approverUserId', e.target.value)}>
          <option value="">Department head (default)</option>{approvers.map((x) => <option key={x.id} value={x.id}>{x.displayName}{x.profile?.designation ? ' — ' + x.profile.designation : ''}</option>)}</select></div> : null}
        <div className="f-field"><label htmlFor="us-mail">Email notifications</label><select id="us-mail" value={f.receiveEmails ? '1' : '0'} onChange={(e) => set('receiveEmails', e.target.value === '1')}>
          <option value="1">On{u.hasEmail ? '' : ' (no email address yet)'}</option><option value="0">Off — no Check Sheets emails</option></select></div>
      </div>
      {op ? (
        <>
          <div className="chart-card-title" style={{ margin: '6px 0 4px' }}>Check sheet mapping</div>
          <label className="chkl" style={{ display: 'flex', gap: 8, alignItems: 'center', fontSize: 12.5, margin: '4px 0 10px' }}><input type="checkbox" checked={f.allSheets} onChange={(e) => set('allSheets', e.target.checked)} /> Every check sheet of the department (follows the department&apos;s list)</label>
          {f.allSheets ? null : <>
            <div className="pick-bar"><span><b>{sheets.length}</b> of {cs.boot.templates.length} selected</span>
              <button type="button" className="btn ghost sm" onClick={() => { const d = data.departments.find((x) => x.id === f.departmentId); if (d) { setSheets(d.templateIds); cs.toast('Check sheets copied from ' + d.name + '.'); } }}>Use department&apos;s sheets</button>
              <button type="button" className="btn ghost sm" onClick={() => setSheets(cs.boot.templates.map((t) => t.id))}>Select all</button>
              <button type="button" className="btn ghost sm" onClick={() => setSheets([])}>Clear</button></div>
            <SheetPicker value={sheets} set={setSheets} sheets={cs.boot.templates} />
          </>}
        </>
      ) : null}
      <Err msg={err} />
      <div className="form-actions"><button type="button" className="btn" disabled={busy} onClick={() => void save()}>Save changes</button><button type="button" className="btn ghost" onClick={() => onDone(false)}>Cancel</button></div>
    </div>
  );
}

// ------------------------------------------------------------------ shifts

function ShiftsTab({ data, reload }: { data: SettingsData; reload: () => Promise<void> }) {
  const cs = useCs();
  const [rows, setRows] = useState(data.shifts.map((s) => ({ ...s })));
  const [busy, setBusy] = useState(false);
  const users = (code: string | null) => data.users.filter((u) => (u.profile?.shiftCode ?? null) === code);
  const save = async () => {
    setBusy(true);
    try { await api.put(`${cs.base}/settings/shifts`, rows.map((r) => ({ code: r.code, start: r.start, end: r.end }))); cs.toast('Shift timings saved.'); await reload(); await cs.reload(); }
    catch (e) { cs.toast(errText(e, 'Could not save the shifts.')); } finally { setBusy(false); }
  };
  return (
    <div className="panel">
      <div className="panel-hd"><div><div className="panel-title">Shift timings</div><div className="panel-meta">Start and end time of each shift. Users are assigned to a shift in Users &amp; access; &quot;General&quot; users (admins, managers) see every shift.</div></div></div>
      <div className="shift-grid">
        {rows.map((s, i) => (
          <div key={s.code} className="shift-card"><div className="h"><span className="sym">{s.symbol}</span>{s.code}-shift</div>
            <div className="row">
              <div className="f-field"><label htmlFor={`sh-s-${s.code}`}>Start</label><input type="time" id={`sh-s-${s.code}`} value={s.start} onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, start: e.target.value } : x)))} /></div>
              <div className="f-field"><label htmlFor={`sh-e-${s.code}`}>End</label><input type="time" id={`sh-e-${s.code}`} value={s.end} onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, end: e.target.value } : x)))} /></div>
            </div>
            <div className="who"><b>{users(s.code).length}</b> user(s): {users(s.code).map((u) => u.displayName).join(', ') || '—'}</div></div>
        ))}
        <div className="shift-card"><div className="h"><span className="sym">G</span>General</div><div className="who" style={{ marginTop: 14 }}>Not tied to a shift — for admins and managers who review all shifts.</div>
          <div className="who"><b>{users(null).length}</b> user(s): {users(null).map((u) => u.displayName).join(', ') || '—'}</div></div>
      </div>
      <div className="form-actions"><button type="button" className="btn" disabled={busy} onClick={() => void save()}>Save shift timings</button></div>
    </div>
  );
}

// ------------------------------------------------------------------ departments & check sheets

function DeptsTab({ data, reload }: { data: SettingsData; reload: () => Promise<void> }) {
  const cs = useCs();
  const [editing, setEditing] = useState<Dept | 'new' | null>(null);
  const del = async (d: Dept) => {
    if (!window.confirm(`Delete department ${d.name}?`)) return;
    try { await api.del(`${cs.base}/settings/departments/${d.id}`); cs.toast('Department removed'); await reload(); } catch (e) { cs.toast(errText(e, 'Could not delete.')); }
  };
  if (editing) return <DeptForm d={editing === 'new' ? null : editing} data={data} onDone={async (saved) => { setEditing(null); if (saved) { await reload(); await cs.reload(); } }} />;
  return (
    <div className="panel">
      <div className="panel-hd"><div><div className="panel-title">Departments</div><div className="panel-meta">Each department has a head (default approver) and a set of check sheets. A new operator in the department gets these sheets, and you can fine-tune per user.</div></div>
        <button type="button" className="btn" onClick={() => setEditing('new')}>+ New department</button></div>
      <div className="scroll-x"><table className="report x" data-name="Departments"><thead><tr><th>Department</th><th>Head / approver</th><th>Engineer</th><th>Check sheets mapped</th><th>Users</th><th>Status</th><th /></tr></thead>
        <tbody>{data.departments.map((d) => {
          const n = data.users.filter((u) => u.profile?.departmentId === d.id).length;
          return (
            <tr key={d.id}><td><b>{d.name}</b><div className="nm" style={{ fontSize: 11, color: 'var(--ink-3)' }}>Code: {d.code}</div></td>
              <td>{data.users.find((u) => u.id === d.headUserId)?.displayName ?? '—'}</td><td>{d.engineerName ?? '—'}</td>
              <td><div className="chip-list">{d.templateIds.slice(0, 5).map((id) => <span key={id} className="mchip">{cs.tpl(id)?.docCode ?? '?'}</span>)}{d.templateIds.length > 5 ? <span className="mchip more">+{d.templateIds.length - 5}</span> : null}{d.templateIds.length ? null : <span style={{ color: '#B3261E' }}>None</span>}</div></td>
              <td>{n}</td><td><span className={`st-pill ${d.isActive ? 'on' : 'off'}`}>{d.isActive ? 'Active' : 'Inactive'}</span></td>
              <td className="nw"><button type="button" className="btn ghost sm" onClick={() => setEditing(d)}>Edit</button>{n ? null : <> <button type="button" className="btn ghost sm" style={{ color: '#B3261E' }} onClick={() => void del(d)}>Delete</button></>}</td></tr>
          );
        })}</tbody></table></div>
    </div>
  );
}

function DeptForm({ d, data, onDone }: { d: Dept | null; data: SettingsData; onDone: (saved: boolean) => void }) {
  const cs = useCs();
  const [f, setF] = useState({ code: d?.code ?? '', name: d?.name ?? '', headUserId: d?.headUserId ?? '', engineerName: d?.engineerName ?? '', isActive: d?.isActive ?? true });
  const [sheets, setSheets] = useState<string[]>(d?.templateIds ?? []);
  const [apply, setApply] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const heads = data.users.filter((u) => u.role !== 'operator' && u.isActive);
  const opsIn = data.users.filter((u) => u.role === 'operator' && u.profile?.departmentId === d?.id).length;
  const save = async () => {
    if (!f.name.trim()) return setErr('Enter the department name.');
    if (!/^[A-Za-z0-9-]{1,16}$/.test(f.code.trim())) return setErr('Code: 1–16 letters, digits or dashes.');
    setBusy(true);
    try {
      const body = { code: f.code.trim().toUpperCase(), name: f.name.trim(), headUserId: f.headUserId || null, engineerName: f.engineerName.trim() || null, templateIds: sheets, applyToOperators: apply, isActive: f.isActive };
      if (d) await api.put(`${cs.base}/settings/departments/${d.id}`, body); else await api.post(`${cs.base}/settings/departments`, body);
      cs.toast((d ? 'Department saved — ' : 'Department created — ') + f.name); onDone(true);
    } catch (e) { setErr(errText(e, 'Could not save.')); } finally { setBusy(false); }
  };
  return (
    <div className="panel entry-form">
      <div className="panel-hd"><div><div className="panel-title">{d ? 'Edit department — ' + d.name : 'New department'}</div><div className="panel-meta">Map the check sheets used in this department</div></div></div>
      <div className="entry-grid">
        <div className="f-field"><label htmlFor="dp-name">Department name <span className="req">*</span></label><input id="dp-name" maxLength={100} value={f.name} placeholder="e.g. Dyeing Plant" onChange={(e) => setF({ ...f, name: e.target.value })} /></div>
        <div className="f-field"><label htmlFor="dp-id">Code <span className="req">*</span></label><input id="dp-id" maxLength={16} value={f.code} disabled={!!d} placeholder="e.g. DYE" onChange={(e) => setF({ ...f, code: e.target.value })} /></div>
        <div className="f-field"><label htmlFor="dp-head">Head / default approver</label><select id="dp-head" value={f.headUserId} onChange={(e) => setF({ ...f, headUserId: e.target.value })}>
          <option value="">—</option>{heads.map((x) => <option key={x.id} value={x.id}>{x.displayName}{x.profile?.designation ? ' — ' + x.profile.designation : ''}</option>)}</select></div>
        <div className="f-field"><label htmlFor="dp-eng">Default engineer (E1 &amp; above)</label><input id="dp-eng" maxLength={100} list="csPeople" value={f.engineerName} onChange={(e) => setF({ ...f, engineerName: e.target.value })} /></div>
        {d ? <div className="f-field"><label htmlFor="dp-act">Status</label><select id="dp-act" value={f.isActive ? '1' : '0'} onChange={(e) => setF({ ...f, isActive: e.target.value === '1' })}><option value="1">Active</option><option value="0">Inactive</option></select></div> : null}
      </div>
      <div className="chart-card-title" style={{ margin: '6px 0 4px' }}>Check sheets in this department</div>
      <div className="pick-bar"><span><b>{sheets.length}</b> of {cs.boot.templates.length} selected</span>
        <button type="button" className="btn ghost sm" onClick={() => setSheets(cs.boot.templates.map((t) => t.id))}>Select all</button><button type="button" className="btn ghost sm" onClick={() => setSheets([])}>Clear</button></div>
      <SheetPicker value={sheets} set={setSheets} sheets={cs.boot.templates} />
      {d ? <label className="chkl" style={{ marginTop: 12, display: 'flex', gap: 8, alignItems: 'center', fontSize: 12.5 }}><input type="checkbox" checked={apply} onChange={(e) => setApply(e.target.checked)} /> Also apply this list to the {opsIn} operator(s) in this department</label> : null}
      <Err msg={err} />
      <div className="form-actions"><button type="button" className="btn" disabled={busy} onClick={() => void save()}>{d ? 'Save department' : 'Create department'}</button><button type="button" className="btn ghost" onClick={() => onDone(false)}>Cancel</button></div>
    </div>
  );
}

// ------------------------------------------------------------------ machines (the machine master used by every M/C drop-down)

function MachinesTab({ data, reload }: { data: SettingsData; reload: () => Promise<void> }) {
  const cs = useCs();
  const blank = { machineType: '', serialNo: '', kind: 'MODULE', isActive: true };
  const [edit, setEdit] = useState<{ id: string | null; f: typeof blank } | null>(null);
  const [err, setErr] = useState('');
  const kinds = [...new Set(['CLOSE DEVELOP', 'OPEN DEVELOP', 'MODULE', ...data.machines.map((m) => m.kind)])];
  const save = async () => {
    if (!edit) return;
    if (!edit.f.machineType.trim() || !edit.f.serialNo.trim() || !edit.f.kind.trim()) return setErr('Enter M/C type, Sr. No. and type.');
    try {
      const body = { machineType: edit.f.machineType.trim(), serialNo: edit.f.serialNo.trim(), kind: edit.f.kind.trim(), isActive: edit.f.isActive };
      if (edit.id) await api.put(`${cs.base}/settings/machines/${edit.id}`, body); else await api.post(`${cs.base}/settings/machines`, body);
      cs.toast('Machine saved — ' + body.machineType + ' / ' + body.serialNo); setEdit(null); setErr(''); await reload(); await cs.reload();
    } catch (e) { setErr(errText(e, 'Could not save.')); }
  };
  return (
    <div className="panel">
      <div className="panel-hd"><div><div className="panel-title">Machine master ({data.machines.length})</div><div className="panel-meta">M/C type, M/C Sr. No. and type — offered in every M/C drop-down. Deactivate a machine that is no longer used; its records stay.</div></div>
        <button type="button" className="btn" onClick={() => { setEdit({ id: null, f: blank }); setErr(''); }}>+ New machine</button></div>
      {edit ? (
        <div className="entry-form" style={{ marginBottom: 14 }}>
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="mc-t">M/C type <span className="req">*</span></label><input id="mc-t" maxLength={40} value={edit.f.machineType} placeholder="e.g. F64008E2-M" onChange={(e) => setEdit({ ...edit, f: { ...edit.f, machineType: e.target.value } })} /></div>
            <div className="f-field"><label htmlFor="mc-s">M/C Sr. No. <span className="req">*</span></label><input id="mc-s" maxLength={20} value={edit.f.serialNo} onChange={(e) => setEdit({ ...edit, f: { ...edit.f, serialNo: e.target.value } })} /></div>
            <div className="f-field"><label htmlFor="mc-k">Type <span className="req">*</span></label><input id="mc-k" maxLength={40} list="mcKinds" value={edit.f.kind} onChange={(e) => setEdit({ ...edit, f: { ...edit.f, kind: e.target.value } })} /><datalist id="mcKinds">{kinds.map((k) => <option key={k} value={k} />)}</datalist></div>
            <div className="f-field"><label htmlFor="mc-a">Status</label><select id="mc-a" value={edit.f.isActive ? '1' : '0'} onChange={(e) => setEdit({ ...edit, f: { ...edit.f, isActive: e.target.value === '1' } })}><option value="1">Active</option><option value="0">Inactive</option></select></div>
          </div>
          <Err msg={err} />
          <div className="form-actions"><button type="button" className="btn" onClick={() => void save()}>Save machine</button><button type="button" className="btn ghost" onClick={() => setEdit(null)}>Cancel</button></div>
        </div>
      ) : null}
      <div className="scroll-x"><table className="report x" data-name="Machines"><thead><tr><th>M/C (as written on sheets)</th><th>M/C type</th><th>M/C Sr. No.</th><th>Type</th><th>Status</th><th /></tr></thead>
        <tbody>{data.machines.map((m) => <tr key={m.id}><td><b>{m.code}</b></td><td>{m.machineType}</td><td>{m.serialNo}</td><td>{m.kind}</td><td><span className={`st-pill ${m.isActive ? 'on' : 'off'}`}>{m.isActive ? 'Active' : 'Inactive'}</span></td>
          <td><button type="button" className="btn ghost sm" onClick={() => { setEdit({ id: m.id, f: { machineType: m.machineType, serialNo: m.serialNo, kind: m.kind, isActive: m.isActive } }); setErr(''); }}>Edit</button></td></tr>)}</tbody></table></div>
    </div>
  );
}

// ------------------------------------------------------------------ email notifications

interface Notif { onSubmitted: boolean; onSentBack: boolean; onApproved: boolean; reminderEnabled: boolean; reminderAfterHours: number; reminderTime: string; lastReminderDate: string | null; emailConfigured: boolean; linksConfigured: boolean }
interface LogRow { id: string; createdUtc: string; kind: string; to: string; subject: string; status: string; attempts: number; sentUtc: string | null; lastError: string | null }

function EmailTab() {
  const cs = useCs();
  const [n, setN] = useState<Notif | null>(null);
  const [log, setLog] = useState<LogRow[]>([]);
  const [busy, setBusy] = useState(false);
  const load = useCallback(async () => {
    try { const [a, b] = await Promise.all([api.get<Notif>(`${cs.base}/settings/notifications`), api.get<LogRow[]>(`${cs.base}/settings/notifications/log`)]); setN(a); setLog(b); }
    catch (e) { cs.toast(errText(e, 'Could not load the email settings.')); }
  }, [cs]);
  useEffect(() => { void load(); }, [load]);
  if (!n) return <div className="panel"><div className="empty">Loading…</div></div>;
  const save = async () => {
    setBusy(true);
    try { await api.put(`${cs.base}/settings/notifications`, { onSubmitted: n.onSubmitted, onSentBack: n.onSentBack, onApproved: n.onApproved, reminderEnabled: n.reminderEnabled, reminderAfterHours: n.reminderAfterHours, reminderTime: n.reminderTime }); cs.toast('Email settings saved.'); await load(); }
    catch (e) { cs.toast(errText(e, 'Could not save.')); } finally { setBusy(false); }
  };
  const test = async () => {
    try { const r = await api.post<{ to: string }>(`${cs.base}/settings/notifications/test`); cs.toast(`Test email queued to ${r.to}.`); await load(); } catch (e) { cs.toast(errText(e, 'Could not send a test email.')); }
  };
  const tog = (k: keyof Notif, label: ReactNode, small: ReactNode) => (
    <div className="toggle"><div>{label}<small>{small}</small></div><label className="sw"><input type="checkbox" checked={!!n[k]} onChange={(e) => setN({ ...n, [k]: e.target.checked })} /><span /></label></div>
  );
  return (
    <>
      {!n.emailConfigured ? <div className="banner"><div><b>Email sending is not switched on for this server yet.</b> Emails are queued and will be sent once the mail server (SMTP) is configured by the administrator.</div></div> : null}
      <div className="cfg-grid">
        <div className="panel">
          <div className="panel-hd"><div><div className="panel-title">Email notifications</div><div className="panel-meta">Who is emailed, for this plant. A user can switch their emails off in Users &amp; access.</div></div></div>
          {tog('onSubmitted', 'Sheet submitted or resubmitted', 'To the approver, with a link that opens the record')}
          {tog('onSentBack', 'Sheet sent back', 'To the operator, with the manager’s remark')}
          {tog('onApproved', 'Sheet approved', 'To the operator')}
          {tog('reminderEnabled', 'Daily reminder', 'To each approver: sheets still waiting for a decision')}
          <div className="entry-grid c2" style={{ marginTop: 8 }}>
            <div className="f-field"><label htmlFor="rm-h">Remind about sheets waiting longer than (hours)</label><input id="rm-h" type="number" min={1} max={720} value={n.reminderAfterHours} onChange={(e) => setN({ ...n, reminderAfterHours: Math.max(1, Math.min(720, +e.target.value || 1)) })} /></div>
            <div className="f-field"><label htmlFor="rm-t">Reminder time (plant time)</label><input id="rm-t" type="time" value={n.reminderTime} onChange={(e) => setN({ ...n, reminderTime: e.target.value })} /></div>
          </div>
          <div className="ph">Last reminder sent: {n.lastReminderDate ?? '—'}{n.linksConfigured ? '' : ' · links in emails are off until the portal address is configured'}</div>
          <div className="form-actions"><button type="button" className="btn" disabled={busy} onClick={() => void save()}>Save email settings</button><button type="button" className="btn ghost" onClick={() => void test()}>Send test email to me</button></div>
        </div>
        <div className="panel">
          <div className="panel-hd"><div><div className="panel-title">Email log ({log.length})</div><div className="panel-meta">The latest Check Sheets emails of this plant and whether they were sent.</div></div></div>
          {log.length ? <div className="scroll-x"><table className="report" style={{ fontSize: 11.5 }}><thead><tr><th>Queued</th><th>To</th><th>Subject</th><th>Status</th></tr></thead>
            <tbody>{log.map((l) => <tr key={l.id} title={l.lastError ?? ''}><td className="nw">{fmtTs(l.createdUtc)}</td><td>{l.to}</td><td>{l.subject}</td>
              <td><span className={`astate ${l.status === 'sent' ? 'sent' : l.status === 'failed' ? 'cancelled' : 'queued'}`}>{l.status}{l.attempts > 1 ? ` (${l.attempts})` : ''}</span></td></tr>)}</tbody></table></div>
            : <div className="note">No emails yet.</div>}
        </div>
      </div>
    </>
  );
}
