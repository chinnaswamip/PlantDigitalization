import { useEffect, useRef, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { Permissions } from '../api/types';
import { VendorCredit } from './VendorCredit';
import { LanguageSwitch } from './LanguageSwitch';

/** Header with the customer's logo, the module tabs the user may open, and the Tracium footer. */
export function AppShell() {
  const { t } = useTranslation();
  const { branding, me, plant, setPlantId, can, logout } = useSession();
  if (!me) return null;

  const hidden = new Set(branding?.hiddenPages ?? []);
  const show = (key: string, permission: string) => can(permission) && !hidden.has(key);
  const adminLinks = [
    { key: 'sap', to: '/admin/sap', label: t('nav.sap', 'SAP Integration'), allowed: show('sap', Permissions.IntegrationManage) },
    { key: 'users', to: '/admin/users', label: t('nav.users'), allowed: show('users', Permissions.UsersManage) },
    { key: 'machines', to: '/admin/machines', label: t('nav.machines'), allowed: show('machines', Permissions.MachinesManage) },
    { key: 'cycle-times', to: '/admin/cycle-times', label: t('nav.cycleTimes', 'Cycle Times'), allowed: show('cycle-times', Permissions.MachinesManage) },
    { key: 'qr-cards', to: '/admin/qr-cards', label: t('nav.qrCards', 'QR Cards'), allowed: show('qr-cards', Permissions.MachinesManage) },
    { key: 'layouts', to: '/admin/layouts', label: t('nav.layouts'), allowed: show('layouts', Permissions.LayoutsManage) },
    { key: 'organisation', to: '/admin/organisation', label: t('nav.organisation'), allowed: show('organisation', Permissions.OrganisationManage) },
    { key: 'audit', to: '/admin/audit', label: t('nav.audit'), allowed: show('audit', Permissions.AuditView) },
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
          <LanguageSwitch />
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
        {show('orders', Permissions.ProductionView) ? <NavLink to="/orders">{t('nav.orders', 'Orders')}</NavLink> : null}
        {can(Permissions.RejectsEnter) ? <NavLink to="/scan">{t('nav.scan', 'Scan Station')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/jobs">{t('nav.jobs', 'Job Entry')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/checks" end>{t('nav.checks', 'Check Sheets')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/checks/report">{t('nav.checkReports', 'Check Reports')}</NavLink> : null}
        {can(Permissions.ProductionView) ? <NavLink to="/operators">{t('nav.operators', 'Operators')}</NavLink> : null}
        {show('reports', Permissions.ReportsView) ? <NavLink to="/reports">{t('nav.reports')}</NavLink> : null}
        {show('health', Permissions.HealthView) ? <NavLink to="/health">{t('nav.health')}</NavLink> : null}
        {adminLinks.length > 0 ? <AdminMenu links={adminLinks} label={t('nav.admin', 'Admin')} /> : null}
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

/** The administration pages under one menu at the right of the navigation bar. */
function AdminMenu({ links, label }: { links: { to: string; label: string }[]; label: string }) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  const { pathname } = useLocation();
  useEffect(() => { setOpen(false); }, [pathname]);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false); };
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false); };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('mousedown', close); document.removeEventListener('keydown', esc); };
  }, [open]);
  const active = links.some((l) => pathname.startsWith(l.to));
  return (
    <div className="nav-admin" ref={ref}>
      <button type="button" className={`nav-admin-btn${active ? ' active' : ''}`} aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen(!open)}>
        {label} <span aria-hidden="true">▾</span>
      </button>
      {open ? (
        <div className="nav-admin-menu" role="menu">
          {links.map((l) => <NavLink key={l.to} to={l.to} role="menuitem">{l.label}</NavLink>)}
        </div>
      ) : null}
    </div>
  );
}
