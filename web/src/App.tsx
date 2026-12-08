import { lazy, useEffect } from 'react';
import { Route, Routes, useLocation, useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { setForbiddenHandler } from './api/client';
import { useSession } from './auth/Session';
import { AppShell } from './components/AppShell';
import { ModuleBoundary } from './components/ModuleBoundary';
import { webModules } from './modules/registry';
import { ChangePasswordPage, LoginPage } from './pages/LoginPage';
import { HomePage } from './pages/HomePage';
import { AccessDeniedPage, NoModulesPage, NotFoundPage } from './pages/StatusPages';
import { ProfilePage } from './pages/ProfilePage';

// Administration is its own chunk too: only administrators download it.
const AdminPages = lazy(() => import('./pages/admin/index'));

export function App() {
  const { t } = useTranslation();
  const { me, loading } = useSession();
  const navigate = useNavigate();
  const location = useLocation();

  // A page whose data the server refuses (403) shows the access-denied page, the same way in every module.
  useEffect(() => setForbiddenHandler(() => navigate('/forbidden', { replace: true, state: { from: location.pathname } })), [navigate, location.pathname]);

  if (loading) return <div className="boot">{t('app.loading', 'Loading…')}</div>;
  if (!me) return <LoginPage returnUrl={location.pathname === '/' ? undefined : location.pathname + location.search} />;
  if (me.mustChangePassword) return <ChangePasswordPage />;

  const knownKeys = new Set(Object.keys(webModules));

  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={<HomePage />} />
        <Route path="no-modules" element={<NoModulesPage />} />
        <Route path="forbidden" element={<AccessDeniedPage />} />
        <Route path="profile" element={<ProfilePage />} />
        <Route path="admin/*" element={me.canAdminister ? <AdminPages /> : <AccessDeniedPage />} />
        {me.modules.map((m) => {
          const web = webModules[m.key];
          return web ? (
            <Route key={m.key} path={`${m.key}/*`} element={<ModuleBoundary name={m.displayName}><web.Routes /></ModuleBoundary>} />
          ) : null;
        })}
        {/* A module the user may not open: access denied, not "not found", so the answer is clear. */}
        {[...knownKeys].filter((k) => !me.modules.some((m) => m.key === k)).map((k) => (
          <Route key={k} path={`${k}/*`} element={<AccessDeniedPage />} />
        ))}
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
}
