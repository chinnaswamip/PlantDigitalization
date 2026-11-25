import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { MachineDetail } from '../api/types';
import { Permissions } from '../api/types';
import { useSession } from '../auth/Session';
import { duration, elapsed, plantTime } from '../util/format';
import { Apq, Gauge, HourlyChart, KindBadge, Progress, ReasonSelect, num, useProductionReference } from './production';
import { StatusPill } from './TowerTile';

/** One machine at a glance, for the operator at the machine or a supervisor on the floor. */
export function MachinePanel({ machineId, onClose }: { machineId: string; onClose: () => void }) {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const ref = useProductionReference();
  const [d, setD] = useState<MachineDetail | null>(null);
  const [saving, setSaving] = useState<string | null>(null);
  const [nowMs, setNowMs] = useState(Date.now());
  const tz = plant?.timeZone ?? 'UTC';

  const load = useCallback(async () => {
    if (!plant) return;
    setD(await api.get<MachineDetail>(`api/production/plants/${plant.id}/machines/${machineId}`));
  }, [plant, machineId]);
  useEffect(() => { void load(); const id = setInterval(() => void load(), 15000); return () => clearInterval(id); }, [load]);
  useEffect(() => { const id = setInterval(() => setNowMs(Date.now()), 1000); return () => clearInterval(id); }, []);
  useEffect(() => { const k = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); }; window.addEventListener('keydown', k); return () => window.removeEventListener('keydown', k); }, [onClose]);

  const tag = async (startUtc: string, reasonCode: string) => {
    if (!plant) return;
    setSaving(startUtc);
    try {
      await api.post(`api/production/plants/${plant.id}/downtime`, { machineId, stopStartUtc: startUtc, reasonCode, comment: null });
      await load();
    } finally { setSaving(null); }
  };

  const threshold = ref?.reasonThresholdMinutes ?? 2;
  return (
    <div className="drawer-back" onClick={onClose}>
      <aside className="drawer" onClick={(e) => e.stopPropagation()} aria-label={d?.machine.displayName}>
        {!d ? <div className="empty">{t('app.loading')}</div> : (
          <>
            <div className="drawer-hd">
              <div>
                <h2>{d.machine.displayName} <StatusPill status={d.status} /> <small className="mono">{elapsed(d.statusSinceUtc, nowMs)}</small></h2>
                <div className="meta">{d.machine.process} · {d.machine.model} · <KindBadge kind={d.machine.kind} /></div>
                <div className="meta">{t('prod.signal', 'Signals')}: {d.machine.signalSource} · {t('prod.workCenter', 'SAP work centre')} <b>{d.machine.workCenter}</b></div>
              </div>
              <button type="button" className="btn ghost" onClick={onClose}>{t('app.close')}</button>
            </div>

            <div className="drawer-grid">
              <div className="panel">
                <h3>{t('prod.currentOrder', 'Current SAP order')}</h3>
                {d.order ? (
                  <>
                    <div className="order-line"><b className="mono">{d.order.orderNumber}</b> · {d.order.material} · {d.order.materialDescription}</div>
                    <Progress value={d.order.produced} total={d.order.plannedQuantity} label={t('prod.goodOfPlanned', 'Good parts of the planned quantity')} />
                    <div className="meta">{t('prod.cycle', 'Cycle time')} {d.order.standardCycleSeconds.toFixed(0)} s <span className="muted">({d.order.cycleSource === 'component' ? t('prod.src.component', 'component on this machine') : d.order.cycleSource === 'routing' ? t('prod.src.routing', 'SAP routing') : t('prod.src.machine', 'machine default')})</span> · {t('prod.startedAt', 'started')} {plantTime(d.order.actualStartUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</div>
                  </>
                ) : <div className="muted">{t('prod.noOrder', 'No order running.')}</div>}
                {d.nextOrders.length > 0 ? <div className="meta">{t('prod.next', 'Next')}: {d.nextOrders.map((o) => `${o.orderNumber} (${o.material}, ${num(o.plannedQuantity)})`).join(' · ')}</div> : null}
              </div>
              <div className="panel">
                <h3>{d.shift?.name ?? t('prod.shift', 'Shift')} · {t('prod.soFar', 'so far')}</h3>
                <div className="gauge-row">
                  <Gauge value={d.figures.oee} label="OEE" size={96} />
                  <div className="grow">
                    <Apq f={d.figures} />
                    <div className="meta">{t('prod.goodParts', 'Good')} <b>{num(d.figures.good)}</b> · {t('prod.rejects', 'Rejects')} <b>{num(d.figures.reject)}</b> · {t('prod.target', 'Target')} <b>{num(d.figures.targetParts)}</b></div>
                    <div className="meta">{t('prod.run', 'Run')} {duration(d.figures.runMinutes)} · {t('prod.downtime', 'Downtime')} {duration(d.figures.downtimeMinutes)}</div>
                  </div>
                </div>
              </div>
            </div>

            <div className="panel">
              <h3>{t('prod.hourly', 'Output by hour')}</h3>
              <HourlyChart hours={d.hours} tz={tz} nowUtc={new Date(nowMs).toISOString()} />
            </div>

            <div className="panel">
              <h3>{t('prod.recentStops', 'Recent stops')}</h3>
              <div className="meta">{t('prod.recentStopsHint', 'Stops of {{n}} minutes or more need a reason. The operator picks it here or on the Downtime page.', { n: threshold })}</div>
              <table className="table compact">
                <thead><tr><th>{t('prod.when', 'When')}</th><th className="num">{t('prod.length', 'Length')}</th><th>{t('prod.reason', 'Reason')}</th><th>{t('prod.by', 'By')}</th></tr></thead>
                <tbody>
                  {d.stops.map((s) => (
                    <tr key={s.startUtc} className={!s.reasonCode && s.minutes >= threshold ? 'needs-reason' : ''}>
                      <td>{plantTime(s.startUtc, tz)}{s.shiftCode ? <small className="muted"> · {s.shiftCode}</small> : null}</td>
                      <td className="num">{s.ongoing ? <span className="pill pill-stopped">{t('prod.now', 'now')}</span> : duration(s.minutes)}</td>
                      <td>
                        {s.minutes < threshold && !s.reasonCode ? <span className="muted">{t('prod.minor', 'Minor stop')}</span>
                          : can(Permissions.DowntimeEdit) && ref ? <ReasonSelect reasons={ref.reasons} value={s.reasonCode} disabled={saving === s.startUtc} onChange={(code) => void tag(s.startUtc, code)} />
                          : s.reasonName ?? <span className="warn-text">{t('prod.notEntered', 'Not entered')}</span>}
                        {s.comment ? <div className="sub muted">{s.comment}</div> : null}
                      </td>
                      <td className="small">{s.enteredBy ?? ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
      </aside>
    </div>
  );
}
