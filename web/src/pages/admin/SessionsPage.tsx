import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import type { SessionRow } from '../../api/types';
import { useSession } from '../../auth/Session';
import { plantDateTime, localZone } from '../../util/format';
import { deviceName } from '../ProfilePage';

/** Who is signed in where, with the option to end a session at once (it is checked on the server on every call). */
export function SessionsPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [rows, setRows] = useState<SessionRow[]>([]);
  const tz = plant?.timeZone ?? localZone;

  const load = useCallback(async () => setRows(await api.get<SessionRow[]>('api/admin/sessions')), []);
  useEffect(() => { void load(); }, [load]);

  return (
    <div className="panel">
      <div className="panel-hd"><h2>{t('nav.sessions', 'Sessions')} <span className="muted">({rows.length})</span></h2>
        <button type="button" className="btn" onClick={() => void load()}>{t('admin.refresh', 'Refresh')}</button></div>
      <div className="scroll-x">
        <table className="table responsive">
          <thead><tr><th>{t('admin.user', 'User')}</th><th>{t('admin.device', 'Device')}</th><th>{t('admin.signedIn', 'Signed in')}</th><th>{t('admin.lastActive', 'Last active')}</th><th>{t('admin.expires', 'Ends at the latest')}</th><th /></tr></thead>
          <tbody>
            {rows.map((s) => (
              <tr key={s.id}>
                <td data-label={t('admin.user', 'User')}><b>{s.displayName}</b><div className="mono muted">{s.userName}</div></td>
                <td data-label={t('admin.device', 'Device')}>{deviceName(s.userAgent)}<div className="mono muted">{s.ipAddress}</div></td>
                <td data-label={t('admin.signedIn', 'Signed in')} className="nowrap">{plantDateTime(s.createdUtc, tz)}</td>
                <td data-label={t('admin.lastActive', 'Last active')} className="nowrap">{plantDateTime(s.lastSeenUtc, tz)}</td>
                <td data-label={t('admin.expires', 'Ends at the latest')} className="nowrap">{s.absoluteExpiresUtc ? plantDateTime(s.absoluteExpiresUtc, tz) : ''}</td>
                <td><button type="button" className="btn sm danger" onClick={async () => { await api.del(`api/admin/sessions/${s.id}`); await load(); }}>{t('admin.endSession', 'End')}</button></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
