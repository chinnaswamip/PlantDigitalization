// The approved portal's record shapes, built from the API's records, so the monthly-sheet code can be ported as written.
import type { Boot, Rec, Tpl } from '../model';

export const range = (a: number, b: number) => Array.from({ length: Math.max(0, b - a + 1) }, (_, i) => a + i);
export const uniq = <T,>(a: (T | null | undefined | '')[]) => [...new Set(a.filter((x): x is T => x !== undefined && x !== null && x !== ''))];
export const sum = (a: (number | string | null | undefined)[]) => a.reduce<number>((x, y) => x + (Number(y) || 0), 0);
export const fmtD = (iso?: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('-') : '—');
export const ini = (n?: string | null) => { if (!n) return ''; const w = String(n).trim().split(/\s+/); return w.length > 1 ? w.map((x) => x[0]).join('').toUpperCase() : w[0].slice(0, 4); };
export const dimOf = (mk: string) => { const [y, m] = mk.split('-').map(Number); return new Date(y, m, 0).getDate(); };
export const monthLabel = (mk: string) => { const [y, m] = mk.split('-').map(Number); return new Date(y, m - 1, 1).toLocaleDateString('en-IN', { month: 'long', year: 'numeric' }); };

export interface PSpec { label: string; nominal: number; min: number; max: number; scaleMin: number; scaleMax: number; step: number; plus: number; minus: number }
export interface PT {
  id: string; tplId: string; code: string; wef: string; title: string; name: string; group: string; dept: string; layout: '' | '5s';
  item: string | null; mc: string | null; shiftBased: boolean; symbols: string; checkedBy: boolean; production: boolean; signE1: boolean;
  lineIncharge: boolean; mcNoSeparate: boolean; hideItem: boolean; itemRow: boolean; spec: PSpec | null; notes: string[]; signoff: string[];
  sections: { key: string; title: string; points: { name: string; hi: string | null; freq: string; type: string; unit: string | null }[] }[];
  printLayout: string;
}
export interface PResp { sec: string; point: string; role: string; result: string; value: string | null; remark: string | null; reason: string | null }
export interface PS {
  id: string; date: string; shift: string; item: string; mc: string; mcNo: string; checkedBy: string; engineerName: string; e1Sign: string;
  lineIncharge: string; production: number | null; remarks: string; readings: number[]; readingsMeta: { value: number; status: string; reason: string | null; remark: string | null }[];
  responses: PResp[]; photos: number; photoList: { id: string; fileName: string }[]; status: string; by: string;
  tplId: string; deptId: string | null; kind: string; recNo: number; fields: { key: string; label: string; value: string }[];
  // slider
  time: string; from: string; to: string; operator: string; sign: string; checks: { point: string; op: string; li: string; reason: string | null }[];
  // breakdown
  stopTime: string; desc: string; cats: string[]; min: number; type: string; spare: string; corrective: string; logRemarks: string; doneBy: string; verifiedBy: string; loto: string; quality: string;
  // waste (by category number order)
  qty: number[];
}

export function toPT(t: Tpl): PT {
  return {
    id: t.key, tplId: t.id, code: t.docCode, wef: t.wef, title: t.title, name: t.name, group: t.categoryCode, dept: t.printedDepartment,
    layout: t.formKind === 'five_s' ? '5s' : '', item: t.defaultItem, mc: t.defaultMachine, shiftBased: t.shiftBased, symbols: t.symbolMode,
    checkedBy: t.requiresCheckedBy, production: t.hasProduction, signE1: t.hasE1Sign, lineIncharge: t.hasLineIncharge, mcNoSeparate: t.machineNoSeparate,
    hideItem: t.hideItem, itemRow: t.itemRow, notes: t.notes, signoff: t.signoff, printLayout: t.printLayout,
    spec: t.spec ? { label: t.spec.label, nominal: t.spec.nominal, min: t.spec.min, max: t.spec.max, scaleMin: t.spec.scaleMin, scaleMax: t.spec.scaleMax, step: t.spec.step, plus: t.spec.plus, minus: t.spec.minus } : null,
    sections: t.sections.map((s) => ({ key: s.key, title: s.title, points: s.points.map((p) => ({ name: p.name, hi: p.localName, freq: p.frequency, type: p.inputType, unit: p.unit })) })),
  };
}

export function toPS(r: Rec, boot: Boot): PS {
  const pts = uniq(r.responses.map((x) => x.point));
  const cats = [...boot.wasteCategories].sort((a, b) => a.number - b.number);
  return {
    id: r.id, date: r.entryDate.slice(0, 10), shift: r.shiftCode ?? '', item: r.itemCode ?? '', mc: r.machineText ?? '', mcNo: r.machineNo ?? '',
    checkedBy: r.checkedBy ?? '', engineerName: r.engineerName ?? '', e1Sign: r.e1Sign ?? '', lineIncharge: r.lineIncharge ?? '', production: r.production,
    remarks: r.remarks ?? '', readings: r.readings.map((x) => +x.value), readingsMeta: r.readings.map((x) => ({ value: +x.value, status: x.status, reason: x.reason, remark: x.remark })),
    responses: r.responses.map((x) => ({ sec: x.sec, point: x.point, role: x.role, result: x.result, value: x.value, remark: x.remark,
      reason: x.reason ? x.reason.replace(/ \((write details|explain in remarks)\)$/, '') + (x.reasonDetail ? ': ' + x.reasonDetail : '') : null })),
    photos: r.photos.length, photoList: r.photos, status: r.status, by: r.submittedByName,
    tplId: r.templateId, deptId: r.departmentId, kind: r.formKind, recNo: r.recordNo, fields: r.fields ?? [],
    time: r.slider?.time.slice(0, 5) ?? '', from: r.slider?.from ?? '', to: r.slider?.to ?? '', operator: r.slider?.operator ?? '', sign: r.slider?.sign ?? (r.formKind === 'waste' ? r.checkedBy ?? '' : ''),
    checks: r.formKind === 'slider' ? pts.map((p) => {
      const op = r.responses.find((x) => x.point === p && x.role === 'op'), li = r.responses.find((x) => x.point === p && x.role === 'li');
      return { point: p, op: op?.result ?? '', li: li?.result ?? '', reason: op?.reason ?? li?.reason ?? null };
    }) : [],
    stopTime: r.breakdown?.stopTime?.slice(0, 5) ?? '', desc: r.breakdown?.description ?? '', cats: r.breakdown?.categories ?? [], min: r.breakdown?.minutes ?? 0,
    type: r.breakdown?.type ?? '', spare: r.breakdown?.spareParts ?? '', corrective: r.breakdown?.correctiveAction ?? '', logRemarks: r.breakdown?.logRemarks ?? '',
    doneBy: r.breakdown?.doneBy ?? '', verifiedBy: r.breakdown?.verifiedBy ?? '', loto: r.breakdown?.loto ?? '', quality: r.breakdown?.quality ?? '',
    qty: cats.map((c) => +(r.waste.find((w) => w.wasteCategoryId === c.id)?.quantity ?? 0)),
  };
}

export const countRes = (s: PS) => {
  const x = s.responses.filter((a) => a.result !== 'na');
  return { ok: x.filter((a) => a.result === 'ok').length, nok: x.filter((a) => a.result === 'nok').length, rep: x.filter((a) => a.result === 'rep').length };
};
export const readingsOOS = (s: PS) => s.readingsMeta.filter((m) => m.status !== 'ok').map((m) => m.value);
export const who = (s: PS) => s.checkedBy || s.e1Sign || s.engineerName || s.operator || s.doneBy || s.by || '—';

/** Signed boxes of one sheet / month / subject: role → name and date. */
export type Signs = Record<string, { name: string; date: string }>;
