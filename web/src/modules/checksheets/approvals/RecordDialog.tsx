import { useEffect, useState, type ReactNode } from 'react';
import { api, ApiError } from '../../../api/client';
import { useCs } from '../context';
import { countRes, fmtD, fmtTs, recNo, specText, sum, type Rec } from '../model';
import { ApvPill } from '../entry/parts';
import { notifyChanged } from './Approvals';

interface Detail { record: Rec; version: { versionNo: number; docCode: string; name: string; status: string } | null; history: { action: string; byName: string; atUtc: string; remark: string | null }[]; canDecide: boolean; canResubmit: boolean }

const resTag = (r: string) => r === 'ok' ? <span className="tick-ok">✓ OK</span> : r === 'nok' ? <span className="tick-nok">✗ NOK</span>
  : r === 'rep' ? <span style={{ color: '#E2701B', fontWeight: 700 }}>⊗ Repaired</span> : <span style={{ color: '#A3A9B6' }}>not checked</span>;

function Kv({ pairs }: { pairs: [string, ReactNode | undefined][] }) {
  return <div className="kv">{pairs.filter((p) => p[1] !== undefined).map(([k, v]) => <div key={k}><b>{k}</b>{v === '' || v == null ? '—' : v}</div>)}</div>;
}

function Modal({ onClose, children }: { onClose: () => void; children: ReactNode }) {
  useEffect(() => {
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    document.addEventListener('keydown', esc);
    return () => document.removeEventListener('keydown', esc);
  }, [onClose]);
  return (
    <div className="modal-bg" role="dialog" aria-modal="true" onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal"><button type="button" className="close" aria-label="Close" onClick={onClose}>✕</button>{children}</div>
    </div>
  );
}

/** Listens for openRecord(id) anywhere in the module and shows the full record with its approval block. */
export function RecordDialogHost() {
  const [id, setId] = useState<string | null>(null);
  const [reject, setReject] = useState<string | null>(null);
  useEffect(() => {
    const h = (e: Event) => setId((e as CustomEvent<string>).detail);
    window.addEventListener('cs-open-record', h);
    return () => window.removeEventListener('cs-open-record', h);
  }, []);
  return (
    <>
      {id ? <RecordDialog id={id} onClose={() => setId(null)} onReject={() => { setReject(id); setId(null); }} /> : null}
      {reject ? <RejectDialog id={reject} onClose={() => setReject(null)} /> : null}
    </>
  );
}

function RecordDialog({ id, onClose, onReject }: { id: string; onClose: () => void; onReject: () => void }) {
  const cs = useCs();
  const { toast, boot } = cs;
  const [d, setD] = useState<Detail | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [photo, setPhoto] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let live = true;
    api.get<Detail>(`${cs.base}/submissions/${id}`).then((x) => { if (live) setD(x); }).catch(() => { if (live) setErr('This record could not be opened.'); });
    return () => { live = false; };
  }, [cs.base, id]);

  const act = async (path: string, msg: string) => {
    setBusy(true);
    try { await api.post(`${cs.base}/submissions/${id}/${path}`); toast(msg); notifyChanged(); onClose(); }
    catch (e) { toast(e instanceof ApiError ? e.text : 'Could not complete. Try again.'); } finally { setBusy(false); }
  };

  if (err) return <Modal onClose={onClose}><h3>Record</h3><div className="empty">{err}</div></Modal>;
  if (!d) return <Modal onClose={onClose}><h3>Loading…</h3></Modal>;

  const r = d.record;
  const t = cs.tpl(r.templateId);
  const sym = boot.shifts.find((s) => s.code === r.shiftCode)?.symbol;
  let body: ReactNode;
  if (r.formKind === 'slider') {
    const points = [...new Set(r.responses.map((x) => x.point))];
    body = <>
      <Kv pairs={[['Date', fmtD(r.entryDate)], ['Time', r.slider?.time.slice(0, 5)], ['M/c No.', r.machineText], ['Slider Change — From', r.slider?.from], ['Slider Change — To', r.slider?.to],
        ['Operator', r.slider?.operator], ['Line Incharge', r.slider?.lineIncharge], ['Sign', r.slider?.sign]]} />
      <div className="scroll-x"><table className="report" style={{ fontSize: 11 }}><thead><tr><th>#</th><th>Check Point</th><th>Operator</th><th>Line Incharge</th><th>✗ Reason</th></tr></thead>
        <tbody>{points.map((p, i) => {
          const op = r.responses.find((x) => x.point === p && x.role === 'op'), li = r.responses.find((x) => x.point === p && x.role === 'li');
          const rs = op?.reason ?? li?.reason, dt = op?.reasonDetail ?? li?.reasonDetail;
          return <tr key={p}><td>{i + 1}</td><td>{p}</td><td>{resTag(op?.result ?? 'na')}</td><td>{resTag(li?.result ?? 'na')}</td><td style={{ color: '#8C2A22' }}>{rs ? `${rs}${dt ? ': ' + dt : ''}` : ''}</td></tr>;
        })}</tbody></table></div>
    </>;
  } else if (r.formKind === 'waste') {
    body = <>
      <Kv pairs={[['Date', fmtD(r.entryDate)], ['Shift', r.shiftCode], ['Item', r.itemCode], ['Section', t?.printedDepartment], ['Sign', r.checkedBy], ['Total', +sum(r.waste.map((w) => w.quantity)).toFixed(2)]]} />
      <div className="scroll-x"><table className="report" style={{ fontSize: 11 }}><thead><tr><th>#</th><th>Category</th><th>Responsibility</th><th>Qty</th></tr></thead>
        <tbody>{boot.wasteCategories.map((c) => <tr key={c.id}><td>{c.number}</td><td>{c.name}{c.subLabel ? ` (${c.subLabel})` : ''}</td>
          <td><span className={`resp-tag ${c.responsibility}`}>{c.responsibility}</span></td><td><b>{r.waste.find((w) => w.wasteCategoryId === c.id)?.quantity ?? 0}</b></td></tr>)}</tbody></table></div>
    </>;
  } else if (r.formKind === 'breakdown') {
    const b = r.breakdown;
    const lbl = (c: string) => boot.breakdownCategories.find((x) => x.code === c)?.label ?? c;
    body = <>
      <Kv pairs={[['Date', fmtD(r.entryDate)], ['M/C Name & No.', r.machineText], ['Item', r.itemCode], ['M/C Stop Time', b?.stopTime?.slice(0, 5)], ['Hours Lost', `${b?.minutes ?? 0} min`],
        ['Type of Breakdown', <span key="t" className={`pill ${(b?.type ?? '').toLowerCase()}`}>{b?.type}</span>], ['Category', b?.categories.map((c) => `${c} - ${lbl(c)}`).join(', ')],
        ['Spare Parts Used', b?.spareParts], ['Done By', b?.doneBy], ['Verified By', b?.verifiedBy], ['LOTO', b?.loto], ['Performance / Quality', b?.quality]]} />
      <Kv pairs={[['Description of Breakdown', b?.description], ['Corrective Action', b?.correctiveAction], ['Log Remarks', b?.logRemarks]]} />
    </>;
  } else {
    const c = countRes(r);
    const sp = t?.spec;
    body = <>
      <Kv pairs={[['Date', fmtD(r.entryDate)], ['Shift', t?.shiftBased ? `${r.shiftCode}-Shift (${sym ?? ''})` : undefined], ['Department', t?.printedDepartment],
        ['Item', t?.hideItem ? undefined : r.itemCode], ['M/C Name / No.', t?.hideItem ? undefined : r.machineText], ['M/C No.', t?.machineNoSeparate ? r.machineNo : undefined],
        [t?.checkedByLabel || 'Checked By', t?.requiresCheckedBy ? r.checkedBy : undefined], ['Engineer (Date/Sign)', r.engineerName || undefined],
        ['Sign (E1 & Above)', t?.hasE1Sign ? r.e1Sign : undefined], ['Line Incharge', t?.hasLineIncharge ? r.lineIncharge : undefined],
        ['Production (1000 pcs)', t?.hasProduction ? r.production : undefined],
        ['Result', <span key="r"><span className="tick-ok">{c.ok} OK</span> · <span className="tick-nok">{c.nok} NOK</span> · {c.rep} Repaired</span>]]} />
      {sp ? (
        <div className="legend-strip" style={{ display: 'block' }}><b>{sp.label}</b> — Standard {specText(sp)} · N = {r.readings.length}
          <div className="chips">{r.readings.map((v) => <span key={v.sampleNo} className={`chip ${v.status !== 'ok' ? 'bad' : ''}`}>{v.value.toFixed(3)}</span>)}</div>
          {r.readings.filter((m) => m.status !== 'ok').map((m) => (
            <div key={m.sampleNo} style={{ marginTop: 6, color: '#8C2A22' }}><b>{m.status === 'above' ? '▲ Above' : '▼ Below'} standard {m.value.toFixed(3)} mm</b> — {m.reason}: {m.remark}</div>
          ))}
        </div>
      ) : null}
      <div className="scroll-x" style={{ marginTop: 12 }}><table className="report" style={{ fontSize: 11 }}>
        <thead><tr><th>Section</th><th>Check Point</th><th>Freq.</th><th>Result</th><th>Value</th><th>Remark</th></tr></thead>
        <tbody>{r.responses.map((x, i) => (
          <tr key={i}><td style={{ fontSize: 10, color: '#6B7385' }}>{x.secTitle}</td><td>{x.point}</td><td>{x.freq === 'daily' ? '' : x.freq}</td><td>{resTag(x.result)}</td><td>{x.value ?? ''}</td>
            <td>{x.reason ? <span style={{ color: '#8C2A22' }}>✗ {x.reason.replace(/ \(write details\)$/, '')}{x.reasonDetail ? ': ' + x.reasonDetail : ''}{x.remark ? ' · ' : ''}</span> : null}{x.remark ?? ''}</td></tr>
        ))}</tbody>
      </table></div>
    </>;
  }

  const col: Record<string, string> = { submitted: '#0072BC', resubmitted: '#0072BC', approved: '#17924A', rejected: '#D0342C' };
  const lbl: Record<string, string> = { submitted: 'Submitted', resubmitted: 'Resubmitted', approved: 'Approved', rejected: 'Sent back' };
  const photoUrl = (pid: string) => `${cs.base}/submissions/${r.id}/photos/${pid}`;

  return (
    <Modal onClose={onClose}>
      <h3>{d.version?.docCode ?? t?.docCode} — {d.version?.name ?? t?.name}</h3>
      <div style={{ margin: '6px 0 2px' }}><ApvPill status={r.status} />{r.status === 'approved' ? <span className="nm" style={{ fontSize: 11.5, color: 'var(--ink-3)' }}> by {r.decidedByName} · {fmtTs(r.decidedUtc)}</span> : null}</div>
      <div className="panel-meta">Record {recNo(r)} · submitted {new Date(r.createdUtc).toLocaleString('en-IN')}
        {d.version && d.version.status !== 'published' ? <> · filled on form version {d.version.versionNo} (since replaced)</> : null}</div>
      {body}
      {r.fields.length ? <Kv pairs={r.fields.map((f) => [f.label, f.value] as [string, ReactNode])} /> : null}
      {r.remarks ? <div className="legend-strip" style={{ display: 'block' }}><b>Remarks:</b> {r.remarks}</div> : null}
      <div className="panel-title" style={{ marginTop: 16, fontSize: 13 }}>Photo evidence ({r.photos.length})</div>
      <div className="thumbs">{r.photos.length ? r.photos.map((p) => (
        <div key={p.id} className="thumb" style={{ width: 150, height: 150 }}><img src={photoUrl(p.id)} alt={p.fileName} loading="lazy" onClick={() => setPhoto(photoUrl(p.id))} /></div>
      )) : <div className="note">No photo.</div>}</div>
      <div className="apv-box"><div className="chart-card-title" style={{ margin: 0 }}>Approval</div>
        <div className="nm" style={{ fontSize: 12, color: 'var(--ink-3)', fontWeight: 500, marginTop: 4 }}>Submitted by <b style={{ color: 'var(--ink)' }}>{r.submittedByName}</b> · approver <b style={{ color: 'var(--ink)' }}>{r.approverName ?? '—'}</b></div>
        <ul className="timeline">{d.history.map((h, i) => (
          <li key={i} style={{ ['--c' as string]: col[h.action] }}><b>{lbl[h.action] ?? h.action}</b> by {h.byName}<small>{fmtTs(h.atUtc)}{h.remark ? ` · “${h.remark}”` : ''}</small></li>
        ))}</ul>
        {d.canDecide ? <div className="form-actions" style={{ border: 0, paddingTop: 4, marginTop: 4 }}>
          <button type="button" className="btn green" disabled={busy} onClick={() => void act('approve', 'Approved — the check sheet now shows as approved.')}>✓ Approve</button>
          <button type="button" className="btn ghost" onClick={onReject}>Send back with remark</button></div> : null}
        {d.canResubmit ? <div className="form-actions" style={{ border: 0, paddingTop: 4 }}>
          <button type="button" className="btn" disabled={busy} onClick={() => void act('resubmit', 'Resubmitted for approval.')}>Resubmit for approval</button></div> : null}
      </div>
      {photo ? <div className="lightbox" onClick={() => setPhoto(null)}><img src={photo} alt="Photo evidence" /></div> : null}
    </Modal>
  );
}

/** "Send back for correction" with the mandatory remark. */
export function RejectDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const cs = useCs();
  const [remark, setRemark] = useState('');
  const [err, setErr] = useState(false);
  const [busy, setBusy] = useState(false);
  const send = async () => {
    if (!remark.trim()) return setErr(true);
    setBusy(true);
    try { await api.post(`${cs.base}/submissions/${id}/reject`, { remark: remark.trim() }); cs.toast('Sent back to the operator.'); notifyChanged(); onClose(); }
    catch (e) { cs.toast(e instanceof ApiError ? e.text : 'Could not send back. Try again.'); } finally { setBusy(false); }
  };
  return (
    <Modal onClose={onClose}>
      <h3>Send back for correction</h3><div className="panel-meta">The operator sees your remark and can resubmit.</div>
      <div className="f-field" style={{ marginTop: 14 }}><label htmlFor="rjRemark">Remark <span className="req">*</span></label>
        <textarea id="rjRemark" maxLength={1000} placeholder="What needs to be corrected?" style={{ minHeight: 90 }} value={remark} autoFocus onChange={(e) => { setRemark(e.target.value); setErr(false); }} /></div>
      {err ? <div className="inline-err">Add a remark so the operator knows what to fix.</div> : null}
      <div className="form-actions">
        <button type="button" className="btn" disabled={busy} style={{ background: 'linear-gradient(180deg,#E0483F,#D0342C)', borderColor: '#B02A23' }} onClick={() => void send()}>Send back</button>
        <button type="button" className="btn ghost" onClick={onClose}>Cancel</button>
      </div>
    </Modal>
  );
}
