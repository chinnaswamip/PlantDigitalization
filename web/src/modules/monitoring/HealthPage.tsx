import { Fragment, useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { HealthRow, Heartbeat, LampSignal } from '../../api/types';
import { signalState } from './TowerTile';
import { useSession } from '../../auth/Session';
import { useMonitoringHub } from './useMonitoringHub';
import { elapsed, plantDateTime, uptimeText, localZone } from '../../util/format';

const towerOf = (r: HealthRow) => [...r.lamps].sort((a, b) => a.position - b.position);

function litLamps(r: HealthRow, t: (k: string) => string) {
  const lit = towerOf(r).filter((l) => signalState(r.state, l.signal).on);
  if (lit.length === 0) return '—';
  return lit.map((l) => <span key={l.position} className="lamp-tag"><i className={`dot dot-${l.color}`} />{t(`lampSignal.${l.signal}`)}</span>);
}

// A heartbeat carries one value per signal; show it under the lamp that gives it.
function beatValue(b: Heartbeat, signal: LampSignal): boolean | null {
  return signal === 'stopped' ? b.redOn : signal === 'warning' ? b.yellowOn : b.greenOn;
}

function signal(rssi: number | null): string {
  if (rssi == null) return '—';
  const quality = rssi >= -60 ? 'good' : rssi >= -70 ? 'fair' : 'weak';
  return `${rssi} dBm (${quality})`;
}

export function HealthPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const tz = plant?.timeZone ?? localZone;
  const [rows, setRows] = useState<HealthRow[] | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const [beats, setBeats] = useState<Heartbeat[]>([]);
  const [nowMs, setNowMs] = useState(Date.now());

  const load = useCallback(async () => {
    if (plant) setRows(await api.get<HealthRow[]>(`api/monitoring/plants/${plant.id}/health`));
  }, [plant]);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => { const id = setInterval(() => setNowMs(Date.now()), 1000); return () => clearInterval(id); }, []);
  useEffect(() => { const id = setInterval(() => void load(), 60000); return () => clearInterval(id); }, [load]);

  useMonitoringHub({
    onMachineState: (s) => setRows((list) => list?.map((r) => (r.machineId === s.machineId ? { ...r, state: s } : r)) ?? list),
    onResync: () => void load(),
  });

  const toggle = async (id: string) => {
    if (open === id) { setOpen(null); return; }
    setOpen(id);
    setBeats([]);
    setBeats(await api.get<Heartbeat[]>(`api/monitoring/machines/${id}/heartbeats?limit=25`));
  };

  if (!rows) return <div className="panel empty">{t('app.loading')}</div>;

  return (
    <div className="panel">
      <h2>{t('health.title')}</h2>
      <p className="meta">{t('health.intro')}</p>
      <div className="scroll-x">
        <table className="table">
          <thead><tr>
            <th>{t('reports.machine')}</th><th>{t('health.link')}</th><th>{t('health.lastHeartbeat')}</th><th>{t('health.age')}</th>
            <th>{t('health.beatsLastHour')}</th><th>{t('health.uptime')}</th><th>{t('health.wifi')}</th><th>{t('health.firmware')}</th>
            <th>{t('health.ip')}</th><th>{t('health.lamps')}</th><th />
          </tr></thead>
          <tbody>
            {rows.map((r) => {
              const offline = r.state.status === 'offline';
              const low = r.beatsExpectedPerHour > 0 && r.beatsLastHour < r.beatsExpectedPerHour * 0.9;
              return (
                <Fragment key={r.machineId}>
                  <tr className={offline ? 'row-offline' : ''}>
                    <td><b>{r.displayName}</b></td>
                    <td><span className={`pill pill-${offline ? 'offline' : 'running'}`}>{offline ? t('status.offline') : t('health.online')}</span></td>
                    <td>{r.state.lastHeartbeatUtc ? plantDateTime(r.state.lastHeartbeatUtc, tz) : t('health.never')}</td>
                    <td className={r.heartbeatOverdue ? 'warn-cell' : ''}>{r.state.lastHeartbeatUtc ? elapsed(r.state.lastHeartbeatUtc, nowMs) : '—'}</td>
                    <td className={low ? 'warn-cell' : ''}>{r.beatsLastHour} / {r.beatsExpectedPerHour}</td>
                    <td>{uptimeText(r.state.uptimeSeconds)}</td>
                    <td>{signal(r.state.wifiRssi)}</td>
                    <td>{r.state.firmware ?? '—'}</td>
                    <td>{r.state.ipAddress ?? '—'}</td>
                    <td className="lamp-tags">{litLamps(r, t)}</td>
                    <td><button type="button" className="btn sm ghost" onClick={() => void toggle(r.machineId)}>{open === r.machineId ? t('health.hide') : t('health.beats')}</button></td>
                  </tr>
                  {open === r.machineId ? (
                    <tr className="sub-row"><td colSpan={11}>
                      <div className="meta">{t('health.recent')}</div>
                      <table className="table compact">
                        <thead><tr><th>{t('health.received')}</th><th>{t('health.uptime')}</th><th>{t('health.wifi')}</th>
                          {towerOf(r).map((l) => <th key={l.position}><span className="lamp-tag"><i className={`dot dot-${l.color}`} />{t(`lampSignal.${l.signal}`)}</span></th>)}
                          <th>{t('health.ip')}</th></tr></thead>
                        <tbody>{beats.map((b) => (
                          <tr key={b.id}>
                            <td>{plantDateTime(b.timestampUtc, tz)}</td><td>{uptimeText(b.uptimeSeconds)}</td><td>{signal(b.wifiRssi)}</td>
                            {towerOf(r).map((l) => { const v = beatValue(b, l.signal); return <td key={l.position}>{v == null ? '—' : v ? 'ON' : 'off'}</td>; })}
                            <td>{b.ipAddress ?? '—'}</td>
                          </tr>
                        ))}</tbody>
                      </table>
                    </td></tr>
                  ) : null}
                </Fragment>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}
