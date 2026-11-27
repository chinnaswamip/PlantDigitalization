import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { FiguresRow, OeeFigures, OeeResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Gauge, KindBadge, gaugePct, num, oeeBand, pct } from '../../components/production';
import { duration } from '../../util/format';
import { PeriodFilter, usePeriod } from './PeriodFilter';

/** OEE bars for a set of rows (days, shifts, machine types), with the factor that is weakest highlighted. */
function OeeBars({ rows, labelWidth = 110 }: { rows: FiguresRow[]; labelWidth?: number }) {
  return (
    <div className="oee-bars">
      {rows.map((r) => (
        <div key={r.key} className="ob-row" style={{ gridTemplateColumns: `${labelWidth}px 1fr 60px` }}>
          <span className="ob-name">{r.label}</span>
          <span className="ob-track"><i className={oeeBand(r.figures.oee)} style={{ width: `${(r.figures.oee ?? 0) * 100}%` }} /></span>
          <b>{pct(r.figures.oee)}</b>
        </div>
      ))}
    </div>
  );
}

const h = (minutes: number) => `${(minutes / 60).toLocaleString('en-IN', { minimumFractionDigits: 1, maximumFractionDigits: 1 })} h`;

/**
 * The formulas, filled in with this period's own figures. Every result is the value the dials above show
 * (same figures, same rounding), so a customer can follow each number to where it comes from.
 */
function OeeFormulas({ f }: { f: OeeFigures }) {
  const { t } = useTranslation();
  const capped = (v: number) => v > 1;
  const rawA = f.plannedMinutes > 0 ? f.runMinutes / f.plannedMinutes : null;
  const rawP = f.runMinutes > 0 ? f.idealMinutes / f.runMinutes : null;
  const rows = [
    {
      name: t('prod.fPlanned', 'Planned production time'),
      rule: t('prod.fPlannedRule', 'Shift time − planned breaks − planned stops (preventive maintenance, no plan, meetings)'),
      calc: `${h(f.elapsedMinutes)} − ${h(f.breakMinutes)} − ${h(f.plannedStopMinutes)}`,
      result: h(f.plannedMinutes),
    },
    {
      name: t('prod.availability', 'Availability'),
      rule: t('prod.fARule', 'Run time ÷ Planned production time'),
      calc: `${h(f.runMinutes)} ÷ ${h(f.plannedMinutes)}`,
      result: gaugePct(f.availability),
      note: rawA !== null && capped(rawA) ? t('prod.fCap', 'capped at 100%') : null,
    },
    {
      name: t('prod.performance', 'Performance'),
      rule: t('prod.fPRule', 'Standard time for the parts made ÷ Run time. Standard time = each part × the cycle time of its component on that machine.'),
      calc: `${h(f.idealMinutes)} ÷ ${h(f.runMinutes)}   (${num(f.good + f.reject)} ${t('prod.fParts', 'parts')})`,
      result: gaugePct(f.performance),
      note: rawP !== null && capped(rawP) ? t('prod.fCap', 'capped at 100%') : null,
    },
    {
      name: t('prod.quality', 'Quality'),
      rule: t('prod.fQRule', 'Good parts ÷ All parts made (good + rejected)'),
      calc: `${num(f.good)} ÷ (${num(f.good)} + ${num(f.reject)}) = ${num(f.good)} ÷ ${num(f.good + f.reject)}`,
      result: gaugePct(f.quality),
    },
    {
      name: 'OEE',
      rule: t('prod.fOeeRule', 'Availability × Performance × Quality'),
      calc: `${gaugePct(f.availability)} × ${gaugePct(f.performance)} × ${gaugePct(f.quality)}`,
      result: gaugePct(f.oee),
      strong: true,
    },
    {
      name: t('prod.target', 'Target'),
      rule: t('prod.fTargetRule', 'Planned production time ÷ cycle time of the component running (added up machine by machine)'),
      calc: `${h(f.plannedMinutes)} ${t('prod.fOver', 'over the cycle times')}`,
      result: `${num(f.targetParts)} ${t('prod.fParts', 'parts')}`,
    },
  ];
  return (
    <div className="panel">
      <h3>{t('prod.fTitle', 'How these numbers are worked out')}</h3>
      <div className="meta">{t('prod.fHint', 'The formulas with the figures of the period, shifts and machines selected above. Each result is the value shown on the dials.')}</div>
      <table className="table compact mt oee-formulas">
        <thead><tr><th>{t('prod.fMeasure', 'Measure')}</th><th>{t('prod.fFormula', 'Formula')}</th><th>{t('prod.fFigures', 'With this period\'s figures')}</th><th className="num">{t('prod.fResult', 'Result')}</th></tr></thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.name} className={r.strong ? 'strong' : ''}>
              <td><b>{r.name}</b></td>
              <td className="small">{r.rule}</td>
              <td className="mono small">{r.calc}{r.note ? <div className="muted">{r.note}</div> : null}</td>
              <td className="num"><b>{r.result}</b></td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="meta mt">{t('prod.fRound', 'Percentages are shown to one decimal. The multiplication uses the exact values, so multiplying the rounded figures by hand can differ by 0.1 in the last place.')}</div>
    </div>
  );
}

export function OeePage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const p = usePeriod();
  const [r, setR] = useState<OeeResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    if (!plant) return;
    let live = true;
    setLoading(true);
    api.get<OeeResponse>(`api/production/plants/${plant.id}/oee${p.query}`)
      .then((x) => { if (live) { setR(x); setError(null); } })
      .catch((e) => { if (live) setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; };
  }, [plant, p.query, t]);

  const machines = useMemo(() => [...(r?.machines ?? [])].sort((a, b) => (a.figures.oee ?? 2) - (b.figures.oee ?? 2)), [r]);
  const s = r?.summary;
  const exportUrl = plant ? `api/production/plants/${plant.id}/oee/export${p.query}` : '#';

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('prod.oeeTitle', 'OEE analysis')}</h2><span className="meta">{loading ? t('app.loading') : t('prod.oeeHint', 'Availability × Performance × Quality, from machine signals, part counts and SAP standard times')}</span></div>
          <div className="toolbar"><a className="btn primary" href={exportUrl} download>{t('reports.excel')}</a><button type="button" className="btn" onClick={() => window.print()}>{t('reports.print')}</button></div>
        </div>
        <PeriodFilter p={p} />
        {error ? <div className="alert error">{error}</div> : null}
        {s && r ? (
          <div className="oee-head">
            <div className="gauges">
              <div><Gauge value={s.oee} label="OEE" size={150} /></div>
              <div><Gauge value={s.availability} label={t('prod.availability', 'Availability')} /><div className="sub center">{t('prod.aPlain', 'was it running?')}</div></div>
              <div><Gauge value={s.performance} label={t('prod.performance', 'Performance')} /><div className="sub center">{t('prod.pPlain', 'at full speed?')}</div></div>
              <div><Gauge value={s.quality} label={t('prod.quality', 'Quality')} /><div className="sub center">{t('prod.qPlain', 'were the parts good?')}</div></div>
            </div>
            <div className="oee-facts">
              <div><span>{t('prod.goodParts', 'Good')}</span><b>{num(s.good)}</b></div>
              <div><span>{t('prod.rejects', 'Rejects')}</span><b>{num(s.reject)}</b></div>
              <div><span>{t('prod.target', 'Target')}</span><b>{num(s.targetParts)}</b></div>
              <div><span>{t('prod.runTime', 'Run time')}</span><b>{(s.runMinutes / 60).toFixed(0)} h</b></div>
              <div><span>{t('prod.downtime', 'Downtime')}</span><b>{(s.downtimeMinutes / 60).toFixed(0)} h</b></div>
              <div><span>{t('prod.vsTarget', 'Good vs target')}</span><b>{s.targetParts > 0 ? `${Math.round((s.good / s.targetParts) * 100)}%` : '—'}</b></div>
            </div>
          </div>
        ) : null}
        {r ? <div className="kpi-foot"><span>{t('prod.oeeRule', 'OEE = Availability × Performance × Quality. Target = planned time ÷ cycle time of the component.')}</span><span>{t('prod.worldClass', 'World-class OEE is 85% (A 90% · P 95% · Q 99.9%).')}</span></div> : null}
      </div>

      {r && s ? (
        <>
          <OeeFormulas f={s} />
          <div className="grid-2">
            <div className="panel"><h3>{t('prod.byDay', 'OEE by day')}</h3><OeeBars rows={r.days} labelWidth={70} /></div>
            <div className="panel">
              <h3>{t('prod.byShift', 'OEE by shift')}</h3><OeeBars rows={r.shifts} labelWidth={170} />
              <h3 className="mt">{t('prod.byKind', 'CNC and conventional machines')}</h3><OeeBars rows={r.kinds} labelWidth={170} />
            </div>
          </div>

          <div className="panel">
            <h3>{t('prod.byMachine', 'OEE by machine')}</h3>
            <div className="meta">{t('prod.byMachineHint', 'Lowest OEE first. Target uses the cycle time of the component that was running on each machine.')}</div>
            <div className="scroll-x">
              <table className="table">
                <thead><tr>
                  <th>{t('reports.machine')}</th><th>OEE</th>
                  <th className="num">{t('prod.goodParts', 'Good')}</th><th className="num">{t('prod.target', 'Target')}</th><th className="num">{t('prod.vsTarget', 'Good vs target')}</th><th className="num">{t('prod.rejects', 'Rejects')}</th>
                  <th className="num">{t('prod.runTime', 'Run time')}</th><th className="num">{t('prod.downtime', 'Downtime')}</th>
                </tr></thead>
                <tbody>
                  {machines.map((m) => (
                    <tr key={m.machine.machineId}>
                      <td><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /><div className="sub">{m.machine.process} · {m.machine.workCenter}</div></td>
                      <td><span className={`oee-pill ${oeeBand(m.figures.oee)}`}>{pct(m.figures.oee)}</span></td>
                      <td className="num">{num(m.figures.good)}</td>
                      <td className="num">{num(m.figures.targetParts)}</td>
                      <td className="num">{m.figures.targetParts > 0 ? `${Math.round((m.figures.good / m.figures.targetParts) * 100)}%` : '—'}</td>
                      <td className="num">{num(m.figures.reject)}</td>
                      <td className="num">{duration(m.figures.runMinutes)}</td>
                      <td className="num">{duration(m.figures.downtimeMinutes)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </>
      ) : null}
    </div>
  );
}
