import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, qs } from '../../api/client';
import type { AuditRow } from '../../api/types';
import { useSession } from '../../auth/Session';
import { plantDateTime } from '../../util/format';

export function AuditPage() {
  const { t } = useTranslation();
  const { plant, me } = useSession();
  const [rows, setRows] = useState<AuditRow[]>([]);
  const [verify, setVerify] = useState<string | null>(null);

  const load = useCallback(async (before?: number) => {
    const page = await api.get<AuditRow[]>(`api/admin/audit${qs({ take: 100, before })}`);
    setRows((r) => (before ? [...r, ...page] : page));
  }, []);
  useEffect(() => { void load(); }, [load]);

  const runVerify = async () => {
    const r = await api.get<{ intact: boolean; firstBrokenId: number | null }>('api/admin/audit/verify');
    setVerify(r.intact ? t('admin.audit.intact') : t('admin.audit.broken', { id: r.firstBrokenId }));
  };

  return (
    <div className="panel">
      <div className="panel-hd">
        <h2>{t('admin.audit.title')}</h2>
        {me?.isSuperAdmin ? <button type="button" className="btn" onClick={() => void runVerify()}>{t('admin.audit.verify')}</button> : null}
      </div>
      {verify ? <div className={`alert ${verify === t('admin.audit.intact') ? 'ok' : 'error'}`}>{verify}</div> : null}
      <div className="scroll-x">
        <table className="table compact">
          <thead><tr><th>#</th><th>{t('admin.audit.when')}</th><th>{t('admin.audit.who')}</th><th>{t('admin.audit.action')}</th><th>{t('admin.audit.entity')}</th><th>{t('admin.audit.details')}</th><th>IP</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="num">{r.id}</td>
                <td className="nowrap">{plantDateTime(r.timestampUtc, plant?.timeZone ?? 'UTC')}</td>
                <td>{r.userName}</td>
                <td className="mono">{r.action}</td>
                <td className="mono">{r.entityType} {r.entityId.slice(0, 8)}</td>
                <td className="mono details">{r.details}</td>
                <td className="mono">{r.ipAddress}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rows.length >= 100 ? <button type="button" className="btn ghost" onClick={() => void load(rows[rows.length - 1].id)}>{t('admin.audit.more')}</button> : null}
    </div>
  );
}
