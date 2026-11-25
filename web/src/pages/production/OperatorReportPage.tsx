import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { OeeFigures, OperatorReportResponse, RejectTotal } from '../../api/types';
import { useSession } from '../../auth/Session';
import { plantTime } from '../../util/format';
import { PeriodFilter, usePeriod } from './PeriodFilter';

const pct = (v: number | null | undefined) => (v == null ? '—' : `${(v * 100).toFixed(1)}%`);
const oeeOf = (f: OeeFigures) => {
  const a = f.plannedMinutes > 0.5 ? Math.min(1, f.runMinutes / f.plannedMinutes) : null;
  const p = f.runMinutes > 0.5 ? Math.min(1, f.idealMinutes / f.runMinutes) : null;
  const total = f.good + f.reject;
  const q = total > 0 ? f.good / total : null;
  return { a, p, q, oee: a != null && p != null ? a * p * (q ?? 1) : null, rejPct: total > 0 ? f.reject / total : null, vsTarget: f.targetParts > 0 ? f.good / f.targetParts : null };
};
const band = (v: number | null, good: number, mid: number) => (v == null ? '' : v >= good ? 'good' : v >= mid ? 'mid' : 'bad');

function Bars({ rows, unit }: { rows: RejectTotal[]; unit: string }) {
  const max = Math.max(1, ...rows.map((r) => r.quantity));
  return (
    <div className="mloss mt">
      {rows.slice(0, 10).map((r) => (
        <div key={r.key} className="ml-row cs-fail">
          <span>{r.label}{r.sub ? <small className="muted"> · {r.sub}</small> : null}</span>
          <span className="ml-track"><i style={{ width: `${(r.quantity / max) * 100}%`, background: 'var(--stop)' }} /></span>
          <b>{r.quantity}</b><small className="muted">{r.entries} {unit}</small>
        </div>
      ))}
    </div>
  );
}

/** Operator-wise performance from the operators' sign-ons, with the rejected parts entered against jobs. */
export function OperatorReportPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const p = usePeriod();
  const tz = p.tz;
  const [r, setR] = useState<OperatorReportResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [who, setWho] = useState('');
  const [limit, setLimit] = useState(60);

  const load = useCallback(async () => {
    if (!plant) return;
    try { setR(await api.get<OperatorReportResponse>(`api/production/plants/${plant.id}/operators/report${p.query}`)); setError(null); }
    catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
  }, [plant, p.query, t]);
  useEffect(() => { void load(); }, [load]);

  const windows = useMemo(() => (r?.windows ?? []).filter((w) => !who || w.operator === who), [r, who]);
  const total = r ? oeeOf(r.total) : null;
  const exportUrl = plant ? `api/production/plants/${plant.id}/operators/export${p.query}` : '#';

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('op.title', 'Operator report')}</h2>
            <span className="meta">{t('op.hint', 'Each operator from the machines they signed on to, shift by shift. Rejected parts are the ones entered against jobs.')}</span></div>
          <div className="toolbar no-print"><a className="btn primary" href={exportUrl} download>{t('reports.excel')}</a><button type="button" className="btn" onClick={() => window.print()}>{t('reports.print')}</button></div>
        </div>
        <PeriodFilter p={p} />
        {error ? <div className="alert error">{error}</div> : null}
        {r && total ? (
          <div className="kpi-row six mt">
            <div className="kpi"><div className="l">{t('op.kOperators', 'Operators')}</div><div className="v">{r.operators.filter((o) => !o.operator.startsWith('(')).length}</div><div className="s">{t('op.kShifts', '{{n}} machine-shifts', { n: r.windows.length })}</div></div>
            <div className="kpi c-run"><div className="l">{t('op.kGood', 'Good parts')}</div><div className="v">{r.total.good.toLocaleString('en-IN')}</div><div className="s">{t('op.kTarget', 'target {{n}}', { n: Math.round(r.total.targetParts).toLocaleString('en-IN') })}</div></div>
            <div className={`kpi ${(total.vsTarget ?? 0) >= 0.85 ? 'c-run' : 'c-warn'}`}><div className="l">{t('op.kVsTarget', 'Good vs target')}</div><div className="v">{pct(total.vsTarget)}</div><div className="s">{t('op.kVsHint', 'target from component cycle times')}</div></div>
            <div className="kpi c-stop"><div className="l">{t('op.kRejected', 'Rejected parts')}</div><div className="v">{r.total.reject.toLocaleString('en-IN')}</div><div className="s">{pct(total.rejPct)} {t('op.kOfMade', 'of parts made')}</div></div>
            <div className="kpi"><div className="l">OEE</div><div className="v">{pct(total.oee)}</div><div className="s">A {pct(total.a)} · P {pct(total.p)} · Q {pct(total.q)}</div></div>
            <div className="kpi c-warn"><div className="l">{t('op.kUntagged', 'Stops without a reason')}</div><div className="v">{r.operators.reduce((a, o) => a + o.untagged, 0)}</div><div className="s">{t('op.kUntaggedHint', '2 min or longer')}</div></div>
          </div>
        ) : null}
      </div>

      {r ? (
        <>
          <div className="panel">
            <h3>{t('op.byOperator', 'By operator')}</h3>
            <div className="meta">{t('op.byOperatorHint', 'Click an operator to see their machines and shifts below. "No operator signed on" is machine time nobody signed on to.')}</div>
            <div className="scroll-x">
              <table className="table compact mt">
                <thead><tr>
                  <th>{t('op.operator', 'Operator')}</th><th className="num">{t('op.shifts', 'Shifts')}</th><th>{t('op.machines', 'Machines')}</th>
                  <th className="num">{t('op.run', 'Run h')}</th><th className="num">{t('op.good', 'Good')}</th><th className="num">{t('op.target', 'Target')}</th><th>{t('op.vsTarget', 'Good vs target')}</th>
                  <th className="num">{t('op.rejected', 'Rejected')}</th><th className="num">{t('op.rejPct', 'Reject %')}</th>
                  <th className="num">A</th><th className="num">P</th><th className="num">Q</th><th className="num">OEE</th><th className="num">{t('op.downtime', 'Downtime')}</th><th className="num">{t('op.untagged', 'No reason')}</th>
                </tr></thead>
                <tbody>
                  {r.operators.map((o) => {
                    const x = oeeOf(o.figures);
                    return (
                      <tr key={o.operator} className={`clickable${who === o.operator ? ' cs-sel' : ''}${o.operator.startsWith('(') ? ' muted' : ''}`} onClick={() => setWho(who === o.operator ? '' : o.operator)}>
                        <td><b>{o.operator}</b></td><td className="num">{o.shifts}</td><td className="small">{o.machines.join(', ')}</td>
                        <td className="num">{(o.figures.runMinutes / 60).toFixed(1)}</td><td className="num">{o.figures.good.toLocaleString('en-IN')}</td><td className="num">{Math.round(o.figures.targetParts).toLocaleString('en-IN')}</td>
                        <td style={{ minWidth: 130 }}><span className="cs-bar"><i className="b-on" style={{ width: `${Math.min(100, (x.vsTarget ?? 0) * 100)}%`, background: (x.vsTarget ?? 0) >= 0.85 ? '#16A34A' : (x.vsTarget ?? 0) >= 0.7 ? '#F59E0B' : '#DC2626' }} /></span><span className={`small cs-pct ${band(x.vsTarget, 0.85, 0.7)}`}>{pct(x.vsTarget)}</span></td>
                        <td className={`num${o.figures.reject ? ' bad-text' : ''}`}>{o.figures.reject}</td><td className="num">{pct(x.rejPct)}</td>
                        <td className="num">{pct(x.a)}</td><td className="num">{pct(x.p)}</td><td className="num">{pct(x.q)}</td>
                        <td className={`num cs-pct ${band(x.oee, 0.75, 0.6)}`}>{pct(x.oee)}</td>
                        <td className="num">{(Math.max(0, o.figures.plannedMinutes - o.figures.runMinutes) / 60).toFixed(1)} h</td>
                        <td className={`num${o.untagged ? ' warn-text' : ''}`}>{o.untagged}</td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>

          <div className="grid-2">
            <div className="panel"><h3>{t('op.byReason', 'Rejected parts by reason')}</h3><Bars rows={r.byReason} unit={t('op.entries', 'entries')} /></div>
            <div className="panel">
              <h3>{t('op.byComponent', 'By component')}</h3><Bars rows={r.byComponent} unit={t('op.entries', 'entries')} />
              <h3 className="mt">{t('op.byMachine', 'By machine')}</h3><Bars rows={r.byMachine} unit={t('op.entries', 'entries')} />
            </div>
          </div>

          <div className="panel">
            <div className="panel-hd tight">
              <div><h3>{who ? t('op.detailFor', '{{w}}: machines and shifts', { w: who }) : t('op.detail', 'Operator on each machine and shift')}</h3>
                <div className="meta">{t('op.detailHint', 'From sign-on to the next operator or the end of the shift; newest first.')}</div></div>
              {who ? <button type="button" className="btn sm" onClick={() => setWho('')}>{t('op.showAll', 'Show all operators')}</button> : null}
            </div>
            <div className="scroll-x">
              <table className="table compact">
                <thead><tr><th>{t('op.date', 'Date')}</th><th>{t('prod.shift', 'Shift')}</th><th>{t('reports.machine')}</th><th>{t('op.operator', 'Operator')}</th><th>{t('op.time', 'Time')}</th><th>{t('op.jobs', 'Jobs')}</th>
                  <th className="num">{t('op.good', 'Good')}</th><th className="num">{t('op.target', 'Target')}</th><th className="num">{t('op.vsTarget', 'Good vs target')}</th><th className="num">{t('op.rejected', 'Rejected')}</th><th className="num">OEE</th></tr></thead>
                <tbody>
                  {windows.slice(0, limit).map((w) => {
                    const x = oeeOf(w.figures);
                    return (
                      <tr key={`${w.machineId}${w.fromUtc}`}>
                        <td className="nowrap">{plantTime(w.fromUtc, tz, { day: '2-digit', month: 'short' })}</td><td>{w.shiftCode}</td><td><b>{w.machineName}</b></td>
                        <td className={w.operator.startsWith('(') ? 'muted' : ''}>{w.operator}</td>
                        <td className="nowrap small">{plantTime(w.fromUtc, tz)}–{plantTime(w.toUtc, tz)}</td>
                        <td className="mono small">{w.orders.join(', ')}</td>
                        <td className="num">{w.figures.good}</td><td className="num">{Math.round(w.figures.targetParts)}</td>
                        <td className={`num cs-pct ${band(x.vsTarget, 0.85, 0.7)}`}>{pct(x.vsTarget)}</td>
                        <td className={`num${w.figures.reject ? ' bad-text' : ''}`}>{w.figures.reject}</td>
                        <td className={`num cs-pct ${band(x.oee, 0.75, 0.6)}`}>{pct(x.oee)}</td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            {windows.length > limit ? <button type="button" className="btn sm" onClick={() => setLimit(limit + 200)}>{t('prod.showMore', 'Show more ({{n}} more)', { n: windows.length - limit })}</button> : null}
          </div>

          <div className="panel">
            <h3>{t('op.log', 'Rejections entered')}</h3>
            <div className="scroll-x">
              <table className="table compact">
                <thead><tr><th>{t('op.entered', 'Entered')}</th><th>{t('reports.machine')}</th><th>{t('prod.shift', 'Shift')}</th><th>{t('op.job', 'Job')}</th><th>{t('op.component', 'Component')}</th><th className="num">{t('op.qty', 'Qty')}</th><th>{t('op.reason', 'Reason')}</th><th>{t('op.disp', 'Scrap / rework')}</th><th>{t('prod.by', 'By')}</th><th>{t('checks.remarks', 'Remarks / action taken')}</th></tr></thead>
                <tbody>
                  {r.rejections.slice(0, 100).map((x) => (
                    <tr key={x.id}>
                      <td className="nowrap">{plantTime(x.enteredUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</td>
                      <td><b>{x.machineName}</b></td><td>{x.shiftCode}</td><td className="mono small">{x.orderNumber ?? ''}</td><td className="small">{x.material ?? ''}</td>
                      <td className="num bad-text"><b>{x.quantity}</b></td><td className="small">{x.reasonName}</td>
                      <td className="small">{x.disposition === 'rework' ? t('jobs.rework', 'Rework') : t('jobs.scrap', 'Scrap')}</td><td className="small">{x.enteredBy}</td><td className="small">{x.remarks ?? ''}</td>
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
