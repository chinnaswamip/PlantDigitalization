import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { api, ApiError } from '../../../api/client';
import { useCs } from '../context';
import { CATEGORIES, fmtTs } from '../model';

interface VersionRow { id: string; versionNo: number; status: 'draft' | 'published' | 'retired'; docCode: string; name: string; wef: string; printLayout: string; changeNote: string | null; createdUtc: string; publishedUtc: string | null; retiredUtc: string | null; points: number; fields: number; records: number }
interface FormRow { id: string; key: string; categoryCode: string; formKind: string; isActive: boolean; sortOrder: number; versions: VersionRow[] }
interface PointDef { name: string; localName: string | null; frequency: string; inputType: string; unit: string | null; minValue: number | null; maxValue: number | null }
interface SectionDef { key: string; title: string; roleLabel: string | null; isOptional: boolean; points: PointDef[] }
interface FieldDef { key: string; label: string; fieldType: string; isRequired: boolean; options: string[] | null; unit: string | null; minValue: number | null; maxValue: number | null; placement: string }
interface SpecDef { label: string; nominal: number; plus: number; minus: number; scaleMin: number; scaleMax: number; step: number; unit: string }
interface Def {
  docCode: string; wef: string; title: string; name: string; printedDepartment: string; defaultItem: string | null; defaultMachine: string | null; shiftBased: boolean; symbolMode: string;
  requiresCheckedBy: boolean; checkedByLabel: string | null; hasProduction: boolean; hasE1Sign: boolean; hasLineIncharge: boolean; machineNoSeparate: boolean; hideItem: boolean; itemRow: boolean;
  printLayout: string; changeNote: string | null; spec: SpecDef | null; sections: SectionDef[]; fields: FieldDef[]; notes: string[]; signoff: string[];
}
interface VersionDetail { id: string; templateId: string; key: string; categoryCode: string; formKind: string; versionNo: number; status: string; definition: Def }

const KIND: Record<string, string> = { grid: 'Check sheet (monthly grid)', five_s: '5S daily inspection', slider: 'Slider changing record', breakdown: 'Machine breakdown', waste: 'Daily waste record' };
const FIELD_TYPES: [string, string][] = [['text', 'Text'], ['number', 'Number'], ['date', 'Date'], ['time', 'Time'], ['select', 'Choice list'], ['person', 'Person (name)'], ['machine', 'Machine'], ['item', 'Item']];
const errText = (e: unknown, f: string) => (e instanceof ApiError ? e.text : f);
const todayIso = () => new Date().toISOString().slice(0, 10);
const newPoint = (): PointDef => ({ name: '', localName: null, frequency: 'daily', inputType: 'check', unit: null, minValue: null, maxValue: null });
const blankDef = (): Def => ({
  docCode: '', wef: todayIso(), title: 'QUALITY CHECK SHEET', name: '', printedDepartment: '', defaultItem: null, defaultMachine: null, shiftBased: true, symbolMode: 'shift',
  requiresCheckedBy: true, checkedByLabel: null, hasProduction: false, hasE1Sign: true, hasLineIncharge: false, machineNoSeparate: false, hideItem: false, itemRow: false,
  printLayout: 'standard', changeNote: 'First version', spec: null, sections: [{ key: 'op', title: 'CHECK POINTS (Operators)', roleLabel: 'Operator', isOptional: false, points: [newPoint()] }],
  fields: [], notes: [], signoff: ['DEPT.MGR.'],
});

/** Admin Settings ▸ Forms: every check sheet with its versions; new forms and new versions are made here. */
export function FormsTab() {
  const cs = useCs();
  const [forms, setForms] = useState<FormRow[] | null>(null);
  const [open, setOpen] = useState<{ templateId: string; versionId: string } | null>(null);
  const [creating, setCreating] = useState(false);
  const [history, setHistory] = useState<string | null>(null);
  const base = `${cs.base}/forms`;
  const load = useCallback(async () => {
    try { setForms((await api.get<{ forms: FormRow[] }>(base)).forms); } catch (e) { cs.toast(errText(e, 'Could not load the forms.')); }
  }, [base, cs]);
  useEffect(() => { void load(); }, [load]);

  const edit = async (f: FormRow) => {
    try { const r = await api.post<{ versionId: string }>(`${base}/${f.id}/draft`); setOpen({ templateId: f.id, versionId: r.versionId }); } catch (e) { cs.toast(errText(e, 'Could not open a draft.')); }
  };
  const toggle = async (f: FormRow) => {
    if (f.isActive && !window.confirm(`Withdraw ${f.versions.find((v) => v.status === 'published')?.docCode ?? f.key}? It will no longer be offered for entry; its records stay.`)) return;
    try { await api.put(`${base}/${f.id}/active`, { isActive: !f.isActive }); cs.toast(f.isActive ? 'Form withdrawn.' : 'Form restored.'); await load(); await cs.reload(); } catch (e) { cs.toast(errText(e, 'Could not change the form.')); }
  };
  const done = async (changed: boolean) => { setOpen(null); setCreating(false); await load(); if (changed) await cs.reload(); };

  if (open) return <FormEditor base={base} templateId={open.templateId} versionId={open.versionId} onDone={done} />;
  if (creating) return <NewForm base={base} onCreated={(templateId, versionId) => { setCreating(false); setOpen({ templateId, versionId }); }} onCancel={() => setCreating(false)} />;
  if (!forms) return <div className="panel"><div className="empty">Loading…</div></div>;
  return (
    <div className="panel">
      <div className="panel-hd"><div><div className="panel-title">Forms ({forms.length})</div><div className="panel-meta">Every check sheet and its versions. A change is made in a draft of the form and takes effect when the draft is published; records keep the version they were filled on. Forms are shared by every plant.</div></div>
        <button type="button" className="btn" onClick={() => setCreating(true)}>+ New form</button></div>
      <div className="scroll-x"><table className="report x" data-name="Forms"><thead><tr><th>Doc. No.</th><th>Check sheet</th><th>Category</th><th>Kind</th><th>Published</th><th>Draft</th><th>Records</th><th>Print</th><th>Status</th><th /></tr></thead>
        <tbody>{forms.map((f) => {
          const pub = f.versions.find((v) => v.status === 'published'), draft = f.versions.find((v) => v.status === 'draft'), cur = pub ?? draft;
          return (
            <FormRows key={f.id} f={f} expanded={history === f.id} onHistory={() => setHistory(history === f.id ? null : f.id)}>
              <td><b>{cur?.docCode ?? '—'}</b></td><td>{cur?.name ?? f.key}<div className="nm" style={{ fontSize: 11, color: 'var(--ink-3)' }}>key {f.key}</div></td><td>{f.categoryCode}</td><td>{KIND[f.formKind] ?? f.formKind}</td>
              <td>{pub ? <>v{pub.versionNo} · w.e.f {pub.wef}<div className="nm" style={{ fontSize: 11, color: 'var(--ink-3)' }}>{pub.points} points{pub.fields ? ` · ${pub.fields} fields` : ''}</div></> : <span style={{ color: '#B3261E' }}>not published</span>}</td>
              <td>{draft ? <span className="apill pending">v{draft.versionNo} draft</span> : '—'}</td>
              <td>{f.versions.reduce((a, v) => a + v.records, 0)}</td>
              <td>{cur?.printLayout.startsWith('paper:') ? 'Paper form' : 'Standard'}</td>
              <td><span className={`st-pill ${f.isActive ? 'on' : 'off'}`}>{f.isActive ? 'Active' : 'Withdrawn'}</span></td>
              <td className="nw"><button type="button" className="btn ghost sm" onClick={() => void edit(f)}>{draft ? 'Open draft' : 'Edit (new version)'}</button>{' '}
                <button type="button" className="btn ghost sm" onClick={() => setHistory(history === f.id ? null : f.id)}>Versions</button>{' '}
                {pub ? <button type="button" className="btn ghost sm" style={f.isActive ? { color: '#B3261E' } : undefined} onClick={() => void toggle(f)}>{f.isActive ? 'Withdraw' : 'Restore'}</button> : null}</td>
            </FormRows>
          );
        })}</tbody></table></div>
    </div>
  );
}

function FormRows({ f, expanded, children }: { f: FormRow; expanded: boolean; onHistory: () => void; children: ReactNode }) {
  return (
    <>
      <tr>{children}</tr>
      {expanded ? <tr><td colSpan={10} style={{ background: 'var(--soft)' }}>
        <ul className="timeline">{f.versions.map((v) => (
          <li key={v.id} style={{ ['--c' as string]: v.status === 'published' ? '#17924A' : v.status === 'draft' ? '#E3A008' : '#A9B4C2' }}>
            <b>v{v.versionNo} · {v.docCode}</b> — {v.status}{v.wef ? ` · w.e.f ${v.wef}` : ''} · {v.points} points · {v.records} record(s)
            <small>created {fmtTs(v.createdUtc)}{v.publishedUtc ? ` · published ${fmtTs(v.publishedUtc)}` : ''}{v.retiredUtc ? ` · replaced ${fmtTs(v.retiredUtc)}` : ''}{v.changeNote ? ` · “${v.changeNote}”` : ''}</small></li>
        ))}</ul></td></tr> : null}
    </>
  );
}

function NewForm({ base, onCreated, onCancel }: { base: string; onCreated: (templateId: string, versionId: string) => void; onCancel: () => void }) {
  const cs = useCs();
  const [f, setF] = useState({ key: '', categoryCode: 'QUALITY', formKind: 'grid', docCode: '', name: '' });
  const [err, setErr] = useState('');
  const create = async () => {
    if (!/^[a-z0-9][a-z0-9-]{1,39}$/.test(f.key)) return setErr('Key: 2–40 lower-case letters, digits or dashes, e.g. ivaf40.');
    if (!f.docCode.trim() || !f.name.trim()) return setErr('Enter the document number and the name.');
    const def = blankDef();
    def.docCode = f.docCode.trim(); def.name = f.name.trim();
    def.printedDepartment = cs.boot.me.departmentName?.toUpperCase() ?? 'DEPARTMENT';
    if (f.formKind === 'five_s') { def.sections = [{ key: 'area', title: 'MAIN AREAS', roleLabel: 'Operator', isOptional: false, points: [newPoint()] }]; def.symbolMode = 'okng'; def.hasE1Sign = false; def.hasLineIncharge = true; def.hideItem = true; }
    try {
      const r = await api.post<{ versionId: string }>(base, { key: f.key, categoryCode: f.categoryCode, formKind: f.formKind, definition: { ...def, sections: def.sections.map((s) => ({ ...s, points: [{ ...s.points[0], name: 'FIRST CHECK POINT' }] })) } });
      const list = (await api.get<{ forms: FormRow[] }>(base)).forms;
      const t = list.find((x) => x.key === f.key);
      if (t) onCreated(t.id, r.versionId);
    } catch (e) { setErr(errText(e, 'Could not create the form.')); }
  };
  return (
    <div className="panel entry-form">
      <div className="panel-hd"><div><div className="panel-title">New form</div><div className="panel-meta">A new form starts as draft version 1. Fill in its check points next, then publish it and map it to departments.</div></div></div>
      <div className="entry-grid">
        <div className="f-field"><label htmlFor="nf-key">Key <span className="req">*</span></label><input id="nf-key" maxLength={40} value={f.key} placeholder="e.g. ivaf40" onChange={(e) => setF({ ...f, key: e.target.value.toLowerCase() })} /><div className="locked-note">Stable id used in links; cannot be changed later.</div></div>
        <div className="f-field"><label htmlFor="nf-doc">Doc. No. <span className="req">*</span></label><input id="nf-doc" maxLength={40} value={f.docCode} placeholder="e.g. IVAF 40/01" onChange={(e) => setF({ ...f, docCode: e.target.value })} /></div>
        <div className="f-field"><label htmlFor="nf-name">Name <span className="req">*</span></label><input id="nf-name" maxLength={200} value={f.name} placeholder="e.g. 5VS — Chain Width" onChange={(e) => setF({ ...f, name: e.target.value })} /></div>
        <div className="f-field"><label htmlFor="nf-cat">Category <span className="req">*</span></label><select id="nf-cat" value={f.categoryCode} onChange={(e) => setF({ ...f, categoryCode: e.target.value })}>{CATEGORIES.filter((c) => c !== 'BREAKDOWN' && c !== 'WASTE').map((c) => <option key={c}>{c}</option>)}</select></div>
        <div className="f-field"><label htmlFor="nf-kind">Kind <span className="req">*</span></label><select id="nf-kind" value={f.formKind} onChange={(e) => setF({ ...f, formKind: e.target.value })}><option value="grid">{KIND.grid}</option><option value="five_s">{KIND.five_s}</option></select></div>
      </div>
      <Err msg={err} />
      <div className="form-actions"><button type="button" className="btn" onClick={() => void create()}>Create draft</button><button type="button" className="btn ghost" onClick={onCancel}>Cancel</button></div>
    </div>
  );
}

const Err = ({ msg }: { msg: string }) => (msg ? <div className="inline-err">{msg}</div> : null);
const num = (v: string) => (v === '' ? null : Number(v));

function FormEditor({ base, templateId, versionId, onDone }: { base: string; templateId: string; versionId: string; onDone: (changed: boolean) => void }) {
  const cs = useCs();
  const [v, setV] = useState<VersionDetail | null>(null);
  const [d, setD] = useState<Def | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    void api.get<VersionDetail>(`${base}/${templateId}/versions/${versionId}`).then((x) => { setV(x); setD({ ...x.definition, wef: String(x.definition.wef).slice(0, 10), notes: x.definition.notes ?? [], signoff: x.definition.signoff ?? [], fields: (x.definition.fields ?? []).map((f) => ({ ...f, options: f.options ?? [] })) }); })
      .catch((e) => setErr(errText(e, 'Could not open the form.')));
  }, [base, templateId, versionId]);
  if (!v || !d) return <div className="panel"><div className="empty">{err || 'Loading…'}</div></div>;
  const draft = v.status === 'draft';
  const isGrid = v.formKind === 'grid';
  const hasPoints = v.formKind === 'grid' || v.formKind === 'five_s' || v.formKind === 'slider';
  const set = (patch: Partial<Def>) => { setD({ ...d, ...patch }); setErr(''); };
  const setSec = (i: number, patch: Partial<SectionDef>) => set({ sections: d.sections.map((s, j) => (j === i ? { ...s, ...patch } : s)) });
  const setPt = (i: number, k: number, patch: Partial<PointDef>) => setSec(i, { points: d.sections[i].points.map((p, j) => (j === k ? { ...p, ...patch } : p)) });
  const move = <T,>(a: T[], i: number, by: number) => { const b = a.slice(); const j = i + by; if (j < 0 || j >= b.length) return b; [b[i], b[j]] = [b[j], b[i]]; return b; };
  const setField = (i: number, patch: Partial<FieldDef>) => set({ fields: d.fields.map((f, j) => (j === i ? { ...f, ...patch } : f)) });

  const payload = () => ({ ...d, defaultItem: d.defaultItem || null, defaultMachine: d.defaultMachine || null, checkedByLabel: d.checkedByLabel || null,
    sections: d.sections.map((s) => ({ ...s, points: s.points.filter((p) => p.name.trim()) })), fields: d.fields.map((f) => ({ ...f, options: f.fieldType === 'select' ? f.options : null })) });
  const save = async (quiet = false) => {
    setBusy(true);
    try { await api.put(`${base}/${templateId}/versions/${versionId}`, payload()); if (!quiet) cs.toast('Draft saved.'); return true; }
    catch (e) { setErr(errText(e, 'Could not save the draft.')); return false; } finally { setBusy(false); }
  };
  const publish = async () => {
    if (!window.confirm(`Publish v${v.versionNo} of ${d.docCode}? New entries will use it from now on; records already filled keep their version.`)) return;
    if (!(await save(true))) return;
    try { await api.post(`${base}/${templateId}/versions/${versionId}/publish`); cs.toast(`${d.docCode} v${v.versionNo} published.`); onDone(true); } catch (e) { setErr(errText(e, 'Could not publish.')); }
  };
  const discard = async () => {
    if (!window.confirm('Discard this draft? Its changes are lost.')) return;
    try { await api.del(`${base}/${templateId}/versions/${versionId}`); cs.toast('Draft discarded.'); onDone(false); } catch (e) { setErr(errText(e, 'Could not discard.')); }
  };
  const tx = (k: keyof Def, label: string, max: number, ph?: string) => (
    <div className="f-field"><label htmlFor={`fd-${k}`}>{label}</label><input id={`fd-${k}`} maxLength={max} disabled={!draft} value={(d[k] as string | null) ?? ''} placeholder={ph} onChange={(e) => set({ [k]: e.target.value } as Partial<Def>)} /></div>
  );
  const ck = (k: keyof Def, label: string) => (
    <label key={k} className="chkl" style={{ display: 'flex', gap: 8, alignItems: 'center', fontSize: 12.5 }}><input type="checkbox" disabled={!draft} checked={!!d[k]} onChange={(e) => set({ [k]: e.target.checked } as Partial<Def>)} />{label}</label>
  );

  return (
    <div className="panel entry-form">
      <div className="panel-hd"><div><div className="panel-title">{d.docCode || v.key} — version {v.versionNo} <span className={`apill ${draft ? 'pending' : v.status === 'published' ? 'approved' : ''}`}>{v.status}</span></div>
        <div className="panel-meta">{KIND[v.formKind]} · {v.categoryCode} · key {v.key}{draft ? ' · changes take effect when this draft is published' : ' · read only'}</div></div></div>

      <div className="chart-card-title" style={{ marginBottom: 8 }}>Document</div>
      <div className="entry-grid">
        {tx('docCode', 'Doc. No. *', 40)}
        <div className="f-field"><label htmlFor="fd-wef">w.e.f *</label><input id="fd-wef" type="date" disabled={!draft} value={d.wef} onChange={(e) => set({ wef: e.target.value })} /></div>
        {tx('name', 'Name *', 200)}
        {tx('title', 'Title printed on the sheet *', 300)}
        {tx('printedDepartment', 'Department printed on the sheet *', 100)}
        {tx('changeNote', 'What changed in this version', 1000)}
      </div>
      <div className="chart-card-title" style={{ margin: '6px 0 8px' }}>Layout</div>
      <div className="entry-grid">
        {v.formKind === 'grid' || v.formKind === 'five_s' ? <div className="f-field"><label htmlFor="fd-sym">Ticks</label><select id="fd-sym" disabled={!draft} value={d.symbolMode} onChange={(e) => set({ symbolMode: e.target.value })}>
          <option value="shift">Shift symbols (A √, B ○, C △) and ✗</option><option value="ok">✓ / ✗</option><option value="okng">OK / NG</option></select></div> : null}
        <div className="f-field"><label htmlFor="fd-print">Print layout</label><select id="fd-print" disabled={!draft} value={d.printLayout} onChange={(e) => set({ printLayout: e.target.value })}>
          <option value="standard">Standard layout (from this definition)</option>{d.printLayout.startsWith('paper:') || ['ivaf', 'ivsf'].some((p) => v.key.startsWith(p)) ? <option value={`paper:${v.key}`}>Original paper form</option> : null}</select></div>
        {tx('defaultItem', 'Default item', 40, 'e.g. 5VS')}
        {tx('defaultMachine', 'Fixed machine (printed)', 60)}
        {tx('checkedByLabel', 'Label of "Checked By"', 60, 'Checked By (Operator)')}
      </div>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: '8px 22px', margin: '4px 0 12px' }}>
        {ck('shiftBased', 'Filled every shift (A / B / C)')}{ck('requiresCheckedBy', 'Checked By (operator) required')}{ck('hasE1Sign', 'Sign (E1 & above)')}{ck('hasLineIncharge', 'Line incharge')}
        {ck('hasProduction', 'Production per shift')}{ck('hideItem', 'No item / machine')}{ck('machineNoSeparate', 'Separate M/C No.')}{ck('itemRow', 'Item row on the monthly sheet')}
      </div>

      {isGrid ? (
        <>
          <div className="chart-card-title" style={{ margin: '6px 0 8px' }}>Measured value <label className="chkl" style={{ fontWeight: 500, fontSize: 12, marginLeft: 10 }}><input type="checkbox" disabled={!draft} checked={!!d.spec}
            onChange={(e) => set({ spec: e.target.checked ? { label: 'THICKNESS', nominal: 2.5, plus: 0.08, minus: 0.08, scaleMin: 2.4, scaleMax: 2.6, step: 0.01, unit: 'mm' } : null })} /> this sheet records measured samples</label></div>
          {d.spec ? <div className="entry-grid">
            {(['label', 'unit'] as const).map((k) => <div key={k} className="f-field"><label htmlFor={`sp-${k}`}>{k === 'label' ? 'Characteristic' : 'Unit'}</label><input id={`sp-${k}`} disabled={!draft} value={d.spec![k]} onChange={(e) => set({ spec: { ...d.spec!, [k]: e.target.value } })} /></div>)}
            {(['nominal', 'plus', 'minus', 'scaleMin', 'scaleMax', 'step'] as const).map((k) => <div key={k} className="f-field"><label htmlFor={`sp-${k}`}>{({ nominal: 'Nominal', plus: '+ tolerance', minus: '− tolerance', scaleMin: 'Scale from', scaleMax: 'Scale to', step: 'Step' })[k]}</label>
              <input id={`sp-${k}`} type="number" step="any" disabled={!draft} value={d.spec![k]} onChange={(e) => set({ spec: { ...d.spec!, [k]: Number(e.target.value) } })} /></div>)}
          </div> : null}
        </>
      ) : null}

      {hasPoints ? (
        <>
          <div className="chart-card-title" style={{ margin: '10px 0 8px' }}>Sections &amp; check points</div>
          {d.sections.map((s, i) => (
            <div key={i} className="entry-checklist">
              <div className="band-hd" style={{ gap: 8, flexWrap: 'wrap' }}>
                <input aria-label="Section title" disabled={!draft} value={s.title} style={{ flex: '1 1 220px', height: 30 }} onChange={(e) => setSec(i, { title: e.target.value })} />
                <input aria-label="Section key" disabled={!draft} value={s.key} style={{ width: 90, height: 30 }} title="Section key (lower-case)" onChange={(e) => setSec(i, { key: e.target.value.toLowerCase() })} />
                <label className="chkl" style={{ fontSize: 11.5 }}><input type="checkbox" disabled={!draft} checked={s.isOptional} onChange={(e) => setSec(i, { isOptional: e.target.checked })} /> optional (— not checked)</label>
                {draft ? <><button type="button" className="btn ghost sm" onClick={() => set({ sections: move(d.sections, i, -1) })}>↑</button><button type="button" className="btn ghost sm" onClick={() => set({ sections: move(d.sections, i, 1) })}>↓</button>
                  <button type="button" className="btn ghost sm" style={{ color: '#B3261E' }} onClick={() => set({ sections: d.sections.filter((_x, j) => j !== i) })}>Remove section</button></> : null}
              </div>
              {s.points.map((p, k) => (
                <div key={k} className="entry-row" style={{ flexWrap: 'wrap', gap: 6 }}>
                  <span className="nm" style={{ width: 22 }}>{k + 1}.</span>
                  <input aria-label="Check point" disabled={!draft} value={p.name} placeholder="Check point" style={{ flex: '2 1 220px' }} onChange={(e) => setPt(i, k, { name: e.target.value })} />
                  <input aria-label="Second language" disabled={!draft} value={p.localName ?? ''} placeholder="हिन्दी (optional)" style={{ flex: '1 1 120px' }} onChange={(e) => setPt(i, k, { localName: e.target.value || null })} />
                  <select aria-label="Frequency" disabled={!draft} value={p.frequency} onChange={(e) => setPt(i, k, { frequency: e.target.value })}><option value="daily">Daily</option><option value="weekly">Weekly</option><option value="monthly">Monthly</option></select>
                  <select aria-label="Answer" disabled={!draft} value={p.inputType} onChange={(e) => setPt(i, k, { inputType: e.target.value })}><option value="check">✓ / ✗</option><option value="number">Number</option></select>
                  {p.inputType === 'number' ? <>
                    <input aria-label="Minimum" type="number" step="any" disabled={!draft} value={p.minValue ?? ''} placeholder="min" style={{ width: 70 }} onChange={(e) => setPt(i, k, { minValue: num(e.target.value) })} />
                    <input aria-label="Maximum" type="number" step="any" disabled={!draft} value={p.maxValue ?? ''} placeholder="max" style={{ width: 70 }} onChange={(e) => setPt(i, k, { maxValue: num(e.target.value) })} />
                    <input aria-label="Unit" disabled={!draft} value={p.unit ?? ''} placeholder="unit" style={{ width: 60 }} onChange={(e) => setPt(i, k, { unit: e.target.value || null })} /></> : null}
                  {draft ? <><button type="button" className="btn ghost sm" onClick={() => setSec(i, { points: move(s.points, k, -1) })}>↑</button><button type="button" className="btn ghost sm" onClick={() => setSec(i, { points: move(s.points, k, 1) })}>↓</button>
                    <button type="button" className="btn ghost sm" style={{ color: '#B3261E' }} aria-label="Remove point" onClick={() => setSec(i, { points: s.points.filter((_x, j) => j !== k) })}>×</button></> : null}
                </div>
              ))}
              {draft ? <div style={{ padding: '8px 12px' }}><button type="button" className="btn ghost sm" onClick={() => setSec(i, { points: [...s.points, newPoint()] })}>+ Add check point</button></div> : null}
            </div>
          ))}
          {draft ? <button type="button" className="btn ghost sm" onClick={() => set({ sections: [...d.sections, { key: 'sec' + (d.sections.length + 1), title: 'NEW SECTION', roleLabel: null, isOptional: false, points: [newPoint()] }] })}>+ Add section</button> : null}
        </>
      ) : null}

      <div className="chart-card-title" style={{ margin: '14px 0 8px' }}>Extra fields <span className="nm" style={{ fontWeight: 500, fontSize: 11.5, color: 'var(--ink-3)' }}>asked on the entry form besides date, shift, item and machine</span></div>
      {d.fields.map((f, i) => (
        <div key={i} className="entry-row" style={{ flexWrap: 'wrap', gap: 6, border: '1px solid var(--line)', borderRadius: 10, marginBottom: 6 }}>
          <input aria-label="Field label" disabled={!draft} value={f.label} placeholder="Label, e.g. Lot No." style={{ flex: '2 1 180px' }} onChange={(e) => setField(i, { label: e.target.value })} />
          <input aria-label="Field key" disabled={!draft} value={f.key} placeholder="key, e.g. lot_no" style={{ width: 120 }} onChange={(e) => setField(i, { key: e.target.value.toLowerCase().replace(/[^a-z0-9_]/g, '_') })} />
          <select aria-label="Field type" disabled={!draft} value={f.fieldType} onChange={(e) => setField(i, { fieldType: e.target.value })}>{FIELD_TYPES.map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select>
          <select aria-label="Placement" disabled={!draft} value={f.placement} onChange={(e) => setField(i, { placement: e.target.value })}><option value="header">before check points</option><option value="footer">after check points</option></select>
          <label className="chkl" style={{ fontSize: 11.5 }}><input type="checkbox" disabled={!draft} checked={f.isRequired} onChange={(e) => setField(i, { isRequired: e.target.checked })} /> required</label>
          {f.fieldType === 'select' ? <input aria-label="Choices" disabled={!draft} value={(f.options ?? []).join(', ')} placeholder="Choices, separated by commas" style={{ flex: '2 1 200px' }} onChange={(e) => setField(i, { options: e.target.value.split(',').map((x) => x.trim()) })} /> : null}
          {f.fieldType === 'number' ? <>
            <input aria-label="Minimum" type="number" step="any" disabled={!draft} value={f.minValue ?? ''} placeholder="min" style={{ width: 70 }} onChange={(e) => setField(i, { minValue: num(e.target.value) })} />
            <input aria-label="Maximum" type="number" step="any" disabled={!draft} value={f.maxValue ?? ''} placeholder="max" style={{ width: 70 }} onChange={(e) => setField(i, { maxValue: num(e.target.value) })} />
            <input aria-label="Unit" disabled={!draft} value={f.unit ?? ''} placeholder="unit" style={{ width: 60 }} onChange={(e) => setField(i, { unit: e.target.value || null })} /></> : null}
          {draft ? <button type="button" className="btn ghost sm" style={{ color: '#B3261E' }} aria-label="Remove field" onClick={() => set({ fields: d.fields.filter((_x, j) => j !== i) })}>×</button> : null}
        </div>
      ))}
      {draft ? <button type="button" className="btn ghost sm" onClick={() => set({ fields: [...d.fields, { key: 'field' + (d.fields.length + 1), label: '', fieldType: 'text', isRequired: false, options: [], unit: null, minValue: null, maxValue: null, placement: 'header' }] })}>+ Add field</button> : null}

      <div className="entry-grid c2" style={{ marginTop: 14 }}>
        <div className="f-field"><label htmlFor="fd-notes">Notes printed on the sheet (one per line)</label><textarea id="fd-notes" disabled={!draft} value={d.notes.join('\n')} onChange={(e) => set({ notes: e.target.value.split('\n') })} /></div>
        <div className="f-field"><label htmlFor="fd-so">Monthly sign-off boxes (comma separated)</label><input id="fd-so" disabled={!draft} value={d.signoff.join(', ')} placeholder="DEPT.MGR., QUALITY INCHARGE" onChange={(e) => set({ signoff: e.target.value.split(',').map((x) => x.trim()) })} /></div>
      </div>

      <Err msg={err} />
      <div className="form-actions">
        {draft ? <><button type="button" className="btn" disabled={busy} onClick={() => void publish()}>Publish version {v.versionNo}</button>
          <button type="button" className="btn ghost" disabled={busy} onClick={() => void save()}>Save draft</button>
          <button type="button" className="btn ghost" style={{ color: '#B3261E' }} onClick={() => void discard()}>Discard draft</button></> : null}
        <button type="button" className="btn ghost" onClick={() => onDone(false)}>Back to forms</button>
      </div>
    </div>
  );
}
