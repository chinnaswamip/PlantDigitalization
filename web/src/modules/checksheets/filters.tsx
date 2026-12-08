import { useEffect, useState } from 'react';
import { todayISO } from './model';
import { I } from './icons';

// ------------------------------------------------------------------ the date filter bar (dashboard, analytics, reports, breakdown)

export type DfMode = 'today' | 'week' | 'month' | 'all' | 'range';
export interface Df { mode: DfMode; from: string; to: string }

/** The approved portal keeps one date filter while moving between pages; so does this module. */
let current: Df = { mode: 'month', from: '', to: '' };
const listeners = new Set<(d: Df) => void>();

export function useDf(): [Df, (d: Df) => void] {
  const [df, setDf] = useState(current);
  useEffect(() => { listeners.add(setDf); return () => { listeners.delete(setDf); }; }, []);
  return [df, (d) => { current = d; listeners.forEach((l) => l(d)); }];
}

/** "All" reads the last 400 days, the most the server returns in one request. */
export const ALL_DAYS = 400;

export function dfRange(df: Df): { from: string; to: string } {
  const t = todayISO();
  if (df.mode === 'today') return { from: t, to: t };
  if (df.mode === 'week') { const d = new Date(t + 'T00:00:00Z'); const dow = (d.getUTCDay() + 6) % 7; d.setUTCDate(d.getUTCDate() - dow); return { from: d.toISOString().slice(0, 10), to: t }; }
  if (df.mode === 'month') return { from: t.slice(0, 8) + '01', to: t };
  if (df.mode === 'range') return { from: df.from || t.slice(0, 8) + '01', to: df.to || t };
  const d = new Date(t + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() - ALL_DAYS); return { from: d.toISOString().slice(0, 10), to: t };
}

export function dfLabel(df: Df) {
  if (df.mode === 'all') return 'All dates';
  const r = dfRange(df);
  const f = (d: string) => new Date(d + 'T00:00:00Z').toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', timeZone: 'UTC' });
  return r.from === r.to ? f(r.from) : f(r.from) + ' – ' + f(r.to);
}

export function DateBar() {
  const [df, setDf] = useDf();
  const r = dfRange(df);
  const [from, setFrom] = useState(df.mode === 'range' ? df.from : r.from);
  const [to, setTo] = useState(df.mode === 'range' ? df.to : r.to);
  const [edited, setEdited] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => { const x = dfRange(df); setFrom(x.from); setTo(x.to); setEdited(false); setErr(''); }, [df]);
  const set = (mode: DfMode) => {
    if (mode === 'range') { const t = todayISO(); setDf({ mode, from: df.from || t.slice(0, 8) + '01', to: df.to || t }); } else setDf({ ...df, mode });
  };
  const apply = () => {
    if (!from || !to) return setErr('Select both From and To dates.');
    if (from > to) return setErr('“From” date must be on or before “To” date.');
    if (to > todayISO()) return setErr('“To” date cannot be in the future.');
    setDf({ mode: 'range', from, to });
  };
  const ch: [DfMode, string][] = [['today', 'Today'], ['week', 'This Week'], ['month', 'This Month'], ['all', 'All'], ['range', 'Date Range']];
  return (
    <div className="dfbar show" id="dfBar">
      <span className="df-l">{I.cal}Date</span>
      <div className="filter-chips" role="group" aria-label="Date filter">
        {ch.map(([k, l]) => <button key={k} type="button" className={`fchip ${df.mode === k ? 'on' : ''}`} onClick={() => set(k)}>{k === 'range' ? I.cal : null}{l}</button>)}
      </div>
      <div className={`df-range ${df.mode === 'range' || edited ? 'on' : ''}`} id="dfRangeBox">
        <label htmlFor="dfFrom">From</label>
        <input type="date" id="dfFrom" value={from} max={todayISO()} onChange={(e) => { setFrom(e.target.value); setEdited(true); setErr(''); }} onKeyDown={(e) => { if (e.key === 'Enter') apply(); }} />
        <label htmlFor="dfTo">To</label>
        <input type="date" id="dfTo" value={to} max={todayISO()} onChange={(e) => { setTo(e.target.value); setEdited(true); setErr(''); }} onKeyDown={(e) => { if (e.key === 'Enter') apply(); }} />
        <button type="button" className="btn" onClick={apply}>Apply</button>
        <span className="df-err" id="dfErr">{err}</span>
      </div>
      <span className="df-show">{I.cal}{dfLabel(df)}</span>
    </div>
  );
}

// ------------------------------------------------------------------ month selector (monthly sheets)

export const thisMonth = () => todayISO().slice(0, 7);

/** Next month and the 14 before it, as the approved portal offers. */
export function monthOptions(): string[] {
  const out: string[] = []; const t = new Date(); const d = new Date(t.getFullYear(), t.getMonth() + 1, 1);
  for (let i = 0; i < 15; i++) { out.push(d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0')); d.setMonth(d.getMonth() - 1); }
  return out;
}

let month = thisMonth();
export function useMonth(): [string, (m: string) => void] {
  const [m, setM] = useState(month);
  return [m, (x) => { month = x; setM(x); }];
}

export const monthEnd = (mk: string) => { const [y, m] = mk.split('-').map(Number); return `${mk}-${String(new Date(y, m, 0).getDate()).padStart(2, '0')}`; };
