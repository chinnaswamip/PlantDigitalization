import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { localName } from '../i18n';
import { api } from '../api/client';
import type { HourPoint, MachineKind, OeeFigures, ProductionReference, Reason, ReasonTotal } from '../api/types';
import { useSession } from '../auth/Session';
import { duration, plantTime } from '../util/format';

/** "61.0%", or a dash when there is nothing to measure. */
export const pct = (v: number | null | undefined, digits = 1) => (v === null || v === undefined ? '—' : `${(v * 100).toFixed(digits)}%`);
export const num = (v: number) => Math.round(v).toLocaleString('en-IN');
/** A percentage as the dials show it: one decimal, or none from 99.5% ("100%"). */
export const gaugePct = (v: number | null | undefined) => pct(v, v !== null && v !== undefined && v >= 0.995 ? 0 : 1);

/** OEE bands as a gear shop reads them: 85% is world class, below 45% needs attention now. */
export function oeeBand(v: number | null | undefined): string {
  if (v === null || v === undefined) return 'b-none';
  return v >= 0.85 ? 'b-top' : v >= 0.65 ? 'b-good' : v >= 0.45 ? 'b-mid' : 'b-low';
}

let referenceCache: Promise<ProductionReference> | null = null;
let referencePlant = '';

/** Shifts and downtime reasons for the plant, loaded once. */
export function useProductionReference(): ProductionReference | null {
  const { plant } = useSession();
  const [ref, setRef] = useState<ProductionReference | null>(null);
  useEffect(() => {
    if (!plant) return;
    if (!referenceCache || referencePlant !== plant.id) {
      referencePlant = plant.id;
      referenceCache = api.get<ProductionReference>(`api/production/plants/${plant.id}/reference`);
    }
    let live = true;
    void referenceCache.then((r) => { if (live) setRef(r); }).catch(() => undefined);
    return () => { live = false; };
  }, [plant]);
  return ref;
}

/** A ring gauge for OEE or one of its factors. */
export function Gauge({ value, label, size = 120, sub }: { value: number | null; label: string; size?: number; sub?: string }) {
  const r = 42;
  const c = 2 * Math.PI * r;
  const v = Math.max(0, Math.min(1, value ?? 0));
  return (
    <div className={`gauge ${oeeBand(value)}`} style={{ width: size }}>
      <svg viewBox="0 0 100 100" width={size} height={size} role="img" aria-label={`${label} ${pct(value)}`}>
        <circle cx="50" cy="50" r={r} className="g-track" />
        <circle cx="50" cy="50" r={r} className="g-val" strokeDasharray={`${v * c} ${c}`} transform="rotate(-90 50 50)" />
        <text x="50" y="53" textAnchor="middle" className="g-num">{gaugePct(value)}</text>
      </svg>
      <b>{label}</b>
      {sub ? <small>{sub}</small> : null}
    </div>
  );
}

/** Availability, performance and quality as three thin bars: which one pulls OEE down. */
export function Apq({ f, compact }: { f: OeeFigures; compact?: boolean }) {
  const { t } = useTranslation();
  const rows: [string, number | null][] = [
    [t('prod.availability', 'Availability'), f.availability],
    [t('prod.performance', 'Performance'), f.performance],
    [t('prod.quality', 'Quality'), f.quality],
  ];
  return (
    <div className={`apq${compact ? ' compact' : ''}`}>
      {rows.map(([label, v]) => (
        <div key={label} className="apq-row">
          <span>{compact ? label[0] : label}</span>
          <span className="apq-track"><i className={oeeBand(v)} style={{ width: `${Math.max(0, Math.min(1, v ?? 0)) * 100}%` }} /></span>
          <b>{pct(v, 0)}</b>
        </div>
      ))}
    </div>
  );
}

export function Progress({ value, total, label }: { value: number; total: number; label?: string }) {
  const share = total > 0 ? Math.min(1, value / total) : 0;
  return (
    <div className="progress" title={label}>
      <span className="progress-track"><i style={{ width: `${share * 100}%` }} className={share >= 1 ? 'done' : ''} /></span>
      <b>{num(value)} / {num(total)}</b>
    </div>
  );
}

export function KindBadge({ kind }: { kind: MachineKind }) {
  const { t } = useTranslation();
  return <span className={`kind kind-${kind}`}>{kind === 'cnc' ? t('prod.kind.cnc', 'CNC') : t('prod.kind.conventional', 'Conventional')}</span>;
}

/** The reason picker, grouped by category; planned reasons are marked as such. */
export function ReasonSelect({ reasons, value, onChange, disabled }: { reasons: Reason[]; value: string | null; onChange: (code: string) => void; disabled?: boolean }) {
  const { t } = useTranslation();
  const groups = reasons.reduce<Record<string, Reason[]>>((acc, r) => { (acc[r.category] ??= []).push(r); return acc; }, {});
  return (
    <select className={`reason-select${value ? '' : ' empty'}`} value={value ?? ''} disabled={disabled} onChange={(e) => e.target.value && onChange(e.target.value)}>
      <option value="">{t('prod.chooseReason', 'Choose a reason…')}</option>
      {Object.entries(groups).map(([cat, list]) => (
        <optgroup key={cat} label={cat}>
          {list.map((r) => <option key={r.code} value={r.code}>{localName(r.name, r.localName)}{r.isPlanned ? ` (${t('prod.planned', 'planned')})` : ''}</option>)}
        </optgroup>
      ))}
    </select>
  );
}

/** Parts per hour against the hour's target, with the running totals for the shift beneath. */
export function HourlyChart({ hours, tz, nowUtc }: { hours: HourPoint[]; tz: string; nowUtc: string }) {
  const { t } = useTranslation();
  if (hours.length === 0) return <div className="chart-empty">{t('prod.noShift', 'No shift is running.')}</div>;
  const max = Math.max(1, ...hours.map((h) => Math.max(h.actual, h.target)));
  const now = Date.parse(nowUtc);
  let cumActual = 0;
  let cumTarget = 0;
  return (
    <div className="hourly">
      <div className="hourly-plot" style={{ gridTemplateColumns: `repeat(${hours.length}, 1fr)` }}>
        {hours.map((h) => {
          const future = Date.parse(h.startUtc) > now;
          const current = !future && Date.parse(h.endUtc) > now;
          // The hour still running is judged against the part of its target already due.
          const due = current ? h.target * Math.min(1, Math.max(0.05, (now - Date.parse(h.startUtc)) / (Date.parse(h.endUtc) - Date.parse(h.startUtc)))) : h.target;
          const ratio = due > 0 ? h.actual / due : 0;
          return (
            <div key={h.startUtc} className={`hcol2${future ? ' future' : ''}${current ? ' current' : ''}`}
              title={`${plantTime(h.startUtc, tz)}–${plantTime(h.endUtc, tz)} · ${t('prod.actual', 'Actual')} ${num(h.actual)} · ${t('prod.target', 'Target')} ${num(h.target)}`}>
              <div className="hbar-wrap">
                <i className="htarget" style={{ bottom: `${(h.target / max) * 100}%` }} />
                {!future ? <i className={`hbar ${ratio >= 0.85 ? 'ok' : ratio >= 0.65 ? 'mid' : 'low'}`} style={{ height: `${(h.actual / max) * 100}%` }}><em>{num(h.actual)}</em></i> : null}
              </div>
            </div>
          );
        })}
      </div>
      <div className="hourly-axis" style={{ gridTemplateColumns: `repeat(${hours.length}, 1fr)` }}>
        {hours.map((h) => <span key={h.startUtc}>{plantTime(h.startUtc, tz)}</span>)}
      </div>
      <div className="hourly-cum" style={{ gridTemplateColumns: `repeat(${hours.length}, 1fr)` }}>
        {hours.map((h) => {
          const future = Date.parse(h.startUtc) > now;
          cumTarget += h.target;
          if (!future) cumActual += h.actual;
          return <span key={h.startUtc} className={future ? 'muted' : cumActual >= cumTarget * 0.85 ? 'good' : cumActual >= cumTarget * 0.65 ? '' : 'bad'}>{future ? num(cumTarget) : `${num(cumActual)} / ${num(cumTarget)}`}</span>;
        })}
      </div>
      <div className="legend dark"><span className="lg lg-actual">{t('prod.actualParts', 'Good parts in the hour')}</span><span className="lg lg-target">{t('prod.targetLine', 'Target (cycle time of the component on the machine)')}</span><span className="muted">{t('prod.cumulative', 'Bottom row: cumulative actual / target')}</span></div>
    </div>
  );
}

/** Downtime by reason, longest first, with the cumulative share: the few reasons that matter most. */
export function ReasonPareto({ reasons, limit = 10 }: { reasons: ReasonTotal[]; limit?: number }) {
  const { t } = useTranslation();
  const list = reasons.filter((r) => r.minutes > 0);
  if (list.length === 0) return <div className="chart-empty">{t('prod.noDowntime', 'No downtime recorded.')}</div>;
  const total = list.reduce((a, r) => a + r.minutes, 0);
  const max = list[0].minutes;
  let running = 0;
  return (
    <div className="rpareto">
      {list.slice(0, limit).map((r) => {
        running += r.minutes;
        return (
          <div key={r.code} className="rp-row" title={`${r.name}: ${duration(r.minutes)} · ${r.count}`}>
            <span className="rp-name"><i style={{ background: r.color }} />{r.name}</span>
            <span className="rp-track"><i style={{ width: `${(r.minutes / max) * 100}%`, background: r.color }} /></span>
            <span className="rp-val">{duration(r.minutes)} <small>· {r.count}×</small></span>
            <span className={`rp-cum${running / total <= 0.8 ? ' vital' : ''}`}>{Math.round((running / total) * 100)}%</span>
          </div>
        );
      })}
    </div>
  );
}

/** Where planned production time went: availability, performance and quality losses down to fully productive time. */
export function Waterfall({ f }: { f: OeeFigures }) {
  const { t } = useTranslation();
  const planned = f.plannedMinutes;
  if (planned <= 0) return <div className="chart-empty">{t('prod.noPlanned', 'No planned production time in this period.')}</div>;
  const availabilityLoss = Math.max(0, planned - f.runMinutes);
  const performanceLoss = Math.max(0, f.runMinutes - f.idealMinutes);
  const qualityLoss = Math.max(0, f.idealMinutes - f.idealGoodMinutes);
  const productive = Math.max(0, f.idealGoodMinutes);
  const steps = [
    { key: 'planned', label: t('prod.wf.planned', 'Planned production time'), value: planned, from: 0, kind: 'total' },
    { key: 'avail', label: t('prod.wf.availability', 'Availability loss (stops)'), value: availabilityLoss, from: planned - availabilityLoss, kind: 'loss' },
    { key: 'perf', label: t('prod.wf.performance', 'Performance loss (slow cycles, minor stops)'), value: performanceLoss, from: planned - availabilityLoss - performanceLoss, kind: 'loss' },
    { key: 'qual', label: t('prod.wf.quality', 'Quality loss (rejects)'), value: qualityLoss, from: productive, kind: 'loss' },
    { key: 'good', label: t('prod.wf.productive', 'Fully productive time'), value: productive, from: 0, kind: 'result' },
  ];
  return (
    <div className="waterfall">
      {steps.map((s) => (
        <div key={s.key} className={`wf-row wf-${s.kind}`}>
          <span className="wf-name">{s.label}</span>
          <span className="wf-track"><i style={{ left: `${(Math.max(0, s.from) / planned) * 100}%`, width: `${(s.value / planned) * 100}%` }} /></span>
          <span className="wf-val">{(s.value / 60).toFixed(1)} h <small>{Math.round((s.value / planned) * 100)}%</small></span>
        </div>
      ))}
    </div>
  );
}
