import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError, qs } from '../../api/client';
import type { CheckReportResponse, CheckStatRow, MeasurementRow, TrendResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { EntryDrawer, limitsText, ResultBadge, StatusPill } from '../../components/checks';
import { plantTime } from '../../util/format';
import { PeriodFilter, usePeriod } from './PeriodFilter';

const pct = (v: number | null | undefined) => (v == null ? '—' : `${(v * 100).toFixed(1)}%`);
const band = (v: number | null) => (v == null ? '' : v >= 0.9 ? 'good' : v >= 0.75 ? 'mid' : 'bad');

/** One compliance bar: on time, late and missed side by side, the failed count beside it. */
function StatBar({ row }: { row: CheckStatRow }) {
  const total = Math.max(1, row.expected);
  return (
    <span className="cs-bar" title={`${row.onTime} on time · ${row.late} late · ${row.missed} missed`}>
      <i className="b-on" style={{ width: `${(row.onTime / total) * 100}%` }} />
      <i className="b-late" style={{ width: `${(row.late / total) * 100}%` }} />
      <i className="b-miss" style={{ width: `${(row.missed / total) * 100}%` }} />
    </span>
  );
}

function StatTable({ rows, label }: { rows: CheckStatRow[]; label: string }) {
  const { t } = useTranslation();
  return (
    <table className="table compact">
      <thead><tr><th>{label}</th><th className="num">{t('checks.due', 'Due')}</th><th style={{ width: '34%' }}>{t('checks.split', 'On time · late · missed')}</th><th className="num">{t('checks.onTimePct', 'On time')}</th><th className="num">{t('checks.missed', 'Missed')}</th><th className="num">{t('checks.failed', 'NOT OK')}</th></tr></thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.key}>
            <td><b>{r.label}</b></td><td className="num">{r.expected}</td><td><StatBar row={r} /></td>
            <td className={`num cs-pct ${band(r.compliance)}`}>{pct(r.compliance)}</td>
            <td className={`num${r.missed ? ' warn-text' : ''}`}>{r.missed}</td>
            <td className={`num${r.failed ? ' warn-text' : ''}`}>{r.failed}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Run chart of one measurement against its limits; readings outside the limits in red. */
function TrendChart({ trend, tz }: { trend: TrendResponse; tz: string }) {
  const { t } = useTranslation();
  const pts = trend.points;
  if (pts.length === 0) return <div className="chart-empty">{t('checks.noReadings', 'No readings in this period.')}</div>;
  const W = 900, H = 260, L = 48, R = 12, T = 14, B = 30;
  const vals = pts.map((p) => p.value);
  const i = trend.item;
  const lo = Math.min(...vals, i.lower ?? Infinity, i.nominal ?? Infinity);
  const hi = Math.max(...vals, i.upper ?? -Infinity, i.nominal ?? -Infinity);
  const pad = (hi - lo) * 0.12 || 1;
  const y0 = lo - pad, y1 = hi + pad;
  const t0 = new Date(pts[0].submittedUtc).getTime(), t1 = Math.max(t0 + 1, new Date(pts[pts.length - 1].submittedUtc).getTime());
  const X = (ms: number) => L + ((ms - t0) / (t1 - t0)) * (W - L - R);
  const Y = (v: number) => T + (1 - (v - y0) / (y1 - y0)) * (H - T - B);
  const ticks = Array.from({ length: 5 }, (_, k) => y0 + ((y1 - y0) * k) / 4);
  const days = Math.max(1, Math.round((t1 - t0) / 864e5));
  const xticks = Array.from({ length: Math.min(8, days + 1) }, (_, k) => t0 + ((t1 - t0) * k) / Math.min(7, Math.max(1, days)));
  const line = (v: number | null, cls: string, label: string) => v == null ? null : (
    <g className={cls}><line x1={L} x2={W - R} y1={Y(v)} y2={Y(v)} /><text x={W - R - 4} y={Y(v) - 4} textAnchor="end">{label} {v}</text></g>
  );
  return (
    <svg viewBox={`0 0 ${W} ${H}`} className="cs-trend" role="img" aria-label={trend.item.text}>
      {ticks.map((v) => <g key={v} className="grid"><line x1={L} x2={W - R} y1={Y(v)} y2={Y(v)} /><text x={L - 6} y={Y(v) + 4} textAnchor="end">{Math.round(v * 10) / 10}</text></g>)}
      {xticks.map((ms) => <text key={ms} className="xt" x={X(ms)} y={H - 10} textAnchor="middle">{plantTime(new Date(ms).toISOString(), tz, { day: '2-digit', month: 'short' })}</text>)}
      {line(i.upper, 'lim', t('checks.usl', 'Upper limit'))}
      {line(i.lower, 'lim', t('checks.lsl', 'Lower limit'))}
      {line(i.nominal, 'nom', t('checks.nominal', 'Nominal'))}
      <polyline className="run" points={pts.map((p) => `${X(new Date(p.submittedUtc).getTime())},${Y(p.value)}`).join(' ')} />
      {pts.map((p) => <circle key={p.entryId} className={p.ok ? 'pt' : 'pt bad'} cx={X(new Date(p.submittedUtc).getTime())} cy={Y(p.value)} r={p.ok ? 2.4 : 4}><title>{`${p.machineName} · ${plantTime(p.submittedUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })} · ${p.value} ${i.unit ?? ''}`}</title></circle>)}
    </svg>
  );
}

/** Check sheet reports: how well the checks are kept, what fails, and what the measurements show. */
export function CheckReportPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const p = usePeriod();
  const tz = p.tz;
  const sheet = p.params.get('sheet') ?? '';
  const [r, setR] = useState<CheckReportResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [itemId, setItemId] = useState<string>('');
  const [trend, setTrend] = useState<TrendResponse | null>(null);
  const [trendMachine, setTrendMachine] = useState('');
  const [logFilter, setLogFilter] = useState('');
  const [limit, setLimit] = useState(100);
  const [viewing, setViewing] = useState<number | null>(null);
  const query = p.query + (sheet ? `${p.query ? '&' : '?'}templateId=${sheet}` : '');

  const load = useCallback(async () => {
    if (!plant) return;
    try { setR(await api.get<CheckReportResponse>(`api/production/plants/${plant.id}/checks/report${query}`)); setError(null); }
    catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
  }, [plant, query, t]);
  useEffect(() => { void load(); }, [load]);

  const measurements = r?.measurements ?? [];
  const selected: MeasurementRow | undefined = measurements.find((m) => m.itemId === itemId) ?? measurements[0];
  useEffect(() => {
    if (!plant || !selected) { setTrend(null); return; }
    const machines = trendMachine ? [trendMachine] : p.machines;
    void api.get<TrendResponse>(`api/production/plants/${plant.id}/checks/trend${qs({ itemId: selected.itemId, from: p.from, to: p.to, machineIds: machines })}`).then(setTrend).catch(() => setTrend(null));
  }, [plant, selected?.itemId, p.from, p.to, p.machines, trendMachine]); // eslint-disable-line react-hooks/exhaustive-deps

  const log = useMemo(() => (r?.log ?? []).filter((x) => !logFilter || (logFilter === 'failed' ? x.failedItems > 0 : x.status === logFilter)), [r, logFilter]);
  const maxFail = Math.max(1, ...(r?.failedItems ?? []).map((f) => f.notOk));
  const exportUrl = plant ? `api/production/plants/${plant.id}/checks/export${query}` : '#';
  const s = r?.summary;

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('checks.reportTitle', 'Check sheet reports')}</h2>
            <span className="meta">{t('checks.reportHint', 'Every check that fell due, whether it was filled in on time, and what it found.')}</span></div>
          <div className="toolbar no-print"><a className="btn primary" href={exportUrl} download>{t('reports.excel')}</a><button type="button" className="btn" onClick={() => window.print()}>{t('reports.print')}</button></div>
        </div>
        <PeriodFilter p={p} />
        <div className="presets no-print">
          <button type="button" className={`chip${sheet === '' ? ' active' : ''}`} onClick={() => p.set({ sheet: null })}>{t('checks.allSheets', 'All check sheets')}</button>
          {(r?.allTemplates ?? []).map((x) => <button type="button" key={x.id} className={`chip${sheet === x.id ? ' active' : ''}`} onClick={() => p.set({ sheet: x.id })}>{x.name}</button>)}
        </div>
        {error ? <div className="alert error">{error}</div> : null}
        {s ? (
          <div className="kpi-row six mt">
            <div className="kpi"><div className="l">{t('checks.kDue', 'Checks due')}</div><div className="v">{s.expected}</div><div className="s">{r!.open ? t('checks.openNow', '+{{n}} open now', { n: r!.open }) : ' '}</div></div>
            <div className={`kpi ${s.compliance != null && s.compliance >= 0.9 ? 'c-run' : 'c-warn'}`}><div className="l">{t('checks.kOnTime', 'Filled in on time')}</div><div className="v">{pct(s.compliance)}</div><div className="s">{s.onTime}</div></div>
            <div className="kpi c-run"><div className="l">{t('checks.kDone', 'Filled in at all')}</div><div className="v">{pct(s.completion)}</div><div className="s">{s.onTime + s.late}</div></div>
            <div className="kpi c-warn"><div className="l">{t('checks.kLate', 'Late')}</div><div className="v">{s.late}</div><div className="s">{t('checks.kLateHint', 'after the due time')}</div></div>
            <div className="kpi c-stop"><div className="l">{t('checks.kMissed', 'Missed')}</div><div className="v">{s.missed}</div><div className="s">{t('checks.kMissedHint', 'never filled in')}</div></div>
            <div className="kpi c-stop"><div className="l">{t('checks.kFailed', 'Sheets with NOT OK')}</div><div className="v">{s.failed}</div><div className="s">{t('checks.kFailedHint', 'a line outside limits')}</div></div>
          </div>
        ) : null}
      </div>

      {r ? (
        <>
          <div className="grid-2">
            <div className="panel"><h3>{t('checks.byMachine', 'By machine')}</h3><StatTable rows={r.machines} label={t('reports.machine')} /></div>
            <div className="panel">
              <h3>{t('checks.bySheet', 'By check sheet')}</h3><StatTable rows={r.templates} label={t('checks.sheet', 'Check sheet')} />
              <h3 className="mt">{t('checks.byShift', 'By shift')}</h3><StatTable rows={r.shifts} label={t('prod.shift', 'Shift')} />
              <h3 className="mt">{t('checks.byDay', 'On time, day by day')}</h3><div className="meta">{t('checks.byDayHint', '% of checks filled in on time; the scale starts at 50%.')}</div>
              <div className="cs-days">
                {r.days.map((d) => (
                  <div key={d.key} className="cs-day" title={`${d.label}: ${pct(d.compliance)} on time · ${d.late} late · ${d.missed} missed`}>
                    <b>{d.compliance == null ? '' : Math.round(d.compliance * 100)}</b>
                    <i className={band(d.compliance)} style={{ height: `${Math.max(4, ((d.compliance ?? 0.5) - 0.5) * 2 * 100)}%` }} />
                    <small>{d.label}</small>
                  </div>))}
              </div>
            </div>
          </div>

          <div className="grid-2">
            <div className="panel">
              <h3>{t('checks.failTitle', 'Lines most often NOT OK')}</h3>
              <div className="meta">{t('checks.failHint', 'Where the checks find problems: fix these first.')}</div>
              <div className="mloss mt">
                {r.failedItems.slice(0, 10).map((f) => (
                  <div key={f.itemId} className="ml-row cs-fail">
                    <span>{f.text}<small className="muted"> · {f.templateName}</small></span>
                    <span className="ml-track"><i style={{ width: `${(f.notOk / maxFail) * 100}%`, background: 'var(--stop)' }} /></span>
                    <b>{f.notOk}</b><small className="muted">{t('checks.ofN', 'of {{n}}', { n: f.checked })}</small>
                  </div>
                ))}
                {r.failedItems.length === 0 ? <div className="muted">{t('checks.noFails', 'Nothing NOT OK in this period.')}</div> : null}
              </div>
            </div>
            <div className="panel">
              <h3>{t('checks.measTitle', 'Measurements')}</h3>
              <div className="meta">{t('checks.measHint', 'Readings against their limits. Cpk under 1.33 means the process is close to its limits. Pick a line to see its run chart.')}</div>
              <table className="table compact mt">
                <thead><tr><th>{t('checks.item', 'Check')}</th><th>{t('checks.limits', 'Limits')}</th><th className="num">{t('checks.n', 'Readings')}</th><th className="num">{t('checks.mean', 'Mean')}</th><th className="num">Cpk</th><th className="num">{t('checks.out', 'Out')}</th></tr></thead>
                <tbody>
                  {measurements.map((m) => (
                    <tr key={m.itemId} className={`clickable${selected?.itemId === m.itemId ? ' cs-sel' : ''}`} onClick={() => setItemId(m.itemId)}>
                      <td><b>{m.text}</b><div className="small muted">{m.templateName}</div></td>
                      <td className="small nowrap">{limitsText(m)}</td>
                      <td className="num">{m.n}</td><td className="num">{m.mean ?? '—'}</td>
                      <td className={`num cs-pct ${m.cpk == null ? '' : m.cpk >= 1.33 ? 'good' : m.cpk >= 1 ? 'mid' : 'bad'}`}>{m.cpk ?? '—'}</td>
                      <td className={`num${m.outOfLimits ? ' warn-text' : ''}`}>{m.outOfLimits}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          {selected ? (
            <div className="panel">
              <div className="panel-hd tight">
                <div><h3>{t('checks.runChart', 'Run chart')}: {selected.text}</h3><div className="meta">{trend?.templateName} · {limitsText(selected)} · {t('checks.runHint', 'every reading in the period; red = outside the limits')}</div></div>
                <select value={trendMachine} onChange={(e) => setTrendMachine(e.target.value)}>
                  <option value="">{t('reports.filter.allMachines')}</option>
                  {r.machines.map((m) => <option key={m.key} value={m.key}>{m.label}</option>)}
                </select>
              </div>
              {trend ? <TrendChart trend={trend} tz={tz} /> : null}
            </div>
          ) : null}

          <div className="panel">
            <div className="panel-hd tight">
              <div><h3>{t('checks.log', 'Check log')}</h3><div className="meta">{t('checks.logHint', 'Every check that fell due, newest first. Open a row to see the filled-in sheet.')}</div></div>
              <select value={logFilter} onChange={(e) => { setLogFilter(e.target.value); setLimit(100); }}>
                <option value="">{t('checks.allChecks', 'All checks')} ({r.log.length})</option>
                <option value="failed">{t('checks.onlyFailed', 'Only with NOT OK')}</option>
                <option value="missed">{t('checks.onlyMissed', 'Only missed')}</option>
                <option value="late">{t('checks.onlyLate', 'Only late')}</option>
              </select>
            </div>
            <div className="scroll-x">
              <table className="table compact">
                <thead><tr><th>{t('reports.machine')}</th><th>{t('checks.sheet', 'Check sheet')}</th><th>{t('prod.shift', 'Shift')}</th><th>{t('checks.dueByCol', 'Due by')}</th><th>{t('checks.filledCol', 'Filled in')}</th><th>{t('prod.by', 'By')}</th><th>{t('checks.status', 'Status')}</th><th>{t('checks.result', 'Result')}</th><th>{t('checks.remarks', 'Remarks / action taken')}</th></tr></thead>
                <tbody>
                  {log.slice(0, limit).map((x) => (
                    <tr key={`${x.machineId}${x.templateId}${x.dueUtc}`} className={`${x.entryId ? 'clickable' : ''}${x.failedItems > 0 || x.status === 'missed' ? ' needs-reason' : ''}`} onClick={() => x.entryId && setViewing(x.entryId)}>
                      <td><b>{x.machineName}</b></td>
                      <td>{x.templateName}{x.index ? <span className="muted"> #{x.index}</span> : null}</td>
                      <td>{x.shiftCode}</td>
                      <td className="nowrap">{plantTime(x.dueUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</td>
                      <td className="nowrap">{x.submittedUtc ? plantTime(x.submittedUtc, tz) : '—'}</td>
                      <td className="small">{x.submittedBy ?? ''}</td>
                      <td><StatusPill status={x.status} /></td>
                      <td>{x.entryId ? <ResultBadge failed={x.failedItems} /> : null}</td>
                      <td className="small">{x.remarks ?? ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {log.length > limit ? <button type="button" className="btn sm" onClick={() => setLimit(limit + 200)}>{t('prod.showMore', 'Show more ({{n}} more)', { n: log.length - limit })}</button> : null}
          </div>
        </>
      ) : null}
      {viewing ? <EntryDrawer entryId={viewing} onClose={() => setViewing(null)} /> : null}
    </div>
  );
}
