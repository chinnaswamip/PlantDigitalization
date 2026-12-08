import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router';
import { api, ApiError } from '../../../api/client';
import { useCs } from '../context';
import { P, countRes, currentShift, fmtD, openRecord, readingsOOS, specText, specValues, todayISO, who, type Rec, type Tpl } from '../model';
import { I } from '../icons';
import {
  ApvPill, EntrySummary, ExtraFields, fieldIssue, HowTo, McSelect, MobileSubmit, NokBox, PhotoBox, Picker, RecentTiles, SheetTiles, Sw, Toggle, VoptBar, WhoBar,
  type Pending, type Req, type Result, type VoptKey,
} from './parts';

interface Ans { result: Result; value: string; remark: string; reason: string; detail: string }
interface Rd { sel: string; val: string; reason: string; remark: string }

const emptyRd = (): Rd => ({ sel: '', val: '', reason: '', remark: '' });

/** Quality, attribute and inspection sheets (grid and 5S): the approved "Log Check Sheet" form. */
export function GridForm({ t, vopt, setVopt }: { t: Tpl; vopt: Record<VoptKey, boolean>; setVopt: (k: VoptKey, v: boolean) => void }) {
  const cs = useCs();
  const { boot, can, toast } = cs;
  const navigate = useNavigate();
  const me = boot.me;
  const operator = can(P.Fill) && !can(P.Approve) && !can(P.Settings);
  const okng = t.symbolMode === 'okng';

  const initAnswers = useCallback(() => {
    const a: Record<string, Ans> = {};
    t.sections.forEach((s) => s.points.forEach((p) => { a[p.id] = { result: s.isOptional ? 'na' : 'ok', value: '', remark: '', reason: '', detail: '' }; }));
    return a;
  }, [t]);

  const [date, setDate] = useState(todayISO());
  const [shift, setShift] = useState(me.shiftCode ?? currentShift(boot.shifts));
  const [item, setItem] = useState(t.defaultItem ?? '');
  const [mc, setMc] = useState('');
  const [mcNo, setMcNo] = useState('');
  const [checkedBy, setCheckedBy] = useState(me.name);
  const [engineer, setEngineer] = useState(me.engineerName ?? '');
  const [e1, setE1] = useState(me.engineerName ?? '');
  const [line, setLine] = useState(me.approverName ?? '');
  const [prod, setProd] = useState('');
  const [remarks, setRemarks] = useState('');
  const [answers, setAnswers] = useState<Record<string, Ans>>(initAnswers);
  const [rds, setRds] = useState<Rd[]>(() => [emptyRd(), emptyRd(), emptyRd()]);
  const [photos, setPhotos] = useState<Pending[]>([]);
  const [xf, setXf] = useState<Record<string, string>>({});
  const [closed, setClosed] = useState<Record<string, boolean>>({});
  const [showErr, setShowErr] = useState(false);
  const [busy, setBusy] = useState(false);
  const [recent, setRecent] = useState<Rec[]>([]);
  const filledAt = useMemo(() => new Date().toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', hour12: false }), []);

  const loadRecent = useCallback(async () => {
    try { setRecent((await api.get<Rec[]>(`${cs.base}/submissions/mine`)).filter((r) => r.templateId === t.id).slice(0, 6)); } catch { setRecent([]); }
  }, [cs.base, t.id]);
  useEffect(() => { void loadRecent(); }, [loadRecent]);

  const reset = () => {
    setAnswers(initAnswers()); setRds([emptyRd(), emptyRd(), emptyRd()]); setPhotos([]); setXf({}); setRemarks(''); setProd(''); setMc(''); setMcNo('');
    setItem(t.defaultItem ?? ''); setShowErr(false);
  };
  useEffect(reset, [t.id]); // eslint-disable-line react-hooks/exhaustive-deps

  const setAns = (id: string, patch: Partial<Ans>) => setAnswers((a) => ({ ...a, [id]: { ...a[id], ...patch } }));
  const sp = t.spec;
  const dp = sp && sp.step < 0.01 ? 3 : 2;
  const isNok = (pId: string, type: string, min: number | null, max: number | null) => {
    const a = answers[pId];
    if (!a) return false;
    if (type === 'number') return a.value !== '' && !((min == null || +a.value >= min) && (max == null || +a.value <= max));
    return a.result === 'nok';
  };

  // readings → what the server receives
  const readings = rds.filter((r) => r.sel).map((r) => r.sel === 'above' || r.sel === 'below'
    ? { status: r.sel, value: r.val === '' ? null : +r.val, reason: r.reason || null, remark: r.remark.trim() || null }
    : { status: 'ok', value: +r.sel, reason: null, remark: null });
  const rdIssue = (r: Rd, i: number): string | null => {
    if (!sp || !(r.sel === 'above' || r.sel === 'below')) return null;
    const n = `Sample ${i + 1}`;
    if (r.val === '' || isNaN(+r.val)) return `${n}: enter the actual measured value.`;
    if (r.sel === 'above' && !(+r.val > sp.max + 1e-9)) return `${n}: value must be above ${sp.max.toFixed(2)} mm for "Above standard".`;
    if (r.sel === 'below' && !(+r.val < sp.min - 1e-9)) return `${n}: value must be below ${sp.min.toFixed(2)} mm for "Below standard".`;
    if (!r.reason) return `${n}: select the reason for the out-of-standard value.`;
    if (!r.remark.trim()) return `${n}: enter remarks — mandatory for out-of-standard values.`;
    return null;
  };

  const allPoints = t.sections.flatMap((s) => s.points.map((p) => ({ s, p })));
  const nokRows = allPoints.filter(({ p }) => isNok(p.id, p.inputType, p.minValue, p.maxValue));
  const nokDone = nokRows.filter(({ p }) => answers[p.id].reason && (!/^Other/.test(answers[p.id].reason) || answers[p.id].detail.trim())).length;
  const engNeeded = t.sections.some((s) => s.key === 'engg') && t.requiresCheckedBy;
  const engChecked = allPoints.some(({ s, p }) => s.key === 'engg' && answers[p.id]?.result !== 'na');

  const req: Req[] = [
    { name: 'Category', done: true }, { name: 'Check Sheet', done: true }, { name: 'Date', done: !!date },
    ...(t.shiftBased ? [{ name: 'Shift', done: !!shift }] : []),
    ...(t.hideItem ? [] : [{ name: 'M/C Name', done: !!mc }]),
    ...(t.requiresCheckedBy ? [{ name: t.checkedByLabel || 'Checked By (Operator)', done: !!checkedBy.trim() }] : []),
    ...(t.hasLineIncharge ? [{ name: 'Line Incharge', done: !!line.trim() }] : []),
    ...(t.hasE1Sign && !t.requiresCheckedBy ? [{ name: 'Sign (E1 & Above)', done: !!e1.trim() }] : []),
    ...(sp ? [{ name: 'Measured values', done: readings.length > 0 }] : []),
    ...(sp && readings.some((r) => r.status !== 'ok') ? [{ name: 'Reason & remarks for out-of-std', done: rds.every((r, i) => !rdIssue(r, i)) }] : []),
    ...t.fields.filter((f) => f.isRequired).map((f) => ({ name: f.label, done: !fieldIssue(f, xf[f.id] ?? '') })),
    ...(nokRows.length ? [{ name: `Reason for every ✗ (${nokDone}/${nokRows.length})`, done: nokDone === nokRows.length }] : []),
  ];
  const counts = (() => {
    let ok = 0, nok = 0, na = 0;
    allPoints.forEach(({ p }) => {
      const a = answers[p.id];
      if (p.inputType === 'number') { if (a.value === '') na++; else if (isNok(p.id, 'number', p.minValue, p.maxValue)) nok++; else ok++; }
      else if (a.result === 'na') na++; else if (a.result === 'nok') nok++; else ok++;
    });
    return { ok, nok, na, total: allPoints.length, okng };
  })();

  const submit = async () => {
    setShowErr(true);
    const firstNok = nokRows.find(({ p }) => !answers[p.id].reason || (/^Other/.test(answers[p.id].reason) && !answers[p.id].detail.trim()));
    if (firstNok) return toast(`${!answers[firstNok.p.id].reason ? 'Select the reason for ✗' : 'Write the details for ✗'} — ${firstNok.p.name}${nokRows.length - nokDone > 1 ? ` (+${nokRows.length - nokDone - 1} more)` : ''}`);
    if (!t.hideItem && !mc) return toast('Select the machine (M/C).');
    if (!date) return toast('Select the date.');
    if (t.requiresCheckedBy && !checkedBy.trim()) return toast(`Enter "${t.checkedByLabel || 'Checked By'}" name.`);
    if (!t.requiresCheckedBy && t.hasE1Sign && !e1.trim()) return toast('Enter Sign (E1 & Above) name.');
    if (t.hasLineIncharge && !line.trim()) return toast('Enter Line Incharge name.');
    if (sp) {
      if (!readings.length) return toast(`Select at least one measured value for ${sp.label.toLowerCase()}.`);
      const iss = rds.map(rdIssue).find(Boolean);
      if (iss) return toast(iss);
    }
    if (engNeeded && engChecked && !engineer.trim()) return toast('Enter the Engineer name for the engineering check points.');
    const fx = t.fields.map((f) => fieldIssue(f, xf[f.id] ?? '')).find(Boolean);
    if (fx) return toast(fx);

    setBusy(true);
    try {
      const body = {
        templateId: t.id, date, shift: t.shiftBased ? shift : null, item: t.hideItem ? null : item, machineId: t.hideItem ? null : mc || null,
        machineNo: t.machineNoSeparate ? mcNo || null : null, checkedBy: t.requiresCheckedBy ? checkedBy : null, engineer: engineer || null,
        e1Sign: t.hasE1Sign ? e1 || null : null, lineIncharge: t.hasLineIncharge ? line : null,
        production: t.hasProduction && prod !== '' ? +prod : null, remarks: remarks || null,
        responses: allPoints.map(({ p }) => {
          const a = answers[p.id];
          const nok = isNok(p.id, p.inputType, p.minValue, p.maxValue);
          return { pointId: p.id, role: null, result: p.inputType === 'number' ? (a.value === '' ? 'na' : nok ? 'nok' : 'ok') : a.result,
            value: p.inputType === 'number' ? a.value || null : null, remark: a.remark || null, reason: nok ? a.reason || null : null, reasonDetail: nok ? a.detail || null : null };
        }),
        readings, slider: null, breakdown: null, waste: null,
        templateVersionId: t.versionId, fields: t.fields.map((f) => ({ fieldId: f.id, value: xf[f.id] ?? '' })),
      };
      const r = await api.post<{ id: string; approverName: string | null }>(`${cs.base}/submissions`, body);
      if (photos.length) await cs.uploadPhotos(r.id, photos.map((p) => p.file));
      const oos = readings.filter((x) => x.status !== 'ok').length;
      toast(`${t.docCode} logged — ${counts.ok} OK / ${counts.nok} ${okng ? 'NG' : 'NOK'}${oos ? ` / ${oos} reading(s) out of standard` : ''}. Sent to ${r.approverName ?? 'your manager'} for approval.`);
      reset();
      await loadRecent();
      window.scrollTo({ top: 0, behavior: 'smooth' });
    } catch (e) {
      toast(e instanceof ApiError ? e.text : 'Could not submit. Check the connection and try again.');
      if (e instanceof ApiError && e.errors.templateVersionId) await cs.reload();
    } finally { setBusy(false); }
  };

  const steps = ['Choose the category, then the check sheet', 'Select the machine (M/C) and check the item', sp ? 'Select each measured value from the list' : null,
    `Tick ${okng ? 'OK or NG' : '✓ or ✗'} for every check point — every ${okng ? 'NG' : '✗'} needs a reason`, 'Remarks and photo are optional', 'Press “Submit & Send for Approval”'].filter(Boolean) as string[];
  const auto = <span className="auto-tag">auto</span>;
  const shiftLocked = !!me.shiftCode;

  return (
    <>
      <div className="entry-layout">
        <div className="panel entry-form" id="geForm">
          <WhoBar /><VoptBar v={vopt} set={setVopt} /><HowTo steps={steps} />
          <div className="panel-hd"><div><div className="panel-title">{t.docCode} — {t.name}</div><div className="panel-meta">{t.title} · w.e.f {t.wef} · Department: {t.printedDepartment}</div></div></div>
          <Picker cur={t} mode="entry" asField />
          <SheetTiles t={t} details={vopt.details} setDetails={(v) => setVopt('details', v)} />
          <div className="entry-grid">
            <div className="f-field"><label htmlFor="geDate">Date <span className="req">*</span></label>
              <input type="date" id="geDate" value={date} max={todayISO()} readOnly={operator} title={operator ? 'Set automatically to today' : undefined} onChange={(e) => setDate(e.target.value)} />
              <div className="fill-stamp">Default: today · filled at {filledAt}</div></div>
            {t.shiftBased ? (
              <div className="f-field"><label htmlFor="geShift">Shift <span className="req">*</span></label>
                <select id="geShift" value={shift} disabled={shiftLocked} title={shiftLocked ? 'Assigned shift' : undefined} onChange={(e) => setShift(e.target.value)}>
                  {boot.shifts.map((s) => <option key={s.code} value={s.code}>{s.code}-Shift ({s.symbol}){t.formKind === 'five_s' ? ' · ' + s.start : ''}</option>)}
                </select>
                {shiftLocked ? <div className="locked-note">Assigned shift — set by admin</div> : null}</div>
            ) : null}
            {t.hideItem ? null : (
              <>
                <div className="f-field"><label htmlFor="geItem">Item</label><input id="geItem" list="csItems" value={item} placeholder="e.g. 5VS" onChange={(e) => setItem(e.target.value)} /></div>
                <div className="f-field"><label htmlFor="geMc">M/C Name{t.machineNoSeparate ? '' : ' / No.'} <span className="req">*</span></label>
                  <McSelect id="geMc" value={mc} onChange={(id) => { setMc(id); const m = boot.machines.find((x) => x.id === id); if (m && t.machineNoSeparate) setMcNo(m.serialNo); }} /></div>
              </>
            )}
            {t.machineNoSeparate ? <div className="f-field"><label htmlFor="geMcNo">M/C No.</label><input id="geMcNo" value={mcNo} placeholder="M/C No." onChange={(e) => setMcNo(e.target.value)} /></div> : null}
            {t.requiresCheckedBy ? (
              <div className="f-field"><label htmlFor="geCheckedBy">{t.checkedByLabel || 'Checked By (Operator)'} <span className="req">*</span> {auto}</label>
                <input id="geCheckedBy" list="csPeople" value={checkedBy} readOnly={operator} placeholder="Name" onChange={(e) => setCheckedBy(e.target.value)} /></div>
            ) : null}
          </div>

          <ExtraFields fields={t.fields} placement="header" values={xf} set={(id, v) => setXf((x) => ({ ...x, [id]: v }))} err={showErr} />

          {sp ? (
            <div className="entry-checklist"><div className="band-hd">{sp.label} — Measured values (mm)</div><div style={{ padding: '14px 16px' }}>
              <div className="note" style={{ margin: '0 0 10px' }}>Standard {specText(sp)} · select each sample from the list. Choose <b>Above</b> or <b>Below standard</b> only when the value is outside the range — the actual value, reason and remarks then become mandatory.</div>
              <div className="rd-list" id="rdList">
                {rds.map((r, i) => {
                  const oos = r.sel === 'above' || r.sel === 'below';
                  const err = showErr ? rdIssue(r, i) : null;
                  const upd = (patch: Partial<Rd>) => setRds(rds.map((x, j) => (j === i ? { ...x, ...patch } : x)));
                  return (
                    <div key={i} className={`rd-row${oos ? ' oos' : ''}`}>
                      <div className="rd-top"><span className="n">Sample {i + 1}{i === 0 ? <> <span className="req">*</span></> : null}</span>
                        <select className="rd-sel" value={r.sel} aria-label={`Sample ${i + 1}`} onChange={(e) => upd({ sel: e.target.value })}>
                          <option value="">Select measured value…</option>
                          <optgroup label={`Within standard (${sp.min.toFixed(dp)} – ${sp.max.toFixed(dp)} mm)`}>
                            {specValues(sp).map((v) => <option key={v} value={String(v)}>{v.toFixed(dp)} mm{Math.abs(v - sp.nominal) < 1e-9 ? ' (nominal)' : ''}</option>)}
                          </optgroup>
                          <optgroup label="Out of standard — reason mandatory">
                            <option value="above">▲ Above standard (&gt; {sp.max.toFixed(dp)} mm)</option>
                            <option value="below">▼ Below standard (&lt; {sp.min.toFixed(dp)} mm)</option>
                          </optgroup>
                        </select>
                        <span className="st">{!r.sel ? null : oos ? <span className="tick-nok">✗ Out of standard — reason required</span> : <span className="tick-ok">✓ Within standard</span>}</span>
                        {i > 0 ? <button type="button" className="x" title="Remove sample" onClick={() => setRds(rds.filter((_, j) => j !== i))}>×</button> : null}
                      </div>
                      <div className="rd-oos">
                        <div><label>Actual value (mm) *</label><input type="number" step="any" inputMode="decimal" className={`rd-val${err && /actual|value must/.test(err) ? ' err' : ''}`}
                          placeholder={`e.g. ${(sp.max + sp.step).toFixed(dp)}`} value={r.val} onChange={(e) => upd({ val: e.target.value })} /></div>
                        <div><label>Reason *</label><select className={`rd-reason${err && /reason/.test(err) ? ' err' : ''}`} value={r.reason} onChange={(e) => upd({ reason: e.target.value })}>
                          <option value="">Select reason…</option>{boot.reasons.filter((x) => x.kind === 'oos').map((x) => <option key={x.text}>{x.text}</option>)}</select></div>
                        <div className="full"><label>Remarks / corrective action *</label><textarea className={`rd-remark${err && /remarks/.test(err) ? ' err' : ''}`} value={r.remark}
                          placeholder="Specific reason and the action taken before production of the lot" onChange={(e) => upd({ remark: e.target.value })} /></div>
                      </div>
                    </div>
                  );
                })}
              </div>
              <button type="button" className="btn ghost sm rd-add" onClick={() => (rds.length >= 10 ? toast('Up to 10 samples per entry.') : setRds([...rds, emptyRd()]))}>+ Add sample</button>
              <div className="chips" id="readChips">
                {readings.length ? <>{readings.map((x, i) => (
                  <span key={i} className={`chip ${x.status !== 'ok' ? 'bad' : ''}`}>{x.value == null ? (x.status === 'above' ? '> ' + sp.max.toFixed(2) : '< ' + sp.min.toFixed(2)) : (+x.value).toFixed(3)} {x.status !== 'ok' ? '✗' : '✓'}</span>
                ))}<span className="chip" style={{ background: '#EEF2F7', color: '#121A26' }}>N = {readings.length}</span></> : null}
              </div>
            </div></div>
          ) : null}

          {t.sections.map((sec) => {
            const isClosed = !!closed[sec.key];
            return (
              <div key={sec.id} className={`entry-checklist${isClosed ? ' closed' : ''}`}>
                <div className="band-hd">{sec.title}{sec.isOptional ? <span style={{ fontWeight: 500, opacity: 0.75 }}> — mark only the points checked this time (— = not checked)</span> : null}
                  <span className="bh-count">{sec.points.length} point{sec.points.length > 1 ? 's' : ''}</span>
                  {okng ? null : <span className="bh-legend"><span><b style={{ color: '#5BE08F' }}>✓</b>OK</span><span><b style={{ color: '#FF7A70' }}>✗</b>NOK</span>{sec.isOptional ? <span><b>—</b>Not checked</span> : null}</span>}
                  <Sw on={!isClosed} onChange={(v) => setClosed({ ...closed, [sec.key]: !v })} label={isClosed ? 'Show' : 'Hide'} />
                </div>
                {sec.points.map((p) => {
                  const a = answers[p.id];
                  const nok = isNok(p.id, p.inputType, p.minValue, p.maxValue);
                  return (
                    <div key={p.id} className={`entry-row${nok ? ' is-nok' : ''}`} data-point={p.name}>
                      {p.inputType === 'number' ? (
                        <>
                          <div className="pt">{p.name}<small>Standard: {p.minValue} – {p.maxValue} {p.unit ?? ''} · leave blank if not checked</small></div>
                          <input type="text" className="ge-remark" placeholder="Remark" value={a.remark} onChange={(e) => setAns(p.id, { remark: e.target.value })} />
                          <input type="number" step="any" className="num" placeholder={p.unit ?? 'value'} value={a.value} onChange={(e) => setAns(p.id, { value: e.target.value })} />
                          <div className="auto">{a.value === '' ? '—' : nok ? <span className="tick-nok">✗ NOK</span> : <span className="tick-ok">✓ OK</span>}</div>
                        </>
                      ) : (
                        <>
                          <div className="pt">{p.name}{p.frequency !== 'daily' ? <span className="freq">{p.frequency}</span> : null}</div>
                          <input type="text" className="ge-remark" placeholder="Remark (optional)" maxLength={250} value={a.remark} onChange={(e) => setAns(p.id, { remark: e.target.value })} />
                          <Toggle value={a.result} optional={sec.isOptional} okng={okng} onChange={(v) => setAns(p.id, { result: v })} />
                        </>
                      )}
                      <NokBox reasons={boot.reasons} reason={a.reason} detail={a.detail} err={showErr}
                        onReason={(v) => setAns(p.id, { reason: v })} onDetail={(v) => setAns(p.id, { detail: v })} />
                    </div>
                  );
                })}
                {sec.key === 'engg' && engNeeded ? (
                  <div className="entry-row"><div className="pt"><b>Engineer (Date / Sign)</b><small>Required if any engineering point is marked</small></div>
                    <input list="csPeople" placeholder="Engineer name" className="ge-remark" style={{ width: 200 }} value={engineer} onChange={(e) => setEngineer(e.target.value)} aria-label="Engineer" /></div>
                ) : null}
              </div>
            );
          })}

          <div className="entry-grid">
            {t.hasProduction ? <div className="f-field"><label htmlFor="geProd">Production this shift (1000 pcs)</label><input type="number" step="any" min={0} id="geProd" placeholder="e.g. 12.5" value={prod} onChange={(e) => setProd(e.target.value)} /></div> : null}
            {t.hasLineIncharge ? <div className="f-field"><label htmlFor="geLine">Line Incharge <span className="req">*</span> {auto}</label><input id="geLine" list="csPeople" placeholder="Name" value={line} onChange={(e) => setLine(e.target.value)} /></div> : null}
            {t.hasE1Sign ? <div className="f-field"><label htmlFor="geE1">Sign (E1 &amp; Above){t.requiresCheckedBy ? '' : <> <span className="req">*</span></>} {auto}</label><input id="geE1" list="csPeople" placeholder="Name" value={e1} onChange={(e) => setE1(e.target.value)} /></div> : null}
          </div>
          <ExtraFields fields={t.fields} placement="footer" values={xf} set={(id, v) => setXf((x) => ({ ...x, [id]: v }))} err={showErr} />
          <div className="f-field" style={{ marginBottom: 12 }}><label htmlFor="geRemarks">Remarks If Any</label><textarea id="geRemarks" placeholder="Corrective action taken, observations…" value={remarks} onChange={(e) => setRemarks(e.target.value)} /></div>
          <PhotoBox photos={photos} setPhotos={setPhotos} />
          <div className="form-actions">
            <button type="button" className="btn" disabled={busy} onClick={() => void submit()}>Submit &amp; Send for Approval</button>
            <button type="button" className="btn ghost" onClick={reset}>Reset</button>
            {can(P.View) ? <button type="button" className="btn ghost" onClick={() => navigate(`/checksheets/sheet/${t.key}`)}>View Monthly Sheet {I.arr}</button> : null}
          </div>
          <RecentTiles recs={recent} render={(s) => {
            const c = countRes(s), oos = readingsOOS(s).length, rd = s.readings.map((x) => x.value);
            return (
              <div key={s.id} className="rec-tile" role="button" tabIndex={0} onClick={() => openRecord(s.id)} onKeyDown={(e) => { if (e.key === 'Enter') openRecord(s.id); }}>
                <div className="t"><span>{fmtD(s.entryDate)}{s.shiftCode ? ' · ' + s.shiftCode + '-shift' : ''}</span><ApvPill status={s.status} /></div>
                <div className="m">{who(s)}{t.hideItem ? '' : ' · M/C ' + (s.machineText || '—')}</div>
                <div className="r"><span className="tick-ok">{c.ok} OK</span><span className={c.nok ? 'tick-nok' : ''}>{c.nok} {okng ? 'NG' : 'NOK'}</span>
                  {t.spec ? <><span>{rd.length ? Math.min(...rd).toFixed(2) + '–' + Math.max(...rd).toFixed(2) + ' mm' : '—'}</span><span className={oos ? 'tick-nok' : ''}>{oos} out of std</span></> : null}</div>
              </div>
            );
          }} />
        </div>
        <EntrySummary title={`${t.docCode} — ${t.name}`} counts={counts} req={req} submitLabel="Submit & Send for Approval" onSubmit={() => void submit()} busy={busy}
          extra={sp ? (
            <div><div className="es-sec">{sp.label}</div><div className="es-big">N = {readings.length}<small>{readings.some((x) => x.status !== 'ok')
              ? <span style={{ color: '#B3261E' }}>{readings.filter((x) => x.status !== 'ok').length} out of std</span> : readings.length ? 'all within std' : 'no readings yet'}</small></div>
              <div className="es-hint" style={{ textAlign: 'left', marginTop: 4 }}>Std {sp.min.toFixed(2)} – {sp.max.toFixed(2)} mm</div></div>
          ) : undefined} />
      </div>
      <MobileSubmit req={req} label="Submit & Send for Approval" onSubmit={() => void submit()} busy={busy} />
    </>
  );
}
