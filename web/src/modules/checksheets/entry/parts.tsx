import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router';
import { useCs } from '../context';
import { CATEGORIES, currentShift, fmtD, initials, type Boot, type Field, type Rec, type Tpl } from '../model';
import { I } from '../icons';

// ------------------------------------------------------------------ show / hide options (remembered on this device)

export type VoptKey = 'details' | 'help' | 'remarks' | 'summary' | 'recent';
const VOPT_KEY = 'ykkVopt';
export function useVopt(): [Record<VoptKey, boolean>, (k: VoptKey, v: boolean) => void, string] {
  const [v, setV] = useState<Record<VoptKey, boolean>>(() => {
    const d = { details: true, remarks: true, summary: true, recent: true, help: true };
    try { return { ...d, ...JSON.parse(localStorage.getItem(VOPT_KEY) || '{}') }; } catch { return d; }
  });
  const set = (k: VoptKey, on: boolean) => setV((x) => {
    const n = { ...x, [k]: on };
    try { localStorage.setItem(VOPT_KEY, JSON.stringify(n)); } catch { /* private mode */ }
    return n;
  });
  const cls = (Object.keys(v) as VoptKey[]).filter((k) => !v[k]).map((k) => 'vo-no-' + k).join(' ');
  return [v, set, cls];
}

export function Sw({ on, onChange, label }: { on: boolean; onChange: (v: boolean) => void; label?: string }) {
  return (
    <>
      {label !== undefined ? <span className="sw-lbl">{label}</span> : null}
      <label className="sw" title="Show / hide"><input type="checkbox" checked={on} onChange={(e) => onChange(e.target.checked)} /><span /></label>
    </>
  );
}

export function VoptBar({ v, set }: { v: Record<VoptKey, boolean>; set: (k: VoptKey, on: boolean) => void }) {
  const it: [VoptKey, string][] = [['details', 'Sheet details'], ['help', 'How to fill'], ['remarks', 'Remark boxes'], ['summary', 'Summary panel'], ['recent', 'Recent entries']];
  return (
    <div className="vopt"><span className="vo-t">Show / hide</span>
      {it.map(([k, l]) => <label key={k} className="vo"><span className="sw"><input type="checkbox" checked={v[k]} onChange={(e) => set(k, e.target.checked)} /><span /></span>{l}</label>)}
    </div>
  );
}

export function HowTo({ steps }: { steps: ReactNode[] }) {
  return <ol className="howto">{steps.map((x, i) => <li key={i}><b>{i + 1}</b><span>{x}</span></li>)}</ol>;
}

// ------------------------------------------------------------------ the logged-in user bar

export function WhoBar() {
  const { boot } = useCs();
  const me = boot.me;
  const sh = boot.shifts.find((s) => s.code === (me.shiftCode ?? currentShift(boot.shifts)));
  return (
    <div className="who-bar">
      <span className="wb-av">{initials(me.name)}</span>
      <div className="wb-u"><b>{me.name}</b><span>{me.employeeId ? `Emp ${me.employeeId} · ` : ''}{me.designation ?? ''}</span></div>
      <div className="wb-i"><span className="k">Shift</span><b>{sh ? `${sh.code}-shift · ${sh.start}–${sh.end}` : 'General'}</b></div>
      <div className="wb-i"><span className="k">Department</span><b>{me.departmentName ?? '—'}</b></div>
      <div className="wb-i"><span className="k">Engineer</span><b>{me.engineerName ?? '—'}</b></div>
      <div className="wb-i"><span className="k">Authorised by</span><b>{me.approverName ?? '—'}</b></div>
      <div className="wb-i"><span className="k">Date</span><b>{new Date().toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })}</b></div>
    </div>
  );
}

// ------------------------------------------------------------------ category ▸ check sheet picker

export function Picker({ cur, mode, asField }: { cur: Tpl; mode: 'entry' | 'sheet'; asField?: boolean }) {
  const { sheets } = useCs();
  const navigate = useNavigate();
  const cats = CATEGORIES.filter((c) => sheets.some((t) => t.categoryCode === c));
  const inCat = sheets.filter((t) => t.categoryCode === cur.categoryCode);
  const goKey = (key: string) => navigate(`/checksheets/${mode}/${key}`);
  const catSel = (
    <select className="pk-cat" value={cur.categoryCode} aria-label="Category"
      onChange={(e) => { const t = sheets.find((x) => x.categoryCode === e.target.value); if (t) goKey(t.key); }}>
      {cats.map((c) => <option key={c} value={c}>{c} ({sheets.filter((t) => t.categoryCode === c).length})</option>)}
    </select>
  );
  const shSel = (
    <select className="pk-sheet" value={cur.key} aria-label="Check sheet" onChange={(e) => goKey(e.target.value)}>
      {inCat.map((t) => <option key={t.key} value={t.key}>{t.docCode} — {t.name}</option>)}
    </select>
  );
  if (asField) {
    return (
      <div className="entry-grid cat-picker c2v">
        <div className="f-field"><label className="stepl" data-n="1">Category <span className="req">*</span></label>{catSel}</div>
        <div className="f-field"><label className="stepl" data-n="2">Check Sheet <span className="req">*</span> <span className="cp-n">{inCat.length} in {cur.categoryCode}</span></label>{shSel}</div>
      </div>
    );
  }
  return <><label>Category</label>{catSel}<label>Check sheet</label>{shSel}</>;
}

// ------------------------------------------------------------------ sheet detail tiles (compact, with show / hide)

export function SheetTiles({ t, details, setDetails }: { t: Tpl; details: boolean; setDetails: (v: boolean) => void }) {
  const tile = (k: ReactNode, v: ReactNode, cls = '') => <div className={`cs-tile ${cls}`}><div className="k">{k}</div><div className="v">{v}</div></div>;
  const points = t.sections.reduce((a, s) => a + s.points.length, 0);
  return (
    <div className="cs-wrap">
      <div className="cs-bar"><span className="cs-ttl">Check sheet details</span>
        <span className="cs-sum">{t.docCode} · w.e.f {t.wef} · {t.categoryCode} · {points} check points</span><Sw on={details} onChange={setDetails} label="" /></div>
      <div className="cs-tiles">
        {tile('Doc. No.', <>{t.docCode}<small>w.e.f {t.wef}</small></>, 'hl')}
        {t.hideItem ? null : tile('Item', t.defaultItem || 'As entered')}
        {t.hideItem ? null : tile('M/C', t.defaultMachine || 'As entered')}
        {t.spec ? tile(t.spec.label.charAt(0) + t.spec.label.slice(1).toLowerCase(), <>{t.spec.min.toFixed(2)} – {t.spec.max.toFixed(2)} mm<small>Nominal {t.spec.nominal.toFixed(2)}</small></>, 'hl') : null}
        {tile('Frequency', t.shiftBased ? 'Every shift (A / B / C)' : 'Daily')}
        {tile('Check points', <>{points}<small>{t.sections.length} section{t.sections.length > 1 ? 's' : ''}</small></>)}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ ✓ / ✗ toggle and the ✗ reason box

export type Result = 'ok' | 'nok' | 'na';

export function Toggle({ value, onChange, optional, okng }: { value: Result; onChange: (v: Result) => void; optional?: boolean; okng?: boolean }) {
  const b = (cls: string, v: Result, lbl: string, title: string) => (
    <button type="button" className={`${cls} ${value === v ? 'sel' : ''}`} title={title} aria-pressed={value === v} onClick={() => onChange(v)}>{lbl}</button>
  );
  if (okng) return <div className="entry-toggle" data-result={value}>{b('ok', 'ok', 'OK', 'OK')}{b('nok', 'nok', 'NG', 'Not good — reason required')}</div>;
  return (
    <div className="entry-toggle" data-result={value}>
      {optional ? b('na', 'na', '—', 'Not checked this time') : null}{b('ok', 'ok', '✓', 'OK')}{b('nok', 'nok', '✗', 'Not OK — reason required')}
    </div>
  );
}

export function NokBox({ reasons, reason, detail, onReason, onDetail, err }: {
  reasons: Boot['reasons']; reason: string; detail: string; onReason: (v: string) => void; onDetail: (v: string) => void; err?: boolean;
}) {
  return (
    <div className="nok-box">
      <span className="nk-l">✗ Reason <b>*</b></span>
      <select className={`nok-reason${err && !reason ? ' err' : ''}`} value={reason} onChange={(e) => onReason(e.target.value)} aria-label="Reason">
        <option value="">Select the reason…</option>
        {reasons.filter((r) => r.kind === 'nok').map((r) => <option key={r.text}>{r.text}</option>)}
      </select>
      <input className={`nok-detail${err && /^Other/.test(reason) && !detail.trim() ? ' err' : ''}`} maxLength={250} value={detail}
        onChange={(e) => onDetail(e.target.value)} placeholder="Details / corrective action taken (required for “Other”)" aria-label="Details" />
    </div>
  );
}

// ------------------------------------------------------------------ machine drop-down with M/C type, Sr. No. and type

export function McSelect({ value, onChange, id }: { value: string; onChange: (id: string) => void; id?: string }) {
  const { boot } = useCs();
  const kinds = [...new Set(boot.machines.map((m) => m.kind))];
  const m = boot.machines.find((x) => x.id === value);
  return (
    <>
      <select id={id} className="mc-sel" value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">Select machine…</option>
        {kinds.map((k) => (
          <optgroup key={k} label={k}>
            {boot.machines.filter((x) => x.kind === k).map((x) => <option key={x.id} value={x.id}>{x.machineType} — M/C Sr. No. {x.serialNo} · {x.kind}</option>)}
          </optgroup>
        ))}
      </select>
      <div className="mc-info">{m ? <><span>M/C Type <b>{m.machineType}</b></span><span>M/C Sr. No. <b>{m.serialNo}</b></span><span>Type <b>{m.kind}</b></span></> : null}</div>
    </>
  );
}

// ------------------------------------------------------------------ photo evidence (optional since V12)

export interface Pending { file: File; url: string }

export function PhotoBox({ photos, setPhotos }: { photos: Pending[]; setPhotos: (p: Pending[]) => void }) {
  const cam = useRef<HTMLInputElement>(null);
  const gal = useRef<HTMLInputElement>(null);
  const { toast } = useCs();
  const add = (list: FileList | null) => {
    const files = [...(list ?? [])];
    const ok = files.filter((f) => f.type.startsWith('image/'));
    if (ok.length < files.length) toast('Only image files can be attached.');
    setPhotos([...photos, ...ok.map((file) => ({ file, url: URL.createObjectURL(file) }))].slice(0, 10));
  };
  useEffect(() => () => photos.forEach((p) => URL.revokeObjectURL(p.url)), []); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <div className="photo-box" id="photoBox">
      <div className="hd">Photo evidence <span className="opt">optional</span></div>
      <div className="sub">Attach a photo of the machine / product / check area if useful — not mandatory for submission or approval.</div>
      <div className="photo-btns">
        <button type="button" className="btn" onClick={() => cam.current?.click()}>{I.cam} Capture Photo</button>
        <button type="button" className="btn ghost" onClick={() => gal.current?.click()}>{I.img} Upload from Device</button>
        <input ref={cam} type="file" accept="image/*" capture="environment" hidden onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
        <input ref={gal} type="file" accept="image/*" multiple hidden onChange={(e) => { add(e.target.files); e.target.value = ''; }} />
      </div>
      <div className="thumbs" id="photoThumbs">
        {photos.length ? photos.map((p, i) => (
          <div key={p.url} className="thumb"><img src={p.url} alt={`photo ${i + 1}`} />
            <button type="button" className="x" title="Remove" onClick={() => { URL.revokeObjectURL(p.url); setPhotos(photos.filter((_, j) => j !== i)); }}>×</button></div>
        )) : <div className="note" style={{ margin: 0 }}>No photo attached yet.</div>}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ entry summary (side panel) and the sticky submit bar

export interface Req { name: string; done: boolean }
export interface Counts { ok: number; nok: number; na: number; total: number; okng?: boolean }

export function EntrySummary({ title, counts, req, extra, submitLabel, onSubmit, busy }: {
  title: string; counts?: Counts; req: Req[]; extra?: ReactNode; submitLabel: string; onSubmit: () => void; busy?: boolean;
}) {
  const { boot } = useCs();
  const sh = boot.me.shiftCode ?? currentShift(boot.shifts);
  const R = 28, C = 2 * Math.PI * R;
  const answered = counts ? counts.total - counts.na : 0;
  const pct = counts && counts.total ? Math.round((answered / counts.total) * 100) : 0;
  const done = req.filter((r) => r.done).length;
  return (
    <aside className="entry-side" id="entrySide">
      <div className="es-card">
        <div className="es-hd"><div className="es-k">Entry summary</div><div className="es-t">{title}</div>
          <div className="es-m">{new Date().toLocaleDateString('en-IN', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' })} · {boot.me.name} · {sh}-shift</div></div>
        <div className="es-body">
          {counts && counts.total ? (
            <div><div className="es-sec">Check points</div>
              <div className="es-prog">
                <svg className="es-ring" width="74" height="74" viewBox="0 0 74 74" aria-hidden="true">
                  <defs><linearGradient id="esG" x1="0" x2="1"><stop offset="0" stopColor="#0072BC" /><stop offset="1" stopColor="#7CC6F2" /></linearGradient></defs>
                  <circle cx="37" cy="37" r={R} fill="none" stroke="#EEF2F7" strokeWidth="8" />
                  <circle cx="37" cy="37" r={R} fill="none" stroke="url(#esG)" strokeWidth="8" strokeLinecap="round" strokeDasharray={`${((C * pct) / 100).toFixed(1)} ${C.toFixed(1)}`} transform="rotate(-90 37 37)" />
                  <text x="37" y="39" textAnchor="middle" className="v">{pct}%</text><text x="37" y="51" textAnchor="middle" className="s">{answered}/{counts.total}</text>
                </svg>
                <div className="es-counts"><div className="es-c ok">OK<b>{counts.ok}</b></div><div className="es-c nok">{counts.okng ? 'NG' : 'NOK'}<b>{counts.nok}</b></div><div className="es-c">Not checked<b>{counts.na}</b></div></div>
              </div>
            </div>
          ) : null}
          {extra}
          <div><div className="es-sec">Required ({done}/{req.length})</div>
            <ul className="es-req">{req.map((r) => <li key={r.name} className={r.done ? 'done' : ''}><i>✓</i>{r.name}</li>)}</ul>
            <div className="es-bar"><div style={{ width: `${req.length ? (done / req.length) * 100 : 0}%` }} /></div></div>
        </div>
        <div className="es-foot"><button type="button" className="btn" disabled={busy} onClick={onSubmit}>{submitLabel}</button>
          <div className="es-hint">{done === req.length ? 'All required items complete' : 'Complete the required items to submit'}</div></div>
      </div>
    </aside>
  );
}

export function MobileSubmit({ req, label, onSubmit, busy }: { req: Req[]; label: string; onSubmit: () => void; busy?: boolean }) {
  const done = req.filter((r) => r.done).length;
  return (
    <div className="m-submit" id="mSubmit">
      <div className="p"><b>{done === req.length ? 'Ready to submit' : `${req.length - done} required item${req.length - done > 1 ? 's' : ''} left`}</b>{done}/{req.length} complete
        <div className="bar"><i style={{ width: `${req.length ? (done / req.length) * 100 : 0}%` }} /></div></div>
      <button type="button" className="btn" disabled={busy} onClick={onSubmit}>{label}</button>
    </div>
  );
}

// ------------------------------------------------------------------ recently filled on this sheet

export function RecentTiles({ recs, render }: { recs: Rec[]; render: (r: Rec) => ReactNode }) {
  if (!recs.length) return null;
  return (
    <>
      <div className="panel-title vo-recent" style={{ marginTop: 18, fontSize: 13 }}>Recently filled on this check sheet — click a tile for full details</div>
      <div className="rec-tiles vo-recent">{recs.map(render)}</div>
    </>
  );
}

export function ApvPill({ status }: { status?: string }) {
  const s = status ?? 'pending';
  return <span className={`apill ${s}`}>{s === 'approved' ? 'Approved' : s === 'rejected' ? 'Sent back' : 'Pending approval'}</span>;
}

export const dmy = fmtD;

// ------------------------------------------------------------------ extra fields of a form (designed in the form builder)

/** The problem with one extra field's value, or null. */
export function fieldIssue(f: Field, v: string): string | null {
  const x = v.trim();
  if (!x) return f.isRequired ? `Enter ${f.label.replace(/\.$/, "")}.` : null;
  if (f.fieldType === 'number') {
    if (isNaN(+x)) return `${f.label}: enter a number.`;
    if ((f.minValue != null && +x < f.minValue) || (f.maxValue != null && +x > f.maxValue)) return `${f.label}: must be between ${f.minValue} and ${f.maxValue}${f.unit ? ' ' + f.unit : ''}.`;
  }
  return null;
}

export function ExtraFields({ fields, placement, values, set, err }: {
  fields: Field[]; placement: 'header' | 'footer'; values: Record<string, string>; set: (id: string, v: string) => void; err?: boolean;
}) {
  const { boot } = useCs();
  const list = fields.filter((f) => f.placement === placement);
  if (!list.length) return null;
  return (
    <div className="entry-grid">
      {list.map((f) => {
        const v = values[f.id] ?? '';
        const bad = err && !!fieldIssue(f, v);
        const id = 'xf-' + f.id;
        const common = { id, value: v, className: bad ? 'err' : undefined, onChange: (e: { target: { value: string } }) => set(f.id, e.target.value) };
        return (
          <div key={f.id} className="f-field">
            <label htmlFor={id}>{f.label}{f.unit ? ` (${f.unit})` : ''}{f.isRequired ? <> <span className="req">*</span></> : null}</label>
            {f.fieldType === 'select' ? <select {...common}><option value="">Select…</option>{f.options.map((o) => <option key={o}>{o}</option>)}</select>
              : f.fieldType === 'machine' ? <select {...common}><option value="">Select machine…</option>{boot.machines.map((m) => <option key={m.id} value={m.code}>{m.code}</option>)}</select>
                : f.fieldType === 'number' ? <input type="number" step="any" inputMode="decimal" min={f.minValue ?? undefined} max={f.maxValue ?? undefined} {...common} />
                  : f.fieldType === 'date' ? <input type="date" {...common} />
                    : f.fieldType === 'time' ? <input type="time" {...common} />
                      : <input maxLength={500} list={f.fieldType === 'person' ? 'csPeople' : f.fieldType === 'item' ? 'csItems' : undefined} {...common} />}
          </div>
        );
      })}
    </div>
  );
}
