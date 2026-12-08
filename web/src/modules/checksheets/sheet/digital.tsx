// The monthly sheets as tables ("Digital view & submission details" of the approved portal). For forms designed later
// (standard print layout) this is the sheet itself.
import { Fragment, type ReactNode } from 'react';
import { openRecord } from '../model';
import { countRes, dimOf, fmtD, ini, monthLabel, range, readingsOOS, sum, uniq, who, type PS, type PT, type Signs } from './proto';
import { I } from '../icons';

export interface SheetCtx {
  mk: string; shifts: { code: string; start: string; symbol: string }[];
  canSign: boolean; canEntry: boolean; signsFor: (subject: string) => Signs;
  onSign: (subject: string) => void; onEntry: () => void;
  wasteCats: { number: number; name: string; subLabel: string | null; responsibility: string }[];
  bdCats: { code: string; label: string }[];
}

const rowProps = (id: string) => ({ className: 'clickable', role: 'button' as const, tabIndex: 0, onClick: () => openRecord(id), onKeyDown: (e: { key: string }) => { if (e.key === 'Enter') openRecord(id); } });

export const Stamp = ({ sm }: { sm?: boolean }) => <span className={`stamp ${sm ? 'sm' : ''}`} title="Internal use only"><span className="s-hi">भीतरी प्रयोग हेतु</span><span className="s-en">INTERNAL USE ONLY</span></span>;

export function Signoff({ c, roles, subject }: { c: SheetCtx; roles: string[]; subject: string }) {
  if (!roles.length) return null;
  const s = c.signsFor(subject);
  return (
    <div style={{ display: 'flex', alignItems: 'flex-end', gap: 8, flexWrap: 'wrap' }}>
      <div className="signoff">{roles.map((r) => <div key={r} className="so"><div className="h">{r}</div><div className="b">{s[r] ? <><b>{s[r].name}</b><small>{fmtD(s[r].date)}</small></> : <small>not signed</small>}</div></div>)}</div>
      {c.canSign ? <button type="button" className="btn ghost sm no-print" onClick={() => c.onSign(subject)}>{I.sign} Sign off</button> : null}
    </div>
  );
}

type Mark = { ok: boolean; txt: string; rep?: boolean; title?: string };
function markOf(t: PT, r: { result: string } | undefined, shift: string, sym: Record<string, string>): Mark | null {
  if (!r || !r.result || r.result === 'na') return null;
  if (t.symbols === 'okng') return r.result === 'ok' ? { ok: true, txt: 'OK' } : { ok: false, txt: 'NG' };
  if (r.result === 'nok') return { ok: false, txt: '✗' };
  if (r.result === 'rep') return { ok: true, txt: '⊗', rep: true };
  return { ok: true, txt: t.symbols === 'shift' && shift ? sym[shift] ?? '✓' : '✓' };
}
const MarkEl = ({ m }: { m: Mark | null }) => (m ? <span className={`mk ${m.rep ? 'rep' : m.ok ? 'ok' : 'nok'}`} title={m.title}>{m.txt}</span> : null);
/** One ✓ or ✗ per box on the monthly sheet. */
function One({ marks }: { marks: (Mark | null)[] }) {
  const l = marks.filter((x): x is Mark => !!x);
  if (!l.length) return null;
  if (l.length === 1) return <MarkEl m={l[0]} />;
  const bad = l.some((x) => !x.ok);
  return <span className={`mk ${bad ? 'nok' : 'ok'}`} title={`${l.length} entries${bad ? ' — at least one ✗' : ' — all OK'}`}>{bad ? '✗' : '✓'}</span>;
}
function SymLegend({ t }: { t: PT }) {
  if (t.symbols === 'shift') return <span className="sym-legend"><span><b>SHIFT SYMBOL:</b></span><span>A- √</span><span>B- ○</span><span>C- △</span><span style={{ color: '#D0342C' }}>✗ Value out of standard / NOK</span><span style={{ color: '#E2701B' }}>⊗ Repaired</span></span>;
  if (t.symbols === 'okng') return <span className="sym-legend"><span><b>STATUS:</b></span><span style={{ color: '#17924A' }}>OK</span><span style={{ color: '#D0342C' }}>NG</span><span>Shifts: A 06:00 · B 14:00 · C 22:00</span></span>;
  return <span className="sym-legend"><span><b>SYMBOL:</b></span><span style={{ color: '#17924A' }}>OK- √</span><span style={{ color: '#D0342C' }}>NOT OK- ×</span><span style={{ color: '#E2701B' }}>REPAIR- ⊗</span></span>;
}
const weekBlocks = (dim: number) => [[1, 7], [8, 14], [15, 21], [22, 28], [29, dim]].filter(([a, b]) => a <= b);
const Photos = ({ n }: { n: number }) => (n ? <span className="nm">{n} photo{n > 1 ? 's' : ''}</span> : <span style={{ color: '#A3A9B6', fontSize: 10 }}>—</span>);
export const Apv = ({ s }: { s: string }) => <span className={`apill ${s}`}>{s === 'approved' ? 'Approved' : s === 'rejected' ? 'Sent back' : 'Pending approval'}</span>;
const Empty = ({ msg, link, c }: { msg: string; link: string; c: SheetCtx }) => (
  <div className="session-note">{msg}{c.canEntry ? <> <a href="#" onClick={(e) => { e.preventDefault(); c.onEntry(); }}>{link} →</a></> : null}</div>
);
const Notes = ({ t }: { t: PT }) => (t.notes.length ? <div className="note"><b>NOTE:</b> {t.notes.map((n, i) => `${i + 1}. ${n}`).join('   ')}</div> : null);

export function MonthSubmissions({ subs, t }: { subs: PS[]; t: PT }) {
  if (!subs.length) return null;
  const extra = uniq(subs.flatMap((s) => s.fields.map((f) => f.label)));
  return (
    <>
      <div className="panel-title" style={{ marginTop: 18, fontSize: 13 }}>Submissions this month ({subs.length}) — click a row for full details &amp; photos</div>
      <div className="scroll-x" style={{ marginTop: 8 }}><table className="report" style={{ fontSize: 11 }}><thead><tr><th>Date</th>{t.shiftBased ? <th>Shift</th> : null}{t.hideItem ? null : <><th>Item</th><th>M/C</th></>}<th>Checked By</th>{t.spec ? <th>Readings</th> : null}<th>OK</th><th>NOK</th><th>Repaired</th>{t.production ? <th>Production</th> : null}{extra.map((l) => <th key={l}>{l}</th>)}<th>Photos</th><th>Approval</th></tr></thead>
        <tbody>{subs.slice().reverse().map((s) => {
          const c = countRes(s); const bad = readingsOOS(s);
          return (
            <tr key={s.id} {...rowProps(s.id)}><td>{fmtD(s.date)}</td>{t.shiftBased ? <td>{s.shift}</td> : null}{t.hideItem ? null : <><td>{s.item || '—'}</td><td>{s.mc || '—'}{s.mcNo ? ' / ' + s.mcNo : ''}</td></>}<td>{who(s)}</td>
              {t.spec ? <td>{s.readings.map((v, i) => <Fragment key={i}>{i ? ', ' : ''}<span style={{ color: bad.includes(v) ? '#D0342C' : 'inherit', fontWeight: bad.includes(v) ? 800 : 400 }}>{v.toFixed(2)}</span></Fragment>)}</td> : null}
              <td className="tick-ok">{c.ok}</td><td className={c.nok ? 'tick-nok' : ''}>{c.nok}</td><td>{c.rep}</td>{t.production ? <td>{s.production == null ? '—' : s.production}</td> : null}{extra.map((l) => <td key={l}>{s.fields.find((f) => f.label === l)?.value ?? ''}</td>)}<td><Photos n={s.photos} /></td><td><Apv s={s.status} /></td></tr>
          );
        })}</tbody></table></div>
    </>
  );
}

function Remarks({ subs }: { subs: PS[] }) {
  const rem: ReactNode[] = [];
  subs.forEach((s) => {
    const tag = `${fmtD(s.date)}${s.shift ? ' (' + s.shift + ')' : ''}`;
    s.readingsMeta.filter((m) => m.status !== 'ok').forEach((m) => rem.push(<span style={{ color: '#D0342C' }}>{tag} — reading {m.value.toFixed(3)} out of standard{m.reason ? ` · ${m.reason}${m.remark ? ': ' + m.remark : ''}` : ''}</span>));
    s.responses.forEach((r) => {
      if (r.result === 'nok' && r.reason) rem.push(<span style={{ color: '#D0342C' }}>{tag} — {r.point}: ✗ {r.reason}</span>);
      if (r.remark) rem.push(<>{tag} — {r.point}: {r.remark}</>);
    });
    if (s.remarks) rem.push(<>{tag}: {s.remarks}</>);
  });
  return <div className="legend-strip" style={{ display: 'block' }}><b>REMARKS IF ANY:</b> {rem.length ? <ul style={{ margin: '6px 0 0 18px' }}>{rem.map((x, i) => <li key={i}>{x}</li>)}</ul> : '—'}</div>;
}

// ---------------------------------------------------------------- grid sheets
type Cell = { h: ReactNode; span?: number };
type Row = { label: ReactNode; cells: Cell[]; cls?: string; sub?: boolean; right?: ReactNode };

export function GridSheet({ t, subs: subs0, mc, c }: { t: PT; subs: PS[]; mc: string; c: SheetCtx }) {
  if (t.layout === '5s') return <FiveSSheet t={t} subs={subs0} c={c} />;
  const sym = Object.fromEntries(c.shifts.map((s) => [s.code, s.symbol]));
  const mk = c.mk, dim = dimOf(mk), days = range(1, dim);
  const subs = subs0.slice().sort((a, b) => (a.date + a.shift).localeCompare(b.date + b.shift));
  const byDay: Record<number, PS[]> = {}; days.forEach((d) => { byDay[d] = []; }); subs.forEach((s) => byDay[+s.date.slice(8, 10)].push(s));
  const tailN = t.spec ? 2 : 0;
  const dayCells = (fn: (d: number, l: PS[]) => ReactNode): Cell[] => days.map((d) => ({ h: fn(d, byDay[d]) }));
  const body: ReactNode[] = [];
  const emit = (label: ReactNode, rows: Row[]) => rows.forEach((r, i) => body.push(
    <tr key={body.length} className={r.cls || ''}>{i === 0 ? <td className="vlab" rowSpan={rows.length}>{label}</td> : null}<td className={`label ${r.sub ? 'sub' : ''}`}>{r.label}</td>
      {r.cells.map((x, j) => <td key={j} className="c" colSpan={x.span && x.span > 1 ? x.span : undefined}>{x.h}</td>)}{tailN ? (r.right !== undefined ? r.right : <td colSpan={tailN} />) : null}</tr>,
  ));
  if (t.itemRow) emit('', [{ label: 'ITEM', cells: dayCells((_d, l) => <span className="nm">{uniq(l.map((s) => s.item)).join('/')}</span>) }]);

  if (t.spec) {
    const sp = t.spec, n = Math.round((sp.scaleMax - sp.scaleMin) / sp.step);
    const vals = range(0, n).map((i) => +(sp.scaleMin + i * sp.step).toFixed(3));
    const cnt: number[] = new Array(n + 3).fill(0), grid: Record<number, Record<number, Mark[]>> = {};
    const binOf = (v: number) => { const i = Math.round((v - sp.scaleMin) / sp.step); return i < 0 ? 0 : i > n ? n + 2 : i + 1; };
    subs.forEach((s) => {
      const d = +s.date.slice(8, 10);
      s.readings.forEach((v) => {
        const b = binOf(v); cnt[b]++; const bad = v < sp.min - 1e-9 || v > sp.max + 1e-9;
        grid[d] = grid[d] || {}; (grid[d][b] = grid[d][b] || []).push({ ok: !bad, txt: bad ? '✗' : '✓', title: `${v.toFixed(3)} mm · ${s.shift} shift` });
      });
    });
    const maxC = Math.max(1, ...cnt);
    const hist = (b: number, bad: boolean) => <><td className="cnt">{cnt[b] || ''}</td><td className="hist">{cnt[b] ? <div className={`hbar ${bad ? 'bad' : ''}`} style={{ width: `${Math.max(6, Math.round(cnt[b] / maxC * 100))}%` }} /> : null}</td></>;
    const at = (d: number, b: number) => <One marks={(grid[d] || {})[b] ?? []} />;
    const rows: Row[] = [{ label: `OUT VALUE (< ${sp.scaleMin.toFixed(2)})`, cls: 'oos', cells: dayCells((d) => at(d, 0)), right: hist(0, true) }];
    vals.forEach((v, i) => {
      const bad = v < sp.min - 1e-9 || v > sp.max + 1e-9;
      rows.push({ label: <>{v.toFixed(2)}{Math.abs(v - sp.nominal) < 1e-9 ? '  ◄ STD' : ''}</>, cls: bad ? 'oos' : 'ins', cells: dayCells((d) => at(d, i + 1)), right: hist(i + 1, bad) });
    });
    rows.push({ label: `OUT VALUE (> ${sp.scaleMax.toFixed(2)})`, cls: 'oos', cells: dayCells((d) => at(d, n + 2)), right: hist(n + 2, true) });
    rows.push({ label: 'N (samples)', cells: dayCells((_d, l) => { const k = sum(l.map((s) => s.readings.length)); return k ? <b>{k}</b> : null; }), right: <><td className="cnt">{sum(cnt)}</td><td className="hist" style={{ fontSize: 9.5, color: '#6B7385' }}>total readings</td></> });
    emit(sp.label, rows);
  }

  t.sections.forEach((sec) => {
    const rows: Row[] = [];
    sec.points.forEach((p) => {
      const freq = p.freq || 'daily';
      const resp = (s: PS) => s.responses.find((x) => x.sec === sec.key && x.point === p.name);
      const markS = (s: PS): Mark | null => {
        const r = resp(s); if (!r) return null;
        if (p.type === 'number') return r.value === '' || r.value == null ? null : { ok: r.result !== 'nok', txt: r.result === 'nok' ? '✗' : '✓', title: `${r.value} ${p.unit || ''} (${s.shift})` };
        return markOf(t, r, s.shift, sym);
      };
      const label = <>{p.name}{freq !== 'daily' ? <span className="freq">{freq}</span> : null}</>;
      if (freq === 'daily') rows.push({ label, cells: dayCells((_d, l) => <One marks={l.map(markS)} />) });
      else {
        const blocks = freq === 'weekly' ? weekBlocks(dim) : [[1, dim]];
        rows.push({
          label, cells: blocks.map(([a, b]) => {
            const list = subs.filter((s) => { const d = +s.date.slice(8, 10); const r = resp(s); return d >= a && d <= b && r && r.result !== 'na'; });
            return { span: b - a + 1, h: <One marks={list.map(markS)} /> };
          }),
        });
      }
    });
    if (sec.key === 'op' && t.checkedBy && t.shiftBased)
      c.shifts.forEach((sh) => rows.push({ label: `CHECKED BY — ${sh.code}-SHIFT`, sub: true, cells: dayCells((_d, l) => l.filter((x) => x.shift === sh.code).map((s, i) => <span key={i} className="nm" title={s.checkedBy}>{i ? ' ' : ''}{ini(s.checkedBy)}</span>)) }));
    emit(sec.title, rows);
  });

  if (t.production) {
    const prod = (l: PS[], sh?: string) => sum(l.filter((s) => !sh || s.shift === sh).map((s) => s.production));
    const lastDay = Math.max(0, ...subs.map((s) => +s.date.slice(8, 10)));
    let cum = 0; const cumArr = days.map((d) => (cum += prod(byDay[d])));
    const rows: Row[] = c.shifts.map((sh) => ({ label: sh.code + '-SHIFT', sub: true, cells: dayCells((_d, l) => (l.some((s) => s.shift === sh.code && s.production != null) ? <span className="nm">{+prod(l, sh.code).toFixed(2)}</span> : null)) }));
    rows.push({ label: 'TOTAL/DAY', cells: dayCells((_d, l) => { const v = prod(l); return v ? <span className="nm"><b>{+v.toFixed(2)}</b></span> : null; }) });
    rows.push({ label: 'CUMULATIVE', cells: days.map((d, i) => ({ h: d <= lastDay && cumArr[i] ? <span className="nm">{+cumArr[i].toFixed(2)}</span> : null })) });
    emit('PRODUCTION (1000 PCS.)', rows);
  }
  if (t.signE1) emit('', [{ label: 'SIGN (E1 & ABOVE)', cells: dayCells((_d, l) => uniq(l.map((s) => s.e1Sign)).map((nm, i) => <span key={i} className="nm" title={nm}>{i ? ' ' : ''}{ini(nm)}</span>)) }]);

  const sp = t.spec;
  const specText = sp ? (sp.plus === sp.minus
    ? `${sp.nominal.toFixed(2)} ± ${sp.plus.toFixed(2)} MM (${sp.min.toFixed(2)} – ${sp.max.toFixed(2)})`
    : `${sp.nominal.toFixed(2)} +${sp.plus.toFixed(2)} / -${sp.minus.toFixed(2)} MM (${sp.min.toFixed(2)} – ${sp.max.toFixed(2)})`) : '';
  return (
    <div className="panel">
      <div className="sheet-head">
        <div><div className="t">{t.title}</div><div className="panel-meta">{t.group} · {subs.length} submission(s) in {monthLabel(mk)}</div></div>
        <div style={{ display: 'flex', gap: 14, alignItems: 'flex-start', flexWrap: 'wrap' }}><Stamp /><span className="doc-code">{t.code}   w.e.f {t.wef}</span><Signoff c={c} roles={t.signoff} subject={mc} /></div>
      </div>
      <div className="sheet-meta">
        <div className="mi"><b>Department</b><span>{t.dept}</span></div>
        <div className="mi"><b>Item</b><span>{t.item || uniq(subs.map((s) => s.item)).join(', ') || '—'}</span></div>
        <div className="mi"><b>M/C Name / No.</b><span>{mc || t.mc || '—'}{t.mcNoSeparate ? ' · M/C No.: ' + (uniq(subs.map((s) => s.mcNo)).join(', ') || '—') : ''}</span></div>
        <div className="mi"><b>Month</b><span>{monthLabel(mk)}</span></div>
        {sp ? <div className="mi" style={{ gridColumn: 'span 2' }}><b>{sp.label}</b><span>{specText}</span></div> : null}
        <div className="mi" style={{ gridColumn: `span ${sp ? 2 : 4}` }}><b>Symbols</b><span><SymLegend t={t} /></span></div>
      </div>
      {subs.length ? null : <Empty msg={`No entries for this sheet in ${monthLabel(mk)} yet.`} link="Log a check" c={c} />}
      <div className="scroll-x">
        <table className="sheet x fixed" data-name={t.code} style={{ width: 24 + 230 + dim * 34 + (sp ? 154 : 0) }}>
          <colgroup><col style={{ width: 24 }} /><col style={{ width: 230 }} />{days.map((d) => <col key={d} style={{ width: 34 }} />)}{sp ? <><col style={{ width: 34 }} /><col style={{ width: 120 }} /></> : null}</colgroup>
          <thead><tr><th colSpan={2} style={{ textAlign: 'left' }}>DATE</th>{days.map((d) => <th key={d}>{d}</th>)}{sp ? <><th>N</th><th style={{ textAlign: 'left' }}>HISTOGRAM →</th></> : null}</tr></thead>
          <tbody>{body}</tbody>
        </table>
      </div>
      <Remarks subs={subs} />
      <div className="note">{sp ? 'N = No. of samples taken in each checking. Shaded green rows are within standard; red rows are outside standard. ' : ''}{t.sections.some((s) => s.points.some((p) => p.freq === 'weekly')) ? 'Weekly engineering points are grouped by week (1–7, 8–14, 15–21, 22–28, 29–end) and show date/initials of the person who checked. ' : ''}</div>
      <Notes t={t} />
      <MonthSubmissions subs={subs} t={t} />
    </div>
  );
}

function FiveSSheet({ t, subs: subs0, c }: { t: PT; subs: PS[]; c: SheetCtx }) {
  const sym = Object.fromEntries(c.shifts.map((s) => [s.code, s.symbol]));
  const mk = c.mk, dim = dimOf(mk);
  const subs = subs0.slice().sort((a, b) => (a.date + a.shift).localeCompare(b.date + b.shift));
  const get = (d: number, sh: string) => { const l = subs.filter((s) => +s.date.slice(8, 10) === d && s.shift === sh); return l[l.length - 1]; };
  const blocks = [[1, 15], [16, 30], [31, 31]].map(([a, b]) => [a, Math.min(b, dim)]).filter(([a, b]) => a <= b);
  const pts = t.sections[0]?.points ?? [];
  const SH = c.shifts.map((s) => s.code);
  return (
    <div className="panel">
      <div className="sheet-head"><div><div className="t">{t.title}</div><div className="panel-meta">{subs.length} shift inspection(s) in {monthLabel(mk)}</div></div>
        <div style={{ display: 'flex', gap: 14, alignItems: 'flex-start', flexWrap: 'wrap' }}><Stamp /><span className="doc-code">{t.code}   w.e.f {t.wef}</span><Signoff c={c} roles={t.signoff} subject="" /></div></div>
      <div className="legend-strip" style={{ margin: '0 0 12px' }}><SymLegend t={t} /></div>
      {subs.length ? null : <Empty msg={`No inspections logged for ${monthLabel(mk)} yet.`} link="Log 5S inspection" c={c} />}
      {blocks.map(([a, b]) => {
        const ds = range(a, b);
        const cells = (fn: (s: PS | undefined) => ReactNode) => ds.flatMap((d) => SH.map((sh) => <td key={d + sh} className="c">{fn(get(d, sh))}</td>));
        return (
          <div key={a} className="scroll-x" style={{ marginBottom: 12 }}><table className="sheet x fixed" data-name={`5S ${a}-${b}`} style={{ width: 24 + 180 + ds.length * 3 * 28 }}>
            <colgroup><col style={{ width: 24 }} /><col style={{ width: 180 }} />{ds.flatMap((d) => [0, 1, 2].map((k) => <col key={d * 3 + k} style={{ width: 28 }} />))}</colgroup>
            <thead><tr><th colSpan={2} rowSpan={3} style={{ textAlign: 'left' }}>MAIN AREAS</th>{ds.map((d) => <th key={d} colSpan={3}>{d}</th>)}</tr>
              <tr>{ds.flatMap((d) => SH.map((s) => <th key={d + s}>{s}</th>))}</tr>
              <tr>{ds.flatMap((d) => c.shifts.map((s) => <th key={d + s.code} style={{ fontSize: 8 }}>{s.start}</th>))}</tr></thead>
            <tbody>
              {pts.map((p, i) => <tr key={p.name}><td className="label">{i + 1}</td><td className="label">{p.name}</td>{cells((s) => (s ? <MarkEl m={markOf(t, s.responses.find((x) => x.point === p.name), '', sym)} /> : null))}</tr>)}
              <tr><td className="label" /><td className="label">EVALUATION</td>{cells((s) => (s ? (countRes(s).nok ? <span className="mk nok">✗</span> : <span className="mk ok">✓</span>) : null))}</tr>
              <tr><td className="label" /><td className="label">OPERATOR</td>{cells((s) => (s ? <span className="nm" title={s.checkedBy}>{ini(s.checkedBy)}</span> : null))}</tr>
              <tr><td className="label" /><td className="label">LINE INCHARGE</td>{ds.map((d) => <td key={d} className="c" colSpan={3}>{uniq(subs.filter((s) => +s.date.slice(8, 10) === d).map((s) => s.lineIncharge)).map((n) => ini(n)).join(' ')}</td>)}</tr>
            </tbody></table></div>
        );
      })}
      <Remarks subs={subs} />
      <Notes t={t} />
      <MonthSubmissions subs={subs} t={t} />
    </div>
  );
}

// ---------------------------------------------------------------- slider changing record
export function SliderSheet({ t, list, mcFilter, c }: { t: PT; list: PS[]; mcFilter: string; c: SheetCtx }) {
  const pts = t.sections.flatMap((s) => s.points);
  const mk = (v?: string) => (v === 'ok' ? <span className="mk ok">✓</span> : v === 'nok' ? <span className="mk nok">✗</span> : null);
  return (
    <div className="panel">
      <div className="sheet-head"><div><div className="t">{t.title}</div><div className="panel-meta">M/c No.: <b>{mcFilter || 'All'}</b> · {list.length} slider change(s) in {monthLabel(c.mk)}</div></div>
        <span className="doc-code">{t.code}   w.e.f {t.wef}</span></div>
      {list.length ? null : <Empty msg="No slider changes logged for this month." link="Log a slider change" c={c} />}
      <div className="scroll-x"><table className="sheet slider-tbl x" data-name="Slider Change">
        <thead>
          <tr><th rowSpan={2}>Sr.<span className="hi">क्रम</span></th><th rowSpan={2}>Date<span className="hi">तारीख</span></th><th rowSpan={2}>Time<span className="hi">समय</span></th><th rowSpan={2}>M/c No.</th><th rowSpan={2}>Checked By<span className="hi">चेक करने वाला</span></th><th colSpan={2}>Slider Change<span className="hi">स्लाइडर बदलाव</span></th><th colSpan={pts.length}>Check Points</th><th rowSpan={2}>Sign<span className="hi">साइन</span></th><th rowSpan={2} className="no-print">Photos</th></tr>
          <tr><th>From</th><th>To</th>{pts.map((p, i) => <th key={p.name} title={p.name}>{i + 1}<span className="hi">{p.hi}</span><span className="hi">{p.name}</span></th>)}</tr>
        </thead>
        <tbody>{list.map((s, i) => (
          <Fragment key={s.id}>
            <tr {...rowProps(s.id)}><td rowSpan={2}>{i + 1}</td><td rowSpan={2}>{fmtD(s.date)}</td><td rowSpan={2}>{s.time}</td><td rowSpan={2}>{s.mc}</td><td className="label">Operator / ऑपरेटर<br /><span className="nm">{s.operator}</span></td><td rowSpan={2}>{s.from}</td><td rowSpan={2}>{s.to}</td>
              {pts.map((p) => <td key={p.name} className="c">{mk(s.checks.find((x) => x.point === p.name)?.op)}</td>)}<td rowSpan={2}>{s.sign}</td><td rowSpan={2} className="no-print"><Photos n={s.photos} /></td></tr>
            <tr {...rowProps(s.id)}><td className="label">Line Incharge / लाइन इनचार्ज<br /><span className="nm">{s.lineIncharge}</span></td>{pts.map((p) => <td key={p.name} className="c">{mk(s.checks.find((x) => x.point === p.name)?.li)}</td>)}</tr>
          </Fragment>
        ))}</tbody></table></div>
      <div className="backside">Back Side <Stamp sm /></div>
      <div className="note">Check points: {pts.map((p, i) => `${i + 1}. ${p.name}${p.hi ? ` (${p.hi})` : ''}`).join(' · ')}</div>
    </div>
  );
}

// ---------------------------------------------------------------- machine breakdown
export function BreakdownSheet({ t, rows, mcFilter, period, c }: { t: PT; rows: PS[]; mcFilter: string; period: string; c: SheetCtx }) {
  const tot = sum(rows.map((r) => r.min)); const major = rows.filter((r) => r.type === 'Major').length;
  const legend = c.bdCats.map((x) => `${x.code} - ${x.label}`).join(', ');
  return (
    <>
      <div className="kpi-row">
        <div className="kpi"><div className="v">{rows.length}</div><div className="l">Breakdown entries</div></div>
        <div className="kpi"><div className="v" style={{ color: major ? '#B3261E' : '#121A26' }}>{major}</div><div className="l">Major breakdowns (&gt; 45 min)</div></div>
        <div className="kpi"><div className="v">{tot}</div><div className="l">Total minutes lost</div></div>
        <div className="kpi"><div className="v">{rows.length ? Math.round(tot / rows.length) : 0}</div><div className="l">Avg. minutes / entry</div></div>
      </div>
      <div className="panel">
        <div className="sheet-head"><div><div className="t">MACHINE BREAKDOWN SHEET</div><div className="panel-meta">Legend: {legend}</div></div>
          <div style={{ display: 'flex', gap: 14, alignItems: 'flex-start', flexWrap: 'wrap' }}><Stamp /><span className="doc-code">{t.code}   w.e.f {t.wef}</span>
            <div className="legend-box"><table><tbody><tr><td><b>Minor</b></td><td>Below 15</td><td>Min</td></tr><tr><td><b>Medium</b></td><td>15 to 45</td><td>Min</td></tr><tr><td><b>Major</b></td><td>Above 45</td><td>Min</td></tr></tbody></table></div></div></div>
        <div className="sheet-meta">
          <div className="mi"><b>ITEM:-</b><span>{uniq(rows.map((r) => r.item)).join(', ') || '—'}</span></div>
          <div className="mi"><b>M/C NAME &amp; NO:-</b><span>{mcFilter || 'All Machines'}</span></div>
          <div className="mi"><b>Period</b><span>{period}</span></div>
          <div className="mi"><b>Entries</b><span>{rows.length}</span></div>
        </div>
        {rows.length ? null : <Empty msg="No breakdowns logged." link="Log a breakdown" c={c} />}
        <div className="scroll-x"><table className="report x" data-name="Breakdown Sheet">
          <thead><tr><th>S. No.</th><th>Date</th><th>Item</th><th>M/C Name &amp; No</th><th>M/C Stop Time</th><th>Description of Breakdown</th><th>Category of Problem</th><th>Hours Lost</th><th>Type of Breakdown</th><th>Spare Parts Used</th><th>Corrective Action</th><th>Log Remarks</th><th>Done By</th><th>Verified By</th><th className="no-print">Photos</th><th className="no-print">Approval</th></tr></thead>
          <tbody>{rows.map((r, i) => (
            <tr key={r.id} {...rowProps(r.id)}><td>{i + 1}</td><td>{fmtD(r.date)}</td><td>{r.item || '—'}</td><td>{r.mc || '—'}</td><td>{r.stopTime || '—'}</td><td>{r.desc}</td>
              <td data-x={r.cats.join('/')}><div className="cat-badges">{c.bdCats.map((x) => <span key={x.code} className={`cat-badge ${r.cats.includes(x.code) ? 'on' : ''}`}>{x.code}</span>)}</div></td>
              <td>{r.min} min</td><td><span className={`pill ${r.type.toLowerCase()}`}>{r.type}</span></td><td>{r.spare || '—'}</td><td>{r.corrective || '—'}</td><td>{r.logRemarks || '—'}</td><td>{r.doneBy || '—'}</td><td>{r.verifiedBy || '—'}</td><td className="no-print"><Photos n={r.photos} /></td><td className="no-print"><Apv s={r.status} /></td></tr>
          ))}</tbody>
        </table></div>
        <div className="sign-row">
          <div className="sign-box"><b>Maintained by</b>Shift Engineer</div>
          <div className="sign-box"><b>Verified by</b>Sr. Engineer / Advance Technician</div>
          <div className="sign-box"><b>Category Legend</b>{legend}</div>
          <div className="sign-box"><b>Note</b>Each entry rolls up into the Breakdown / PM Record (master log)</div>
        </div>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- daily waste record
export function WasteSheet({ t, list, itemFilter, shiftFilter, c }: { t: PT; list: PS[]; itemFilter: string; shiftFilter: string; c: SheetCtx }) {
  const mk = c.mk, dim = dimOf(mk), cats = c.wasteCats;
  const per: Record<number, { q: number[]; has: boolean; sign: string[] }> = {};
  range(1, dim).forEach((d) => { per[d] = { q: new Array(cats.length).fill(0), has: false, sign: [] }; });
  list.forEach((w) => { const d = +w.date.slice(8, 10); w.qty.forEach((v, i) => { per[d].q[i] += +v || 0; }); per[d].has = true; per[d].sign.push(w.sign); });
  const colTot = cats.map((_x, i) => sum(range(1, dim).map((d) => per[d].q[i])));
  const grand = sum(colTot);
  const mon = new Date(mk + '-01T00:00:00').toLocaleDateString('en-IN', { month: 'short' });
  const maxC = Math.max(1, ...colTot);
  const top = colTot.indexOf(Math.max(...colTot));
  return (
    <>
      <div className="kpi-row">
        <div className="kpi"><div className="v">{+grand.toFixed(2)}</div><div className="l">Total waste — {monthLabel(mk)}</div></div>
        <div className="kpi"><div className="v">{list.length}</div><div className="l">Shift entries logged</div></div>
        <div className="kpi"><div className="v">{Object.values(per).filter((p) => p.has).length}</div><div className="l">Days recorded</div></div>
        <div className="kpi"><div className="v" style={{ fontSize: 16, letterSpacing: 0 }}>{grand ? cats[top].name : '—'}</div><div className="l">Highest waste category</div></div>
      </div>
      <div className="panel">
        <div className="sheet-head"><div><div className="t">DAILY WASTE RECORD</div><div className="panel-meta">Section - {t.dept} · Item: <b>{itemFilter || 'All'}</b> · Shift: <b>{shiftFilter || 'All'}</b></div></div>
          <span className="doc-code">Ref. {t.code}   wef: {t.wef}</span></div>
        {list.length ? null : <Empty msg={`No waste logged for ${monthLabel(mk)}.`} link="Log daily waste" c={c} />}
        <div className="scroll-x"><table className="sheet x" data-name="Daily Waste">
          <thead>
            <tr><th colSpan={2}>Category</th>{cats.map((x) => <th key={x.number}>{x.number}</th>)}<th rowSpan={2}>TOTAL</th><th rowSpan={2}>SIGN.</th></tr>
            <tr><th>Date</th><th>Month</th>{cats.map((x) => <th key={x.number} className="cat-hd">{x.name}{x.subLabel ? <><br />({x.subLabel})</> : null}</th>)}</tr>
          </thead>
          <tbody>
            {range(1, dim).map((d) => { const p = per[d]; return <tr key={d}><td className="label">{d}</td><td className="label">{mon}</td>{p.q.map((v, i) => <td key={i}>{p.has && v ? +v.toFixed(2) : ''}</td>)}<td><b>{p.has ? +sum(p.q).toFixed(2) : ''}</b></td><td><span className="nm">{uniq(p.sign).join(', ')}</span></td></tr>; })}
            <tr><td className="label" colSpan={2}>Total</td>{colTot.map((v, i) => <td key={i}><b>{v ? +v.toFixed(2) : ''}</b></td>)}<td><b>{grand ? +grand.toFixed(2) : ''}</b></td><td /></tr>
          </tbody></table></div>
        <div style={{ marginTop: 12 }}><Signoff c={c} roles={t.signoff} subject={itemFilter} /></div>
        {t.notes.length ? <div className="note">{t.notes.join(' ')}</div> : null}
      </div>
      <div className="chart-card"><div className="chart-card-title">Waste by category — {monthLabel(mk)}</div>
        <div className="bar-chart">{cats.map((x, i) => <div key={x.number} className="bar-row"><div className="bar-label" title={x.name}>{x.number}. {x.name}</div><div className="bar-track"><div className={`bar-fill ${i === top && grand ? 'warn' : ''}`} style={{ width: `${Math.round(colTot[i] / maxC * 100)}%` }} /></div><div className="bar-pct">{+colTot[i].toFixed(2)}</div></div>)}</div>
      </div>
      {list.length ? (
        <div className="panel no-print"><div className="panel-title" style={{ fontSize: 13 }}>Entries this month ({list.length}) — click for details &amp; photos</div>
          <div className="scroll-x" style={{ marginTop: 8 }}><table className="report" style={{ fontSize: 11 }}><thead><tr><th>Date</th><th>Shift</th><th>Item</th>{cats.map((x) => <th key={x.number}>{x.number}</th>)}<th>Total</th><th>Sign</th><th>Photos</th><th>Approval</th></tr></thead>
            <tbody>{list.slice().sort((a, b) => b.date.localeCompare(a.date)).map((w) => <tr key={w.id} {...rowProps(w.id)}><td>{fmtD(w.date)}</td><td>{w.shift}</td><td>{w.item || '—'}</td>{w.qty.map((v, i) => <td key={i}>{v || ''}</td>)}<td><b>{+sum(w.qty).toFixed(2)}</b></td><td>{w.sign}</td><td><Photos n={w.photos} /></td><td><Apv s={w.status} /></td></tr>)}</tbody></table></div></div>
      ) : null}
    </>
  );
}
