import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { CycleSource, JobMachine, JobsTodayResponse, RejectReasonDto } from '../../api/types';
import { Permissions } from '../../api/types';
import { useSession } from '../../auth/Session';
import { KindBadge } from '../../components/production';
import { plantTime } from '../../util/format';
import { localName } from '../../i18n';

export function cycleSourceText(s: CycleSource, t: (k: string, d: string) => string) {
  return s === 'component' ? t('prod.src.component', 'component on this machine') : s === 'routing' ? t('prod.src.routing', 'job standard') : t('prod.src.machine', 'machine default');
}

/** Change component: the operator says what the machine runs now; the target follows that component's cycle time. */
function ComponentDrawer({ m, onClose, onSaved }: { m: JobMachine; onClose: () => void; onSaved: (text: string) => void }) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const running = m.orders.find((o) => o.running);
  const [material, setMaterial] = useState(m.components.find((c) => c.material !== running?.material)?.material ?? m.components[0]?.material ?? '');
  const [job, setJob] = useState('');
  const [qty, setQty] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const submit = async () => {
    if (!plant) return;
    setSaving(true); setError(null);
    try {
      const r = await api.post<{ orderNumber: string }>(`api/production/plants/${plant.id}/jobs/start`, { machineId: m.machine.machineId, material, jobNumber: job || null, quantity: qty ? Number(qty) : null });
      onSaved(t('jobs.started', '{{m}} now runs {{c}} (job {{j}}).', { m: m.machine.displayName, c: material, j: r.orderNumber }));
    } catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
    finally { setSaving(false); }
  };
  return (
    <div className="drawer-back" onClick={onClose}>
      <div className="drawer cs-form" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-hd">
          <div><h2>{t('jobs.changeTitle', 'Change component')}</h2><div className="meta"><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /> · {m.machine.process}{running ? ` · ${t('jobs.nowRuns', 'now runs')} ${running.material}` : ''}</div></div>
          <button type="button" className="btn ghost" onClick={onClose}>{t('checks.close', 'Close')}</button>
        </div>
        <div className="panel jb-form">
          <div className="field"><small>{t('jobs.component', 'Component')}</small>
            {m.components.length === 0 ? <div className="alert error">{t('jobs.noComponents', 'No components with a cycle time for this machine. Add them in Administration → Cycle Times.')}</div> : null}
            <div className="jb-comps">
              {m.components.map((c) => (
                <button type="button" key={c.material} className={`jb-comp${material === c.material ? ' sel' : ''}`} onClick={() => setMaterial(c.material)}>
                  <b>{c.material}</b><span>{c.description}</span><small>{t('jobs.cycleIs', 'cycle {{s}} s', { s: Math.round(c.cycleSeconds) })} · {Math.floor(3600 / c.cycleSeconds)} {t('jobs.perHour', 'per hour')}</small>
                </button>
              ))}
            </div>
          </div>
          <div className="jb-row">
            <label className="field"><small>{t('jobs.jobNo', 'Job / lot number (optional)')}</small><input value={job} maxLength={20} onChange={(e) => setJob(e.target.value)} placeholder={t('jobs.auto', 'made up if empty')} /></label>
            <label className="field"><small>{t('jobs.plannedQty', 'Quantity (optional)')}</small><input type="number" min={1} value={qty} onChange={(e) => setQty(e.target.value)} /></label>
          </div>
          {error ? <div className="alert error">{error}</div> : null}
          <div className="cs-submit">
            <span className="meta">{t('jobs.changeEffect', 'From now on, the target on this machine is counted with this component\'s cycle time.')}</span>
            <button type="button" className="btn primary" disabled={saving || !material} onClick={() => void submit()}>{t('jobs.start', 'Start this component')}</button>
          </div>
        </div>
      </div>
    </div>
  );
}

/** The rejection form: job, quantity, reason and what happens to the parts. */
function RejectDrawer({ m, r, onClose, onSaved }: { m: JobMachine; r: JobsTodayResponse; onClose: () => void; onSaved: (text: string) => void }) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [previous, setPrevious] = useState(false);
  const orders = previous ? m.previousOrders : m.orders;
  const [order, setOrder] = useState(orders.find((o) => o.running)?.orderNumber ?? orders[orders.length - 1]?.orderNumber ?? '');
  const [qty, setQty] = useState('');
  const [reason, setReason] = useState('');
  const [disposition, setDisposition] = useState<'scrap' | 'rework'>('scrap');
  const [remarks, setRemarks] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const job = orders.find((o) => o.orderNumber === order);
  const left = job ? job.made - job.rejected : 0;
  const groups = useMemo(() => {
    const g = new Map<string, RejectReasonDto[]>();
    for (const x of r.reasons) g.set(x.category, [...(g.get(x.category) ?? []), x]);
    return [...g.entries()];
  }, [r.reasons]);

  const pickShift = (prev: boolean) => {
    setPrevious(prev);
    const list = prev ? m.previousOrders : m.orders;
    setOrder(list.find((o) => o.running)?.orderNumber ?? list[list.length - 1]?.orderNumber ?? '');
  };
  const submit = async () => {
    if (!plant) return;
    setSaving(true); setError(null);
    try {
      await api.post(`api/production/plants/${plant.id}/rejections`, { machineId: m.machine.machineId, previousShift: previous, orderNumber: order || null, quantity: Number(qty), reasonCode: reason, disposition, remarks: remarks || null });
      onSaved(t('jobs.saved', '{{q}} rejected parts recorded on {{m}}, job {{o}}.', { q: qty, m: m.machine.displayName, o: order || '—' }));
    } catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
    finally { setSaving(false); }
  };

  return (
    <div className="drawer-back" onClick={onClose}>
      <div className="drawer cs-form" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-hd">
          <div><h2>{t('jobs.enterTitle', 'Enter rejected parts')}</h2><div className="meta"><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /> · {m.machine.process}</div></div>
          <button type="button" className="btn ghost" onClick={onClose}>{t('checks.close', 'Close')}</button>
        </div>
        <div className="panel jb-form">
          <div className="field"><small>{t('prod.shift', 'Shift')}</small>
            <div className="chips">
              <button type="button" className={`chip${!previous ? ' active' : ''}`} onClick={() => pickShift(false)}>{t('jobs.thisShift', 'This shift')} ({r.shift?.code})</button>
              {r.previous ? <button type="button" className={`chip${previous ? ' active' : ''}`} onClick={() => pickShift(true)}>{t('jobs.prevShift', 'Previous shift')} ({r.previous.code}, {plantTime(r.previous.startUtc, plant?.timeZone ?? 'UTC', { day: '2-digit', month: 'short' })})</button> : null}
            </div>
          </div>
          <label className="field"><small>{t('jobs.job', 'Job')}</small>
            <select value={order} onChange={(e) => setOrder(e.target.value)}>
              {orders.length === 0 ? <option value="">{t('jobs.noJobs', 'No job ran in this shift')}</option> : null}
              {orders.map((o) => <option key={o.orderNumber} value={o.orderNumber}>{o.orderNumber} · {o.material} {o.description}{o.running ? ` · ${t('jobs.running', 'running')}` : ''}</option>)}
            </select>
          </label>
          {job ? <div className="meta">{t('jobs.madeLeft', 'Made on this job in the shift: {{made}} · already rejected: {{rej}}', { made: job.made, rej: job.rejected })}</div> : null}
          <div className="jb-row">
            <label className="field"><small>{t('jobs.qty', 'Rejected quantity')}</small>
              <input type="number" inputMode="numeric" min={1} max={Math.max(1, left)} value={qty} onChange={(e) => setQty(e.target.value)} className="jb-qty" /></label>
            <div className="field"><small>{t('jobs.disposition', 'Parts are')}</small>
              <div className="cs-ok">
                <button type="button" className={`btn${disposition === 'scrap' ? ' sel-bad' : ''}`} onClick={() => setDisposition('scrap')}>{t('jobs.scrap', 'Scrap')}</button>
                <button type="button" className={`btn${disposition === 'rework' ? ' sel-warn' : ''}`} onClick={() => setDisposition('rework')}>{t('jobs.rework', 'Rework')}</button>
              </div>
            </div>
          </div>
          <div className="field"><small>{t('jobs.reason', 'Reason')}</small>
            <div className="jb-reasons">
              {groups.map(([cat, list]) => (
                <div key={cat}><span className="muted small">{cat}</span>
                  <div className="chips">{list.map((x) => <button type="button" key={x.code} className={`chip${reason === x.code ? ' active' : ''}`} onClick={() => setReason(x.code)}>{localName(x.name, x.localName)}</button>)}</div>
                </div>
              ))}
            </div>
          </div>
          <label className="field"><small>{t('checks.remarks', 'Remarks / action taken')}</small><textarea rows={2} maxLength={300} value={remarks} onChange={(e) => setRemarks(e.target.value)} /></label>
          {error ? <div className="alert error">{error}</div> : null}
          <div className="cs-submit">
            <span className="meta">{t('jobs.effect', 'Moves the parts from good to rejected: quality and OEE include them.')}</span>
            <button type="button" className="btn primary" disabled={saving || !(Number(qty) > 0) || !reason} onClick={() => void submit()}>{t('jobs.submit', 'Record rejection')}</button>
          </div>
        </div>
      </div>
    </div>
  );
}

/** Job entry on the floor: who runs each machine this shift, the jobs it ran, and the parts rejected against each job. */
export function JobEntryPage() {
  const { t } = useTranslation();
  const { plant, can, me } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const [r, setR] = useState<JobsTodayResponse | null>(null);
  const [entering, setEntering] = useState<JobMachine | null>(null);
  const [changing, setChanging] = useState<JobMachine | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [q, setQ] = useState('');
  const canEnter = can(Permissions.RejectsEnter);
  const canManage = can(Permissions.OrdersManage);

  const load = useCallback(async () => { if (plant) try { setR(await api.get<JobsTodayResponse>(`api/production/plants/${plant.id}/jobs/today`)); } catch { /* keep */ } }, [plant]);
  useEffect(() => { void load(); const h = window.setInterval(() => void load(), 30000); return () => window.clearInterval(h); }, [load]);

  const signOn = async (m: JobMachine) => {
    if (!plant) return;
    await api.post(`api/production/plants/${plant.id}/jobs/sign-on`, { machineId: m.machine.machineId });
    setNotice(t('jobs.signedOn', 'You are signed on to {{m}} for this shift.', { m: m.machine.displayName }));
    void load();
  };
  const remove = async (id: number) => {
    if (!plant || !window.confirm(t('jobs.confirmRemove', 'Remove this rejection? The parts count as good again.'))) return;
    try { await api.del(`api/production/plants/${plant.id}/rejections/${id}`); void load(); }
    catch (e) { setNotice(e instanceof ApiError ? e.message : t('app.error')); }
  };
  const machines = (r?.machines ?? []).filter((m) => !q || m.machine.displayName.toLowerCase().includes(q.toLowerCase()) || m.machine.process.toLowerCase().includes(q.toLowerCase()));
  const myName = me?.displayName || me?.userName;

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('jobs.title', 'Job entry')}</h2>
            <span className="meta">{r?.shift ? `${r.shift.name} · ${plantTime(r.shift.startUtc, tz, { weekday: 'short', day: '2-digit', month: 'short' })}` : t('app.loading')} · {t('jobs.hint', 'Sign on to the machines you run, and enter rejected parts against the job.')}</span></div>
          <input type="search" placeholder={t('jobs.search', 'Machine…')} value={q} onChange={(e) => setQ(e.target.value)} />
        </div>
        {notice ? <div className="alert ok">{notice}</div> : null}
      </div>

      <div className="cs-grid">
        {machines.map((m) => {
          const current = m.operators[m.operators.length - 1];
          const mine = current && (current.userId === me?.id || current.name === myName);
          const f = m.shift;
          const thisShift = m.rejections.filter((x) => x.shiftDate === r?.shift?.date && x.shiftCode === r?.shift?.code);
          return (
            <div key={m.machine.machineId} className="panel cs-card jb-card">
              <div className="cs-card-hd"><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /><span className="muted small">{m.machine.process}</span></div>
              <div className="jb-op">
                {current ? <span>{t('jobs.operator', 'Operator')}: <b>{current.name}</b> <span className="muted small">{t('jobs.since', 'since {{t}}', { t: plantTime(current.signedOnUtc, tz) })}</span></span>
                  : <span className="warn-text">{t('jobs.nobody', 'Nobody signed on this shift')}</span>}
                {canEnter && !mine ? <button type="button" className="btn sm" onClick={() => void signOn(m)}>{t('jobs.signOn', 'Sign on as me')}</button> : null}
              </div>
              <div className="jb-figs">
                <div><small>{t('jobs.made', 'Made')}</small><b>{f.good + f.reject}</b></div>
                <div><small>{t('jobs.rejected', 'Rejected')}</small><b className={f.reject ? 'bad-text' : ''}>{f.reject}</b></div>
                <div><small>{t('jobs.good', 'Good')}</small><b>{f.good}</b></div>
                <div><small>{t('jobs.target', 'Target so far')}</small><b>{Math.round(f.targetParts)}</b></div>
              </div>
              <div className="jb-jobs">
                {m.orders.length === 0 ? <div className="muted small">{t('jobs.noJobs', 'No job ran in this shift')}</div> : m.orders.map((o) => (
                  <div key={o.orderNumber} className="jb-job">
                    <span><b className="mono">{o.orderNumber}</b> {o.running ? <span className="pill pill-running">{t('jobs.running', 'running')}</span> : null}<br /><span className="small">{o.material} · {o.description}</span></span>
                    <span className="small right">{t('jobs.cycleIs', 'cycle {{s}} s', { s: Math.round(o.cycleSeconds) })}<br /><span className="muted">{cycleSourceText(o.cycleSource, t)}</span></span>
                    <span className="small right"><b>{o.made}</b> {t('jobs.madeShort', 'made')}<br /><span className={o.rejected ? 'bad-text' : 'muted'}>{o.rejected} {t('jobs.rejShort', 'rejected')}</span></span>
                  </div>
                ))}
              </div>
              {canEnter ? (
                <div className="jb-actions">
                  <button type="button" className="btn" onClick={() => { setNotice(null); setChanging(m); }}>{t('jobs.change', 'Change component')}</button>
                  <button type="button" className="btn primary" onClick={() => { setNotice(null); setEntering(m); }}>{t('jobs.enter', 'Enter rejected parts')}</button>
                </div>
              ) : null}
              {thisShift.length > 0 ? (
                <table className="table compact">
                  <tbody>
                    {thisShift.map((x) => (
                      <tr key={x.id}>
                        <td className="nowrap small">{plantTime(x.enteredUtc, tz)}</td>
                        <td className="num"><b className="bad-text">{x.quantity}</b></td>
                        <td className="small">{x.reasonName}<div className="muted">{x.orderNumber ?? ''} · {x.disposition === 'rework' ? t('jobs.rework', 'Rework') : t('jobs.scrap', 'Scrap')} · {x.enteredBy}</div></td>
                        <td>{x.mine || canManage ? <button type="button" className="btn sm ghost" title={t('ct.remove', 'Remove')} onClick={() => void remove(x.id)}>✕</button> : null}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              ) : null}
            </div>
          );
        })}
      </div>

      {changing ? <ComponentDrawer m={changing} onClose={() => setChanging(null)} onSaved={(text) => { setNotice(text); setChanging(null); void load(); }} /> : null}
      {entering && r ? <RejectDrawer m={entering} r={r} onClose={() => setEntering(null)} onSaved={(text) => { setNotice(text); setEntering(null); void load(); }} /> : null}
    </div>
  );
}
