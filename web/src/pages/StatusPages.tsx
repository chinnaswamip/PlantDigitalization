import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { Icon } from '../components/Icon';

function StatusPage({ icon, title, text, children }: { icon: string; title: string; text: string; children?: React.ReactNode }) {
  return (
    <div className="status-page" role="status">
      <span className="status-icon"><Icon name={icon} size={40} /></span>
      <h1>{title}</h1>
      <p className="muted">{text}</p>
      <div className="toolbar center">{children}</div>
    </div>
  );
}

/** Signed in, but no module granted yet. */
export function NoModulesPage() {
  const { t } = useTranslation();
  const { me, logout } = useSession();
  return (
    <StatusPage icon="lock" title={t('portal.noModulesTitle', 'No modules assigned')}
      text={t('portal.noModules', 'No modules are assigned to you. Contact your administrator.')}>
      {me?.canAdminister ? <Link to="/admin" className="btn primary">{t('nav.admin', 'Administration')}</Link> : null}
      <button type="button" className="btn" onClick={() => void logout()}>{t('app.logout', 'Sign out')}</button>
    </StatusPage>
  );
}

/** The answer to a 403, the same for every module. */
export function AccessDeniedPage() {
  const { t } = useTranslation();
  return (
    <StatusPage icon="shield" title={t('portal.deniedTitle', 'Access denied')}
      text={t('portal.denied', 'You do not have permission to open this page. If you need it, ask your administrator.')}>
      <Link to="/" className="btn primary">{t('portal.backHome', 'Back to Home')}</Link>
    </StatusPage>
  );
}

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <StatusPage icon="alert" title={t('portal.notFoundTitle', 'Page not found')} text={t('portal.notFound', 'This page does not exist.')}>
      <Link to="/" className="btn primary">{t('portal.backHome', 'Back to Home')}</Link>
    </StatusPage>
  );
}
