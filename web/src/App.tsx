import { Navigate, Route, Routes } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from './auth/Session';
import { AppShell } from './components/AppShell';
import { Permissions } from './api/types';
import { ChangePasswordPage, LoginPage } from './pages/LoginPage';
import { FloorPage } from './pages/FloorPage';
import { ReportsPage } from './pages/ReportsPage';
import { HealthPage } from './pages/HealthPage';
import { UsersPage } from './pages/admin/UsersPage';
import { MachinesPage } from './pages/admin/MachinesPage';
import { LayoutsPage } from './pages/admin/LayoutsPage';
import { OrganisationPage } from './pages/admin/OrganisationPage';
import { AuditPage } from './pages/admin/AuditPage';
import { DashboardPage } from './pages/production/DashboardPage';
import { OeePage } from './pages/production/OeePage';
import { DowntimePage } from './pages/production/DowntimePage';
import { OrdersPage } from './pages/production/OrdersPage';
import { IntegrationPage } from './pages/production/IntegrationPage';
import { ChecksPage } from './pages/production/ChecksPage';
import { CheckReportPage } from './pages/production/CheckReportPage';
import { JobEntryPage } from './pages/production/JobEntryPage';
import { OperatorReportPage } from './pages/production/OperatorReportPage';
import { CycleTimesPage } from './pages/admin/CycleTimesPage';
import { ScanPage } from './pages/production/ScanPage';
import { QrCardsPage } from './pages/admin/QrCardsPage';
import type { ReactElement } from 'react';

function Guard({ permission, children }: { permission: string; children: ReactElement }) {
  const { can } = useSession();
  return can(permission) ? children : <Navigate to="/" replace />;
}

export function App() {
  const { t } = useTranslation();
  const { me, loading, can } = useSession();

  if (loading) return <div className="boot">{t('app.loading')}</div>;
  if (!me) return <LoginPage />;
  if (me.mustChangePassword) return <ChangePasswordPage />;

  // The first page is the first module the user is allowed into.
  const home = can(Permissions.ProductionView) ? <DashboardPage /> : can(Permissions.FloorView) ? <FloorPage /> : can(Permissions.ReportsView) ? <Navigate to="/reports" replace />
    : can(Permissions.UsersManage) ? <Navigate to="/admin/users" replace /> : <div className="panel empty">{t('app.noAccess')}</div>;

  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={home} />
        <Route path="floor" element={<Guard permission={Permissions.FloorView}><FloorPage /></Guard>} />
        <Route path="oee" element={<Guard permission={Permissions.ProductionView}><OeePage /></Guard>} />
        <Route path="downtime" element={<Guard permission={Permissions.ProductionView}><DowntimePage /></Guard>} />
        <Route path="orders" element={<Guard permission={Permissions.ProductionView}><OrdersPage /></Guard>} />
        <Route path="scan" element={<Guard permission={Permissions.RejectsEnter}><ScanPage /></Guard>} />
        <Route path="admin/qr-cards" element={<Guard permission={Permissions.MachinesManage}><QrCardsPage /></Guard>} />
        <Route path="jobs" element={<Guard permission={Permissions.ProductionView}><JobEntryPage /></Guard>} />
        <Route path="operators" element={<Guard permission={Permissions.ProductionView}><OperatorReportPage /></Guard>} />
        <Route path="admin/cycle-times" element={<Guard permission={Permissions.MachinesManage}><CycleTimesPage /></Guard>} />
        <Route path="checks" element={<Guard permission={Permissions.ProductionView}><ChecksPage /></Guard>} />
        <Route path="checks/report" element={<Guard permission={Permissions.ProductionView}><CheckReportPage /></Guard>} />
        <Route path="admin/sap" element={<Guard permission={Permissions.IntegrationManage}><IntegrationPage /></Guard>} />
        <Route path="reports" element={<Guard permission={Permissions.ReportsView}><ReportsPage /></Guard>} />
        <Route path="health" element={<Guard permission={Permissions.HealthView}><HealthPage /></Guard>} />
        <Route path="admin/users" element={<Guard permission={Permissions.UsersManage}><UsersPage /></Guard>} />
        <Route path="admin/machines" element={<Guard permission={Permissions.MachinesManage}><MachinesPage /></Guard>} />
        <Route path="admin/layouts" element={<Guard permission={Permissions.LayoutsManage}><LayoutsPage /></Guard>} />
        <Route path="admin/organisation" element={<Guard permission={Permissions.OrganisationManage}><OrganisationPage /></Guard>} />
        <Route path="admin/audit" element={<Guard permission={Permissions.AuditView}><AuditPage /></Guard>} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  );
}
