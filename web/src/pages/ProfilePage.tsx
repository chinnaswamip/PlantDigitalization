import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { SessionRow } from '../api/types';
import { useSession } from '../auth/Session';
import { plantDateTime, localZone } from '../util/format';
import { ChangePasswordForm } from './LoginPage';

/** Short description of a browser from its user-agent string. */
export function deviceName(ua: string | null): string {
  if (!ua) return 'Unknown device';
  const browser = /Edg\//.test(ua) ? 'Edge' : /Chrome\//.test(ua) ? 'Chrome' : /Firefox\//.test(ua) ? 'Firefox' : /Safari\//.test(ua) ? 'Safari' : 'Browser';
  const os = /Windows/.test(ua) ? 'Windows' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Mac OS/.test(ua) ? 'macOS' : /Linux/.test(ua) ? 'Linux' : '';
  return [browser, os].filter(Boolean).join(' on ');
}

export function ProfilePage() {
  const { t } = useTranslation();
  const { me, plant } = useSession();
  const [sessions, setSessions] = useState<SessionRow[]>([]);

  const load = useCallback(async () => setSessions(await api.get<SessionRow[]>('api/portal/sessions')), []);
  useEffect(() => { void load(); }, [load]);
  useEffect(() => { if (window.location.hash === '#password') document.getElementById('password')?.scrollIntoView(); }, []);

  if (!me) return null;
  const tz = plant?.timeZone ?? localZone;

  return (
    <div className="page narrow">
      <div className="panel">
        <h2>{me.displayName}</h2>
        <dl className="facts">
          <dt>{t('admin.userName', 'User name')}</dt><dd>{me.userName}</dd>
          {me.email ? <><dt>{t('admin.email', 'Email')}</dt><dd>{me.email}</dd></> : null}
          <dt>{t('portal.modules', 'Modules')}</dt><dd>{me.modules.map((m) => m.displayName).join(', ') || '—'}</dd>
          <dt>{t('portal.plantsRoles', 'Plants and roles')}</dt>
          <dd>{me.isSuperAdmin ? 'Super Admin (all plants)' : me.plants.map((p) => `${p.name}: ${p.roles.join(', ')}`).join('; ') || '—'}</dd>
        </dl>
      </div>

      <div className="panel" id="password">
        <h3>{t('portal.changePassword', 'Change password')}</h3>
        <ChangePasswordForm onDone={() => void load()} />
      </div>

      <div className="panel">
        <h3>{t('portal.yourSessions', 'Where you are signed in')}</h3>
        <ul className="session-list">
          {sessions.map((s) => (
            <li key={s.id}>
              <div>
                <b>{deviceName(s.userAgent)}</b>{s.current ? <span className="pill pill-running">{t('portal.thisDevice', 'this device')}</span> : null}
                <span className="muted">{s.ipAddress} · {t('portal.lastActive', 'last active')} {plantDateTime(s.lastSeenUtc, tz)}</span>
              </div>
              {!s.current ? (
                <button type="button" className="btn sm danger" onClick={async () => { await api.del(`api/portal/sessions/${s.id}`); await load(); }}>
                  {t('portal.signOutDevice', 'Sign out')}
                </button>
              ) : null}
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}
