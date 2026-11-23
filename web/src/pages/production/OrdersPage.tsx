import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { OrderRow, OrderStatus } from '../../api/types';
import { Permissions } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Progress, num } from '../../components/production';
import { duration, plantTime } from '../../util/format';

const statuses: OrderStatus[] = ['running', 'released', 'completed'];

/** SAP production orders and how the floor is doing against each: planned quantity and time against actual. */
export function OrdersPage() {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const [status, setStatus] = useState<OrderStatus>('running');
  const [rows, setRows] = useState<OrderRow[] | null>(null);
  const [search, setSearch] = useState('');
  const [busy, setBusy] = useState<string | null>(null);
  const tz = plant?.timeZone ?? 'UTC';
  const dt = (v: string | null) => plantTime(v, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false });

  const load = useCallback(async () => {
    if (!plant) return;
    setRows(await api.get<OrderRow[]>(`api/production/plants/${plant.id}/orders?status=${status}`));
  }, [plant, status]);
  useEffect(() => { setRows(null); void load(); const id = setInterval(() => void load(), 30000); return () => clearInterval(id); }, [load]);

  const act = async (o: OrderRow, action: 'start' | 'complete') => {
    if (!plant) return;
    setBusy(o.orderNumber);
    try { await api.post(`api/production/plants/${plant.id}/orders/${o.orderNumber}/${action}`, { machineId: o.machineId }); await load(); }
    finally { setBusy(null); }
  };

  const shown = useMemo(() => {
    const q = search.trim().toLowerCase();
    const list = (rows ?? []).filter((o) => !q || [o.orderNumber, o.material, o.materialDescription, o.workCenter, o.machineName ?? ''].some((x) => x.toLowerCase().includes(q)));
    return status === 'released' ? list.sort((a, b) => a.plannedStartUtc.localeCompare(b.plannedStartUtc)) : list;
  }, [rows, search, status]);

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('prod.ordersTitle', 'Production orders')}</h2><span className="meta">{t('prod.ordersHint', 'Released in SAP S/4HANA, routed to machines by work centre; progress from live part counts.')}</span></div>
          <div className="toolbar">
            <input type="search" placeholder={t('prod.searchOrders', 'Order, material, machine…')} value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
        </div>
        <div className="board-tabs light">
          {statuses.map((s) => <button type="button" key={s} className={status === s ? 'active' : ''} onClick={() => setStatus(s)}>{t(`prod.orderStatus.${s}`, s === 'running' ? 'In production' : s === 'released' ? 'Released, not started' : 'Completed')}</button>)}
        </div>
        {!rows ? <div className="empty">{t('app.loading')}</div> : (
          <div className="scroll-x">
            <table className="table">
              <thead><tr>
                <th>{t('prod.order', 'SAP order')}</th><th>{t('prod.material', 'Material')}</th><th>{t('prod.workCenterShort', 'Work centre')}</th><th>{t('reports.machine')}</th>
                <th>{t('prod.goodOfPlanned', 'Good parts of the planned quantity')}</th><th className="num">{t('prod.rejects', 'Rejects')}</th>
                <th>{t('prod.plannedWindow', 'Planned')}</th><th>{t('prod.actualWindow', 'Actual')}</th><th className="num">{t('prod.rateVsStd', 'Rate vs standard')}</th>
                <th className="num">{t('prod.confirmedInSap', 'Confirmed in SAP')}</th>{can(Permissions.OrdersManage) && status !== 'completed' ? <th /> : null}
              </tr></thead>
              <tbody>
                {shown.map((o) => {
                  const late = o.status !== 'completed' && Date.parse(o.plannedEndUtc) < Date.now();
                  // Good parts made against what the standard cycle time allows in the time since the order started.
                  const rate = o.expectedMinutes && o.actualRunMinutes ? (o.expectedMinutes * (o.good / o.plannedQuantity)) / o.actualRunMinutes : null;
                  return (
                    <tr key={o.orderNumber}>
                      <td><b className="mono">{o.orderNumber}</b><div className="sub">{t('prod.op', 'Op')} {o.operation}</div></td>
                      <td>{o.material}<div className="sub">{o.materialDescription}</div></td>
                      <td className="mono">{o.workCenter}</td>
                      <td>{o.machineName ?? '—'}</td>
                      <td style={{ minWidth: 190 }}>{o.status === 'released' ? <span className="muted">{num(o.plannedQuantity)} {o.unit}</span> : <Progress value={o.good} total={o.plannedQuantity} />}</td>
                      <td className="num">{o.reject || '—'}</td>
                      <td className="nowrap small">{dt(o.plannedStartUtc)}<div className={`sub${late ? ' bad' : ''}`}>→ {dt(o.plannedEndUtc)}</div></td>
                      <td className="nowrap small">{o.actualStartUtc ? dt(o.actualStartUtc) : '—'}<div className="sub">{o.actualEndUtc ? `→ ${dt(o.actualEndUtc)}` : o.actualStartUtc ? t('prod.inProgress', 'in progress') : ''}</div></td>
                      <td className="num small">{rate === null ? '—' : <span className={rate >= 0.85 ? 'good-text' : rate >= 0.65 ? 'warn-text' : 'bad-text'}>{Math.round(rate * 100)}%</span>}<div className="sub">{o.expectedMinutes ? `${t('prod.std', 'std')} ${duration(o.expectedMinutes)}` : ''}</div></td>
                      <td className="num">{o.confirmedYield ? `${num(o.confirmedYield)}${o.confirmedScrap ? ` + ${o.confirmedScrap}` : ''}` : '—'}</td>
                      {can(Permissions.OrdersManage) && status !== 'completed' ? (
                        <td>{o.status === 'released' && o.machineId ? <button type="button" className="btn sm" disabled={busy === o.orderNumber} onClick={() => void act(o, 'start')}>{t('prod.start', 'Start')}</button>
                          : o.status === 'running' ? <button type="button" className="btn sm" disabled={busy === o.orderNumber} onClick={() => void act(o, 'complete')}>{t('prod.complete', 'Complete')}</button> : null}</td>
                      ) : null}
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {shown.length === 0 ? <div className="empty">{t('prod.noOrders', 'No orders.')}</div> : null}
          </div>
        )}
      </div>
    </div>
  );
}
