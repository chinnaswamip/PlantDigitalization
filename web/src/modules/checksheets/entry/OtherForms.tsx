import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router';
import { api, ApiError } from '../../../api/client';
import { useCs } from '../context';
import { P, bdType, currentShift, fmtD, openRecord, sum, todayISO, type Rec, type Tpl } from '../model';
import { I } from '../icons';
import { EntrySummary, HowTo, McSelect, MobileSubmit, NokBox, PhotoBox, Picker, Toggle, VoptBar, WhoBar, type Pending, type Req, type VoptKey } from './parts';

type Vo = { vopt: Record<VoptKey, boolean>; setVopt: (k: VoptKey, v: boolean) => void };

/** Posts a submission, uploads its photos and returns the approver's name. */
function useSubmit(t: Tpl) {
  const cs = useCs();
  const [recent, setRecent] = useState<Rec[]>([]);
  const loadRecent = useCallback(async () => {
    try { setRecent((await api.get<Rec[]>(`${cs.base}/submissions/mine`)).filter((r) => r.templateId === t.id).slice(0, 6)); } catch { setRecent([]); }
  }, [cs.base, t.id]);
  useEffect(() => { void loadRecent(); }, [loadRecent]);
  const post = async (body: Record<string, unknown>, photos: Pending[]) => {
    const r = await api.post<{ id: string; approverName: string | null }>(`${cs.base}/submissions`, {
      templateId: t.id, shift: null, item: null, machineId: null, machineNo: null, checkedBy: null, engineer: null, e1Sign: null, lineIncharge: null,
      production: null, remarks: null, responses: null, readings: null, slider: null, breakdown: null, waste: null, templateVersionId: t.versionId, ...body,
    });
    if (photos.length) await cs.uploadPhotos(r.id, photos.map((p) => p.file));
    await loadRecent();
    window.scrollTo({ top: 0, behavior: 'smooth' });
    return r.approverName ?? 'your manager';
  };
  return { recent, post };
}

const errText = (e: unknown) => (e instanceof ApiError ? e.text : 'Could not submit. Check the connection and try again.');
const hhmm = () => new Date().toTimeString().slice(0, 5);

function Head({ t, meta }: { t: Tpl; meta: string }) {
  return <div className="panel-hd"><div><div className="panel-title">{t.title}</div><div className="panel-meta">{meta}</div></div></div>;
}

function RecentTable({ head, rows }: { head: string[]; rows: { id: string; cells: ReactNode[] }[] }) {
  if (!rows.length) return null;
  return (
    <div className="vo-recent">
      <div className="panel-title" style={{ marginTop: 18, fontSize: 13 }}>Recently logged — click a row for full details</div>
      <div className="scroll-x" style={{ marginTop: 8 }}><table className="report" style={{ fontSize: 11 }}>
        <thead><tr>{head.map((h) => <th key={h}>{h}</th>)}</tr></thead>
        <tbody>{rows.map((r) => <tr key={r.id} className="clickable" onClick={() => openRecord(r.id)}>{r.cells.map((c, i) => <td key={i}>{c}</td>)}</tr>)}</tbody>
      </table></div>
    </div>
  );
}

// ================================================================== Slider change (IVAF 26/04)

interface SlAns { op: 'ok' | 'nok'; li: 'ok' | 'nok'; reason: string; detail: string }

export function SliderForm({ t, vopt, setVopt }: { t: Tpl } & Vo) {
  const { boot, toast, can } = useCs();
  const navigate = useNavigate();
  const { recent, post } = useSubmit(t);
  const points = t.sections.flatMap((s) => s.points);
  const init = () => Object.fromEntries(points.map((p) => [p.id, { op: 'ok', li: 'ok', reason: '', detail: '' } as SlAns]));
  const [date, setDate] = useState(todayISO());
  const [time, setTime] = useState(hhmm());
  const [mc, setMc] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [op, setOp] = useState(boot.me.name);
  const [li, setLi] = useState(boot.me.approverName ?? '');
  const [sign, setSign] = useState('');
  const [remarks, setRemarks] = useState('');
  const [ans, setAns] = useState<Record<string, SlAns>>(init);
  const [photos, setPhotos] = useState<Pending[]>([]);
  const [showErr, setShowErr] = useState(false);
  const [busy, setBusy] = useState(false);
  const reset = () => { setAns(init()); setMc(''); setFrom(''); setTo(''); setSign(''); setRemarks(''); setPhotos([]); setShowErr(false); setTime(hhmm()); };
  const upd = (id: string, p: Partial<SlAns>) => setAns((a) => ({ ...a, [id]: { ...a[id], ...p } }));
  const nokIds = points.filter((p) => ans[p.id].op === 'nok' || ans[p.id].li === 'nok');
  const needs = (id: string) => !ans[id].reason || (/^Other/.test(ans[id].reason) && !ans[id].detail.trim());
  const nokDone = nokIds.filter((p) => !needs(p.id)).length;
  const req: Req[] = [
    { name: 'Date & Time', done: !!date && !!time }, { name: 'M/c No.', done: !!mc }, { name: 'Slider From / To', done: !!from.trim() && !!to.trim() },
    { name: 'Operator', done: !!op.trim() }, { name: 'Line Incharge', done: !!li.trim() },
    ...(nokIds.length ? [{ name: `Reason for every ✗ (${nokDone}/${nokIds.length})`, done: nokDone === nokIds.length }] : []),
  ];
  const counts = { ok: points.filter((p) => ans[p.id].op === 'ok' && ans[p.id].li === 'ok').length, nok: nokIds.length, na: 0, total: points.length };

  const submit = async () => {
    setShowErr(true);
    const bad = nokIds.filter((p) => needs(p.id));
    if (bad.length) return toast(`${!ans[bad[0].id].reason ? 'Select the reason for ✗' : 'Write the details for ✗'} — ${bad[0].name}${bad.length > 1 ? ` (+${bad.length - 1} more)` : ''}`);
    if (!date || !time || !mc || !from.trim() || !to.trim()) return toast('Fill Date, Time, M/c No. and Slider From / To.');
    if (!op.trim() || !li.trim()) return toast('Enter both Operator and Line Incharge names.');
    setBusy(true);
    try {
      const responses = points.flatMap((p) => (['op', 'li'] as const).map((role) => {
        const a = ans[p.id], nok = a[role] === 'nok';
        return { pointId: p.id, role, result: a[role], value: null, remark: null, reason: nok ? a.reason : null, reasonDetail: nok ? a.detail || null : null };
      }));
      const who = await post({ date, machineId: mc, remarks: remarks || null, responses, slider: { time, from, to, operator: op, lineIncharge: li, sign: sign || null } }, photos);
      const m = boot.machines.find((x) => x.id === mc);
      toast(`Slider change logged — ${m?.code ?? ''}: ${from} → ${to}${nokIds.length ? ` (${nokIds.length} point(s) NOK)` : ''}. Sent to ${who} for approval.`);
      reset();
    } catch (e) { toast(errText(e)); } finally { setBusy(false); }
  };

  return (
    <>
      <div className="entry-layout">
        <div className="panel entry-form" id="slForm">
          <WhoBar /><VoptBar v={vopt} set={setVopt} />
          <HowTo steps={['Select the machine and the slider change (from → to)', 'Tick ✓ or ✗ for the Operator and the Line Incharge on every check point', 'Every ✗ needs a reason', 'Press “Submit Slider Change”']} />
          <Head t={t} meta={`${t.docCode} · w.e.f ${t.wef} · each check point is confirmed by the Operator and the Line Incharge`} />
          <Picker cur={t} mode="entry" asField />
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="slDate">Date / तारीख <span className="req">*</span></label><input type="date" id="slDate" value={date} max={todayISO()} onChange={(e) => setDate(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="slTime">Time / समय <span className="req">*</span></label><input type="time" id="slTime" value={time} onChange={(e) => setTime(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="slMc">M/c No. <span className="req">*</span></label><McSelect id="slMc" value={mc} onChange={setMc} /></div>
            <div className="f-field"><label htmlFor="slFrom">Slider Change — From <span className="req">*</span></label><input id="slFrom" maxLength={100} placeholder="Logo slider (from)" value={from} onChange={(e) => setFrom(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="slTo">Slider Change — To <span className="req">*</span></label><input id="slTo" maxLength={100} placeholder="Logo slider (to)" value={to} onChange={(e) => setTo(e.target.value)} /></div>
          </div>
          <div className="entry-checklist">
            <div className="band-hd" style={{ display: 'flex' }}><span style={{ flex: 1 }}>Check Points (removal of old sliders)</span>
              <span style={{ width: 110, textAlign: 'center' }}>Operator</span><span style={{ width: 110, textAlign: 'center' }}>Line Incharge</span></div>
            {points.map((p, i) => {
              const a = ans[p.id], nok = a.op === 'nok' || a.li === 'nok';
              return (
                <div key={p.id} className={`entry-row${nok ? ' is-nok' : ''}`} data-point={p.name}>
                  <div className="pt"><b>{i + 1}.</b> {p.name}{p.localName ? <small>{p.localName}</small> : null}</div>
                  <div className="sl-op"><Toggle value={a.op} onChange={(v) => upd(p.id, { op: v === 'nok' ? 'nok' : 'ok' })} /></div>
                  <div className="sl-li"><Toggle value={a.li} onChange={(v) => upd(p.id, { li: v === 'nok' ? 'nok' : 'ok' })} /></div>
                  <NokBox reasons={boot.reasons} reason={a.reason} detail={a.detail} err={showErr} onReason={(v) => upd(p.id, { reason: v })} onDetail={(v) => upd(p.id, { detail: v })} />
                </div>
              );
            })}
          </div>
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="slOp">Checked By — Operator / ऑपरेटर <span className="req">*</span> <span className="auto-tag">auto</span></label><input id="slOp" list="csPeople" value={op} onChange={(e) => setOp(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="slLi">Checked By — Line Incharge / लाइन इनचार्ज <span className="req">*</span> <span className="auto-tag">auto</span></label><input id="slLi" list="csPeople" value={li} onChange={(e) => setLi(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="slSign">Sign / साइन</label><input id="slSign" list="csPeople" value={sign} onChange={(e) => setSign(e.target.value)} /></div>
          </div>
          <div className="f-field" style={{ marginBottom: 12 }}><label htmlFor="slRemarks">Remarks</label><textarea id="slRemarks" value={remarks} onChange={(e) => setRemarks(e.target.value)} /></div>
          <PhotoBox photos={photos} setPhotos={setPhotos} />
          <div className="form-actions">
            <button type="button" className="btn" disabled={busy} onClick={() => void submit()}>Submit Slider Change</button>
            <button type="button" className="btn ghost" onClick={reset}>Reset</button>
            {can(P.View) ? <button type="button" className="btn ghost" onClick={() => navigate(`/checksheets/sheet/${t.key}`)}>View Record Sheet {I.arr}</button> : null}
          </div>
          <RecentTable head={['Date', 'Time', 'M/c', 'From → To', 'Operator', 'Line Incharge', 'NOK', 'Status']} rows={recent.map((s) => ({
            id: s.id, cells: [fmtD(s.entryDate), s.slider?.time.slice(0, 5) ?? '—', s.machineText ?? '—', `${s.slider?.from ?? ''} → ${s.slider?.to ?? ''}`,
              s.slider?.operator ?? '—', s.slider?.lineIncharge ?? '—', new Set(s.responses.filter((r) => r.result === 'nok').map((r) => r.point)).size, <StatusPill key="s" s={s.status} />],
          }))} />
        </div>
        <EntrySummary title={`${t.docCode} — ${t.name}`} counts={counts} req={req} submitLabel="Submit Slider Change" onSubmit={() => void submit()} busy={busy} />
      </div>
      <MobileSubmit req={req} label="Submit Slider Change" onSubmit={() => void submit()} busy={busy} />
    </>
  );
}

function StatusPill({ s }: { s: string }) {
  return <span className={`apill ${s}`}>{s === 'approved' ? 'Approved' : s === 'rejected' ? 'Sent back' : 'Pending approval'}</span>;
}

// ================================================================== Machine breakdown (IVAF 32/01)

export function TypePill({ min }: { min: number }) {
  const ty = bdType(min);
  return <><span className={`pill ${ty.toLowerCase()}`}>{ty}</span> <span className="nm">Minor &lt;15 · Medium 15–45 · Major &gt;45 min</span></>;
}

export function BreakdownForm({ t, vopt, setVopt }: { t: Tpl } & Vo) {
  const { boot, toast, can } = useCs();
  const navigate = useNavigate();
  const { recent, post } = useSubmit(t);
  const blank = { item: '', mc: '', date: todayISO(), stop: '', min: '15', doneBy: boot.me.name, verifiedBy: boot.me.engineerName ?? '', loto: 'LOTO', desc: '', corrective: '', spare: '', remark: '', quality: 'Checked OK' };
  const [f, setF] = useState(blank);
  const [cats, setCats] = useState<string[]>([]);
  const [photos, setPhotos] = useState<Pending[]>([]);
  const [busy, setBusy] = useState(false);
  const set = (k: keyof typeof blank) => (e: { target: { value: string } }) => setF((x) => ({ ...x, [k]: e.target.value }));
  const reset = () => { setF(blank); setCats([]); setPhotos([]); };
  const min = parseInt(f.min, 10) || 0;
  const req: Req[] = [{ name: 'M/C Name & No.', done: !!f.mc }, { name: 'Date', done: !!f.date }, { name: 'Hours lost (minutes)', done: f.min !== '' },
    { name: 'Description of Breakdown', done: !!f.desc.trim() }, { name: 'Category of Problem', done: cats.length > 0 }];

  const submit = async () => {
    if (!f.mc || !f.date || !f.desc.trim()) return toast('Fill M/C Name & No., Date and Description.');
    if (!cats.length) return toast('Select at least one Category of Problem.');
    setBusy(true);
    try {
      const who = await post({
        date: f.date, item: f.item || null, machineId: f.mc,
        breakdown: { stopTime: f.stop || null, description: f.desc, minutes: min, spareParts: f.spare || null, correctiveAction: f.corrective || null, logRemarks: f.remark || null,
          doneBy: f.doneBy || null, verifiedBy: f.verifiedBy || null, loto: f.loto, quality: f.quality, categories: cats },
      }, photos);
      const m = boot.machines.find((x) => x.id === f.mc);
      toast(`Breakdown logged — ${m?.code ?? ''} (${bdType(min)}, ${min} min). Sent to ${who} for approval.`);
      reset();
    } catch (e) { toast(errText(e)); } finally { setBusy(false); }
  };

  return (
    <>
      <div className="entry-layout">
        <div className="panel entry-form" id="beForm">
          <WhoBar /><VoptBar v={vopt} set={setVopt} />
          <HowTo steps={['Select the machine and the date', 'Enter the minutes lost — the breakdown type is set automatically', 'Describe the breakdown and tick the category of problem', 'Press “Submit Breakdown”']} />
          <div className="panel-hd"><div><div className="panel-title">Log Machine Breakdown</div><div className="panel-meta">{t.docCode} · w.e.f {t.wef} · Maintained by Shift Engineer · Verified by Sr. Engineer / Advance Technician</div></div></div>
          <Picker cur={t} mode="entry" asField />
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="beItem">Item</label><input id="beItem" list="csItems" placeholder="e.g. 5VS" value={f.item} onChange={set('item')} /></div>
            <div className="f-field"><label htmlFor="beMc">M/C Name &amp; No. <span className="req">*</span></label><McSelect id="beMc" value={f.mc} onChange={(v) => setF((x) => ({ ...x, mc: v }))} /></div>
            <div className="f-field"><label htmlFor="beDate">Date <span className="req">*</span></label><input type="date" id="beDate" max={todayISO()} value={f.date} onChange={set('date')} /></div>
            <div className="f-field"><label htmlFor="beStop">M/C Stop Time</label><input type="time" id="beStop" value={f.stop} onChange={set('stop')} /></div>
            <div className="f-field"><label htmlFor="beMin">Hours Lost (minutes) <span className="req">*</span></label><input type="number" id="beMin" min={0} value={f.min} onChange={set('min')} /></div>
            <div className="f-field"><label>Type of Breakdown (auto)</label><div id="beType" style={{ padding: '11px 0' }}><TypePill min={min} /></div></div>
            <div className="f-field"><label htmlFor="beDone">Done By <span className="auto-tag">auto</span></label><input id="beDone" list="csPeople" value={f.doneBy} onChange={set('doneBy')} /></div>
            <div className="f-field"><label htmlFor="beVer">Verified By</label><input id="beVer" list="csPeople" value={f.verifiedBy} onChange={set('verifiedBy')} /></div>
            <div className="f-field"><label htmlFor="beLoto">LOTO Applied</label><select id="beLoto" value={f.loto} onChange={set('loto')}><option>LOTO</option><option>Not Required</option><option>No</option></select></div>
          </div>
          <div className="entry-grid c2">
            <div className="f-field"><label htmlFor="beDesc">Description of Breakdown <span className="req">*</span></label><textarea id="beDesc" maxLength={1000} placeholder="What failed / was observed" value={f.desc} onChange={set('desc')} /></div>
            <div className="f-field"><label htmlFor="beCor">Corrective Action</label><textarea id="beCor" maxLength={1000} placeholder="What was done to fix it" value={f.corrective} onChange={set('corrective')} /></div>
          </div>
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="beSpare">Spare Parts Used</label><input id="beSpare" maxLength={300} value={f.spare} onChange={set('spare')} /></div>
            <div className="f-field"><label htmlFor="beRemark">Log Remarks</label><input id="beRemark" maxLength={300} value={f.remark} onChange={set('remark')} /></div>
            <div className="f-field"><label htmlFor="beQ">Performance / Quality after repair</label><select id="beQ" value={f.quality} onChange={set('quality')}><option>Checked OK</option><option>Not OK — follow up</option><option>Pending</option></select></div>
          </div>
          <div className="f-field" style={{ marginBottom: 16 }}><label>Category of Problem <span className="req">*</span> <span style={{ color: '#6B7385', fontWeight: 500 }}>(S-Sensor, P-Pneumatic, H-Hydraulic, E-Electrical, M-Mechanical, O-Others)</span></label>
            <div className="cat-pick">{boot.breakdownCategories.map((c) => (
              <label key={c.code}><input type="checkbox" className="be-cat" checked={cats.includes(c.code)}
                onChange={(e) => setCats(e.target.checked ? [...cats, c.code] : cats.filter((x) => x !== c.code))} />{c.code} — {c.label}</label>
            ))}</div></div>
          <PhotoBox photos={photos} setPhotos={setPhotos} />
          <div className="form-actions">
            <button type="button" className="btn" disabled={busy} onClick={() => void submit()}>Submit Breakdown</button>
            <button type="button" className="btn ghost" onClick={reset}>Reset</button>
            {can(P.View) ? <button type="button" className="btn ghost" onClick={() => navigate(`/checksheets/sheet/${t.key}`)}>View Breakdown Sheet {I.arr}</button> : null}
          </div>
          <RecentTable head={['Date', 'M/C', 'Description', 'Minutes', 'Type', 'Category', 'Status']} rows={recent.map((s) => ({
            id: s.id, cells: [fmtD(s.entryDate), s.machineText ?? '—', s.breakdown?.description ?? '—', s.breakdown?.minutes ?? 0,
              <span key="t" className={`pill ${(s.breakdown?.type ?? '').toLowerCase()}`}>{s.breakdown?.type}</span>, s.breakdown?.categories.join(', ') ?? '', <StatusPill key="s" s={s.status} />],
          }))} />
        </div>
        <EntrySummary title={`${t.docCode} — Machine Breakdown`} req={req} submitLabel="Submit Breakdown" onSubmit={() => void submit()} busy={busy}
          extra={<div><div className="es-sec">Breakdown</div><div className="es-big">{min} min<small><TypePill min={min} /></small></div></div>} />
      </div>
      <MobileSubmit req={req} label="Submit Breakdown" onSubmit={() => void submit()} busy={busy} />
    </>
  );
}

// ================================================================== Daily waste record (IVAF 25/01)

export function WasteForm({ t, vopt, setVopt }: { t: Tpl } & Vo) {
  const { boot, toast, can } = useCs();
  const navigate = useNavigate();
  const { recent, post } = useSubmit(t);
  const locked = !!boot.me.shiftCode;
  const [date, setDate] = useState(todayISO());
  const [shift, setShift] = useState(boot.me.shiftCode ?? currentShift(boot.shifts));
  const [item, setItem] = useState(t.defaultItem ?? '');
  const [qty, setQty] = useState<Record<string, string>>({});
  const [sign, setSign] = useState(boot.me.name);
  const [remarks, setRemarks] = useState('');
  const [photos, setPhotos] = useState<Pending[]>([]);
  const [busy, setBusy] = useState(false);
  const total = +sum(Object.values(qty).map((v) => (v === '' ? 0 : +v))).toFixed(2);
  const reset = () => { setQty({}); setRemarks(''); setPhotos([]); setItem(t.defaultItem ?? ''); };
  const req: Req[] = [{ name: 'Date', done: !!date }, { name: 'Shift', done: !!shift }, { name: 'Item', done: !!item.trim() }, { name: 'Sign', done: !!sign.trim() }];

  const submit = async () => {
    if (!date || !item.trim()) return toast('Fill Date and Item.');
    if (!sign.trim()) return toast('Enter Sign name.');
    if (Object.values(qty).some((v) => v !== '' && +v < 0)) return toast('Quantities cannot be negative.');
    setBusy(true);
    try {
      const waste = boot.wasteCategories.map((c) => ({ categoryId: c.id, quantity: qty[c.id] ? +qty[c.id] : 0 })).filter((w) => w.quantity > 0);
      const who = await post({ date, shift, item, checkedBy: sign, remarks: remarks || null, waste }, photos);
      toast(`Waste logged — ${item}, ${shift}-shift: total ${total}. Sent to ${who} for approval.`);
      reset();
    } catch (e) { toast(errText(e)); } finally { setBusy(false); }
  };

  return (
    <>
      <div className="entry-layout">
        <div className="panel entry-form" id="wsForm">
          <WhoBar /><VoptBar v={vopt} set={setVopt} />
          <HowTo steps={['Check the date, shift and item', 'Enter the waste quantity for each category (leave blank for none)', 'Press “Submit Waste Record”']} />
          <div className="panel-hd"><div><div className="panel-title">Log Daily Waste Record</div><div className="panel-meta">Ref. {t.docCode} · wef {t.wef} · Section - {t.printedDepartment}</div></div></div>
          <Picker cur={t} mode="entry" asField />
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="wsDate">Date <span className="req">*</span></label><input type="date" id="wsDate" max={todayISO()} value={date} onChange={(e) => setDate(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="wsShift">Shift <span className="req">*</span></label>
              <select id="wsShift" value={shift} disabled={locked} title={locked ? 'Assigned shift' : undefined} onChange={(e) => setShift(e.target.value)}>
                {boot.shifts.map((s) => <option key={s.code} value={s.code}>{s.code}</option>)}</select>
              {locked ? <div className="locked-note">Assigned shift — set by admin</div> : null}</div>
            <div className="f-field"><label htmlFor="wsItem">Item <span className="req">*</span></label><input id="wsItem" list="csItems" placeholder="e.g. 5VS" value={item} onChange={(e) => setItem(e.target.value)} /></div>
          </div>
          <div className="waste-grid">{boot.wasteCategories.map((c) => (
            <div key={c.id} className="f-field"><label><span>{c.number}. {c.name}{c.subLabel ? <> <span style={{ fontWeight: 500, color: '#6B7385' }}>({c.subLabel})</span></> : null}</span>
              <span className={`resp-tag ${c.responsibility}`}>{c.responsibility}</span></label>
              <input type="number" min={0} step="any" className="ws-q" placeholder="0" aria-label={c.name} value={qty[c.id] ?? ''} onChange={(e) => setQty({ ...qty, [c.id]: e.target.value })} /></div>
          ))}</div>
          <div className="total-box" id="wsTotal">Total: {total}</div>
          <div className="entry-grid c2">
            <div className="f-field"><label htmlFor="wsSign">Sign <span className="req">*</span> <span className="auto-tag">auto</span></label><input id="wsSign" list="csPeople" placeholder="Name" value={sign} onChange={(e) => setSign(e.target.value)} /></div>
            <div className="f-field"><label htmlFor="wsRemarks">Remarks</label><input id="wsRemarks" value={remarks} onChange={(e) => setRemarks(e.target.value)} /></div>
          </div>
          <PhotoBox photos={photos} setPhotos={setPhotos} />
          <div className="form-actions">
            <button type="button" className="btn" disabled={busy} onClick={() => void submit()}>Submit Waste Record</button>
            <button type="button" className="btn ghost" onClick={reset}>Reset</button>
            {can(P.View) ? <button type="button" className="btn ghost" onClick={() => navigate(`/checksheets/sheet/${t.key}`)}>View Waste Record {I.arr}</button> : null}
          </div>
          <RecentTable head={['Date', 'Shift', 'Item', 'Total', 'Sign', 'Status']} rows={recent.map((s) => ({
            id: s.id, cells: [fmtD(s.entryDate), s.shiftCode ?? '—', s.itemCode ?? '—', +sum(s.waste.map((w) => w.quantity)).toFixed(2), s.checkedBy ?? '—', <StatusPill key="s" s={s.status} />],
          }))} />
        </div>
        <EntrySummary title={`${t.docCode} — Daily Waste`} req={req} submitLabel="Submit Waste Record" onSubmit={() => void submit()} busy={busy}
          extra={<div><div className="es-sec">Total waste</div><div className="es-big">{total}<small>{Object.values(qty).filter((v) => v !== '' && +v > 0).length} categories</small></div></div>} />
      </div>
      <MobileSubmit req={req} label="Submit Waste Record" onSubmit={() => void submit()} busy={busy} />
    </>
  );
}
