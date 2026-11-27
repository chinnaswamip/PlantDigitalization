import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { FiguresRow, OeeResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Gauge, KindBadge, num, oeeBand, pct } from '../../components/production';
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
