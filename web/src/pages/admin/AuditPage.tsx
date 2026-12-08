import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { AuditRow } from '../../api/types';
import { useSession } from '../../auth/Session';
import { plantDateTime, localZone } from '../../util/format';
import { deviceName } from '../ProfilePage';

/** The append-only, hash-chained audit log, filterable by module, action and user. */
export function AuditPage() {
  const { t } = useTranslation();
  const { plant, me } = useSession();
  const [rows, setRows] = useState<AuditRow[]>([]);
  const [verify, setVerify] = useState<{ ok: boolean; text: string } | null>(null);
  const [module, setModule] = useState('');
  const [action, setAction] = useState('');
  const [user, setUser] = useState('');
  const tz = plant?.timeZone ?? localZone;

  const load = useCallback(async (before?: number) => {
    const page = await api.get<AuditRow[]>(`api/admin/audit${qs({ take: 100, before, module, action, user })}`);
    setRows((r) => (before ? [...r, ...page] : page));
  }, [module, action, user]);
  useEffect(() => { void load(); }, [load]);

  const runVerify = async () => {
    const r = await api.get<{ intact: boolean; firstBrokenId: number | null }>('api/admin/audit/verify');
    setVerify(r.intact ? { ok: true, text: t('admin.audit.intact') } : { ok: false, text: t('admin.audit.broken', { id: r.firstBrokenId }) });
  };

  return (
    <div className="panel">
      <div className="panel-hd">
        <h2>{t('admin.audit.title', 'Audit log')}</h2>
        {me?.isSuperAdmin ? <button type="button" className="btn" onClick={() => void runVerify()}>{t('admin.audit.verify', 'Check integrity')}</button> : null}
      </div>
      <div className="form-row">
        <label className="field sm"><span>{t('admin.module', 'Module')}</span>
          <select value={module} onChange={(e) => setModule(e.target.value)}>
            <option value="">{t('app.all', 'All')}</option>
            <option value="platform">{t('nav.admin', 'Administration')} / {t('admin.signIns', 'sign-ins')}</option>
            {me?.modules.map((m) => <option key={m.key} value={m.key}>{m.displayName}</option>)}
          </select></label>
        <label className="field sm"><span>{t('admin.audit.action', 'Action')}</span>
          <input value={action} placeholder="auth." onChange={(e) => setAction(e.target.value)} /></label>
        <label className="field sm"><span>{t('admin.user', 'User')}</span>
          <input value={user} onChange={(e) => setUser(e.target.value)} /></label>
      </div>
      {verify ? <div className={`alert ${verify.ok ? 'ok' : 'error'}`}>{verify.text}</div> : null}
      <div className="scroll-x">
        <table className="table compact responsive">
          <thead><tr><th>#</th><th>{t('admin.audit.when', 'When')}</th><th>{t('admin.audit.who', 'Who')}</th><th>{t('admin.module', 'Module')}</th><th>{t('admin.audit.action', 'Action')}</th><th>{t('admin.audit.entity', 'Record')}</th><th>{t('admin.audit.details', 'Details')}</th><th>{t('admin.device', 'Device')}</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="num">{r.id}</td>
                <td data-label={t('admin.audit.when', 'When')} className="nowrap">{plantDateTime(r.timestampUtc, tz)}</td>
                <td data-label={t('admin.audit.who', 'Who')}>{r.userName}</td>
                <td data-label={t('admin.module', 'Module')}>{r.moduleKey ?? '—'}</td>
                <td data-label={t('admin.audit.action', 'Action')} className="mono">{r.action}</td>
                <td data-label={t('admin.audit.entity', 'Record')} className="mono">{r.entityType} {r.entityId.slice(0, 12)}</td>
                <td data-label={t('admin.audit.details', 'Details')} className="mono details" title={r.details ?? ''}>{r.details}</td>
                <td data-label={t('admin.device', 'Device')} className="mono" title={r.userAgent ?? ''}>{r.ipAddress} {r.userAgent ? `· ${deviceName(r.userAgent)}` : ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rows.length >= 100 ? <button type="button" className="btn ghost" onClick={() => void load(rows[rows.length - 1].id)}>{t('admin.audit.more', 'Older entries')}</button> : null}
    </div>
  );
}
