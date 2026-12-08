import { useCallback, useEffect, useState } from 'react';
import { api, ApiError, qs } from '../../../api/client';
import { useCs } from '../context';
import type { Rec, Tpl } from '../model';
import { countRes, readingsOOS, sum, toPS, uniq, who, type PS } from '../sheet/proto';

/** A record with the sheet it belongs to. */
export interface RS extends PS { t: Tpl | undefined; code: string; name: string; key: string; group: string }

/** All submissions in scope between two dates (the View scope of the user: plant, department or own). */
export function useRecords(from: string, to: string): { recs: RS[] | null; reload: () => void } {
  const cs = useCs();
  const [recs, setRecs] = useState<RS[] | null>(null);
  const load = useCallback(async () => {
    setRecs(null);
    try {
      const list = await api.get<Rec[]>(`${cs.base}/submissions${qs({ from, to })}`);
      setRecs(list.map((r) => {
        const t = cs.tpl(r.templateId);
        return { ...toPS(r, cs.boot), t, code: t?.docCode ?? '—', name: t?.name ?? '—', key: t?.key ?? '', group: t?.categoryCode ?? '' };
      }));
    } catch (e) { setRecs([]); cs.toast(e instanceof ApiError ? e.text : 'Could not load the records.'); }
  }, [cs, from, to]);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { const h = () => void load(); window.addEventListener('cs-changed', h); return () => window.removeEventListener('cs-changed', h); }, [load]);
  return { recs, reload: () => void load() };
}

export const isLog = (r: RS) => r.kind === 'breakdown' || r.kind === 'waste';
export const sliderCounts = (s: PS) => ({ ok: s.checks.reduce((a, c) => a + (c.op === 'ok' ? 1 : 0) + (c.li === 'ok' ? 1 : 0), 0), nok: s.checks.reduce((a, c) => a + (c.op === 'nok' ? 1 : 0) + (c.li === 'nok' ? 1 : 0), 0) });

export interface RecRow { r: RS; id: string; date: string; item: string; mc: string; shift: string; by: string; ok: number; nok: number; rep: number; oos: number; waste: number; bd: number }
export function allRecords(rs: RS[]): RecRow[] {
  return rs.map((r) => {
    if (r.kind === 'slider') { const c = sliderCounts(r); return { r, id: r.id, date: r.date, item: `${r.from} → ${r.to}`, mc: r.mc, shift: '—', by: r.operator, ok: c.ok, nok: c.nok, rep: 0, oos: 0, waste: 0, bd: 0 }; }
    if (r.kind === 'waste') return { r, id: r.id, date: r.date, item: r.item, mc: '', shift: r.shift, by: r.sign || r.checkedBy, ok: 0, nok: 0, rep: 0, oos: 0, waste: sum(r.qty), bd: 0 };
    if (r.kind === 'breakdown') return { r, id: r.id, date: r.date, item: r.item, mc: r.mc, shift: '—', by: r.doneBy, ok: 0, nok: 0, rep: 0, oos: 0, waste: 0, bd: r.min };
    const c = countRes(r); return { r, id: r.id, date: r.date, item: r.item, mc: r.mc, shift: r.shift || '—', by: who(r), ok: c.ok, nok: c.nok, rep: c.rep, oos: readingsOOS(r).length, waste: 0, bd: 0 };
  }).sort((a, b) => b.date.localeCompare(a.date) || b.r.recNo - a.r.recNo);
}

export interface Tick { id: string; key: string; date: string; sheet: string; sheetName: string; mc: string; shift: string; by: string; section: string; point: string; result: string; value: string; remark: string }
export function allChecks(rs: RS[]): Tick[] {
  const out: Tick[] = [];
  rs.forEach((s) => {
    if (s.kind === 'slider') {
      s.checks.forEach((c) => ([['op', 'Operator', s.operator], ['li', 'Line Incharge', s.lineIncharge]] as const).forEach(([k, lab, nm]) => {
        if (c[k]) out.push({ id: s.id, key: s.key, date: s.date, sheet: s.code, sheetName: s.name, mc: s.mc, shift: '—', by: nm, section: 'Checked by ' + lab, point: c.point, result: c[k], value: '', remark: c[k] === 'nok' ? c.reason ?? '' : '' });
      }));
      return;
    }
    s.responses.forEach((r) => {
      if (r.result === 'na') return;
      out.push({ id: s.id, key: s.key, date: s.date, sheet: s.code, sheetName: s.name, mc: s.mc, shift: s.shift || '—', by: who(s), section: s.t?.sections.find((x) => x.key === r.sec)?.title ?? r.sec, point: r.point, result: r.result, value: r.value ?? '', remark: [r.reason ? '✗ ' + r.reason : '', r.remark ?? ''].filter(Boolean).join(' · ') });
    });
  });
  return out.sort((a, b) => b.date.localeCompare(a.date));
}

export function oosRows(rs: RS[]): Tick[] {
  const out: Tick[] = [];
  rs.forEach((s) => {
    const sp = s.t?.spec;
    s.readingsMeta.filter((m) => m.status !== 'ok').forEach((m) => out.push({
      id: s.id, key: s.key, date: s.date, sheet: s.code, sheetName: s.name, mc: s.mc, shift: s.shift || '—', by: who(s), section: 'Measurement', point: sp?.label ?? 'Reading',
      result: 'oos', value: m.value.toFixed(3), remark: m.reason ? m.reason + (m.remark ? ' — ' + m.remark : '') : sp ? `Standard ${sp.min.toFixed(2)} – ${sp.max.toFixed(2)} mm` : '',
    }));
  });
  return out;
}

export interface McAgg { subs: number; ok: number; nok: number; rep: number; oos: number; bd: number; down: number; slider: number }
export function machineAgg(rs: RS[]): [string, McAgg][] {
  const m: Record<string, McAgg> = {};
  const g = (k: string) => (m[k || 'Unassigned'] ??= { subs: 0, ok: 0, nok: 0, rep: 0, oos: 0, bd: 0, down: 0, slider: 0 });
  rs.forEach((s) => {
    if (s.kind === 'waste') return;
    if (s.kind === 'breakdown') { const a = g(s.mc); a.bd++; a.down += s.min; return; }
    if (s.kind === 'slider') { const a = g(s.mc), c = sliderCounts(s); a.slider++; a.ok += c.ok; a.nok += c.nok; return; }
    const a = g(s.mc), c = countRes(s); a.subs++; a.ok += c.ok; a.nok += c.nok; a.rep += c.rep; a.oos += readingsOOS(s).length;
  });
  return Object.entries(m).sort((a, b) => a[0].localeCompare(b[0]));
}

export const pct = (ok: number, all: number) => (all ? Math.round(ok / all * 100) + '%' : '—');

// ------------------------------------------------------------------ dashboard & analytical view filters (kept while moving between pages)

export const LOG_CAT = 'Logs (Slider / Breakdown / Waste)';
export interface Dsf { dept: string; cat: string; sheet: string; shift: string; mc: string; by: string }
let dsfState: Dsf = { dept: '', cat: '', sheet: '', shift: '', mc: '', by: '' };
export function useDsf(): [Dsf, (d: Dsf) => void] {
  const [d, setD] = useState(dsfState);
  return [d, (x) => { dsfState = x; setD(x); }];
}
export const dsfActive = (d: Dsf) => !!(d.dept || d.cat || d.sheet || d.shift || d.mc || d.by);
const isLogKind = (k: string) => k === 'slider' || k === 'breakdown' || k === 'waste';
/** Sheet's department: the departments it is mapped to (first). */
export function sheetDept(departments: { id: string; templateIds: string[] }[], tplId: string) { return departments.find((x) => x.templateIds.includes(tplId))?.id ?? ''; }
export function dsfApply(rs: RS[], d: Dsf, departments: { id: string; templateIds: string[] }[]): RS[] {
  return rs.filter((s) => {
    if (d.dept && (s.deptId ?? sheetDept(departments, s.tplId)) !== d.dept) return false;
    if (d.cat) { if (d.cat === LOG_CAT ? !isLogKind(s.kind) : s.group !== d.cat || isLogKind(s.kind)) return false; }
    if (d.sheet && s.tplId !== d.sheet) return false;
    if (d.shift && s.shift !== d.shift) return false;
    if (d.mc && s.mc !== d.mc) return false;
    if (d.by && (s.kind === 'slider' ? s.operator : s.kind === 'breakdown' ? s.doneBy : s.kind === 'waste' ? s.sign : who(s)) !== d.by) return false;
    return true;
  });
}
export const peopleOf = (rs: RS[]) => uniq(rs.map((s) => (s.kind === 'slider' ? s.operator : s.kind === 'breakdown' ? s.doneBy : s.kind === 'waste' ? s.sign : who(s)))).filter((x) => x !== '—').sort();
