import { Navigate, Route, Routes } from 'react-router';
import { useTranslation } from 'react-i18next';
import { Permissions } from '../../api/types';
import { useSession } from '../../auth/Session';
import { ModuleTabs } from '../../components/AppShell';
import { AuditPage } from './AuditPage';
import { ModulesPage } from './ModulesPage';
import { OrganisationPage } from './OrganisationPage';
import { RolesPage } from './RolesPage';
import { SessionsPage } from './SessionsPage';
import { UsersPage } from './UsersPage';

/** Administration: each tab is shown only with its permission; the server checks every call again. */
export default function AdminPages() {
  const { t } = useTranslation();
  const { canAnywhere } = useSession();

  const tabs = [
    { path: 'users', label: t('nav.users', 'Users'), allowed: canAnywhere(Permissions.UsersManage) || canAnywhere(Permissions.ScopesManage), element: <UsersPage /> },
    { path: 'roles', label: t('nav.roles', 'Roles'), allowed: canAnywhere(Permissions.RolesManage), element: <RolesPage /> },
    { path: 'modules', label: t('nav.modules', 'Modules'), allowed: canAnywhere(Permissions.ModulesManage), element: <ModulesPage /> },
    { path: 'sessions', label: t('nav.sessions', 'Sessions'), allowed: canAnywhere(Permissions.SessionsManage), element: <SessionsPage /> },
    { path: 'organisation', label: t('nav.organisation', 'Organisation'), allowed: canAnywhere(Permissions.OrganisationManage), element: <OrganisationPage /> },
    { path: 'audit', label: t('nav.audit', 'Audit log'), allowed: canAnywhere(Permissions.AuditView), element: <AuditPage /> },
  ].filter((x) => x.allowed);

  return (
    <div className="page">
      <ModuleTabs tabs={tabs.map((x) => ({ to: `/admin/${x.path}`, label: x.label }))} />
      <Routes>
        <Route index element={tabs.length ? <Navigate to={tabs[0].path} replace /> : <Navigate to="/forbidden" replace />} />
        {tabs.map((x) => <Route key={x.path} path={`${x.path}/*`} element={x.element} />)}
        <Route path="*" element={<Navigate to="/forbidden" replace />} />
      </Routes>
    </div>
  );
}
