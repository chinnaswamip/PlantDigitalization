import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { Icon } from '../components/Icon';
import { ModuleBoundary } from '../components/ModuleBoundary';
import { webModules } from '../modules/registry';
import { NoModulesPage } from './StatusPages';
import { plantDateTime, localZone } from '../util/format';

/** Everyone lands here (or straight in their only module): a welcome, their modules, and module summaries they may see. */
export function HomePage() {
  const { t } = useTranslation();
  const { me, plant } = useSession();
  if (!me) return null;
  // Nothing to open and nothing to administer: say so plainly.
  if (me.modules.length === 0 && !me.canAdminister) return <NoModulesPage />;

  const hour = new Date().getHours();
  const greeting = hour < 12 ? t('portal.morning', 'Good morning') : hour < 17 ? t('portal.afternoon', 'Good afternoon') : t('portal.evening', 'Good evening');
  const widgets = me.modules.filter((m) => webModules[m.key]?.HomeWidget);

  return (
    <div className="page home">
      <section className="welcome">
        <div>
          <h1>{greeting}, {me.displayName || me.userName}</h1>
          <p className="muted">
            {me.modules.length === 0
              ? t('portal.noModulesShort', 'No modules assigned to you yet.')
              : t('portal.homeIntro', 'Open a module below or from the launcher at the top right.')}
            {me.lastSignInUtc ? <> {t('portal.lastSignIn', 'Last sign-in')}: {plantDateTime(me.lastSignInUtc, plant?.timeZone ?? localZone)}.</> : null}
          </p>
        </div>
      </section>

      <section aria-labelledby="mods">
        <h2 id="mods" className="section-title">{t('portal.yourModules', 'Your modules')}</h2>
        <div className="module-cards">
          {me.modules.map((m) => (
            <Link key={m.key} to={m.route} className="module-card">
              <span className="tile-icon"><Icon name={m.icon} size={28} /></span>
              <span className="module-card-text"><b>{m.displayName}</b><span>{m.description}</span></span>
              <Icon name="chevron" size={16} />
            </Link>
          ))}
          {me.canAdminister ? (
            <Link to="/admin" className="module-card admin">
              <span className="tile-icon"><Icon name="settings" size={28} /></span>
              <span className="module-card-text"><b>{t('nav.admin', 'Administration')}</b><span>{t('portal.adminIntro', 'Users, roles, data scope, modules and the audit log')}</span></span>
              <Icon name="chevron" size={16} />
            </Link>
          ) : null}
          {me.modules.length === 0 && !me.canAdminister ? (
            <div className="panel empty">{t('portal.noModules', 'No modules are assigned to you. Contact your administrator.')}</div>
          ) : null}
        </div>
      </section>

      {widgets.length > 0 ? (
        <section aria-labelledby="sums">
          <h2 id="sums" className="section-title">{t('portal.summaries', 'At a glance')}</h2>
          <div className="widget-grid">
            {widgets.map((m) => {
              const Widget = webModules[m.key].HomeWidget!;
              return (
                <div key={m.key} className="panel widget">
                  <div className="panel-hd tight"><h3><Icon name={m.icon} size={18} /> {m.displayName}</h3><Link to={m.route} className="btn sm">{t('portal.open', 'Open')}</Link></div>
                  <ModuleBoundary name={m.displayName} compact><Widget /></ModuleBoundary>
                </div>
              );
            })}
          </div>
        </section>
      ) : null}
    </div>
  );
}
