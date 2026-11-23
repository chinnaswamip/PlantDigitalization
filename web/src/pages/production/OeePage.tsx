import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { FiguresRow, OeeFigures, OeeResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Apq, Gauge, KindBadge, ReasonPareto, Waterfall, num, oeeBand, pct } from '../../components/production';
import { duration } from '../../util/format';
import { PeriodFilter, usePeriod } from './PeriodFilter';

function Delta({ now, before }: { now: number | null; before: number | null }) {
  if (now === null || before === null) return <div className="delta flat">&nbsp;</div>;
  const d = (now - before) * 100;
  if (Math.abs(d) < 0.05) return <div className="delta flat">= 0.0 pts</div>;
  return <div className={`delta ${d > 0 ? 'good' : 'bad'}`}>{d > 0 ? '▲' : '▼'} {Math.abs(d).toFixed(1)} pts</div>;
}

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

function weakest(f: OeeFigures, t: (k: string, d: string) => string): string {
  const list: [string, number | null][] = [[t('prod.availability', 'Availability'), f.availability], [t('prod.performance', 'Performance'), f.performance], [t('prod.quality', 'Quality'), f.quality]];
  const w = list.filter((x) => x[1] !== null).sort((a, b) => (a[1] as number) - (b[1] as number))[0];
  return w ? w[0] : '—';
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
              <div><Gauge value={s.oee} label="OEE" size={150} /><Delta now={s.oee} before={r.previous.oee} /></div>
              <div><Gauge value={s.availability} label={t('prod.availability', 'Availability')} /><Delta now={s.availability} before={r.previous.availability} /></div>
              <div><Gauge value={s.performance} label={t('prod.performance', 'Performance')} /><Delta now={s.performance} before={r.previous.performance} /></div>
              <div><Gauge value={s.quality} label={t('prod.quality', 'Quality')} /><Delta now={s.quality} before={r.previous.quality} /></div>
            </div>
            <div className="oee-facts">
              <div><span>{t('prod.goodParts', 'Good')}</span><b>{num(s.good)}</b></div>
              <div><span>{t('prod.rejects', 'Rejects')}</span><b>{num(s.reject)}</b></div>
              <div><span>{t('prod.target', 'Target')}</span><b>{num(s.targetParts)}</b></div>
              <div><span>{t('prod.runTime', 'Run time')}</span><b>{(s.runMinutes / 60).toFixed(0)} h</b></div>
              <div><span>{t('prod.downtime', 'Downtime')}</span><b>{(s.downtimeMinutes / 60).toFixed(0)} h</b></div>
              <div><span>{t('prod.biggestLoss', 'Weakest factor')}</span><b>{weakest(s, t)}</b></div>
            </div>
          </div>
        ) : null}
        {r ? <div className="kpi-foot"><span>{t('prod.vsPrevious', 'Arrows compare with the previous period of the same length.')}</span><span>{t('prod.worldClass', 'World-class OEE is 85% (A 90% · P 95% · Q 99.9%).')}</span></div> : null}
      </div>

      {r && s ? (
        <>
          <div className="grid-2">
            <div className="panel"><h3>{t('prod.lossesTitle', 'Where planned time goes')}</h3><div className="meta">{t('prod.lossesHint', 'The six big losses grouped into OEE\'s three factors, in machine-hours.')}</div><Waterfall f={s} /></div>
            <div className="panel"><h3>{t('prod.reasonsTitle', 'Downtime by reason')}</h3><div className="meta">{t('prod.reasonsHint', 'Longest first; the red percentages make up 80% of the loss.')}</div><ReasonPareto reasons={r.reasons} limit={9} /></div>
          </div>

          <div className="grid-2">
            <div className="panel"><h3>{t('prod.byDay', 'OEE by day')}</h3><OeeBars rows={r.days} labelWidth={70} /></div>
            <div className="panel">
              <h3>{t('prod.byShift', 'OEE by shift')}</h3><OeeBars rows={r.shifts} labelWidth={170} />
              <h3 className="mt">{t('prod.byKind', 'CNC and conventional machines')}</h3><OeeBars rows={r.kinds} labelWidth={170} />
            </div>
          </div>

          <div className="panel">
            <h3>{t('prod.byMachine', 'OEE by machine')}</h3>
            <div className="meta">{t('prod.byMachineHint', 'Lowest OEE first. Target uses the standard cycle time of the SAP routing for the order that was running.')}</div>
            <div className="scroll-x">
              <table className="table">
                <thead><tr>
                  <th>{t('reports.machine')}</th><th>OEE</th><th>A · P · Q</th>
                  <th className="num">{t('prod.goodParts', 'Good')}</th><th className="num">{t('prod.rejects', 'Rejects')}</th><th className="num">{t('prod.target', 'Target')}</th>
                  <th className="num">{t('prod.runTime', 'Run time')}</th><th className="num">{t('prod.downtime', 'Downtime')}</th><th className="num">{t('prod.plannedStops', 'Planned stops')}</th>
                </tr></thead>
                <tbody>
                  {machines.map((m) => (
                    <tr key={m.machine.machineId}>
                      <td><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /><div className="sub">{m.machine.process} · {m.machine.workCenter}</div></td>
                      <td><span className={`oee-pill ${oeeBand(m.figures.oee)}`}>{pct(m.figures.oee)}</span></td>
                      <td style={{ minWidth: 200 }}><Apq f={m.figures} compact /></td>
                      <td className="num">{num(m.figures.good)}</td>
                      <td className="num">{num(m.figures.reject)}</td>
                      <td className="num">{num(m.figures.targetParts)}</td>
                      <td className="num">{duration(m.figures.runMinutes)}</td>
                      <td className="num">{duration(m.figures.downtimeMinutes)}</td>
                      <td className="num">{duration(m.figures.plannedStopMinutes)}</td>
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
