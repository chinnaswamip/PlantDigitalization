/** Formats a UTC instant in the plant's own time zone. */
export function plantTime(utc: string | null | undefined, timeZone: string, opts: Intl.DateTimeFormatOptions = { hour: '2-digit', minute: '2-digit', hour12: false }): string {
  if (!utc) return '—';
  return new Intl.DateTimeFormat('en-IN', { timeZone, ...opts }).format(new Date(utc));
}

export function plantDateTime(utc: string | null | undefined, timeZone: string): string {
  return plantTime(utc, timeZone, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false });
}

/** "12:56" under an hour, "1h 05m" above: the time a machine has been in its current state. */
export function elapsed(fromUtc: string | null | undefined, nowMs: number): string {
  if (!fromUtc) return '—';
  const s = Math.max(0, Math.floor((nowMs - new Date(fromUtc).getTime()) / 1000));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const two = (n: number) => String(n).padStart(2, '0');
  if (h >= 24) return `${Math.floor(h / 24)}d ${h % 24}h`;
  return h > 0 ? `${h}h ${two(m)}m` : `${two(m)}:${two(s % 60)}`;
}

export function duration(minutes: number): string {
  if (!minutes || minutes <= 0) return '—';
  // A real stop of a few seconds is not "0 min".
  if (minutes < 0.5) return '< 1 min';
  const m = Math.round(minutes);
  return m >= 60 ? `${Math.floor(m / 60)}h ${String(m % 60).padStart(2, '0')}m` : `${m} min`;
}

export function hours(h: number): string {
  return `${h.toFixed(1)} hrs`;
}

export function uptimeText(seconds: number | null): string {
  if (seconds == null) return '—';
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  return d > 0 ? `${d}d ${h}h` : h > 0 ? `${h}h ${m}m` : `${m}m`;
}

/** Today's date in the plant's time zone, as yyyy-mm-dd. */
export function plantToday(timeZone: string): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}

export function addDays(isoDate: string, days: number): string {
  const d = new Date(`${isoDate}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/** The browser's own time zone, for dates that belong to no plant (sign-ins, sessions). */
export const localZone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
