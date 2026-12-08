import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Navigate, useNavigate, useParams } from 'react-router';
import { api, ApiError, qs } from '../../../api/client';
import { useCs } from '../context';
import { P, todayISO, type Rec } from '../model';
import { I } from '../icons';
import { usePage } from '../page';
import { Picker } from '../entry/parts';
import { DateBar, dfLabel, dfRange, monthEnd, monthOptions, useDf, useMonth } from '../filters';
import { ExportMenu } from '../reports/exporter';
import { hasPaper, loadPaper, makePaper, type PaperData } from './paper';
import { BreakdownSheet, GridSheet, SliderSheet, WasteSheet, type SheetCtx } from './digital';
import { monthLabel, toPS, toPT, uniq, type PS, type Signs } from './proto';

interface SignRow { subject: string; role: string; name: string; date: string }

/**
 * Prints its children alone (no portal header, menu or footer): they are rendered into a print-only container,
 * the browser's print window opens, and the container is removed afterwards. paper = A4 landscape pages.
 */
export function PrintHost({ paper, children, onDone }: { paper: boolean; children: ReactNode; onDone: () => void }) {
  useEffect(() => {
    document.body.classList.add('cs-printing');
    const done = () => onDone();
    window.addEventListener('afterprint', done);
    const t = window.setTimeout(() => window.print(), 50);
    return () => { window.clearTimeout(t); window.removeEventListener('afterprint', done); document.body.classList.remove('cs-printing'); };
  }, [onDone]);
  return createPortal(
    <div id="csPrint"><div className={paper ? 'ykk-cs pp' : 'ykk-cs cs-print-digital'}>{paper ? <div id="paperPrint">{children}</div> : <div className="content">{children}</div>}</div></div>,
    document.body,
  );
}

export function SheetPage() {
  const { key } = useParams();
  const cs = useCs();
  const { sheets, boot, can, toast } = cs;
  const navigate = useNavigate();
  const t = sheets.find((x) => x.key === key);
  const [mk, setMk] = useMonth();
  const [df] = useDf();
  const [mc, setMc] = useState('');
  const [item, setItem] = useState('');
  const [shift, setShift] = useState('');
  const [recs, setRecs] = useState<Rec[] | null>(null);
  const [signRows, setSignRows] = useState<SignRow[]>([]);
  const [paperData, setPaperData] = useState<PaperData | null>(null);
  const [signing, setSigning] = useState<string | null>(null);
  const [printing, setPrinting] = useState(false);
  const kind = t?.formKind;
  const isBd = kind === 'breakdown';

  useEffect(() => { setMc(''); setItem(''); setShift(''); }, [key]);
  useEffect(() => { void loadPaper().then(setPaperData).catch(() => setPaperData(null)); }, []);
  const paper = useMemo(() => (paperData ? makePaper(paperData) : null), [paperData]);

  const range = isBd ? dfRange(df) : { from: `${mk}-01`, to: monthEnd(mk) };
  const load = useCallback(async () => {
    if (!t) return;
    setRecs(null);
    try {
      const [r, s] = await Promise.all([
        api.get<Rec[]>(`${cs.base}/submissions${qs({ from: range.from, to: range.to, templateId: t.id })}`),
        isBd ? Promise.resolve([] as SignRow[]) : api.get<SignRow[]>(`${cs.base}/signoffs${qs({ templateId: t.id, month: mk })}`),
      ]);
      setRecs(r); setSignRows(s);
    } catch (e) { setRecs([]); toast(e instanceof ApiError ? e.text : 'Could not load the sheet.'); }
  }, [cs.base, t?.id, range.from, range.to, mk, isBd, toast]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { const h = () => void load(); window.addEventListener('cs-changed', h); return () => window.removeEventListener('cs-changed', h); }, [load]);

  const pt = useMemo(() => (t ? toPT(t) : null), [t]);
  const all: PS[] = useMemo(() => (recs ?? []).map((r) => toPS(r, boot)), [recs, boot]);
  const mcs = uniq(all.map((s) => s.mc)).sort();
  const items = uniq(all.map((s) => s.item)).sort();
  const subs = useMemo(() => all.filter((s) => (!mc || s.mc === mc) && (!item || s.item === item) && (!shift || s.shift === shift)), [all, mc, item, shift]);

  const signsFor = useCallback((subject: string): Signs => {
    const o: Signs = {};
    signRows.filter((r) => r.subject === subject).forEach((r) => { o[r.role] = { name: r.name, date: r.date }; });
    return o;
  }, [signRows]);
  const ctx: SheetCtx = {
    mk, shifts: boot.shifts, canSign: can(P.Approve) || can(P.Settings), canEntry: can(P.Fill), signsFor,
    onSign: setSigning, onEntry: () => navigate(`/checksheets/entry/${key}`),
    wasteCats: [...boot.wasteCategories].sort((a, b) => a.number - b.number), bdCats: boot.breakdownCategories,
  };

  const usePaper = !!(paperData && pt && hasPaper(paperData, pt));
  const pages = useMemo<ReactNode[]>(() => {
    if (!usePaper || !paper || !pt || !recs) return [];
    if (kind === 'five_s') return paper.fiveSPage(pt, subs, mk, signsFor(''));
    if (kind === 'slider') return paper.sliderPages(pt, subs, mc);
    if (kind === 'breakdown') return paper.bdPages(pt, subs, mc, boot.breakdownCategories.map((c) => c.code));
    if (kind === 'waste') return paper.wastePages(pt, subs, item, shift);
    return paper.gridPages(pt, subs, mk, mc, signsFor);
  }, [usePaper, paper, pt, recs, kind, subs, mk, mc, item, shift, signsFor, boot.breakdownCategories]);

  const digital = !pt ? null : kind === 'slider' ? <SliderSheet t={pt} list={subs} mcFilter={mc} c={ctx} />
    : kind === 'breakdown' ? <BreakdownSheet t={pt} rows={subs} mcFilter={mc} period={dfLabel(df)} c={ctx} />
      : kind === 'waste' ? <WasteSheet t={pt} list={subs} itemFilter={item} shiftFilter={shift} c={ctx} /> : <GridSheet t={pt} subs={subs} mc={mc} c={ctx} />;

  const print = () => setPrinting(true);
  const pdf = () => { toast('In the print window choose “Save as PDF” — A4, landscape, scale 100 %.'); window.setTimeout(print, 700); };
  const endPrint = useCallback(() => setPrinting(false), []);

  const sel = (label: string, value: string, set: (v: string) => void, opts: string[], allLabel = 'All') => (
    <><label>{label}</label><select value={value} onChange={(e) => set(e.target.value)}><option value="">{allLabel}</option>{opts.map((o) => <option key={o} value={o}>{o}</option>)}</select></>
  );

  usePage({
    title: t ? `${t.docCode} — ${t.name}` : 'Check Sheet',
    sub: <>Department: {boot.me.departmentName ?? '—'} · {isBd ? dfLabel(df) : monthLabel(mk)}</>,
    controls: t ? (
      <>
        <Picker cur={t} mode="sheet" />
        {kind === 'grid' ? sel('M/C', mc, setMc, mcs) : null}
        {kind === 'slider' ? sel('M/C No.', mc, setMc, mcs) : null}
        {kind === 'breakdown' ? sel('Machine', mc, setMc, mcs, 'All Machines') : null}
        {kind === 'waste' ? <>{sel('Item', item, setItem, items)}{sel('Shift', shift, setShift, boot.shifts.map((s) => s.code))}</> : null}
        {isBd ? null : <><label>Month</label><select value={mk} onChange={(e) => setMk(e.target.value)}>{monthOptions().map((k) => <option key={k} value={k}>{monthLabel(k)}</option>)}</select></>}
      </>
    ) : undefined,
    actions: t ? (
      <>
        <button type="button" className="btn ghost" onClick={print}>{I.print} Print</button>
        <button type="button" className="btn ghost" onClick={pdf}>{I.dl} Download PDF</button>
        {can(P.Export) ? <ExportMenu base={cs.base} name={`${t.docCode}_${isBd ? range.from + '_' + range.to : mk}`} toast={toast} /> : null}
      </>
    ) : undefined,
    dfbar: isBd ? <DateBar /> : undefined,
  }, [t?.id, mk, mc, item, shift, mcs.join('|'), items.join('|'), df]);

  if (!t || !pt) return sheets[0] ? <Navigate to={`/checksheets/sheet/${sheets[0].key}`} replace /> : null;
  if (!recs) return <div className="panel"><div className="empty">Loading the sheet…</div></div>;

  return (
    <>
      {usePaper && pages.length ? (
        <div className="paper-view">
          <div className="pv-bar no-print"><b>Check sheet</b> <span>{pages.length} page{pages.length > 1 ? 's' : ''} · A4 landscape · same layout as the paper form</span>
            <button type="button" className="btn sm" onClick={print}>{I.print} Print</button>
            <button type="button" className="btn ghost sm" onClick={pdf}>{I.dl} Download PDF</button></div>
          {pages.map((p, i) => <Fit key={i}>{p}</Fit>)}
          <details className="digital no-print"><summary>Digital view &amp; submission details</summary>{digital}</details>
        </div>
      ) : digital}
      {printing ? <PrintHost paper={usePaper && pages.length > 0} onDone={endPrint}>{usePaper && pages.length ? pages : digital}</PrintHost> : null}
      {signing !== null ? <SignoffDialog subject={signing} roles={t.signoff} month={mk} templateId={t.id} current={signsFor(signing)}
        onClose={() => setSigning(null)} onSaved={() => { setSigning(null); void load(); }} /> : null}
    </>
  );
}

/** One A4 page, scaled to the available width (at most 1.6×), as the approved portal's fitPaper did. */
function Fit({ children }: { children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const host = ref.current; if (!host) return;
    const run = () => {
      const pg = host.firstElementChild as HTMLElement | null; if (!pg) return;
      const k = Math.min(1.6, host.clientWidth / pg.offsetWidth);
      pg.style.transform = `scale(${k})`; host.style.height = pg.offsetHeight * k + 'px';
    };
    run();
    const ro = new ResizeObserver(run); ro.observe(host);
    return () => ro.disconnect();
  }, []);
  return <div ref={ref} className="pscale">{children}</div>;
}

function SignoffDialog({ subject, roles, month, templateId, current, onClose, onSaved }: {
  subject: string; roles: string[]; month: string; templateId: string; current: Signs; onClose: () => void; onSaved: () => void;
}) {
  const cs = useCs();
  const [rows, setRows] = useState(roles.map((r) => ({ role: r, name: current[r]?.name ?? '', date: current[r]?.date?.slice(0, 10) ?? todayISO() })));
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true);
    try {
      await api.put(`${cs.base}/signoffs`, { templateId, month, subject, entries: rows.map((r) => ({ role: r.role, name: r.name.trim() || null, date: r.date || null })) });
      cs.toast('Sign-off saved'); onSaved();
    } catch (e) { cs.toast(e instanceof ApiError ? e.text : 'Could not save the sign-off.'); } finally { setBusy(false); }
  };
  return (
    <div className="modal-bg" role="dialog" aria-modal="true" onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal"><button type="button" className="close" aria-label="Close" onClick={onClose}>✕</button>
        <h3>Monthly sign-off — {monthLabel(month)}</h3><div className="panel-meta">Captured against this sheet{subject ? ' · ' + subject : ''}</div>
        <div className="entry-grid c2" style={{ marginTop: 14 }}>
          {rows.map((r, i) => (
            <div key={r.role} style={{ display: 'contents' }}>
              <div className="f-field"><label htmlFor={`so_n${i}`}>{r.role} — Name</label><input id={`so_n${i}`} list="csPeople" maxLength={100} value={r.name} onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)))} /></div>
              <div className="f-field"><label htmlFor={`so_d${i}`}>Date</label><input type="date" id={`so_d${i}`} value={r.date} onChange={(e) => setRows(rows.map((x, j) => (j === i ? { ...x, date: e.target.value } : x)))} /></div>
            </div>
          ))}
        </div>
        <div className="form-actions"><button type="button" className="btn" disabled={busy} onClick={() => void save()}>Save Sign-off</button></div>
      </div>
    </div>
  );
}
