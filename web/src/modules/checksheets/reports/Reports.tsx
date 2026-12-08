import { useCallback, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router';
import { useCs } from '../context';
import { P, fmtD, openRecord } from '../model';

const recNo = (r: { recNo: number }) => 'CS-' + String(r.recNo).padStart(6, '0');
import { I } from '../icons';
import { usePage } from '../page';
import { DateBar, dfLabel, dfRange, useDf } from '../filters';
import { PrintHost } from '../sheet/SheetPage';
import { ExportMenu } from './exporter';
import { allChecks, allRecords, machineAgg, oosRows, pct, useRecords, type RS, type Tick } from './data';

export type ReportKey = 'records' | 'ticks' | 'machinewise' | 'datewise' | 'operatorwise' | 'nok' | 'photos' | 'master';
const TITLES: Record<ReportKey, string> = {
  records: 'All Records', ticks: 'All Ticks Log', machinewise: 'Machine Wise', datewise: 'Date Wise', operatorwise: 'Operator Wise',
  nok: 'NOK / Defects', photos: 'Photo Evidence', master: 'Breakdown / PM Record',
};
const PRINTABLE: ReportKey[] = ['records', 'nok', 'master'];

const row = (id: string) => ({ className: 'clickable', role: 'button' as const, tabIndex: 0, onClick: () => openRecord(id), onKeyDown: (e: { key: string }) => { if (e.key === 'Enter') openRecord(id); } });
export const ResTag = ({ r }: { r: string }) => (r === 'ok' ? <span className="tick-ok">✓ OK</span> : r === 'nok' ? <span className="tick-nok">✗ NOK</span>
  : r === 'rep' ? <span style={{ color: '#E2701B', fontWeight: 700 }}>⊗ Repaired</span> : r === 'oos' ? <span className="tick-nok">✗ Out of Std</span> : <>—</>);
const Bad = ({ v }: { v: number }) => <td style={{ color: v ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{v || ''}</td>;

function Empty({ msg }: { msg: string }) {
  const navigate = useNavigate();
  const { can } = useCs();
  return <div className="empty">{msg}{can(P.Fill) ? <><br /><button type="button" className="btn" onClick={() => navigate('/checksheets/entry')}>{I.pen} Log a Check Sheet</button></> : null}</div>;
}

/** The sheet filter of the approved reports (all forms, including the three registers). */
function SheetFilter({ value, set }: { value: string; set: (v: string) => void }) {
  const { sheets } = useCs();
  return <><label>Sheet</label><select style={{ maxWidth: 280 }} value={value} onChange={(e) => set(e.target.value)}><option value="">All Sheets</option>{sheets.map((t) => <option key={t.id} value={t.id}>{t.docCode} — {t.name}</option>)}</select></>;
}

export function ReportPage({ report }: { report: ReportKey }) {
  const cs = useCs();
  const { can, toast, boot } = cs;
  const [df] = useDf();
  const r = dfRange(df);
  const { recs } = useRecords(r.from, r.to);
  const [sheet, setSheet] = useState('');
  const [result, setResult] = useState('');
  const [mc, setMc] = useState('');
  const [printing, setPrinting] = useState(false);
  const endPrint = useCallback(() => setPrinting(false), []);
  const list = (recs ?? []).filter((x) => !sheet || x.tplId === sheet);
  const bdMcs = [...new Set((recs ?? []).filter((x) => x.kind === 'breakdown').map((x) => x.mc).filter(Boolean))].sort();

  usePage({
    title: TITLES[report],
    sub: <>Department: {boot.me.departmentName ?? 'All departments'} · {dfLabel(df)}</>,
    controls: report === 'records' || report === 'photos' ? <SheetFilter value={sheet} set={setSheet} />
      : report === 'ticks' ? <><SheetFilter value={sheet} set={setSheet} /><label>Result</label><select value={result} onChange={(e) => setResult(e.target.value)}><option value="">All</option><option value="ok">OK only</option><option value="nok">NOK only</option><option value="rep">Repaired only</option></select></>
        : report === 'master' ? <><label>Machine</label><select value={mc} onChange={(e) => setMc(e.target.value)}><option value="">All Machines</option>{bdMcs.map((m) => <option key={m}>{m}</option>)}</select></> : undefined,
    actions: (
      <>
        {PRINTABLE.includes(report) ? <button type="button" className="btn ghost" onClick={() => setPrinting(true)}>{I.print} Print</button> : null}
        {can(P.Export) ? <ExportMenu base={cs.base} name={`${TITLES[report]}_${r.from}_${r.to}`} toast={toast} /> : null}
      </>
    ),
    dfbar: <DateBar />,
  }, [report, sheet, result, mc, bdMcs.join('|'), df]);

  if (!recs) return <div className="panel"><div className="empty">Loading…</div></div>;
  const body = report === 'records' ? <Records rs={list} /> : report === 'ticks' ? <Ticks rs={list} result={result} /> : report === 'machinewise' ? <MachineWise rs={list} />
    : report === 'datewise' ? <DateWise rs={list} /> : report === 'operatorwise' ? <OperatorWise rs={list} /> : report === 'nok' ? <Nok rs={list} />
      : report === 'photos' ? <Photos rs={list} /> : <Master rs={list.filter((x) => x.kind === 'breakdown' && (!mc || x.mc === mc))} />;
  return (
    <>
      {body}
      {printing ? <PrintHost paper={false} onDone={endPrint}><div className="print-title"><h2>{TITLES[report]}</h2><div className="sub">{dfLabel(df)}</div></div>{body}</PrintHost> : null}
    </>
  );
}

function Panel({ title, meta, children }: { title: ReactNode; meta: ReactNode; children: ReactNode }) {
  return <div className="panel"><div className="panel-hd"><div><div className="panel-title">{title}</div><div className="panel-meta">{meta}</div></div></div>{children}</div>;
}

function Records({ rs }: { rs: RS[] }) {
  const rows = allRecords(rs);
  return (
    <Panel title={`All Records (${rows.length})`} meta="One row per submitted check sheet / log entry — click any row to see every captured field and the photos">
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="All Records"><thead><tr><th>Record ID</th><th>Date</th><th>Doc. No.</th><th>Sheet</th><th>Item</th><th>M/C</th><th>Shift</th><th>Checked / Done By</th><th>OK</th><th>NOK</th><th>Repaired</th><th>Out of Std</th><th>Photos</th><th>Approval</th></tr></thead>
        <tbody>{rows.map((x) => <tr key={x.id} {...row(x.id)}><td>{recNo(x.r)}</td><td>{fmtD(x.date)}</td><td>{x.r.code}</td><td>{x.r.name}</td><td>{x.item || '—'}</td><td>{x.mc || '—'}</td><td>{x.shift}</td><td>{x.by}</td>
          <td className="tick-ok">{x.ok || ''}</td><Bad v={x.nok} /><td>{x.rep || ''}</td><Bad v={x.oos} /><td>{x.r.photos || ''}</td><td><span className={`apill ${x.r.status}`}>{x.r.status === 'approved' ? 'Approved' : x.r.status === 'rejected' ? 'Sent back' : 'Pending'}</span></td></tr>)}</tbody></table></div>
        : <Empty msg="No records yet." />}
    </Panel>
  );
}

function Ticks({ rs, result }: { rs: RS[]; result: string }) {
  const rows = allChecks(rs).filter((x) => !result || x.result === result);
  const ok = rows.filter((x) => x.result === 'ok').length, nok = rows.filter((x) => x.result === 'nok').length, rep = rows.filter((x) => x.result === 'rep').length;
  const shown = rows.slice(0, 1500);
  return (
    <Panel title={`All Checklist Ticks (${rows.length.toLocaleString('en-IN')})`} meta={<><span className="tick-ok">{ok}</span> OK · <span className="tick-nok">{nok}</span> NOK · <span style={{ color: '#E2701B', fontWeight: 700 }}>{rep}</span> Repaired</>}>
      {rows.length ? <>
        <div className="scroll-x"><table className="report x" data-name="Ticks Log"><thead><tr><th>Date</th><th>Doc. No.</th><th>Sheet</th><th>M/C</th><th>Shift</th><th>Section</th><th>Check Point</th><th>Result</th><th>Value</th><th>Remark</th><th>By</th></tr></thead>
          <tbody>{shown.map((x, i) => <TickRow key={i} x={x} section />)}</tbody></table></div>
        {rows.length > shown.length ? <div className="note">Showing first {shown.length} of {rows.length} ticks — narrow with the filters above.</div> : null}
      </> : <Empty msg="No ticks logged yet." />}
    </Panel>
  );
}

function TickRow({ x, section }: { x: Tick; section?: boolean }) {
  return (
    <tr {...row(x.id)}><td>{fmtD(x.date)}</td><td>{x.sheet}</td><td>{x.sheetName}</td><td>{x.mc || '—'}</td><td>{x.shift}</td>
      {section ? <td style={{ fontSize: 10.5, color: '#6B7385' }}>{x.section}</td> : null}<td>{x.point}</td><td><ResTag r={x.result} /></td><td>{x.value}</td>
      <td style={section ? { fontSize: 10.5, color: '#6B7385' } : undefined}>{x.remark || '—'}</td><td>{x.by}</td></tr>
  );
}

function MachineWise({ rs }: { rs: RS[] }) {
  const rows = machineAgg(rs);
  return (
    <Panel title="Machine Wise Summary" meta="Aggregated across check sheets, slider changes and breakdowns">
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="Machine Wise"><thead><tr><th>M/C</th><th>Check Sheets</th><th>Slider Changes</th><th>OK</th><th>NOK</th><th>Repaired</th><th>Compliance</th><th>Readings Out of Std</th><th>Breakdowns</th><th>Downtime (min)</th></tr></thead>
        <tbody>{rows.map(([k, v]) => <tr key={k}><td><b>{k}</b></td><td>{v.subs}</td><td>{v.slider}</td><td className="tick-ok">{v.ok}</td><td style={{ color: v.nok ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{v.nok}</td><td>{v.rep}</td><td>{pct(v.ok, v.ok + v.nok + v.rep)}</td><td>{v.oos}</td><td>{v.bd}</td><td>{v.down}</td></tr>)}</tbody></table></div>
        : <Empty msg="No data yet." />}
    </Panel>
  );
}

function DateWise({ rs }: { rs: RS[] }) {
  const m: Record<string, { subs: number; sheets: Set<string>; ok: number; nok: number; oos: number; bd: number; waste: number; photos: number }> = {};
  allRecords(rs).forEach((x) => {
    const a = (m[x.date] ??= { subs: 0, sheets: new Set(), ok: 0, nok: 0, oos: 0, bd: 0, waste: 0, photos: 0 });
    if (x.r.kind !== 'breakdown' && x.r.kind !== 'waste') { a.subs++; a.sheets.add(x.r.code); }
    a.ok += x.ok; a.nok += x.nok + x.rep; a.oos += x.oos; if (x.r.kind === 'breakdown') a.bd++; a.waste += x.waste; a.photos += x.r.photos;
  });
  const rows = Object.entries(m).sort((a, b) => b[0].localeCompare(a[0]));
  return (
    <Panel title="Date Wise Summary" meta={`${rows.length} date(s) with activity`}>
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="Date Wise"><thead><tr><th>Date</th><th>Check Submissions</th><th>Sheets Covered</th><th>OK</th><th>NOK / Repaired</th><th>Readings Out of Std</th><th>Breakdowns</th><th>Waste Total</th><th>Photos</th></tr></thead>
        <tbody>{rows.map(([d, v]) => <tr key={d}><td>{fmtD(d)}</td><td>{v.subs}</td><td>{v.sheets.size}</td><td className="tick-ok">{v.ok}</td><td style={{ color: v.nok ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{v.nok}</td><td>{v.oos}</td><td>{v.bd}</td><td>{+v.waste.toFixed(2)}</td><td>{v.photos}</td></tr>)}</tbody></table></div>
        : <Empty msg="No data yet." />}
    </Panel>
  );
}

function OperatorWise({ rs }: { rs: RS[] }) {
  const m: Record<string, { subs: number; ok: number; nok: number; rep: number; oos: number; photos: number }> = {};
  allRecords(rs).filter((x) => x.r.kind !== 'breakdown' && x.r.kind !== 'waste').forEach((x) => {
    const a = (m[x.by] ??= { subs: 0, ok: 0, nok: 0, rep: 0, oos: 0, photos: 0 }); a.subs++; a.ok += x.ok; a.nok += x.nok; a.rep += x.rep; a.oos += x.oos; a.photos += x.r.photos;
  });
  const rows = Object.entries(m).sort((a, b) => b[1].subs - a[1].subs);
  return (
    <Panel title="Operator Wise Summary" meta={`${rows.length} person(s) — grouped by "Checked By" on each submission`}>
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="Operator Wise"><thead><tr><th>Checked By</th><th>Submissions</th><th>OK</th><th>NOK</th><th>Repaired</th><th>Readings Out of Std</th><th>Compliance</th><th>Photos</th></tr></thead>
        <tbody>{rows.map(([n, v]) => <tr key={n}><td><b>{n}</b></td><td>{v.subs}</td><td className="tick-ok">{v.ok}</td><td style={{ color: v.nok ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{v.nok}</td><td>{v.rep}</td><td>{v.oos}</td><td>{pct(v.ok, v.ok + v.nok + v.rep)}</td><td>{v.photos}</td></tr>)}</tbody></table></div>
        : <Empty msg="No data yet." />}
    </Panel>
  );
}

function Nok({ rs }: { rs: RS[] }) {
  const rows = [...allChecks(rs).filter((x) => x.result === 'nok' || x.result === 'rep'), ...oosRows(rs)].sort((a, b) => b.date.localeCompare(a.date));
  return (
    <Panel title={`NOK / Defects Report (${rows.length})`} meta="Every check point flagged NOK or Repaired, plus every measurement reading outside standard">
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="NOK Defects"><thead><tr><th>Date</th><th>Doc. No.</th><th>Sheet</th><th>M/C</th><th>Shift</th><th>Check Point / Parameter</th><th>Result</th><th>Value</th><th>Remark</th><th>By</th></tr></thead>
        <tbody>{rows.map((x, i) => <TickRow key={i} x={x} />)}</tbody></table></div>
        : <div className="empty">No defects logged.</div>}
    </Panel>
  );
}

function Photos({ rs }: { rs: RS[] }) {
  const { base } = useCs();
  const [big, setBig] = useState<string | null>(null);
  const cards = rs.flatMap((r) => r.photoList.map((p, i) => ({ r, p, i })));
  const url = (r: RS, id: string) => `${base}/submissions/${r.id}/photos/${id}`;
  return (
    <Panel title={`Photo Evidence (${cards.length})`} meta="Every photo captured at submission — click a photo to enlarge, click the caption to open the record">
      {cards.length ? <>
        <div className="gallery">{cards.map(({ r, p, i }) => (
          <div key={p.id} className="gcard"><img src={url(r, p.id)} alt={`${r.code} photo`} loading="lazy" onClick={() => setBig(url(r, p.id))} />
            <div {...row(r.id)} className="cap" style={{ cursor: 'pointer' }}><b>{r.code}</b> · {fmtD(r.date)} {r.shift ? '· ' + r.shift + '-shift' : ''}<br />{r.name}<br />{r.mc} {r.by}{r.photoList.length > 1 ? ` · photo ${i + 1}/${r.photoList.length}` : ''}</div></div>
        ))}</div>
        <table className="report x" data-name="Photo Index" style={{ display: 'none' }}><thead><tr><th>Record</th><th>Date</th><th>Sheet</th><th>Photo #</th><th>File</th></tr></thead>
          <tbody>{cards.map(({ r, p, i }) => <tr key={p.id}><td>{recNo(r)}</td><td>{fmtD(r.date)}</td><td>{r.code}</td><td>{i + 1}</td><td>{p.fileName}</td></tr>)}</tbody></table>
      </> : <div className="empty">No photos yet — every submission form has a Capture Photo button.</div>}
      {big ? <div className="lightbox" onClick={() => setBig(null)}><img src={big} alt="Photo evidence" /></div> : null}
    </Panel>
  );
}

function Master({ rs }: { rs: RS[] }) {
  const rows = rs.slice().sort((a, b) => b.date.localeCompare(a.date));
  const bd = rows[0]?.code ?? 'IVAF 32/01';
  return (
    <Panel title="Breakdown / Preventive Maintenance Record" meta={`Consolidated master log — every entry rolls up from the Machine Breakdown Sheet (${bd})`}>
      {rows.length ? <div className="scroll-x"><table className="report x" data-name="Master Record"><thead><tr><th>Sr. No.</th><th>Date</th><th>M/C Name &amp; No.</th><th>Item</th><th>Record No.</th><th>Type of Maintenance</th><th>Fault Description</th><th>Action Taken</th><th>Time Taken (min)</th><th>Type</th><th>Done By</th><th>Verified By</th><th>Performance / Quality</th><th>LOTO</th></tr></thead>
        <tbody>{rows.map((r, i) => <tr key={r.id} {...row(r.id)}><td>{rows.length - i}</td><td>{fmtD(r.date)}</td><td>{r.mc}</td><td>{r.item || '—'}</td><td>{recNo(r)}</td><td>BREAKDOWN</td><td>{r.desc}</td><td>{r.corrective || '—'}</td><td>{r.min}</td><td><span className={`pill ${r.type.toLowerCase()}`}>{r.type}</span></td><td>{r.doneBy || '—'}</td><td>{r.verifiedBy || '—'}</td><td>{r.quality || '—'}</td><td>{r.loto || '—'}</td></tr>)}</tbody></table></div>
        : <div className="empty">No breakdowns logged yet.</div>}
    </Panel>
  );
}
