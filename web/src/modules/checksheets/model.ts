// Types of the Check Sheets API, and the small helpers the approved portal used everywhere.

export interface Point { id: string; name: string; localName: string | null; frequency: 'daily' | 'weekly' | 'monthly'; inputType: 'check' | 'number'; unit: string | null; minValue: number | null; maxValue: number | null }
export interface Section { id: string; key: string; title: string; roleLabel: string; isOptional: boolean; points: Point[] }
export interface Spec { label: string; nominal: number; plus: number; minus: number; min: number; max: number; scaleMin: number; scaleMax: number; step: number; unit: string }
export interface Field {
  id: string; key: string; label: string; fieldType: 'text' | 'number' | 'date' | 'time' | 'select' | 'person' | 'machine' | 'item';
  isRequired: boolean; options: string[]; unit: string | null; minValue: number | null; maxValue: number | null; placement: 'header' | 'footer';
}
export interface Tpl {
  /** The form; versionId is the published version the screens show. */
  id: string; versionId: string; versionNo: number; printLayout: string; fields: Field[]; key: string; docCode: string; wef: string; title: string; name: string; categoryCode: string;
  formKind: 'grid' | 'five_s' | 'slider' | 'breakdown' | 'waste'; printedDepartment: string; defaultItem: string | null; defaultMachine: string | null;
  shiftBased: boolean; symbolMode: 'shift' | 'ok' | 'okng'; requiresCheckedBy: boolean; checkedByLabel: string | null; hasProduction: boolean; hasE1Sign: boolean;
  hasLineIncharge: boolean; machineNoSeparate: boolean; hideItem: boolean; itemRow: boolean; sortOrder: number;
  spec: Spec | null; sections: Section[]; notes: string[]; signoff: string[];
}
export interface Me {
  userId: string; name: string; shiftCode: string | null; engineerName: string | null; approverUserId: string | null; approverName: string | null;
  employeeId: string | null; designation: string | null; departmentId: string | null; departmentName: string | null; can: string[]; templateIds: string[];
}
export interface Machine { id: string; code: string; machineType: string; serialNo: string; kind: string }
export interface Boot {
  me: Me;
  categories: { code: string; name: string; icon: string; sortOrder: number }[];
  templates: Tpl[];
  reasons: { kind: 'nok' | 'oos'; text: string; requiresDetail: boolean }[];
  wasteCategories: { id: string; number: number; name: string; subLabel: string | null; responsibility: string }[];
  breakdownCategories: { code: string; label: string }[];
  shifts: { code: string; start: string; end: string; symbol: string }[];
  machines: Machine[];
  items: string[];
  departments: { id: string; code: string; name: string; headUserId: string | null; engineerName: string | null; templateIds: string[] }[];
  approvers: { id: string; displayName: string }[];
}

export interface ResponseRow { pointId: string | null; sec: string; secTitle: string; point: string; freq: string; type: string; role: string; result: 'ok' | 'nok' | 'rep' | 'na'; value: string | null; remark: string | null; reason: string | null; reasonDetail: string | null }
export interface ReadingRow { sampleNo: number; value: number; status: 'ok' | 'above' | 'below'; reason: string | null; remark: string | null }
export interface Rec {
  id: string; recordNo: number; templateId: string; formKind: Tpl['formKind']; entryDate: string; shiftCode: string | null; itemCode: string | null;
  machineText: string | null; machineNo: string | null; checkedBy: string | null; engineerName: string | null; e1Sign: string | null; lineIncharge: string | null;
  production: number | null; remarks: string | null; filledAtUtc: string; createdBy: string; submittedByName: string; approverUserId: string | null;
  approverName: string | null; status: 'pending' | 'approved' | 'rejected'; decidedByName: string | null; decidedUtc: string | null; decisionRemark: string | null;
  createdUtc: string; departmentId: string | null;
  templateVersionId: string; fields: { key: string; label: string; value: string }[];
  responses: ResponseRow[]; readings: ReadingRow[]; photos: { id: string; fileName: string }[]; waste: { wasteCategoryId: string; quantity: number }[];
  slider: { time: string; from: string; to: string; operator: string; lineIncharge: string; sign: string | null } | null;
  breakdown: { stopTime: string | null; description: string; minutes: number; type: string; spareParts: string | null; correctiveAction: string | null; logRemarks: string | null;
    doneBy: string | null; verifiedBy: string | null; loto: string | null; quality: string | null; categories: string[] } | null;
}

export const P = {
  View: 'checksheets.sheets.view', Fill: 'checksheets.entries.create', Approve: 'checksheets.entries.approve',
  Dashboard: 'checksheets.dashboard.view', Settings: 'checksheets.settings.manage', Export: 'checksheets.reports.export',
  FormDesign: 'checksheets.forms.manage',
} as const;

export const CATEGORIES = ['QUALITY', 'ATTRIBUTE', 'INSPECTION', 'BREAKDOWN', 'WASTE'] as const;

/** dd-mm-yyyy, as the approved portal prints dates. */
export const fmtD = (iso?: string | null) => (iso ? iso.slice(0, 10).split('-').reverse().join('-') : '—');
export const todayISO = () => { const d = new Date(); return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 10); };
export const fmtTs = (t?: string | null) => (t ? new Date(t).toLocaleString('en-IN', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false }) : '—');
export const ini = (n?: string | null) => { if (!n) return ''; const w = String(n).trim().split(/\s+/); return w.length > 1 ? w.map((x) => x[0]).join('').toUpperCase() : w[0].slice(0, 4); };
export const initials = (n: string) => { const w = n.trim().split(/\s+/); return ((w[0] || '')[0] || 'U').toUpperCase() + ((w[1] || w[0] || '')[w[1] ? 0 : 1] || '').toUpperCase(); };
export const uniq = <T,>(a: (T | null | undefined | '')[]) => [...new Set(a.filter((x): x is T => x !== undefined && x !== null && x !== ''))];
export const sum = (a: (number | null | undefined)[]) => a.reduce<number>((x, y) => x + (Number(y) || 0), 0);
export const recNo = (r: { recordNo: number }) => 'CS-' + String(r.recordNo).padStart(6, '0');

export function specText(sp: Spec): string {
  const f = (v: number) => v.toFixed(2);
  return sp.plus === sp.minus
    ? `${f(sp.nominal)} ± ${f(sp.plus)} MM (${f(sp.min)} – ${f(sp.max)})`
    : `${f(sp.nominal)} +${f(sp.plus)} / -${f(sp.minus)} MM (${f(sp.min)} – ${f(sp.max)})`;
}

/** Values offered in the measured-value drop-down: the standard range in steps. */
export function specValues(sp: Spec): number[] {
  const n = Math.round((sp.max - sp.min) / sp.step);
  return Array.from({ length: n + 1 }, (_, i) => +(sp.min + i * sp.step).toFixed(3));
}

export function countRes(r: Rec) {
  const x = r.responses.filter((a) => a.result !== 'na');
  return { ok: x.filter((a) => a.result === 'ok').length, nok: x.filter((a) => a.result === 'nok').length, rep: x.filter((a) => a.result === 'rep').length };
}
export const readingsOOS = (r: Rec) => r.readings.filter((x) => x.status !== 'ok');
export const who = (r: Rec) => r.checkedBy || r.e1Sign || r.engineerName || r.slider?.operator || r.breakdown?.doneBy || r.submittedByName || '—';
export const bdType = (min: number) => (min > 45 ? 'Major' : min >= 15 ? 'Medium' : 'Minor');

/** The shift running now, by the plant's shift times. */
export function currentShift(shifts: { code: string; start: string; end: string }[]): string {
  const hm = new Date().toTimeString().slice(0, 5);
  for (const s of shifts) {
    if (s.start <= s.end ? hm >= s.start && hm < s.end : hm >= s.start || hm < s.end) return s.code;
  }
  return shifts[0]?.code ?? 'A';
}

/** Opens the record dialog from anywhere in the module. */
export const openRecord = (id: string) => window.dispatchEvent(new CustomEvent('cs-open-record', { detail: id }));
