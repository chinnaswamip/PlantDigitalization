import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { FloorResponse, MachineStatus } from '../../api/types';
import { useSession } from '../../auth/Session';
import { MonitoringPermissions as P } from './permissions';

/** Home summary: how many of the machines this user may see are running, stopped and so on, in the selected plant. */
export default function MonitoringHomeWidget() {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const [counts, setCounts] = useState<Record<MachineStatus, number> | null>(null);
  const allowed = can(P.FloorView);

  useEffect(() => {
    if (!plant || !allowed) return;
    void api.get<FloorResponse>(`api/monitoring/plants/${plant.id}/floor`).then((f) => {
      const c = { running: 0, warning: 0, stopped: 0, idle: 0, offline: 0 } as Record<MachineStatus, number>;
      f.machines.forEach((m) => { c[m.state?.status ?? 'idle'] += 1; });
      setCounts(c);
    }).catch(() => setCounts(null));
  }, [plant, allowed]);

  if (!allowed) return <p className="muted">{t('monitoring.noFloorHere', 'No live floor access in this plant.')}</p>;
  if (!counts) return <p className="muted">{t('app.loading', 'Loading…')}</p>;
  const total = Object.values(counts).reduce((a, b) => a + b, 0);

  return (
    <div className="stats">
      {(['running', 'warning', 'stopped', 'offline'] as MachineStatus[]).map((s) => (
        <div key={s} className={`stat stat-${s}`}>
          <b>{counts[s]}</b>
          <span>{t(`status.${s}`, s)}</span>
        </div>
      ))}
      <p className="muted small stats-foot">{t('monitoring.ofMachines', '{{n}} machines in {{plant}}', { n: total, plant: plant?.name })}</p>
    </div>
  );
}
