import type { ReactElement } from 'react';
import { Navigate, Route, Routes } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../../auth/Session';
import { ModuleTabs } from '../../components/AppShell';
import { AccessDeniedPage } from '../../pages/StatusPages';
import { FloorPage } from './FloorPage';
import { HealthPage } from './HealthPage';
import { ReportsPage } from './ReportsPage';
import { LayoutsPage } from './admin/LayoutsPage';
import { MachinesPage } from './admin/MachinesPage';
import { MonitoringPermissions as P } from './permissions';

/** Machine Monitoring, mounted by the portal at /monitoring/*. Pages follow the plant chosen in the header. */
export default function MonitoringModule() {
  const { t } = useTranslation();
  const { can, plant } = useSession();

  const pages: { path: string; label: string; permission: string; element: ReactElement }[] = [
    { path: '', label: t('nav.floor', 'Production Floor'), permission: P.FloorView, element: <FloorPage /> },
    { path: 'reports', label: t('nav.reports', 'Performance'), permission: P.ReportsView, element: <ReportsPage /> },
    { path: 'health', label: t('nav.health', 'Machine Health'), permission: P.HealthView, element: <HealthPage /> },
    { path: 'machines', label: t('nav.machines', 'Machines'), permission: P.MachinesManage, element: <MachinesPage /> },
    { path: 'layouts', label: t('nav.layouts', 'Layouts'), permission: P.LayoutsManage, element: <LayoutsPage /> },
  ];
  const allowed = pages.filter((p) => can(p.permission));

  if (!plant) return <AccessDeniedPage />;
  if (allowed.length === 0) {
    return <div className="panel empty">{t('monitoring.noneInPlant', 'You have no access to Machine Monitoring in {{plant}}. Choose another plant at the top.', { plant: plant.name })}</div>;
  }

  return (
    <div className="page">
      <ModuleTabs tabs={allowed.map((p) => ({ to: p.path ? `/monitoring/${p.path}` : '/monitoring', label: p.label, end: p.path === '' }))} />
      <Routes>
        {pages.map((p) => (
          <Route key={p.path} index={p.path === ''} path={p.path || undefined}
            element={can(p.permission) ? p.element : p.path === '' ? <Navigate to={`/monitoring/${allowed[0].path}`} replace /> : <AccessDeniedPage />} />
        ))}
        <Route path="*" element={<Navigate to="/monitoring" replace />} />
      </Routes>
    </div>
  );
}
