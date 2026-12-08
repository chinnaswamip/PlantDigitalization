import { Suspense } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { Icon } from './Icon';
import { Launcher, usePopup } from './Launcher';
import { VendorCredit } from './VendorCredit';

function UserMenu() {
  const { t } = useTranslation();
  const { me, logout } = useSession();
  const navigate = useNavigate();
  const { open, setOpen, root, button, close } = usePopup();
  if (!me) return null;
  const initials = (me.displayName || me.userName).split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase();

  const go = (to: string) => { close(); navigate(to); };

  return (
    <div className="user-menu" ref={root}>
      <button ref={button} type="button" className="avatar-btn" aria-haspopup="menu" aria-expanded={open}
        aria-label={t('portal.userMenu', 'Account menu for {{name}}', { name: me.displayName || me.userName })} onClick={() => setOpen(!open)}>
        <span className="avatar" aria-hidden>{initials}</span>
        <span className="who"><b>{me.displayName || me.userName}</b><span>{me.isSuperAdmin ? 'Super Admin' : me.userName}</span></span>
        <Icon name="chevron" size={16} />
      </button>
      {open ? (
        <div className="popover menu" role="menu" onKeyDown={(e) => {
          const items = Array.from(e.currentTarget.querySelectorAll<HTMLButtonElement>('[role=menuitem]'));
          const i = items.indexOf(document.activeElement as HTMLButtonElement);
          if (e.key === 'ArrowDown') { e.preventDefault(); items[(i + 1) % items.length]?.focus(); }
          if (e.key === 'ArrowUp') { e.preventDefault(); items[(i - 1 + items.length) % items.length]?.focus(); }
        }}>
          <div className="menu-head"><b>{me.displayName}</b><span>{me.userName}</span></div>
          <button type="button" role="menuitem" autoFocus onClick={() => go('/profile')}><Icon name="user" size={18} />{t('portal.profile', 'Profile')}</button>
          <button type="button" role="menuitem" onClick={() => go('/profile#password')}><Icon name="key" size={18} />{t('portal.changePassword', 'Change password')}</button>
          {me.canAdminister ? <button type="button" role="menuitem" onClick={() => go('/admin')}><Icon name="settings" size={18} />{t('nav.admin', 'Administration')}</button> : null}
          <button type="button" role="menuitem" className="danger" onClick={() => { close(); void logout(); }}><Icon name="logout" size={18} />{t('app.logout', 'Sign out')}</button>
        </div>
      ) : null}
    </div>
  );
}

/**
 * The portal frame: logo, application name and the active module in the header; the plant picker, the app launcher
 * and the account menu on the right; the active page below. Module pages bring their own tabs.
 */
export function AppShell() {
  const { t } = useTranslation();
  const { branding, me, plant, setPlantId } = useSession();
  const location = useLocation();
  if (!me) return null;

  const first = location.pathname.split('/')[1] ?? '';
  const active = me.modules.find((m) => m.route === '/' + first) ?? null;
  const section = active?.displayName ?? (first === 'admin' ? t('nav.admin', 'Administration') : first === 'profile' ? t('portal.profile', 'Profile') : null);

  return (
    <div className="shell">
      <a href="#main" className="skip-link">{t('portal.skip', 'Skip to content')}</a>
      <header className="app-header">
        <Link to="/" className="brand" aria-label={t('portal.home', 'Home')}>
          {branding?.customer.logoUrl ? <img src={branding.customer.logoUrl} alt="" className="brand-logo" /> : <Icon name="layers" size={28} />}
          <span className="brand-text">
            <b>{branding?.productName ?? 'Plant Digitalization'}</b>
            <span>{branding?.customer.name}</span>
          </span>
        </Link>
        {section ? (
          <nav className="crumb" aria-label={t('portal.breadcrumb', 'Breadcrumb')}>
            <Icon name="chevron" size={14} />
            <span aria-current="page">{section}</span>
          </nav>
        ) : null}
        <div className="header-right">
          {me.plants.length > 1 ? (
            <label className="plant-select">
              <span className="sr-only-sm">{t('app.plant', 'Plant')}</span>
              <select value={plant?.id ?? ''} onChange={(e) => setPlantId(e.target.value)} aria-label={t('app.plant', 'Plant')}>
                {me.plants.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </select>
            </label>
          ) : null}
          <Launcher modules={me.modules} activeKey={active?.key ?? null} />
          <UserMenu />
        </div>
      </header>

      <main className="app-main" id="main" tabIndex={-1}>
        <Suspense fallback={<div className="boot">{t('app.loading', 'Loading…')}</div>}>
          <Outlet />
        </Suspense>
      </main>

      <footer className="app-footer no-print">
        <VendorCredit />
        <span className="footer-right">© {new Date().getFullYear()} {branding?.vendor.fullName}</span>
      </footer>
    </div>
  );
}

/** A module's own tab bar, under the portal header. */
export function ModuleTabs({ tabs }: { tabs: { to: string; label: string; end?: boolean }[] }) {
  const location = useLocation();
  if (tabs.length <= 1) return null;
  return (
    <nav className="module-tabs no-print" aria-label="Module">
      {tabs.map((tab) => {
        const activeTab = tab.end ? location.pathname === tab.to : location.pathname.startsWith(tab.to);
        return <Link key={tab.to} to={tab.to} className={activeTab ? 'active' : ''} aria-current={activeTab ? 'page' : undefined}>{tab.label}</Link>;
      })}
    </nav>
  );
}
