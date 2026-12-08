import { useCallback, useEffect, useState } from 'react';
import { useNavigate } from 'react-router';
import { api, ApiError } from '../../../api/client';
import { useCs } from '../context';
import { countRes, fmtD, fmtTs, openRecord, readingsOOS, type Rec } from '../model';
import { I } from '../icons';
import { usePage } from '../page';
import { ApvPill } from '../entry/parts';
import { RejectDialog } from './RecordDialog';

/** Fired after an approval, a send-back or a resubmission so open lists reload. */
export const CHANGED = 'cs-changed';
export const notifyChanged = () => window.dispatchEvent(new Event(CHANGED));

function useOnChanged(fn: () => void) {
  useEffect(() => { window.addEventListener(CHANGED, fn); return () => window.removeEventListener(CHANGED, fn); }, [fn]);
}

type Tab = 'pending' | 'approved' | 'rejected' | 'all';

function row(cs: ReturnType<typeof useCs>, r: Rec) {
  const t = cs.tpl(r.templateId);
  const c = r.formKind === 'slider'
    ? { ok: new Set(r.responses.filter((x) => x.result === 'ok').map((x) => x.point)).size, nok: new Set(r.responses.filter((x) => x.result === 'nok').map((x) => x.point)).size }
    : countRes(r);
  return { t, c, oos: readingsOOS(r).length, mc: r.machineText || r.machineNo || '—', shift: r.shiftCode || '—' };
}

// ================================================================== Approval inbox (managers and admins)

export function ApprovalsPage() {
  const cs = useCs();
  const { toast } = cs;
  const [tab, setTab] = useState<Tab>('pending');
  const [data, setData] = useState<{ counts: { status: string; count: number }[]; allTeams: boolean; rows: Rec[] } | null>(null);
  const [sel, setSel] = useState<Set<string>>(new Set());
  const [reject, setReject] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  usePage({ title: 'Approvals', sub: <>Department: {cs.boot.me.departmentName ?? '—'} · approve or send back the check sheets submitted by your team</> }, [cs.boot.me.departmentName]);

  const load = useCallback(async () => {
    try { setData(await api.get(`${cs.base}/approvals?status=${tab}`)); setSel(new Set()); } catch { setData({ counts: [], allTeams: false, rows: [] }); }
  }, [cs.base, tab]);
  useEffect(() => { void load(); }, [load]);
  useOnChanged(load);

  const cnt = (k: Tab) => (data ? (k === 'all' ? data.counts.reduce((a, x) => a + x.count, 0) : data.counts.find((x) => x.status === k)?.count ?? 0) : 0);
  const rows = data?.rows ?? [];
  const pend = tab === 'pending';

  const approve = async (ids: string[]) => {
    if (!ids.length) return toast('Select at least one check sheet.');
    setBusy(true);
    try {
      if (ids.length === 1) {
        await api.post(`${cs.base}/submissions/${ids[0]}/approve`);
        toast('Approved — the check sheet now shows as approved.');
      } else {
        const r = await api.post<{ approved: number; skipped: number }>(`${cs.base}/approvals/approve-bulk`, { ids });
        toast(`${r.approved} check sheet${r.approved !== 1 ? 's' : ''} approved.${r.skipped ? ` ${r.skipped} skipped (already decided or not yours).` : ''}`);
      }
      notifyChanged();
    } catch (e) { toast(e instanceof ApiError ? e.text : 'Could not approve. Try again.'); } finally { setBusy(false); }
  };

  const tabs: [Tab, string][] = [['pending', 'Pending'], ['approved', 'Approved'], ['rejected', 'Sent back'], ['all', 'All']];
  const title = `${data?.allTeams ? 'All teams' : 'Your team'} — ${pend ? 'waiting for your approval' : tab === 'approved' ? 'approved' : tab === 'rejected' ? 'sent back for correction' : 'all submissions'} (${rows.length})`;

  return (
    <>
      <div className="apv-tabs">
        {tabs.map(([k, l]) => <button key={k} type="button" className={tab === k ? 'on' : ''} onClick={() => setTab(k)}>{l}<span className="c">{cnt(k)}</span></button>)}
        {pend && rows.length ? <button type="button" disabled={busy} style={{ marginLeft: 'auto', background: 'var(--ok)', color: '#fff', borderColor: 'var(--ok)' }} onClick={() => void approve([...sel])}>✓ Approve selected</button> : null}
      </div>
      <div className="panel">
        <div className="panel-hd"><div><div className="panel-title">{title}</div><div className="panel-meta">Click a row to open the full sheet with photos, then approve or send back with a remark.</div></div></div>
        {!data ? <div className="empty">Loading…</div> : rows.length ? (
          <div className="scroll-x"><table className="report x" data-name="Approvals">
            <thead><tr>
              {pend ? <th><input type="checkbox" className="rowchk" aria-label="Select all" checked={sel.size === rows.length && rows.length > 0}
                onChange={(e) => setSel(e.target.checked ? new Set(rows.map((r) => r.id)) : new Set())} /></th> : null}
              <th>Submitted</th><th>Doc. No.</th><th>Check sheet</th><th>M/C</th><th>Shift</th><th>Submitted by</th><th>OK</th><th>NOK</th><th>Status</th><th>{pend ? 'Action' : 'Decided by'}</th>
            </tr></thead>
            <tbody>{rows.map((r) => {
              const x = row(cs, r);
              return (
                <tr key={r.id} className="clickable" onClick={() => openRecord(r.id)}>
                  {pend ? <td onClick={(e) => e.stopPropagation()}><input type="checkbox" className="rowchk apvChk" aria-label="Select" checked={sel.has(r.id)}
                    onChange={(e) => { const n = new Set(sel); if (e.target.checked) n.add(r.id); else n.delete(r.id); setSel(n); }} /></td> : null}
                  <td className="nw">{fmtD(r.entryDate)}<div className="nm" style={{ fontSize: 10.5, color: 'var(--ink-3)' }}>{fmtTs(r.createdUtc)}</div></td>
                  <td><b>{x.t?.docCode}</b></td><td>{x.t?.name}</td><td>{x.mc}</td><td>{x.shift}</td><td>{r.submittedByName}</td>
                  <td className="tick-ok">{x.c.ok || ''}</td>
                  <td style={{ color: x.c.nok + x.oos ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{x.c.nok + x.oos || ''}</td>
                  <td><ApvPill status={r.status} /></td>
                  <td onClick={(e) => e.stopPropagation()} className="nw">
                    {pend ? <><button type="button" className="btn sm green" disabled={busy} onClick={() => void approve([r.id])}>✓ Approve</button>{' '}
                      <button type="button" className="btn ghost sm" onClick={() => setReject(r.id)}>Send back</button></>
                      : <>{r.decidedByName ?? '—'}<div className="nm" style={{ fontSize: 10.5, color: 'var(--ink-3)' }}>{fmtTs(r.decidedUtc)}</div></>}
                  </td>
                </tr>
              );
            })}</tbody>
          </table></div>
        ) : <div className="empty">{pend ? 'Nothing waiting — every submitted check sheet is decided.' : 'No check sheets here.'}</div>}
      </div>
      {reject ? <RejectDialog id={reject} onClose={() => setReject(null)} /> : null}
    </>
  );
}

// ================================================================== My submissions (operators)

export function MySubmissionsPage() {
  const cs = useCs();
  const { toast, boot } = cs;
  const navigate = useNavigate();
  const [mine, setMine] = useState<Rec[] | null>(null);
  usePage({ title: 'My Submissions', sub: <>Department: {boot.me.departmentName ?? '—'} · your check sheets and their approval status</> }, [boot.me.departmentName]);

  const load = useCallback(async () => {
    try { setMine(await api.get<Rec[]>(`${cs.base}/submissions/mine`)); } catch { setMine([]); }
  }, [cs.base]);
  useEffect(() => { void load(); }, [load]);
  useOnChanged(load);

  const resubmit = async (id: string) => {
    try { await api.post(`${cs.base}/submissions/${id}/resubmit`); toast('Resubmitted for approval.'); notifyChanged(); }
    catch (e) { toast(e instanceof ApiError ? e.text : 'Could not resubmit. Try again.'); }
  };

  const list = mine ?? [];
  const k = (s: string) => list.filter((r) => r.status === s).length;
  const ap = boot.me.approverName ?? 'your manager';
  const logBtn = <button type="button" className="btn" onClick={() => navigate('/checksheets/entry')}>{I.pen} Log a check sheet</button>;

  return (
    <>
      <div className="grid4">
        <div className="kpi"><div className="v">{list.length}</div><div className="l">Submitted by you</div></div>
        <div className="kpi"><div className="v" style={{ color: '#95610D' }}>{k('pending')}</div><div className="l">Waiting for {ap}</div></div>
        <div className="kpi"><div className="v" style={{ color: 'var(--ok)' }}>{k('approved')}</div><div className="l">Approved</div></div>
        <div className="kpi"><div className="v" style={{ color: 'var(--nok)' }}>{k('rejected')}</div><div className="l">Sent back — fix &amp; resubmit</div></div>
      </div>
      <div className="panel">
        <div className="panel-hd"><div><div className="panel-title">My submissions ({list.length})</div><div className="panel-meta">Your check sheets go to {ap} for approval.</div></div>{cs.can('checksheets.entries.create') ? logBtn : null}</div>
        {!mine ? <div className="empty">Loading…</div> : list.length ? (
          <div className="scroll-x"><table className="report x" data-name="My Submissions">
            <thead><tr><th>Date</th><th>Doc. No.</th><th>Check sheet</th><th>M/C</th><th>Shift</th><th>Status</th><th>Manager remark</th><th /></tr></thead>
            <tbody>{list.map((r) => {
              const x = row(cs, r);
              return (
                <tr key={r.id} className="clickable" onClick={() => openRecord(r.id)}>
                  <td>{fmtD(r.entryDate)}</td><td><b>{x.t?.docCode}</b></td><td>{x.t?.name}</td><td>{x.mc}</td><td>{x.shift}</td><td><ApvPill status={r.status} /></td>
                  <td style={{ color: r.status === 'rejected' ? '#B3261E' : 'inherit' }}>{r.decisionRemark || '—'}</td>
                  <td onClick={(e) => e.stopPropagation()}>{r.status === 'rejected' ? <button type="button" className="btn sm" onClick={() => void resubmit(r.id)}>Resubmit</button> : null}</td>
                </tr>
              );
            })}</tbody>
          </table></div>
        ) : <div className="empty">You haven&apos;t submitted anything yet.<br />{logBtn}</div>}
      </div>
    </>
  );
}
