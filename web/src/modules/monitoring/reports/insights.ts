import type { TFunction } from 'i18next';
import type { PeriodReport } from '../../../api/types';
import { duration, plantTime } from '../../../util/format';

export type Tone = 'bad' | 'warn' | 'good' | 'info';
export interface Finding { tone: Tone; title: string; text: string }

/** "Tue 14 Oct" for a plant date. */
export function dayLabel(isoDate: string): string {
  return new Intl.DateTimeFormat('en-IN', { timeZone: 'UTC', weekday: 'short', day: 'numeric', month: 'short' }).format(new Date(`${isoDate}T00:00:00Z`));
}

export const hrs = (h: number) => `${h.toFixed(1)} h`;
const pct = (v: number) => `${Math.round(v)}%`;

/** Stopped machine-minutes in each clock hour, over the whole period. */
export function stoppedByHour(r: PeriodReport): number[] {
  const out = new Array<number>(24).fill(0);
  for (const d of r.days) d.hourStopped.forEach((m, h) => { out[h] += m; });
  return out;
}

/** The two-hour stretch of the day that loses the most time, if it stands out. */
export function peakWindow(byHour: number[]): { from: number; share: number } | null {
  const total = byHour.reduce((a, b) => a + b, 0);
  if (total <= 0) return null;
  let best = 0;
  for (let h = 1; h < 23; h++) if (byHour[h] + byHour[h + 1] > byHour[best] + byHour[best + 1]) best = h;
  return { from: best, share: ((byHour[best] + byHour[best + 1]) / total) * 100 };
}

/**
 * What a production manager would want pointed out, most important first. Each finding is
 * only made when the data supports it: a 1-point uptime wobble or a machine with one stop
 * is not news.
 */
export function findings(r: PeriodReport, t: TFunction, tz: string): Finding[] {
  const s = r.summary;
  const p = r.previous;
  const out: (Finding & { weight: number })[] = [];
  const add = (weight: number, tone: Tone, key: string, values: Record<string, unknown> = {}) =>
    out.push({ weight, tone, title: t(`reports.find.${key}.title`, values), text: t(`reports.find.${key}.text`, values) });

  if (s.machinesWorked === 0) {
    add(100, 'info', 'nothingRan');
    return out;
  }

  const lost = s.stoppedHours;
  if (s.stops === 0) add(90, 'good', 'noStops', { hours: hrs(s.runningHours) });

  // Concentration: management fixes the biggest loss first.
  const byLoss = [...r.machines].filter((m) => m.stoppedHours > 0).sort((a, b) => b.stoppedHours - a.stoppedHours);
  if (byLoss.length > 0 && lost > 0) {
    const top = byLoss[0];
    const share = (top.stoppedHours / lost) * 100;
    if (r.machines.length > 1) {
      add(80 + share / 10, share >= 40 ? 'bad' : 'warn', 'concentration',
        { name: top.displayName, share: pct(share), hours: hrs(top.stoppedHours), total: hrs(lost), stops: top.stops });
    }
  }

  // The shape of the losses decides the fix: many short stops or a few long ones.
  if (s.stops >= 3) {
    const short = r.stopProfile.find((b) => b.key === 'lt5');
    const long = r.stopProfile.filter((b) => b.fromMinutes >= 60);
    const longCount = long.reduce((a, b) => a + b.count, 0);
    const longMinutes = long.reduce((a, b) => a + b.minutes, 0);
    const lostMinutes = lost * 60;
    if (short && short.count / s.stops >= 0.5) {
      add(70, 'warn', 'shortStops', { count: short.count, stops: s.stops, time: duration(short.minutes), share: pct((short.minutes / Math.max(1, lostMinutes)) * 100) });
    }
    if (longCount > 0 && longMinutes / Math.max(1, lostMinutes) >= 0.5) {
      add(75, 'bad', 'longStops', { count: longCount, time: duration(longMinutes), share: pct((longMinutes / lostMinutes) * 100) });
    }
  }

  // When in the day the losses fall.
  const peak = peakWindow(stoppedByHour(r));
  if (peak && peak.share >= 25 && lost >= 0.5) {
    const hh = (h: number) => `${String(h).padStart(2, '0')}:00`;
    add(65, 'warn', 'peakHours', { from: hh(peak.from), to: hh(peak.from + 2), share: pct(peak.share) });
  }

  // The trend against the previous period.
  if (p.machinesWorked > 0 && p.runningHours + p.stoppedHours > 0) {
    const d = s.uptimePercent - p.uptimePercent;
    if (Math.abs(d) >= 1) {
      add(60 + Math.min(20, Math.abs(d)), d > 0 ? 'good' : 'bad', d > 0 ? 'better' : 'worse',
        { pts: Math.abs(d).toFixed(1), now: s.uptimePercent.toFixed(1), before: p.uptimePercent.toFixed(1),
          hours: hrs(Math.abs(s.stoppedHours - p.stoppedHours)), more: s.stoppedHours >= p.stoppedHours ? t('reports.find.more') : t('reports.find.less') });
    }
  }

  // The machine that slipped most against its own previous period.
  const slipped = r.machines
    .filter((m) => m.previousUptimePercent !== null && m.runningHours + m.stoppedHours > 0.5)
    .map((m) => ({ m, d: m.uptimePercent - (m.previousUptimePercent ?? 0) }))
    .sort((a, b) => a.d - b.d)[0];
  if (slipped && slipped.d <= -5) {
    add(58, 'bad', 'slipped', { name: slipped.m.displayName, now: slipped.m.uptimePercent.toFixed(1), before: (slipped.m.previousUptimePercent ?? 0).toFixed(1) });
  }

  // Reliability: the machine that stops most often for the running it does.
  // A machine that hardly ran has a tiny MTBF by arithmetic, not by behaviour; it is covered by the loss findings.
  const frequent = r.machines.filter((m) => m.stops >= 3 && m.runningHours >= 1 && (m.mtbfMinutes ?? 0) > 0)
    .sort((a, b) => (a.mtbfMinutes ?? 0) - (b.mtbfMinutes ?? 0))[0];
  if (frequent) add(55, 'warn', 'frequent', { name: frequent.displayName, every: duration(frequent.mtbfMinutes ?? 0), stops: frequent.stops });

  // The single longest stop is often one breakdown worth a review.
  const longest = r.longestStops[0];
  if (longest && longest.minutes >= 15) {
    add(52, longest.ongoing ? 'bad' : 'warn', longest.ongoing ? 'longestOngoing' : 'longest', {
      name: longest.displayName, time: duration(longest.minutes),
      start: `${longest.startedBefore ? `${t('reports.beforeWord')} ` : ''}${r.dayCount > 1 ? `${dayLabel(plantDate(longest.startUtc, tz))} ` : ''}${plantTime(longest.startUtc, tz)}`,
    });
  }

  if (r.dayCount > 1) {
    const worked = r.days.filter((d) => d.runningHours + d.stoppedHours > 0);
    const worst = [...worked].sort((a, b) => a.uptimePercent - b.uptimePercent)[0];
    const best = [...worked].sort((a, b) => b.uptimePercent - a.uptimePercent)[0];
    if (worst && best && best.uptimePercent - worst.uptimePercent >= 5) {
      add(50, 'warn', 'worstDay', { day: dayLabel(worst.date), uptime: worst.uptimePercent.toFixed(1), stops: worst.stops, best: dayLabel(best.date), bestUptime: best.uptimePercent.toFixed(1) });
    }
  }

  const idle = r.machines.filter((m) => m.daysWorked === 0);
  if (idle.length > 0) add(45, 'info', 'didNotRun', { count: idle.length, names: idle.map((m) => m.displayName).join(', ') });

  // Figures are only as good as the data behind them.
  const patchy = r.machines.filter((m) => m.monitoredPercent !== null && m.monitoredPercent < 80 && m.daysWorked > 0);
  if (patchy.length > 0) {
    add(40, 'info', 'coverage', { names: patchy.map((m) => `${m.displayName} (${pct(m.monitoredPercent ?? 0)})`).join(', ') });
  }

  return out.sort((a, b) => b.weight - a.weight).slice(0, 7).map(({ tone, title, text }) => ({ tone, title, text }));
}

/** The plant-local date of an instant, as yyyy-mm-dd. */
export function plantDate(utc: string, timeZone: string): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date(utc));
}
