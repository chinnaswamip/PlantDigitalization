import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { api, ApiError, qs } from '../../api/client';
import type { FloorResponse, MachinePeriod, PeriodReport } from '../../api/types';
import { MonitoringPermissions as Permissions } from './permissions';
import { useSession } from '../../auth/Session';
import { MultiSelect, type Option } from '../../components/MultiSelect';
import { StatusPill } from './TowerTile';
import { useMonitoringHub } from './useMonitoringHub';
import { addDays, duration, plantTime, plantToday, localZone } from '../../util/format';
import { DailyTrend, DayTimeline, HourHeatmap, HourlyBars, LayoutCompare, LossPareto, MachineDayHeatmap, StopProfile, UptimeBar } from './reports/charts';
import { dayLabel, findings, hrs, plantDate } from './reports/insights';

const MAX_DAYS = 92;
const isDate = (v: string | null): v is string => !!v && /^\d{4}-\d{2}-\d{2}$/.test(v);
const ids = (v: string | null) => (v ? v.split(',').filter(Boolean) : []);
const dayDiff = (a: string, b: string) => Math.round((Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86400000);
const clock = (minutes: number | null) => (minutes === null ? '—' : `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(Math.round(minutes % 60)).padStart(2, '0')}`);
const monthStart = (iso: string) => `${iso.slice(0, 8)}01`;

function presets(today: string) {
  const firstThis = monthStart(today);
  const lastPrev = addDays(firstThis, -1);
  return [
    { key: 'today', from: today, to: today },
    { key: 'yesterday', from: addDays(today, -1), to: addDays(today, -1) },
    { key: 'last7', from: addDays(today, -6), to: today },
    { key: 'last30', from: addDays(today, -29), to: today },
    { key: 'thisMonth', from: firstThis, to: today },
    { key: 'lastMonth', from: monthStart(lastPrev), to: lastPrev },
  ];
}

/** The change against the previous period, coloured by whether it is good news. */
function Delta({ now, before, higherIsBetter, format }: { now: number | null; before: number | null; higherIsBetter: boolean; format: (v: number) => string }) {
  if (now === null || before === null) return <div className="delta flat">&nbsp;</div>;
  const d = now - before;
  if (Math.abs(d) < 0.05) return <div className="delta flat">= {format(0)}</div>;
  const good = higherIsBetter ? d > 0 : d < 0;
  return <div className={`delta ${good ? 'good' : 'bad'}`}>{d > 0 ? '▲' : '▼'} {format(Math.abs(d))}</div>;
}

type SortKey = 'name' | 'running' | 'stopped' | 'uptime' | 'stops' | 'short' | 'mtbf' | 'mttr' | 'longest' | 'first' | 'monitored';
const sorters: Record<SortKey, (m: MachinePeriod) => number | string> = {
  name: (m) => m.displayName.toLowerCase(),
  running: (m) => m.runningHours,
  stopped: (m) => m.stoppedHours,
  uptime: (m) => (m.runningHours + m.stoppedHours > 0 ? m.uptimePercent : -1),
  stops: (m) => m.stops,
  short: (m) => m.shortStops,
  mtbf: (m) => m.mtbfMinutes ?? Number.MAX_SAFE_INTEGER,
  mttr: (m) => m.mttrMinutes ?? -1,
  longest: (m) => m.longestStopMinutes,
  first: (m) => m.avgFirstRunMinutes ?? Number.MAX_SAFE_INTEGER,
  monitored: (m) => m.monitoredPercent ?? -1,
};

export function ReportsPage() {
  const { t } = useTranslation();
  const { plant, can, branding } = useSession();
  const tz = plant?.timeZone ?? localZone;
  const today = plantToday(tz);
  const [params, setParams] = useSearchParams();

  // The selection lives in the address, so a view can be bookmarked or sent to a colleague.
  const from = isDate(params.get('from')) && params.get('from')! <= today ? params.get('from')! : today;
  const toParam = params.get('to');
  const to = isDate(toParam) && toParam >= from && toParam <= today ? toParam : from;
  const layoutIds = useMemo(() => ids(params.get('layouts')), [params]);
  const machineIds = useMemo(() => ids(params.get('machines')), [params]);

  const update = (patch: { from?: string; to?: string; layouts?: string[]; machines?: string[] }) => {
    const next = new URLSearchParams(params);
    if (patch.from !== undefined) next.set('from', patch.from);
    if (patch.to !== undefined) next.set('to', patch.to);
    if (patch.layouts !== undefined) { if (patch.layouts.length) next.set('layouts', patch.layouts.join(',')); else next.delete('layouts'); }
    if (patch.machines !== undefined) { if (patch.machines.length) next.set('machines', patch.machines.join(',')); else next.delete('machines'); }
    setParams(next);
  };

  const [floor, setFloor] = useState<FloorResponse | null>(null);
  const [report, setReport] = useState<PeriodReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [sort, setSort] = useState<{ key: SortKey; desc: boolean }>({ key: 'stopped', desc: true });
  const request = useRef(0);

  useEffect(() => {
    if (!plant) return;
    void api.get<FloorResponse>(`api/monitoring/plants/${plant.id}/floor`).then(setFloor).catch(() => undefined);
  }, [plant]);

  const query = useMemo(() => qs({ from, to, layoutIds, machineIds }), [from, to, layoutIds, machineIds]);
  const load = useCallback(async () => {
    if (!plant) return;
    const mine = ++request.current;
    setLoading(true);
    try {
      setError(null);
      const r = await api.get<PeriodReport>(`api/monitoring/plants/${plant.id}/reports/period${query}`);
      if (mine === request.current) setReport(r);
    } catch (e) {
      if (mine === request.current) setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error'));
    } finally {
      if (mine === request.current) setLoading(false);
    }
  }, [plant, query, t]);
  useEffect(() => { void load(); }, [load]);

  // A period that runs to now moves while you watch it; refresh at most once a minute on live changes.
  const lastLive = useRef(0);
  useMonitoringHub({
    onMachineState: () => {
      if (!report?.isLive || Date.now() - lastLive.current < 60000) return;
      lastLive.current = Date.now();
      void load();
    },
  }, to === today);

  // The machine list follows the chosen boards.
  const layoutOptions: Option[] = useMemo(() => (floor?.layouts ?? []).map((l) => ({ id: l.id, label: l.name })), [floor]);
  const machineOptions: Option[] = useMemo(() => {
    const onChosen = layoutIds.length ? new Set((floor?.layouts ?? []).filter((l) => layoutIds.includes(l.id)).flatMap((l) => l.cells.map((c) => c.machineId).filter(Boolean))) : null;
    return (floor?.machines ?? []).filter((m) => !onChosen || onChosen.has(m.id))
      .sort((a, b) => a.sortOrder - b.sortOrder || a.machineNumber - b.machineNumber)
      .map((m) => ({ id: m.id, label: m.displayName }));
  }, [floor, layoutIds]);
  const setLayouts = (next: string[]) => {
    const allowed = next.length ? new Set((floor?.layouts ?? []).filter((l) => next.includes(l.id)).flatMap((l) => l.cells.map((c) => c.machineId).filter(Boolean))) : null;
    update({ layouts: next, machines: allowed ? machineIds.filter((id) => allowed.has(id)) : machineIds });
  };

  const setFrom = (v: string) => { if (!v) return; update({ from: v, to: dayDiff(v, to) < 0 || dayDiff(v, to) >= MAX_DAYS ? v : to }); };
  const setTo = (v: string) => { if (!v) return; update({ to: v, from: dayDiff(from, v) < 0 || dayDiff(from, v) >= MAX_DAYS ? v : from }); };
  const openDay = (date: string) => update({ from: date, to: date });
  const shift = (days: number) => {
    const span = dayDiff(from, to) + 1;
    const nextTo = addDays(to, days * span);
    if (nextTo > today) return;
    update({ from: addDays(from, days * span), to: nextTo });
  };

  const exportUrl = (format: 'xlsx' | 'csv') => plant ? `api/monitoring/plants/${plant.id}/reports/period/export${qs({ from, to, layoutIds, machineIds, format })}` : '#';
  const r = report;
  const s = r?.summary;
  const p = r?.previous;
  const found = useMemo(() => (r ? findings(r, t, tz) : []), [r, t, tz]);
  const periodLabel = from === to ? dayLabel(from) : `${dayLabel(from)} – ${dayLabel(to)}`;
  const previousLabel = r ? (r.previousFrom === r.previousTo ? dayLabel(r.previousFrom) : `${dayLabel(r.previousFrom)} – ${dayLabel(r.previousTo)}`) : '';
  const sorted = useMemo(() => {
    if (!r) return [];
    const f = sorters[sort.key];
    return [...r.machines].sort((a, b) => {
      const x = f(a), y = f(b);
      const c = typeof x === 'string' ? x.localeCompare(String(y)) : (x as number) - (y as number);
      return sort.desc ? -c : c;
    });
  }, [r, sort]);
  const th = (key: SortKey, label: string, num = true) => (
    <th className={`${num ? 'num ' : ''}sortable${sort.key === key ? ' sorted' : ''}`} aria-sort={sort.key === key ? (sort.desc ? 'descending' : 'ascending') : 'none'}>
      <button type="button" onClick={() => setSort({ key, desc: sort.key === key ? !sort.desc : key !== 'name' && key !== 'mtbf' && key !== 'first' })}>
        {label}{sort.key === key ? (sort.desc ? ' ▼' : ' ▲') : ''}
      </button>
    </th>
  );
  const pts = (v: number) => `${v.toFixed(1)} pts`;
  const worked = (s?.runningHours ?? 0) + (s?.stoppedHours ?? 0) > 0;

  return (
    <div className="page report">
      <div className="print-head print-only">
        {branding?.customer.logoUrl ? <img src={branding.customer.logoUrl} alt="" /> : null}
        <div>
          <b>{branding?.customer.name} · {t('reports.title')}</b>
          <span>{periodLabel} · {plant?.name} · {t('reports.compared', { period: previousLabel })} · {branding?.productName}, {t('app.productOf', { vendor: branding?.vendor.fullName })}</span>
        </div>
      </div>

      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title">
            <h2>{t('reports.title')}</h2>
            <span className="meta">
              {periodLabel}{r?.isLive ? ` · ${t('reports.todaySoFar', { time: plantTime(r.clampUtc, tz) })}` : ''}
              {r ? ` · ${t('reports.machineCount', { count: r.summary.machineCount })}` : ''}
              {loading ? ` · ${t('app.loading')}` : ''}
            </span>
          </div>
          <div className="toolbar no-print">
            {can(Permissions.ReportsExport) ? (
              <>
                <a className="btn primary" href={exportUrl('xlsx')} download>{t('reports.excel')}</a>
                <a className="btn" href={exportUrl('csv')} download>{t('reports.csv')}</a>
              </>
            ) : null}
            <button type="button" className="btn" onClick={() => window.print()}>{t('reports.print')}</button>
          </div>
        </div>

        <div className="filters no-print">
          <div className="filter-dates">
            <button type="button" className="btn step" title={t('reports.earlier')} onClick={() => shift(-1)}>◀</button>
            <label className="date-field"><small>{t('reports.from')}</small>
              <input type="date" value={from} max={today} onChange={(e) => setFrom(e.target.value)} /></label>
            <label className="date-field"><small>{t('reports.to')}</small>
              <input type="date" value={to} min={from} max={today} onChange={(e) => setTo(e.target.value)} /></label>
            <button type="button" className="btn step" title={t('reports.later')} disabled={to >= today} onClick={() => shift(1)}>▶</button>
          </div>
          <div className="presets" role="group" aria-label={t('reports.quickRange')}>
            {presets(today).map((pr) => (
              <button type="button" key={pr.key} className={`chip${pr.from === from && pr.to === to ? ' active' : ''}`} onClick={() => update({ from: pr.from, to: pr.to })}>
                {t(`reports.preset.${pr.key}`)}
              </button>
            ))}
          </div>
          <div className="filter-picks">
            {layoutOptions.length > 0 ? (
              <MultiSelect label={t('reports.filter.layouts')} allLabel={t('reports.filter.allLayouts')} options={layoutOptions} selected={layoutIds} onChange={setLayouts} />
            ) : null}
            <MultiSelect label={t('reports.filter.machines')} allLabel={t('reports.filter.allMachines')} options={machineOptions} selected={machineIds} onChange={(v) => update({ machines: v })} searchable />
            {layoutIds.length || machineIds.length ? <button type="button" className="link" onClick={() => update({ layouts: [], machines: [] })}>{t('reports.filter.reset')}</button> : null}
          </div>
        </div>

        {error ? <div className="alert error">{error}</div> : null}
        {!r && !error ? <div className="empty">{t('app.loading')}</div> : null}
        {s && p ? (
          <>
            <div className="kpi-row six">
              <div className={`kpi ${worked ? (s.uptimePercent >= 85 ? 'c-run' : s.uptimePercent >= 70 ? 'c-warn' : 'c-stop') : ''}`}>
                <div className="l">{t('reports.kpi.uptime')}</div>
                <div className="v">{worked ? `${s.uptimePercent.toFixed(1)}%` : '—'}</div>
                <Delta now={worked ? s.uptimePercent : null} before={p.runningHours + p.stoppedHours > 0 ? p.uptimePercent : null} higherIsBetter format={pts} />
                <div className="s">{t('reports.kpi.uptimeHint')}</div>
              </div>
              <div className="kpi c-run">
                <div className="l">{t('reports.kpi.running')}</div>
                <div className="v">{hrs(s.runningHours)}</div>
                <Delta now={s.runningHours} before={p.runningHours} higherIsBetter format={hrs} />
                <div className="s">{t('reports.kpi.worked', { worked: s.machinesWorked, total: s.machineCount })}</div>
              </div>
              <div className="kpi c-stop">
                <div className="l">{t('reports.kpi.lost')}</div>
                <div className="v">{hrs(s.stoppedHours)}</div>
                <Delta now={s.stoppedHours} before={p.stoppedHours} higherIsBetter={false} format={hrs} />
                <div className="s">{worked ? t('reports.kpi.lostShare', { share: (100 - s.uptimePercent).toFixed(1) }) : '—'}</div>
              </div>
              <div className="kpi">
                <div className="l">{t('reports.kpi.stops')}</div>
                <div className="v">{s.stops}</div>
                <Delta now={s.stops} before={p.stops} higherIsBetter={false} format={(v) => String(Math.round(v))} />
                <div className="s">{t('reports.kpi.short', { count: s.shortStops })} · {t('reports.kpi.starts', { count: s.starts })}</div>
              </div>
              <div className="kpi">
                <div className="l">{t('reports.kpi.mttr')}</div>
                <div className="v">{s.mttrMinutes === null ? '—' : duration(s.mttrMinutes)}</div>
                <Delta now={s.mttrMinutes} before={p.mttrMinutes} higherIsBetter={false} format={(v) => (v === 0 ? '0' : duration(v))} />
                <div className="s">{t('reports.kpi.mttrHint')}</div>
              </div>
              <div className="kpi">
                <div className="l">{t('reports.kpi.mtbf')}</div>
                <div className="v">{s.mtbfMinutes === null ? (worked ? t('reports.kpi.noStop') : '—') : duration(s.mtbfMinutes)}</div>
                <Delta now={s.mtbfMinutes} before={p.mtbfMinutes} higherIsBetter format={(v) => (v === 0 ? '0' : duration(v))} />
                <div className="s">{t('reports.kpi.mtbfHint')}</div>
              </div>
            </div>
            <div className="kpi-foot">
              <span>{t('reports.compared', { period: previousLabel })}{r?.isLive ? ` ${t('reports.sameTime')}` : ''}</span>
              {s.monitoredPercent !== null && s.monitoredPercent < 95 ? <span className="warn-text">{t('reports.coverage', { pct: s.monitoredPercent.toFixed(0) })}</span> : null}
            </div>
          </>
        ) : null}
      </div>

      {r && r.machines.length === 0 ? <div className="panel empty">{t('reports.noMachines')}</div> : null}

      {r && s && r.machines.length > 0 ? (
        <>
          <div className="panel">
            <h3>{t('reports.findingsTitle')}</h3>
            <ul className="findings">
              {found.map((f, i) => (
                <li key={i} className={`finding f-${f.tone}`}><b>{f.title}</b><span>{f.text}</span></li>
              ))}
            </ul>
          </div>

          <div className="grid-2">
            <div className="panel">
              <h3>{t('reports.paretoTitle')}</h3>
              <div className="meta">{t('reports.paretoHint')}</div>
              <LossPareto machines={r.machines} onPick={r.machines.length > 1 ? (id) => update({ machines: [id] }) : undefined} />
            </div>
            <div className="panel">
              <h3>{t('reports.profileTitle')}</h3>
              <div className="meta">{t('reports.profileHint')}</div>
              <StopProfile buckets={r.stopProfile} />
            </div>
          </div>

          {r.dayCount > 1 ? (
            <>
              <div className="panel">
                <div className="panel-hd tight">
                  <div><h3>{t('reports.trendTitle')}</h3><div className="meta">{t('reports.trendHint')}</div></div>
                  <UptimeLegend />
                </div>
                <DailyTrend days={r.days} previousUptime={p && p.runningHours + p.stoppedHours > 0 ? p.uptimePercent : null} onPick={openDay} />
              </div>
              <div className="panel">
                <h3>{t('reports.whenTitle')}</h3>
                <div className="meta">{t('reports.whenHint')}</div>
                <HourHeatmap days={r.days} />
              </div>
              <div className="panel">
                <div className="panel-hd tight">
                  <div><h3>{t('reports.machineDaysTitle')}</h3><div className="meta">{t('reports.machineDaysHint')}</div></div>
                  <UptimeLegend withNone />
                </div>
                <MachineDayHeatmap machines={[...r.machines].sort((a, b) => a.machineNumber - b.machineNumber)} days={r.days} onPick={openDay} />
              </div>
            </>
          ) : (
            <>
              <div className="panel">
                <div className="panel-hd tight">
                  <div><h3>{t('reports.timeline')}</h3><div className="meta">{t('reports.timelineHint')}</div></div>
                  <div className="legend dark">
                    {['running', 'stopped', 'idle', 'offline', 'unknown'].map((k) => <span key={k} className={`lg sw-${k}`}>{t(`status.${k}`)}</span>)}
                  </div>
                </div>
                <DayTimeline machines={r.machines} startUtc={r.windowStartUtc} endUtc={addHoursIso(r.windowStartUtc, 24, r.windowEndUtc, r.isLive)} tz={tz} />
              </div>
              <div className="panel">
                <h3>{t('reports.byHour')}</h3>
                <div className="meta">{t('reports.byHourHint')}</div>
                {r.days[0] ? <HourlyBars day={r.days[0]} machineCount={r.machines.length} /> : null}
              </div>
            </>
          )}

          {r.layouts.length > 1 ? (
            <div className="panel">
              <h3>{t('reports.layoutsTitle')}</h3>
              <div className="meta">{t('reports.layoutsHint')}</div>
              <LayoutCompare layouts={r.layouts} />
            </div>
          ) : null}

          {r.longestStops.length > 0 ? (
            <div className="panel">
              <h3>{t('reports.longestTitle')}</h3>
              <div className="meta">{t('reports.longestHint')}</div>
              <div className="scroll-x">
                <table className="table">
                  <thead><tr>
                    <th className="num">#</th><th>{t('reports.machine')}</th><th>{t('reports.stoppedAt')}</th><th>{t('reports.restartedAt')}</th><th className="num">{t('reports.lasted')}</th>
                  </tr></thead>
                  <tbody>
                    {r.longestStops.map((x, i) => (
                      <tr key={`${x.machineId}-${x.startUtc}`}>
                        <td className="num">{i + 1}</td><td><b>{x.displayName}</b></td>
                        <td>{x.startedBefore ? <span className="muted" title={t('reports.startedBeforeHint')}>{t('reports.beforeWord')} </span> : null}{r.dayCount > 1 ? `${dayLabel(plantDate(x.startUtc, tz))} ` : ''}{plantTime(x.startUtc, tz)}</td>
                        <td>{x.ongoing ? <span className="pill pill-stopped">{t('reports.stillStopped')}</span> : `${r.dayCount > 1 || plantDate(x.endUtc, tz) !== plantDate(x.startUtc, tz) ? `${dayLabel(plantDate(x.endUtc, tz))} ` : ''}${plantTime(x.endUtc, tz)}`}</td>
                        <td className="num"><b>{x.startedBefore ? '> ' : ''}{duration((Date.parse(x.endUtc) - Date.parse(x.startUtc)) / 60000)}</b></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          ) : null}

          <div className="panel">
            <h3>{t('reports.scorecardTitle')}</h3>
            <div className="meta">{t('reports.scorecardHint')}</div>
            <div className="scroll-x">
              <table className="table scorecard">
                <thead><tr>
                  {th('name', t('reports.machine'), false)}
                  <th>{t('reports.currentStatus')}</th>
                  {r.dayCount > 1 ? <th className="num">{t('reports.daysWorked')}</th> : null}
                  {th('running', t('reports.running'))}
                  {th('stopped', t('reports.stopped'))}
                  {th('uptime', t('reports.uptime'), false)}
                  {th('stops', t('reports.stops'))}
                  {th('short', t('reports.shortStops'))}
                  {th('mtbf', t('reports.mtbf'))}
                  {th('mttr', t('reports.mttr'))}
                  {th('longest', t('reports.longestStop'))}
                  {th('first', t('reports.firstRun'))}
                  <th className="num">{t('reports.lastRun')}</th>
                  {th('monitored', t('reports.monitored'))}
                </tr></thead>
                <tbody>
                  {sorted.map((m) => {
                    const didWork = m.runningHours + m.stoppedHours > 0;
                    return (
                      <tr key={m.machineId}>
                        <td><b>{m.displayName}</b>{m.layouts.length ? <div className="sub">{m.layouts.join(', ')}</div> : null}</td>
                        <td><StatusPill status={m.currentStatus} /></td>
                        {r.dayCount > 1 ? <td className="num">{m.daysWorked} / {r.dayCount}</td> : null}
                        <td className="num">{didWork ? hrs(m.runningHours) : '—'}</td>
                        <td className="num">{didWork ? hrs(m.stoppedHours) : '—'}</td>
                        <td>
                          <UptimeBar value={m.uptimePercent} worked={didWork} />
                          {didWork && m.previousUptimePercent !== null ? <Delta now={m.uptimePercent} before={m.previousUptimePercent} higherIsBetter format={pts} /> : null}
                        </td>
                        <td className="num">{m.stops}{m.previousStops !== null && m.previousStops !== m.stops ? <div className={`sub ${m.stops > m.previousStops ? 'bad' : 'good'}`}>{t('reports.was', { value: m.previousStops })}</div> : null}</td>
                        <td className="num">{m.shortStops || '—'}</td>
                        <td className="num">{m.mtbfMinutes === null ? '—' : duration(m.mtbfMinutes)}</td>
                        <td className="num">{m.mttrMinutes === null ? '—' : duration(m.mttrMinutes)}</td>
                        <td className="num">{duration(m.longestStopMinutes)}</td>
                        <td className="num">{clock(m.avgFirstRunMinutes)}</td>
                        <td className="num">{clock(m.avgLastRunMinutes)}</td>
                        <td className={`num${m.monitoredPercent !== null && m.monitoredPercent < 80 ? ' warn-cell' : ''}`}>{m.monitoredPercent === null ? t('reports.notRecorded') : `${m.monitoredPercent.toFixed(0)}%`}</td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            {r.dayCount > 1 ? <div className="meta">{t('reports.firstRunHint')}</div> : null}
          </div>
        </>
      ) : null}
    </div>
  );
}

function UptimeLegend({ withNone }: { withNone?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="legend dark ulegend">
      <span className="lg u-hi">≥ 95%</span><span className="lg u-mid">85–95%</span><span className="lg u-low">70–85%</span><span className="lg u-bad">&lt; 70%</span>
      {withNone ? <span className="lg u-none">{t('reports.didNotRun')}</span> : null}
    </div>
  );
}

/** The timeline always spans the whole plant day, even while today is still running. */
function addHoursIso(startUtc: string, hours: number, endUtc: string, live: boolean): string {
  return live ? new Date(new Date(startUtc).getTime() + hours * 3600000).toISOString() : endUtc;
}
