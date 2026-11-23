import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { DowntimeResponse, StopRow } from '../../api/types';
import { Permissions } from '../../api/types';
import { useSession } from '../../auth/Session';
import { KindBadge, ReasonPareto, ReasonSelect, useProductionReference } from '../../components/production';
import { duration, plantTime } from '../../util/format';
import { PeriodFilter, usePeriod } from './PeriodFilter';

/** Every stop with its reason: the Pareto of causes, by category and machine, and the list operators complete. */
export function DowntimePage() {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const ref = useProductionReference();
  const p = usePeriod();
  const [r, setR] = useState<DowntimeResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState<string | null>(null);
  const [onlyOpen, setOnlyOpen] = useState(p.params.get('untagged') === '1');
  const [reasonFilter, setReasonFilter] = useState<string>('');
  const [limit, setLimit] = useState(100);
  const tz = p.tz;
  const threshold = ref?.reasonThresholdMinutes ?? 2;

  const load = useCallback(async () => {
    if (!plant) return;
    try { setR(await api.get<DowntimeResponse>(`api/production/plants/${plant.id}/downtime${p.query}`)); setError(null); }
    catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
  }, [plant, p.query, t]);
  useEffect(() => { void load(); }, [load]);

  const tag = async (s: StopRow, reasonCode: string) => {
    if (!plant) return;
    setSaving(`${s.machineId}${s.startUtc}`);
    try {
      await api.post(`api/production/plants/${plant.id}/downtime`, { machineId: s.machineId, stopStartUtc: s.startUtc, reasonCode, comment: null });
      const reason = ref?.reasons.find((x) => x.code === reasonCode);
      setR((cur) => cur && {
        ...cur,
        untagged: s.reasonCode ? cur.untagged : Math.max(0, cur.untagged - 1),
        stops: cur.stops.map((x) => x.machineId === s.machineId && x.startUtc === s.startUtc
          ? { ...x, reasonCode, reasonName: reason?.name ?? reasonCode, category: reason?.category ?? null, isPlanned: reason?.isPlanned ?? false } : x),
      });
    } finally { setSaving(null); }
  };

  const stops = useMemo(() => (r?.stops ?? []).filter((s) =>
    (!onlyOpen || (!s.reasonCode && s.minutes >= threshold)) &&
    (!reasonFilter || (reasonFilter === 'minor' ? !s.reasonCode && s.minutes < threshold : reasonFilter === 'unassigned' ? !s.reasonCode && s.minutes >= threshold : s.reasonCode === reasonFilter))), [r, onlyOpen, reasonFilter, threshold]);
  const total = r ? r.reasons.reduce((a, x) => a + x.minutes, 0) : 0;
  const maxMachine = Math.max(1, ...(r?.machines ?? []).map((m) => m.minutes));

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('prod.downtimeTitle', 'Downtime and reasons')}</h2>
            <span className="meta">{r ? t('prod.downtimeMeta', '{{stops}} stops · {{time}} stopped · {{open}} need a reason', { stops: r.stops.length, time: duration(total), open: r.untagged }) : t('app.loading')}</span></div>
        </div>
        <PeriodFilter p={p} />
        {error ? <div className="alert error">{error}</div> : null}
        {r ? (
          <div className="kpi-row">
            <div className="kpi c-stop"><div className="l">{t('prod.stoppedTime', 'Stopped time')}</div><div className="v">{(r.stoppedMinutes / 60).toFixed(1)} h</div><div className="s">{t('prod.stopsCount', '{{n}} stops', { n: r.stops.length })}</div></div>
            <div className="kpi c-warn"><div className="l">{t('prod.withoutReason', 'Without a reason')}</div><div className="v">{r.untagged}</div><div className="s">{t('prod.withoutReasonHint', 'stops of {{n}} min or more', { n: threshold })}</div></div>
            <div className="kpi"><div className="l">{t('prod.idleTime', 'Idle (no lamp lit)')}</div><div className="v">{(r.idleMinutes / 60).toFixed(1)} h</div><div className="s">{t('prod.idleHint', 'machine on, not running')}</div></div>
            <div className="kpi"><div className="l">{t('prod.offlineTime', 'Not reporting')}</div><div className="v">{(r.offlineMinutes / 60).toFixed(1)} h</div><div className="s">{t('prod.offlineHint', 'network or power to the panel')}</div></div>
          </div>
        ) : null}
      </div>

      {r ? (
        <>
          <div className="grid-2">
            <div className="panel"><h3>{t('prod.reasonsTitle', 'Downtime by reason')}</h3><div className="meta">{t('prod.reasonsHint', 'Longest first; the red percentages make up 80% of the loss.')}</div><ReasonPareto reasons={r.reasons} limit={12} /></div>
            <div className="panel">
              <h3>{t('prod.byCategory', 'By category')}</h3>
              <div className="cat-bar">{r.categories.map((c) => <i key={c.code} style={{ width: `${(c.minutes / Math.max(1, total)) * 100}%`, background: c.color }} title={`${c.name}: ${duration(c.minutes)}`} />)}</div>
              <div className="cat-legend">{r.categories.map((c) => <span key={c.code}><i style={{ background: c.color }} />{c.name} <b>{Math.round((c.minutes / Math.max(1, total)) * 100)}%</b> <small>{duration(c.minutes)}</small></span>)}</div>
              <h3 className="mt">{t('prod.byMachineLoss', 'By machine')}</h3>
              <div className="mloss">
                {r.machines.slice(0, 10).map((m) => (
                  <div key={m.machineId} className="ml-row">
                    <span>{m.displayName}</span><span className="ml-track"><i style={{ width: `${(m.minutes / maxMachine) * 100}%` }} /></span>
                    <b>{duration(m.minutes)}</b><small className={m.untagged ? 'warn-text' : 'muted'}>{m.untagged ? t('prod.openN', '{{n}} open', { n: m.untagged }) : `${m.count}×`}</small>
                  </div>
                ))}
              </div>
            </div>
          </div>

          <div className="panel">
            <div className="panel-hd tight">
              <div><h3>{t('prod.stopLog', 'Stop log')}</h3><div className="meta">{can(Permissions.DowntimeEdit) ? t('prod.stopLogEdit', 'Pick a reason to record it; every change is kept in the audit log.') : t('prod.stopLogView', 'Reasons are recorded by operators and supervisors.')}</div></div>
              <div className="chips">
                <label className="check"><input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} />{t('prod.onlyOpen', 'Only stops without a reason')}</label>
                <select value={reasonFilter} onChange={(e) => setReasonFilter(e.target.value)}>
                  <option value="">{t('prod.allReasons', 'All reasons')}</option>
                  {r.reasons.map((x) => <option key={x.code} value={x.code}>{x.name} ({x.count})</option>)}
                </select>
              </div>
            </div>
            <div className="scroll-x">
              <table className="table compact">
                <thead><tr>
                  <th>{t('reports.machine')}</th><th>{t('prod.shift', 'Shift')}</th><th>{t('reports.stoppedAt')}</th><th>{t('reports.restartedAt')}</th>
                  <th className="num">{t('prod.length', 'Length')}</th><th>{t('prod.reason', 'Reason')}</th><th>{t('prod.order', 'SAP order')}</th><th>{t('prod.by', 'By')}</th>
                </tr></thead>
                <tbody>
                  {stops.slice(0, limit).map((s) => (
                    <tr key={`${s.machineId}${s.startUtc}`} className={!s.reasonCode && s.minutes >= threshold ? 'needs-reason' : ''}>
                      <td><b>{s.displayName}</b> <KindBadge kind={s.kind} /></td>
                      <td>{s.shiftCode ?? ''}</td>
                      <td className="nowrap">{plantTime(s.startUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</td>
                      <td className="nowrap">{s.ongoing ? <span className="pill pill-stopped">{t('reports.stillStopped')}</span> : plantTime(s.endUtc, tz)}</td>
                      <td className="num">{duration(s.minutes)}</td>
                      <td style={{ minWidth: 260 }}>
                        {!s.reasonCode && s.minutes < threshold ? <span className="muted">{t('prod.minor', 'Minor stop')}</span>
                          : can(Permissions.DowntimeEdit) && ref ? <ReasonSelect reasons={ref.reasons} value={s.reasonCode} disabled={saving === `${s.machineId}${s.startUtc}`} onChange={(code) => void tag(s, code)} />
                          : s.reasonName ?? <span className="warn-text">{t('prod.notEntered', 'Not entered')}</span>}
                        {s.comment ? <div className="sub muted">{s.comment}</div> : null}
                      </td>
                      <td className="mono small">{s.orderNumber ?? ''}</td>
                      <td className="small">{s.enteredBy ?? ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {stops.length > limit ? <button type="button" className="btn sm" onClick={() => setLimit(limit + 200)}>{t('prod.showMore', 'Show more ({{n}} more)', { n: stops.length - limit })}</button> : null}
          </div>
        </>
      ) : null}
    </div>
  );
}
