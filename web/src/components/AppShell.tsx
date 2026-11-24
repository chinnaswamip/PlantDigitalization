import { NavLink, Outlet } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { Permissions } from '../api/types';
import { VendorCredit } from './VendorCredit';

/** Header with the customer's logo, the module tabs the user may open, and the Tracium footer. */
export function AppShell() {
  const { t } = useTranslation();
  const { branding, me, plant, setPlantId, can, logout } = useSession();
  if (!me) return null;

  const adminLinks = [
    { to: '/admin/users', label: t('nav.users'), allowed: can(Permissions.UsersManage) },
    { to: '/admin/machines', label: t('nav.machines'), allowed: can(Permissions.MachinesManage) },
    { to: '/admin/layouts', label: t('nav.layouts'), allowed: can(Permissions.LayoutsManage) },
    { to: '/admin/organisation', label: t('nav.organisation'), allowed: can(Permissions.OrganisationManage) },
    { to: '/admin/audit', label: t('nav.audit'), allowed: can(Permissions.AuditView) },
    { to: '/admin/sap', label: t('nav.sap', 'SAP Integration'), allowed: can(Permissions.IntegrationManage) },
  ].filter((l) => l.allowed);

  return (
    <div className="shell">
      <header className="app-header">
        <div className="brand">
          {branding?.customer.logoUrl ? <img src={branding.customer.logoUrl} alt="" className="brand-logo" /> : null}
          <div>
            <b>{branding?.customer.name}</b>
            <span>{[branding?.customer.site, branding?.productName].filter(Boolean).join(' — ')}</span>
          </div>
        </div>
        <div className="header-right">
          {me.plants.length > 1 ? (
            <label className="plant-select">
              <span>{t('app.plant')}</span>
              <select value={plant?.id ?? ''} onChange={(e) => setPlantId(e.target.value)}>
                {me.plants.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </select>
            </label>
          ) : null}
          <div className="who">
            <b>{me.displayName || me.userName}</b>
            <span>{me.email ?? me.userName}</span>
          </div>
          {me.isSuperAdmin ? <span className="role-tag">SUPER ADMIN</span>
            : plant?.roles.length ? <span className="role-tag">{plant.roles[0].replace('-', ' ').toUpperCase()}</span> : null}
          <button type="button" className="btn ghost" onClick={() => void logout()}>{t('app.logout')}</button>
        </div>
      </header>

      <nav className="app-nav no-print">
        {can(Permissions.ProductionView) ? <NavLink to="/" end>{t('nav.dashboard', 'Dashboard')}</NavLink> : null}
        {can(Permissions.FloorView) ? <NavLink to={can(Permissions.ProductionView) ? '/floor' : '/'} end>{t('nav.floor')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/oee">{t('nav.oee', 'OEE')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/downtime">{t('nav.downtime', 'Downtime')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/orders">{t('nav.orders', 'SAP Orders')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/checks" end>{t('nav.checks', 'Check Sheets')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/checks/report">{t('nav.checkReports', 'Check Reports')}</NavLink> : null}
        {can(Permissions.ReportsView) ? <NavLink to="/reports">{t('nav.reports')}</NavLink> : null}
        {can(Permissions.HealthView) ? <NavLink to="/health">{t('nav.health')}</NavLink> : null}
        {adminLinks.length > 0 ? (
          <div className="nav-admin">
            {adminLinks.map((l) => <NavLink key={l.to} to={l.to}>{l.label}</NavLink>)}
          </div>
        ) : null}
      </nav>

      <main className="app-main">
        {plant ? <Outlet /> : <div className="panel empty">{t('app.noAccess')}</div>}
      </main>

      <footer className="app-footer no-print">
        <VendorCredit />
        <span className="footer-right">
          {branding?.productName} v{branding?.version}
          <span>© {new Date().getFullYear()} {branding?.vendor.fullName}</span>
        </span>
      </footer>
    </div>
  );
}
