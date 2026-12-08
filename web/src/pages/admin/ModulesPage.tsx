import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { AdminModule } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Icon, iconNames } from '../../components/Icon';

/** The module registry: modules register themselves at start-up; here they are switched on or off, named and ordered. */
export function ModulesPage() {
  const { t } = useTranslation();
  const { reload } = useSession();
  const [rows, setRows] = useState<AdminModule[]>([]);
  const [editing, setEditing] = useState<AdminModule | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => setRows(await api.get<AdminModule[]>('api/admin/modules')), []);
  useEffect(() => { void load(); }, [load]);

  const save = async (m: AdminModule) => {
    setError(null);
    try {
      await api.put(`api/admin/modules/${m.key}`, { displayName: m.displayName, description: m.description, icon: m.icon, sortOrder: m.sortOrder, isActive: m.isActive });
      setEditing(null);
      await load();
      await reload();
    } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  return (
    <div className="panel">
      <div className="panel-hd">
        <h2>{t('nav.modules', 'Modules')}</h2>
        <p className="meta">{t('admin.modulesHint', 'A module appears here when it is installed on the server. An inactive module is hidden from everyone and its API refuses every call.')}</p>
      </div>
      {error ? <div className="alert error" role="alert">{error}</div> : null}
      <div className="module-admin-grid">
        {rows.map((m) => editing?.key === m.key ? (
          <form key={m.key} className="module-admin editing stack" onSubmit={(e) => { e.preventDefault(); void save(editing); }}>
            <label className="field"><span>{t('admin.name', 'Name')}</span><input value={editing.displayName} maxLength={100} required onChange={(e) => setEditing({ ...editing, displayName: e.target.value })} /></label>
            <label className="field"><span>{t('admin.description', 'Description')}</span><input value={editing.description} maxLength={500} onChange={(e) => setEditing({ ...editing, description: e.target.value })} /></label>
            <div className="form-row">
              <label className="field sm"><span>{t('admin.icon', 'Icon')}</span>
                <select value={editing.icon} onChange={(e) => setEditing({ ...editing, icon: e.target.value })}>{iconNames.map((n) => <option key={n}>{n}</option>)}</select></label>
              <label className="field sm"><span>{t('admin.order', 'Order')}</span>
                <input type="number" min={0} max={10000} value={editing.sortOrder} onChange={(e) => setEditing({ ...editing, sortOrder: Number(e.target.value) })} /></label>
            </div>
            <label className="check"><input type="checkbox" checked={editing.isActive} disabled={!m.isInstalled} onChange={(e) => setEditing({ ...editing, isActive: e.target.checked })} />{t('admin.moduleActive', 'Active')}</label>
            <div className="toolbar"><button className="btn primary">{t('app.save', 'Save')}</button><button type="button" className="btn ghost" onClick={() => setEditing(null)}>{t('app.cancel', 'Cancel')}</button></div>
          </form>
        ) : (
          <div key={m.key} className={`module-admin${m.isActive ? '' : ' off'}`}>
            <span className="tile-icon"><Icon name={m.icon} size={26} /></span>
            <div className="grow">
              <b>{m.displayName}</b> <span className="mono muted">{m.route}</span>
              <div className="muted small">{m.description}</div>
              <div className="chips">
                {m.isActive ? <span className="pill pill-running">{t('admin.active', 'active')}</span> : <span className="pill pill-idle">{t('admin.inactive', 'inactive')}</span>}
                {!m.isInstalled ? <span className="pill pill-stopped">{t('admin.notInstalled', 'not installed')}</span> : null}
                <span className="badge">{m.permissions} {t('admin.permissionsShort', 'permissions')}</span>
              </div>
            </div>
            <button type="button" className="btn sm" onClick={() => setEditing(m)}>{t('app.edit', 'Edit')}</button>
          </div>
        ))}
      </div>
    </div>
  );
}
