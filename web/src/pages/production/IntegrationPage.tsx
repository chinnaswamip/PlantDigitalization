import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { IntegrationRun, IntegrationStatus } from '../../api/types';
import { useSession } from '../../auth/Session';
import { num } from '../../components/production';
import { duration, plantTime } from '../../util/format';

/** The SAP S/4HANA exchange: what is connected, what moved and when, and anything SAP rejected. */
export function IntegrationPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [s, setS] = useState<IntegrationStatus | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [last, setLast] = useState<IntegrationRun | null>(null);
  const tz = plant?.timeZone ?? 'UTC';
  const dt = (v: string | null) => plantTime(v, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false });

  const load = useCallback(async () => {
    if (!plant) return;
    setS(await api.get<IntegrationStatus>(`api/production/plants/${plant.id}/integration`));
  }, [plant]);
  useEffect(() => { void load(); const id = setInterval(() => void load(), 20000); return () => clearInterval(id); }, [load]);

  const run = async (what: 'pull' | 'post') => {
    if (!plant) return;
    setBusy(what);
    try { setLast(await api.post<IntegrationRun>(`api/production/plants/${plant.id}/integration/${what}`)); await load(); }
    finally { setBusy(null); }
  };

  if (!s) return <div className="panel empty">{t('app.loading')}</div>;
  const c = s.connection;
  const lastOk = (kind: string) => s.runs.find((r) => r.kind === kind && r.status !== 'failed');

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('prod.sapTitle', 'SAP S/4HANA integration')}</h2>
            <span className={`pill ${c.enabled ? 'pill-running' : 'pill-idle'}`}>{c.enabled ? t('prod.connected', 'Connected') : t('prod.disabled', 'Disabled')}</span></div>
          <div className="toolbar">
            <button type="button" className="btn primary" disabled={!!busy} onClick={() => void run('pull')}>{busy === 'pull' ? t('app.loading') : t('prod.pullNow', 'Pull production orders now')}</button>
            <button type="button" className="btn" disabled={!!busy} onClick={() => void run('post')}>{busy === 'post' ? t('app.loading') : t('prod.postNow', 'Post confirmations now')}</button>
          </div>
        </div>
        {last ? <div className={`alert ${last.status === 'failed' ? 'error' : 'ok'}`}>{last.message}</div> : null}

        <div className="sap-flow">
          <div className="sap-box sap">
            <b>{c.systemName}</b>
            <span>{t('prod.sapPlant', 'Plant')} {c.plant} · {t('prod.client', 'client')} {c.client}</span>
            <span className="mono small">{c.host}</span>
            <span className="small">{t('prod.commUser', 'Communication user')}: <span className="mono">{c.user}</span></span>
          </div>
          <div className="sap-arrows">
            {c.apis.map((a) => (
              <div key={a.path} className="sap-arrow">
                <b>{a.direction}</b><span>{a.name}</span><code>{a.path}</code>
              </div>
            ))}
            <div className="small muted">{t('prod.sapAuth', 'OData V2 over HTTPS · basic authentication of the communication arrangement · CSRF token on every post')}</div>
          </div>
          <div className="sap-box plant">
            <b>{t('prod.platform', 'Tracium Plant Digitalization')}</b>
            <span>{t('prod.orderEvery', 'Orders read every {{n}} min', { n: c.orderSyncMinutes })}</span>
            <span>{t('prod.confEvery', 'Shift confirmations posted every {{n}} min', { n: c.confirmationMinutes })}</span>
            <span>{t('prod.wcMapped', '{{n}} work centres mapped to machines', { n: s.stats.workCenters })}</span>
          </div>
        </div>

        <div className="kpi-row six">
          <div className="kpi"><div className="l">{t('prod.ordersAll', 'Orders received')}</div><div className="v">{num(s.stats.orders)}</div><div className="s">{t('prod.lastPull', 'last read')} {dt(lastOk('orders-pull')?.startedUtc ?? null)}</div></div>
          <div className="kpi"><div className="l">{t('prod.orderStatus.released', 'Released, not started')}</div><div className="v">{s.stats.released}</div><div className="s">{t('prod.queue', 'queue on the floor')}</div></div>
          <div className="kpi c-run"><div className="l">{t('prod.orderStatus.running', 'In production')}</div><div className="v">{s.stats.running}</div><div className="s">{t('prod.oneEach', 'one per machine')}</div></div>
          <div className="kpi c-run"><div className="l">{t('prod.posted', 'Confirmations posted')}</div><div className="v">{num(s.stats.posted)}</div><div className="s">{t('prod.lastPost', 'last post')} {dt(lastOk('confirmations-post')?.startedUtc ?? null)}</div></div>
          <div className={`kpi ${s.stats.pending ? 'c-warn' : ''}`}><div className="l">{t('prod.pending', 'Waiting or rejected')}</div><div className="v">{s.stats.pending}</div><div className="s">{t('prod.retried', 'retried automatically')}</div></div>
          <div className="kpi"><div className="l">{t('prod.whatIsSent', 'Sent per confirmation')}</div><div className="v small-v">{t('prod.sentList', 'Yield · scrap · machine time')}</div><div className="s">{t('prod.finalFlag', 'final confirmation when the order completes')}</div></div>
        </div>
      </div>

      <div className="panel">
        <h3>{t('prod.confirmations', 'Production order confirmations')}</h3>
        <div className="meta">{t('prod.confirmationsHint', 'One per machine, order and shift, created when the shift ends from the counted parts and the recorded run time.')}</div>
        <div className="scroll-x">
          <table className="table compact">
            <thead><tr>
              <th>{t('prod.order', 'SAP order')}</th><th>{t('reports.machine')}</th><th>{t('prod.window', 'Shift window')}</th>
              <th className="num">{t('prod.yield', 'Yield')}</th><th className="num">{t('prod.scrap', 'Scrap')}</th><th className="num">{t('prod.machineTime', 'Machine time')}</th>
              <th>{t('prod.final', 'Final')}</th><th>{t('prod.statusCol', 'Status')}</th><th>{t('prod.sapRef', 'SAP confirmation')}</th>
            </tr></thead>
            <tbody>
              {s.confirmations.map((x) => (
                <tr key={x.id}>
                  <td className="mono">{x.orderNumber}<span className="muted"> / {x.operation}</span></td>
                  <td>{x.machineName ?? x.workCenter}<div className="sub mono">{x.workCenter}</div></td>
                  <td className="nowrap small">{plantTime(x.fromUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })} – {plantTime(x.toUtc, tz)}</td>
                  <td className="num">{num(x.yield)}</td>
                  <td className="num">{x.scrap || '—'}</td>
                  <td className="num">{duration(x.runMinutes)}</td>
                  <td>{x.finalConfirmation ? '✓' : ''}</td>
                  <td><span className={`pill ${x.status === 'posted' ? 'pill-running' : x.status === 'failed' ? 'pill-stopped' : 'pill-warning'}`}>{t(`prod.conf.${x.status}`, x.status === 'posted' ? 'Posted' : x.status === 'failed' ? 'Rejected' : 'Queued')}</span>
                    {x.message ? <div className="sub bad-text">{x.message}</div> : null}</td>
                  <td className="mono small">{x.sapReference ?? (x.attempts ? t('prod.attempts', '{{n}} attempt(s)', { n: x.attempts }) : '')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="panel">
        <h3>{t('prod.runs', 'Integration log')}</h3>
        <table className="table compact">
          <thead><tr><th>{t('prod.when', 'When')}</th><th>{t('prod.exchange', 'Exchange')}</th><th>{t('prod.trigger', 'Started by')}</th><th>{t('prod.statusCol', 'Status')}</th><th>{t('prod.result', 'Result')}</th></tr></thead>
          <tbody>
            {s.runs.map((x) => (
              <tr key={x.id}>
                <td className="nowrap small">{dt(x.startedUtc)}</td>
                <td>{x.kind === 'orders-pull' ? t('prod.kindPull', 'Orders SAP → plant') : t('prod.kindPost', 'Confirmations plant → SAP')}</td>
                <td className="small">{x.trigger === 'scheduled' ? t('prod.scheduled', 'Schedule') : x.trigger}</td>
                <td><span className={`pill ${x.status === 'ok' ? 'pill-running' : x.status === 'failed' ? 'pill-stopped' : 'pill-warning'}`}>{x.status}</span></td>
                <td className="small">{x.message}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
