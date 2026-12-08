import { useTranslation } from 'react-i18next';
import type { LayoutFigures, MachinePeriod, PeriodDay, Segment, StopBucket } from '../../../api/types';
import { duration, plantTime } from '../../../util/format';
import { dayLabel, hrs } from './insights';

const hh = (h: number) => `${String(h).padStart(2, '0')}:00`;

/** Uptime band, shared by the trend bars, the heatmap and the scorecard. */
export function uptimeBand(u: number): string {
  return u >= 95 ? 'u-hi' : u >= 85 ? 'u-mid' : u >= 70 ? 'u-low' : 'u-bad';
}

/** Machines ranked by time lost, with the running share of the total: the few that matter most come first. */
export function LossPareto({ machines, onPick }: { machines: MachinePeriod[]; onPick?: (id: string) => void }) {
  const { t } = useTranslation();
  const ranked = [...machines].filter((m) => m.stoppedHours > 0).sort((a, b) => b.stoppedHours - a.stoppedHours);
  if (ranked.length === 0) return <div className="chart-empty">{t('reports.noStops')}</div>;
  const total = ranked.reduce((a, m) => a + m.stoppedHours, 0);
  const max = ranked[0].stoppedHours;
  let running = 0;
  const shown = ranked.slice(0, 12);

  return (
    <div className="pareto">
      {shown.map((m) => {
        running += m.stoppedHours;
        const cumulative = (running / total) * 100;
        return (
          <button type="button" className="pareto-row" key={m.machineId} onClick={() => onPick?.(m.machineId)}
            title={`${m.displayName}: ${hrs(m.stoppedHours)} stopped, ${m.stops} ${t('reports.stopsLower')}`}>
            <span className="pareto-name">{m.displayName}</span>
            <span className="pareto-track"><i style={{ width: `${(m.stoppedHours / max) * 100}%` }} /></span>
            <span className="pareto-val">{hrs(m.stoppedHours)} <small>· {m.stops}</small></span>
            <span className={`pareto-cum${cumulative <= 80 ? ' vital' : ''}`}>{Math.round(cumulative)}%</span>
          </button>
        );
      })}
      {ranked.length > shown.length ? <div className="meta">{t('reports.andMore', { count: ranked.length - shown.length })}</div> : null}
    </div>
  );
}

/** How long stops last: the count and the time lost in each band, side by side. */
export function StopProfile({ buckets }: { buckets: StopBucket[] }) {
  const { t } = useTranslation();
  const total = buckets.reduce((a, b) => a + b.count, 0);
  if (total === 0) return <div className="chart-empty">{t('reports.noStops')}</div>;
  const maxCount = Math.max(...buckets.map((b) => b.count));
  const maxMinutes = Math.max(...buckets.map((b) => b.minutes));
  const lost = buckets.reduce((a, b) => a + b.minutes, 0);

  return (
    <div className="profile">
      <div className="profile-hd"><span /><span>{t('reports.profile.count')}</span><span>{t('reports.profile.time')}</span></div>
      {buckets.map((b) => (
        <div className="profile-row" key={b.key}>
          <span className="profile-name">{t(`reports.band.${b.key}`)}</span>
          <span className="profile-bar count" title={`${b.count} ${t('reports.stopsLower')}`}>
            <i style={{ width: `${maxCount ? (b.count / maxCount) * 100 : 0}%` }} /><b>{b.count}</b>
          </span>
          <span className="profile-bar time" title={`${duration(b.minutes)} · ${Math.round((b.minutes / Math.max(1, lost)) * 100)}%`}>
            <i style={{ width: `${maxMinutes ? (b.minutes / maxMinutes) * 100 : 0}%` }} /><b>{b.minutes > 0 ? duration(b.minutes) : '—'}</b>
          </span>
        </div>
      ))}
    </div>
  );
}

/** Uptime day by day, against the previous period's average. Click a day to open it. */
export function DailyTrend({ days, previousUptime, onPick }: { days: PeriodDay[]; previousUptime: number | null; onPick: (date: string) => void }) {
  const { t } = useTranslation();
  const step = days.length > 45 ? 7 : days.length > 16 ? 3 : 1;
  return (
    <div className="trend">
      <div className="trend-plot" style={{ gridTemplateColumns: `repeat(${days.length}, 1fr)` }}>
        {previousUptime !== null ? <div className="trend-ref" style={{ bottom: `${previousUptime}%` }}><span>{t('reports.previousAvg', { value: previousUptime.toFixed(1) })}</span></div> : null}
        {days.map((d) => {
          const worked = d.runningHours + d.stoppedHours > 0;
          return (
            <button type="button" key={d.date} className="trend-col" onClick={() => onPick(d.date)}
              title={worked ? `${dayLabel(d.date)} · ${d.uptimePercent.toFixed(1)}% · ${hrs(d.stoppedHours)} stopped · ${d.stops} ${t('reports.stopsLower')}` : `${dayLabel(d.date)} · ${t('reports.didNotRun')}`}>
              {worked && days.length <= 31 ? <em>{Math.round(d.uptimePercent)}%</em> : null}
              {worked ? <i className={uptimeBand(d.uptimePercent)} style={{ height: `${Math.max(2, d.uptimePercent * 0.9)}%` }} /> : <i className="u-none" style={{ height: '2%' }} />}
            </button>
          );
        })}
      </div>
      <div className="trend-axis" style={{ gridTemplateColumns: `repeat(${days.length}, 1fr)` }}>
        {days.map((d, i) => <span key={d.date}>{i % step === 0 ? dayLabel(d.date).replace(/^\w+ /, '') : ''}</span>)}
      </div>
    </div>
  );
}

const WEEKDAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];

/**
 * Stopped machine-minutes by hour of day. Up to two weeks shows each day; longer periods
 * fold into weekdays (the average for that weekday) so shift patterns show through.
 */
export function HourHeatmap({ days }: { days: PeriodDay[] }) {
  const { t } = useTranslation();
  const byWeekday = days.length > 14;
  const rows: { key: string; label: string; values: number[] }[] = [];
  if (byWeekday) {
    const sums = WEEKDAYS.map(() => new Array<number>(24).fill(0));
    const counts = new Array<number>(7).fill(0);
    for (const d of days) {
      const w = (new Date(`${d.date}T00:00:00Z`).getUTCDay() + 6) % 7;
      counts[w]++;
      d.hourStopped.forEach((m, h) => { sums[w][h] += m; });
    }
    WEEKDAYS.forEach((w, i) => rows.push({ key: w, label: w, values: sums[i].map((v) => (counts[i] ? v / counts[i] : 0)) }));
  } else {
    for (const d of days) rows.push({ key: d.date, label: dayLabel(d.date), values: d.hourStopped });
  }
  const max = Math.max(1, ...rows.flatMap((r) => r.values));
  const totals = new Array<number>(24).fill(0);
  rows.forEach((r) => r.values.forEach((v, h) => { totals[h] += v; }));
  if (totals.every((v) => v === 0)) return <div className="chart-empty">{t('reports.noStops')}</div>;

  return (
    <div className="heat scroll-x">
      <div className="heat-grid" style={{ gridTemplateColumns: `86px repeat(24, minmax(18px, 1fr))` }}>
        <span />
        {Array.from({ length: 24 }, (_, h) => <span key={h} className="heat-h">{h % 3 === 0 ? String(h).padStart(2, '0') : ''}</span>)}
        {rows.map((r) => (
          <div key={r.key} className="heat-line">
            <span className="heat-label">{r.label}</span>
            {r.values.map((v, h) => (
              <span key={h} className="heat-cell" style={{ background: v > 0 ? `rgba(220, 38, 38, ${0.12 + 0.88 * (v / max)})` : undefined }}
                title={`${r.label} ${hh(h)}–${hh(h + 1)} · ${v > 0 ? duration(v) : '0 min'} ${t('reports.stoppedLower')}${byWeekday ? ` (${t('reports.avgPerDay')})` : ''}`} />
            ))}
          </div>
        ))}
      </div>
      {byWeekday ? <div className="meta">{t('reports.heatWeekdayHint')}</div> : null}
    </div>
  );
}

/** Every machine, every day, coloured by uptime: chronic problems show as a row, one-off events as a cell. */
export function MachineDayHeatmap({ machines, days, onPick }: { machines: MachinePeriod[]; days: PeriodDay[]; onPick: (date: string) => void }) {
  const { t } = useTranslation();
  const showValues = days.length <= 16;
  const step = days.length > 45 ? 7 : days.length > 16 ? 3 : 1;
  return (
    <div className="heat scroll-x">
      <div className="heat-grid md" style={{ gridTemplateColumns: `120px repeat(${days.length}, minmax(${showValues ? 38 : 12}px, 1fr))` }}>
        <span />
        {days.map((d, i) => <span key={d.date} className="heat-h">{i % step === 0 ? dayLabel(d.date).replace(/^\w+ /, '') : ''}</span>)}
        {machines.map((m) => (
          <div key={m.machineId} className="heat-line">
            <span className="heat-label" title={m.displayName}>{m.displayName}</span>
            {m.days.map((d) => {
              const worked = d.runningHours + d.stoppedHours > 0;
              const cls = worked ? uptimeBand(d.uptimePercent) : d.hasConnectivityData ? 'u-none' : 'u-unknown';
              return (
                <button type="button" key={d.date} className={`heat-cell md ${cls}`} onClick={() => onPick(d.date)}
                  title={`${m.displayName} · ${dayLabel(d.date)} · ${worked ? `${d.uptimePercent.toFixed(1)}% · ${hrs(d.stoppedHours)} stopped · ${d.stops} ${t('reports.stopsLower')}` : t('reports.didNotRun')}`}>
                  {showValues && worked ? Math.round(d.uptimePercent) : ''}
                </button>
              );
            })}
          </div>
        ))}
      </div>
    </div>
  );
}

/** Short slivers are merged into their neighbour so the strip stays readable; the figures are not affected. */
function displaySegments(segments: Segment[]): Segment[] {
  const out: Segment[] = [];
  for (const s of segments) {
    const minutes = (new Date(s.endUtc).getTime() - new Date(s.startUtc).getTime()) / 60000;
    const last = out[out.length - 1];
    if (last && (minutes < 1.5 || last.kind === s.kind)) last.endUtc = s.endUtc;
    else out.push({ ...s });
  }
  return out;
}

/** One strip per machine across a single day, midnight to midnight in plant time. */
export function DayTimeline({ machines, startUtc, endUtc, tz }: { machines: MachinePeriod[]; startUtc: string; endUtc: string; tz: string }) {
  const { t } = useTranslation();
  const start = new Date(startUtc).getTime();
  const span = new Date(endUtc).getTime() - start;
  const pct = (utc: string) => ((new Date(utc).getTime() - start) / span) * 100;
  const hourCount = Math.round(span / 3600000);
  return (
    <div className="timeline">
      <div className="tl-row axis"><div className="tl-name" /><div className="tl-track ticks">
        {Array.from({ length: Math.floor(hourCount / 4) + 1 }, (_, i) => i * 4).map((h) => <span key={h} style={{ left: `${(h / hourCount) * 100}%` }}>{hh(h)}</span>)}
      </div></div>
      {machines.map((m) => (
        <div className="tl-row" key={m.machineId}>
          <div className="tl-name" title={m.displayName}>{m.displayName}</div>
          <div className="tl-track">
            {displaySegments(m.segments ?? []).map((seg, i) => (
              <div key={i} className={`tl-seg seg-${seg.kind}`}
                style={{ left: `${pct(seg.startUtc)}%`, width: `${Math.max(0.15, pct(seg.endUtc) - pct(seg.startUtc))}%` }}
                title={`${t(`status.${seg.kind}`)} ${plantTime(seg.startUtc, tz)} – ${plantTime(seg.endUtc, tz)}`} />
            ))}
          </div>
        </div>
      ))}
    </div>
  );
}

/** Every machine's minutes added together, hour by hour, for one day. */
export function HourlyBars({ day, machineCount }: { day: PeriodDay; machineCount: number }) {
  const share = (minutes: number) => Math.min(100, (minutes / (60 * Math.max(1, machineCount))) * 100);
  return (
    <div className="hours">
      {day.hourRunning.map((_, h) => (
        <div className="hour" key={h} title={`${hh(h)} · running ${duration(day.hourRunning[h])} · stopped ${duration(day.hourStopped[h])}`}>
          <div className="hcol">
            <div className="hseg seg-running" style={{ height: `${share(day.hourRunning[h])}%` }} />
            <div className="hseg seg-stopped" style={{ height: `${share(day.hourStopped[h])}%` }} />
            <div className="hseg seg-idle" style={{ height: `${share(day.hourIdle[h])}%` }} />
            <div className="hseg seg-offline" style={{ height: `${share(day.hourOffline[h])}%` }} />
          </div>
          <div className="hlab">{h % 3 === 0 ? String(h).padStart(2, '0') : ''}</div>
        </div>
      ))}
    </div>
  );
}

/** Boards side by side: which area of the floor is losing the most. */
export function LayoutCompare({ layouts }: { layouts: LayoutFigures[] }) {
  const { t } = useTranslation();
  const sorted = [...layouts].sort((a, b) => a.uptimePercent - b.uptimePercent);
  return (
    <div className="scroll-x">
      <table className="table">
        <thead><tr>
          <th>{t('reports.layout')}</th><th className="num">{t('reports.machines')}</th><th>{t('reports.uptime')}</th>
          <th className="num">{t('reports.running')}</th><th className="num">{t('reports.stopped')}</th><th className="num">{t('reports.stops')}</th>
          <th className="num">{t('reports.mtbf')}</th><th className="num">{t('reports.mttr')}</th>
        </tr></thead>
        <tbody>
          {sorted.map((l) => (
            <tr key={l.layoutId}>
              <td><b>{l.name}</b></td><td className="num">{l.machineCount}</td>
              <td><UptimeBar value={l.uptimePercent} worked={l.runningHours + l.stoppedHours > 0} /></td>
              <td className="num">{hrs(l.runningHours)}</td><td className="num">{hrs(l.stoppedHours)}</td><td className="num">{l.stops}</td>
              <td className="num">{l.mtbfMinutes === null ? '—' : duration(l.mtbfMinutes)}</td>
              <td className="num">{l.mttrMinutes === null ? '—' : duration(l.mttrMinutes)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function UptimeBar({ value, worked }: { value: number; worked: boolean }) {
  const { t } = useTranslation();
  if (!worked) return <span className="muted">{t('reports.didNotRun')}</span>;
  return (
    <div className="ubar" title={`${value.toFixed(1)}%`}>
      <div className="ubar-track"><i className={uptimeBand(value)} style={{ width: `${value}%` }} /></div>
      <b>{value.toFixed(1)}%</b>
    </div>
  );
}
