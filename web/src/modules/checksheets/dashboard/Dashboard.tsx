import { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router';
import { api } from '../../../api/client';
import { useCs } from '../context';
import { CATEGORIES, P, fmtD, openRecord, todayISO } from '../model';
import { I } from '../icons';
import { usePage } from '../page';
import { DateBar, dfLabel, dfRange, useDf } from '../filters';
import { countRes, readingsOOS, sum, uniq } from '../sheet/proto';
import { allChecks, dsfActive, dsfApply, LOG_CAT, machineAgg, oosRows, peopleOf, sheetDept, useDsf, useRecords, type Dsf, type RS } from '../reports/data';
import { ResTag } from '../reports/Reports';
import { Bars, DonutCard, Gauge, PALETTE, Spark, Trend, WI } from './charts';

const minusDays = (iso: string, n: number) => { const d = new Date(iso + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() - n); return d.toISOString().slice(0, 10); };

/** Department, category, sheet, shift, machine and operator filters of the dashboard and analytical view. */
function useDsfControls(all: RS[]) {
  const { boot, sheets } = useCs();
  const [d, setD] = useDsf();
  const mcs = uniq(all.map((s) => s.mc)).sort();
  const ppl = peopleOf(all);
  const deptOk = (id: string) => !d.dept || sheetDept(boot.departments, id) === d.dept;
  const cats = CATEGORIES.filter((c) => c !== 'BREAKDOWN' && c !== 'WASTE' && sheets.some((t) => t.categoryCode === c && deptOk(t.id)));
  const sheetList = sheets.filter((t) => deptOk(t.id) && (!d.cat || (d.cat === LOG_CAT ? ['slider', 'breakdown', 'waste'].includes(t.formKind) : t.categoryCode === d.cat && !['slider', 'breakdown', 'waste'].includes(t.formKind))));
  const sel = (lab: string, key: keyof Dsf, opts: [string, string][], w?: number) => (
    <><label>{lab}</label><select style={w ? { maxWidth: w } : undefined} value={d[key]} onChange={(e) => setD({ ...d, [key]: e.target.value, ...(key === 'cat' ? { sheet: '' } : key === 'dept' ? { cat: '', sheet: '' } : {}) })}>
      <option value="">All</option>{opts.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></>
  );
  const controls = (
    <>
      {sel('Department', 'dept', boot.departments.map((x) => [x.id, x.name]), 200)}
      {sel('Category', 'cat', [...cats, LOG_CAT].map((c) => [c, c]), 190)}
      {sel('Check sheet', 'sheet', sheetList.map((t) => [t.id, `${t.docCode} — ${t.name}`]), 300)}
      {sel('Shift', 'shift', boot.shifts.map((s) => [s.code, s.code + '-shift']))}
      {sel('M/C', 'mc', mcs.map((m) => [m, m]))}
      {sel('Operator', 'by', ppl.map((p) => [p, p]), 160)}
      {dsfActive(d) ? <button type="button" className="btn ghost sm" onClick={() => setD({ dept: '', cat: '', sheet: '', shift: '', mc: '', by: '' })}>Reset filters</button> : null}
    </>
  );
  return { d, setD, controls };
}

function DsfNote({ d, reset, period }: { d: Dsf; reset: () => void; period: string }) {
  const { boot, sheets } = useCs();
  if (!dsfActive(d)) return null;
  const lab: [string, string][] = [];
  if (d.dept) lab.push(['Department', boot.departments.find((x) => x.id === d.dept)?.name ?? d.dept]);
  if (d.cat) lab.push(['Category', d.cat]);
  if (d.sheet) { const t = sheets.find((x) => x.id === d.sheet); lab.push(['Sheet', t ? `${t.docCode} — ${t.name}` : d.sheet]); }
  if (d.shift) lab.push(['Shift', d.shift]); if (d.mc) lab.push(['M/C', d.mc]); if (d.by) lab.push(['Operator', d.by]);
  return <div className="dsf-note">{I.cal}<span>Showing data for {lab.map(([k, v], i) => <span key={k}>{i ? ' · ' : ''}{k}: <b>{v}</b></span>)} · {period}</span><button type="button" className="btn ghost sm" onClick={reset}>Show all check sheets</button></div>;
}

function ApprovalBanner() {
  const cs = useCs();
  const navigate = useNavigate();
  const [n, setN] = useState<{ pending: number; rejected: number; mine?: boolean } | null>(null);
  useEffect(() => {
    let live = true;
    (async () => {
      try {
        if (cs.can(P.Approve)) {
          const r = await api.get<{ counts: { status: string; count: number }[]; allTeams: boolean }>(`${cs.base}/approvals?status=pending`);
          if (live) setN({ pending: r.counts.find((c) => c.status === 'pending')?.count ?? 0, rejected: 0 });
        } else if (cs.can(P.Fill)) {
          const r = await api.get<{ status: string }[]>(`${cs.base}/submissions/mine`);
          if (live) setN({ pending: r.filter((x) => x.status === 'pending').length, rejected: r.filter((x) => x.status === 'rejected').length, mine: true });
        }
      } catch { /* optional */ }
    })();
    return () => { live = false; };
  }, [cs]);
  if (!n) return null;
  if (!n.mine && !n.pending) return null;
  return n.mine ? (
    <div className="apv-banner"><span className="ic">{I.pen}</span><div><b>{n.pending} of your check sheets are waiting for approval{n.rejected ? ` · ${n.rejected} sent back` : ''}</b><br /><span>{n.rejected ? 'Open My Submissions to see the remark, fix and resubmit.' : 'You will see them as Approved once your manager signs off.'}</span></div>
      <button type="button" className="btn amber" onClick={() => navigate('/checksheets/my-submissions')}>My submissions {I.arr}</button></div>
  ) : (
    <div className="apv-banner"><span className="ic">{WI.shield}</span><div><b>{n.pending} check sheet{n.pending > 1 ? 's' : ''} waiting for your approval</b><br /><span>Submitted by {cs.can(P.Settings) ? 'operators across the plant' : 'your team'} — approve or send back with a remark.</span></div>
      <button type="button" className="btn amber" onClick={() => navigate('/checksheets/approvals')}>Open approval inbox {I.arr}</button></div>
  );
}

// ================================================================== Dashboard

export function DashboardPage() {
  const cs = useCs();
  const { boot, sheets } = cs;
  const navigate = useNavigate();
  const [df] = useDf();
  const rg = dfRange(df);
  const t0 = todayISO();
  const from = [rg.from, minusDays(t0, 13)].sort()[0];
  const { recs } = useRecords(from, t0);
  const raw = useMemo(() => recs ?? [], [recs]);
  const { d, setD, controls } = useDsfControls(raw);
  usePage({ title: 'Dashboard', sub: <>Department: {boot.me.departmentName ?? 'All departments'} · {dfLabel(df)}</>, controls, dfbar: <DateBar /> }, [df, d, raw.length]);
  if (!recs) return <div className="panel"><div className="empty">Loading…</div></div>;

  const ALL = dsfApply(raw, d, boot.departments);
  const R = ALL.filter((x) => x.date >= rg.from && x.date <= rg.to);
  const checks = allChecks(R.filter((x) => x.kind !== 'slider')), sl = R.filter((x) => x.kind === 'slider');
  const ok = checks.filter((c) => c.result === 'ok').length, nok = checks.filter((c) => c.result === 'nok').length, rep = checks.filter((c) => c.result === 'rep').length;
  const comp = ok + nok + rep ? ok / (ok + nok + rep) * 100 : null;
  const oos = oosRows(R).length;
  const BD = R.filter((x) => x.kind === 'breakdown'), WS = R.filter((x) => x.kind === 'waste');
  const major = BD.filter((b) => b.type === 'Major').length;
  const photos = sum(R.map((r) => r.photos));
  const days = Array.from({ length: 14 }, (_, i) => minusDays(t0, 13 - i));
  const subsS = days.map((x) => ALL.filter((s) => s.date === x && s.kind !== 'breakdown' && s.kind !== 'waste').length);
  const nokS = days.map((x) => sum(ALL.filter((s) => s.date === x && s.kind !== 'breakdown' && s.kind !== 'waste' && s.kind !== 'slider').map((s) => { const c = countRes(s); return c.nok + c.rep + readingsOOS(s).length; })));
  const downS = days.map((x) => sum(ALL.filter((s) => s.date === x && s.kind === 'breakdown').map((b) => b.min)));
  const bt: Record<string, number> = { Major: 0, Medium: 0, Minor: 0 }; BD.forEach((b) => { bt[b.type] = (bt[b.type] || 0) + b.min; }); const btT = Math.max(1, bt.Major + bt.Medium + bt.Minor);
  const deptOk = (id: string) => !d.dept || sheetDept(boot.departments, id) === d.dept;
  const covT = sheets.filter((t) => (t.formKind === 'grid' || t.formKind === 'five_s') && deptOk(t.id) && (!d.cat || t.categoryCode === d.cat) && (!d.sheet || t.id === d.sheet));
  const shN = d.shift ? 1 : boot.shifts.length;
  const today = ALL.filter((s) => s.date === t0);
  const expected = Math.max(1, covT.filter((t) => t.shiftBased).length * shN + covT.filter((t) => !t.shiftBased).length);
  const done = covT.filter((t) => t.shiftBased).reduce((a, t) => a + boot.shifts.filter((sh) => (!d.shift || sh.code === d.shift) && today.some((s) => s.tplId === t.id && s.shift === sh.code)).length, 0)
    + covT.filter((t) => !t.shiftBased).filter((t) => today.some((s) => s.tplId === t.id)).length;
  const covPct = Math.round(done / expected * 100);
  const delta = sum(nokS.slice(7)) - sum(nokS.slice(0, 7));
  const bySheet: Record<string, number> = {}; R.forEach((r) => { if (r.kind !== 'breakdown') bySheet[r.code] = (bySheet[r.code] || 0) + 1; });
  const recentNok = [...allChecks(R).filter((c) => c.result !== 'ok'), ...oosRows(R)].sort((a, b) => b.date.localeCompare(a.date)).slice(0, 8);
  const mcAgg = machineAgg(R).filter(([, v]) => v.bd);
  const wcats = [...boot.wasteCategories].sort((a, b) => a.number - b.number);
  const wcat = wcats.map((_c, i) => sum(WS.map((w) => w.qty[i])));
  const period = dfLabel(df);

  return (
    <>
      <DsfNote d={d} reset={() => setD({ dept: '', cat: '', sheet: '', shift: '', mc: '', by: '' })} period={period} />
      <ApprovalBanner />
      {raw.length === 0 ? <div className="banner"><div><b>No entries yet.</b> Start logging from <b>Data Entry</b> in the top menu.</div>{cs.can(P.Fill) ? <div><button type="button" className="btn" onClick={() => navigate('/checksheets/entry')}>{I.pen} Log Quality Check</button></div> : null}</div> : null}
      <div className="w-grid">
        <div className="widget hero"><Gauge pct={comp} />
          <div style={{ position: 'relative', zIndex: 1 }}><div className="wt">Overall compliance · {period}</div>
            <div className="wv"><em>{comp == null ? 'No checks yet' : comp >= 98 ? 'On target' : comp >= 95 ? 'Watch closely' : 'Below target'}</em>{ok.toLocaleString('en-IN')} OK of {(ok + nok + rep).toLocaleString('en-IN')} check points</div>
            <div className="wd">{nok} NOK · {rep} repaired · {oos} readings out of standard</div></div></div>
        <div className="widget"><div className="wh"><span className="wi">{WI.sheet}</span><span className="wt">Check sheets submitted</span></div>
          <div className="wv">{R.filter((r) => r.kind !== 'breakdown' && r.kind !== 'waste').length.toLocaleString('en-IN')}</div><div className="wd">{(checks.length + sl.reduce((a, s) => a + s.checks.length * 2, 0)).toLocaleString('en-IN')} check points logged</div><Spark vals={subsS} color="#0072BC" /></div>
        <div className="widget"><div className="wh"><span className="wi r">{WI.ruler}</span><span className="wt">Defects &amp; out of standard</span></div>
          <div className="wv" style={{ color: nok + oos ? 'var(--nok)' : 'var(--ink)' }}>{nok + rep + oos}</div><div className="wd">{delta > 0 ? <span className="tick-nok">▲ {delta}</span> : delta < 0 ? <span className="tick-ok">▼ {-delta}</span> : 'No change'} vs previous 7 days</div><Spark vals={nokS} color="#D0342C" /></div>
        <div className="widget"><div className="wh"><span className="wi g">{WI.clock}</span><span className="wt">Breakdown downtime</span></div>
          <div className="wv">{sum(BD.map((b) => b.min))}<small>min</small></div><div className="wd">{BD.length} entries · {major} major</div>
          <div className="split"><i style={{ width: `${bt.Major / btT * 100}%`, background: 'var(--nok)' }} /><i style={{ width: `${bt.Medium / btT * 100}%`, background: 'var(--warn)' }} /><i style={{ width: `${bt.Minor / btT * 100}%`, background: 'var(--ok)' }} /></div>
          <div className="split-l"><span><i style={{ background: 'var(--nok)' }} />Major {bt.Major}</span><span><i style={{ background: 'var(--warn)' }} />Medium {bt.Medium}</span><span><i style={{ background: 'var(--ok)' }} />Minor {bt.Minor}</span></div></div>
      </div>
      <div className="grid4">
        <div className="widget"><div className="wh"><span className="wi k">{WI.cover}</span><span className="wt">Today&apos;s coverage</span></div><div className="wv">{covPct}<small>%</small></div><div className="wd">{done} of {expected} sheet-shifts done</div><div className="split"><i style={{ width: `${covPct}%`, background: 'linear-gradient(90deg,var(--ykk),var(--gold))' }} /></div></div>
        <div className="widget"><div className="wh"><span className="wi g">{WI.trash}</span><span className="wt">Waste · {period}</span></div><div className="wv">{(+sum(wcat).toFixed(2)).toLocaleString('en-IN')}</div><div className="wd">{WS.length} shift entries</div></div>
        <div className="widget"><div className="wh"><span className="wi">{WI.cam}</span><span className="wt">Photos captured</span></div><div className="wv">{photos.toLocaleString('en-IN')}</div><div className="wd">Optional evidence on records</div></div>
        <div className="widget"><div className="wh"><span className="wi r">{WI.wrench}</span><span className="wt">Downtime trend · 14 days</span></div><div className="wv">{sum(downS)}<small>min</small></div><Spark vals={downS} color="#E2701B" /></div>
      </div>
      <div className="chart-card"><div className="chart-card-title">Today&apos;s coverage — {fmtD(t0)} (✓ = submitted)</div>
        <div className="scroll-x"><table className="report cov" style={{ fontSize: 11.5 }}><thead><tr><th>Doc. No.</th><th>Check Sheet</th>{boot.shifts.map((s) => <th key={s.code} style={{ textAlign: 'center' }}>{s.code}</th>)}<th /></tr></thead><tbody>
          {covT.length ? null : <tr><td colSpan={3 + boot.shifts.length} className="empty">No check sheet in this filter.</td></tr>}
          {covT.map((t) => {
            const l = today.filter((s) => s.tplId === t.id);
            return (
              <tr key={t.id}><td><b>{t.docCode}</b></td><td>{t.name}</td>
                {t.shiftBased ? boot.shifts.map((sh) => (l.some((s) => s.shift === sh.code) ? <td key={sh.code} className="y">✓</td> : <td key={sh.code} className="n">○</td>))
                  : <td colSpan={boot.shifts.length} className={l.length ? 'y' : 'n'} style={{ fontSize: 12 }}>{l.length ? '✓ checked today' : '○ (daily, not shift-based)'}</td>}
                <td>{cs.can(P.Fill) ? <a href="#" onClick={(e) => { e.preventDefault(); navigate(`/checksheets/entry/${t.key}`); }}>Log {I.arr}</a> : null}</td></tr>
            );
          })}
        </tbody></table></div></div>
      <div className="grid2">
        <div className="chart-card"><div className="chart-card-title">Submissions by check sheet</div>
          {Object.keys(bySheet).length ? <Bars rows={Object.entries(bySheet).sort((a, b) => b[1] - a[1]).map(([label, value]) => ({ label, value }))} /> : <div className="note">No submissions yet.</div>}</div>
        <div className="chart-card"><div className="chart-card-title">Recent NOK / defects</div>
          {recentNok.length ? <div className="scroll-x"><table className="report" style={{ fontSize: 11.5 }}><thead><tr><th>Date</th><th>Sheet</th><th>Point</th><th>Result</th></tr></thead>
            <tbody>{recentNok.map((n, i) => <tr key={i} className="clickable" onClick={() => openRecord(n.id)}><td>{fmtD(n.date)}</td><td>{n.sheet}</td><td>{n.point}{n.value ? ` (${n.value})` : ''}</td><td><ResTag r={n.result} /></td></tr>)}</tbody></table></div> : <div className="note">No defects logged.</div>}</div>
      </div>
      <div className="grid2">
        <div className="chart-card"><div className="chart-card-title">Machine breakdown snapshot</div>
          {mcAgg.length ? <Bars warn rows={mcAgg.map(([k, v]) => ({ label: k, value: v.bd, text: `${v.bd} · ${v.down}m` }))} /> : <div className="note">No breakdowns logged.</div>}</div>
        <div className="chart-card"><div className="chart-card-title">Waste by category — {period}</div>
          {sum(wcat) ? <Bars rows={wcats.map((c, i) => ({ label: `${c.number}. ${c.name}`, value: wcat[i], text: String(+wcat[i].toFixed(2)) }))} /> : <div className="note">No waste logged in this period.</div>}</div>
      </div>
    </>
  );
}

// ================================================================== Analytical View

export function AnalyticsPage() {
  const cs = useCs();
  const { boot } = cs;
  const [df] = useDf();
  const rg = dfRange(df);
  const { recs } = useRecords(rg.from, rg.to);
  const raw = useMemo(() => recs ?? [], [recs]);
  const { d, setD, controls } = useDsfControls(raw);
  usePage({ title: 'Analytical View', sub: <>Department: {boot.me.departmentName ?? 'All departments'} · {dfLabel(df)}</>, controls, dfbar: <DateBar /> }, [df, d, raw.length]);
  if (!recs) return <div className="panel"><div className="empty">Loading…</div></div>;

  const R = dsfApply(raw, d, boot.departments);
  const checks = allChecks(R);
  const ok = checks.filter((c) => c.result === 'ok').length, nok = checks.filter((c) => c.result === 'nok').length, rep = checks.filter((c) => c.result === 'rep').length;
  const BD = R.filter((x) => x.kind === 'breakdown'), WS = R.filter((x) => x.kind === 'waste');
  const grp: Record<string, number> = {};
  R.forEach((s) => { const g = s.kind === 'slider' ? 'Slider Changing' : s.kind === 'waste' ? 'Daily Waste' : s.kind === 'breakdown' ? '' : s.group; if (g) grp[g] = (grp[g] || 0) + 1; });
  const grpSegs = Object.entries(grp).sort((a, b) => b[1] - a[1]).map(([label, value], i) => ({ label, value, color: PALETTE[i % PALETTE.length] }));
  const byCat: Record<string, number> = {}; BD.forEach((b) => b.cats.forEach((c) => { byCat[c] = (byCat[c] || 0) + 1; }));
  const catSegs = boot.breakdownCategories.filter((c) => byCat[c.code]).map((c, i) => ({ label: c.label, value: byCat[c.code], color: PALETTE[i % PALETTE.length] }));
  const byType: Record<string, number> = {}; BD.forEach((b) => { byType[b.type] = (byType[b.type] || 0) + 1; });
  const typeSegs = (['Major', 'Medium', 'Minor'] as const).filter((t) => byType[t]).map((t) => ({ label: t, value: byType[t], color: { Major: '#D0342C', Medium: '#E3A008', Minor: '#17924A' }[t] }));
  const wcats = [...boot.wasteCategories].sort((a, b) => a.number - b.number);
  const wSegs = wcats.map((c, i) => ({ label: `${c.number}. ${c.name}`, value: +sum(WS.map((w) => w.qty[i])).toFixed(2), color: PALETTE[i % PALETTE.length] })).filter((s) => s.value > 0);
  const dates = uniq(R.filter((x) => x.kind !== 'waste').map((x) => x.date)).sort().slice(-14);
  const okS = dates.map((x) => checks.filter((c) => c.date === x && c.result === 'ok').length), nokS = dates.map((x) => checks.filter((c) => c.date === x && c.result !== 'ok').length), bdS = dates.map((x) => BD.filter((b) => b.date === x).length);
  const tot = sum(BD.map((b) => b.min));
  const cap = cs.sheets.filter((t) => t.spec).map((t) => {
    const v = R.filter((s) => s.tplId === t.id).flatMap((s) => s.readings); if (!v.length) return null;
    const n = v.length, mean = sum(v) / n, sd = n > 1 ? Math.sqrt(sum(v.map((x) => (x - mean) ** 2)) / (n - 1)) : 0, sp = t.spec!;
    const cpk = sd ? Math.min(sp.max - mean, mean - sp.min) / (3 * sd) : null; const out = v.filter((x) => x < sp.min - 1e-9 || x > sp.max + 1e-9).length;
    return { t, n, mean, sd, min: Math.min(...v), max: Math.max(...v), cpk, out };
  }).filter((x): x is NonNullable<typeof x> => !!x);
  const specText = (sp: NonNullable<(typeof cap)[number]['t']['spec']>) => (sp.plus === sp.minus ? `${sp.nominal.toFixed(2)} ± ${sp.plus.toFixed(2)} MM` : `${sp.nominal.toFixed(2)} +${sp.plus.toFixed(2)} / -${sp.minus.toFixed(2)} MM`) + ` (${sp.min.toFixed(2)} – ${sp.max.toFixed(2)})`;

  return (
    <>
      <DsfNote d={d} reset={() => setD({ dept: '', cat: '', sheet: '', shift: '', mc: '', by: '' })} period={dfLabel(df)} />
      <div className="grid4">
        <div className="kpi"><div className="v">{checks.length.toLocaleString('en-IN')}</div><div className="l">Check points logged</div></div>
        <div className="kpi"><div className="v">{BD.length}</div><div className="l">Breakdown entries</div></div>
        <div className="kpi"><div className="v">{tot}</div><div className="l">Total minutes lost</div></div>
        <div className="kpi"><div className="v">{BD.length ? Math.round(tot / BD.length) : 0}</div><div className="l">Avg. minutes / breakdown</div></div>
      </div>
      <div className="grid2">
        <DonutCard title="Overall check result — OK / NOK / Repaired" segs={[{ label: 'OK', value: ok, color: '#17924A' }, { label: 'NOK', value: nok, color: '#D0342C' }, { label: 'Repaired', value: rep, color: '#E2701B' }]} empty="No data" />
        <DonutCard title="Submissions by sheet group" segs={grpSegs} empty="No data" />
      </div>
      <div className="grid2">
        <DonutCard title="Breakdowns by category" segs={catSegs} size={124} empty="No breakdown data" />
        <DonutCard title="Breakdowns by type (Major >45 / Medium 15–45 / Minor <15 min)" segs={typeSegs} size={124} empty="No breakdown data" />
      </div>
      <div className="chart-card"><div className="chart-card-title">Measurement capability — readings in this period</div>
        {cap.length ? <><div className="scroll-x"><table className="report x" data-name="Capability" style={{ fontSize: 11.5 }}><thead><tr><th>Doc. No.</th><th>Parameter</th><th>Standard</th><th>N</th><th>Mean</th><th>Min</th><th>Max</th><th>Std Dev</th><th>Cpk</th><th>Out of Std</th></tr></thead>
          <tbody>{cap.map((c) => <tr key={c.t.id}><td><b>{c.t.docCode}</b></td><td>{c.t.name}</td><td>{specText(c.t.spec!)}</td><td>{c.n}</td><td>{c.mean.toFixed(3)}</td><td>{c.min.toFixed(3)}</td><td>{c.max.toFixed(3)}</td><td>{c.sd.toFixed(4)}</td>
            <td style={{ fontWeight: 800, color: c.cpk == null ? '#6B7385' : c.cpk < 1.33 ? '#D0342C' : '#17924A' }}>{c.cpk == null ? '—' : c.cpk.toFixed(2)}</td><td style={{ color: c.out ? '#D0342C' : '#6B7385', fontWeight: 700 }}>{c.out}</td></tr>)}</tbody></table></div>
          <div className="note">Cpk ≥ 1.33 shown green. Needs at least 2 readings.</div></> : <div className="note">No readings logged in this period.</div>}
      </div>
      <div className="grid2">
        <DonutCard title="Waste by category" segs={wSegs} size={124} empty="No waste data" />
        <div className="chart-card"><div className="chart-card-title">Daily trend — checks (OK / NOK) &amp; breakdowns (last {dates.length} days)</div>
          {dates.length ? <Trend labels={dates.map((x) => new Date(x + 'T00:00:00').toLocaleDateString('en-IN', { day: '2-digit', month: 'short' }))} series={[{ color: '#17924A', values: okS }, { color: '#D0342C', values: nokS }, { color: '#8E6FCE', values: bdS }]} /> : <div className="note">No data</div>}
          <div className="trend-legend"><span><i style={{ background: '#17924A' }} />OK checks</span><span><i style={{ background: '#D0342C' }} />NOK / repaired</span><span><i style={{ background: '#8E6FCE' }} />Breakdowns</span></div></div>
      </div>
    </>
  );
}
