import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { PermissionGroup, Role } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Icon } from '../../components/Icon';

interface Form {
  id?: string; key: string; name: string; description: string; isActive: boolean; requiresDataScope: boolean;
  idleTimeoutMinutes: string; absoluteTimeoutHours: string; permissions: string[]; isSystem: boolean; locked: boolean;
}

/** Roles bundle permissions. Modules declare permissions; administrators decide who gets which bundle. */
export function RolesPage() {
  const { t } = useTranslation();
  const { me } = useSession();
  const [roles, setRoles] = useState<Role[]>([]);
  const [groups, setGroups] = useState<PermissionGroup[]>([]);
  const [form, setForm] = useState<Form | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    const [r, g] = await Promise.all([api.get<Role[]>('api/admin/roles'), api.get<PermissionGroup[]>('api/admin/permissions')]);
    setRoles(r);
    setGroups(g);
  }, []);
  useEffect(() => { void load(); }, [load]);

  const open = (r?: Role) => {
    setError(null);
    setForm(r ? {
      id: r.id, key: r.key, name: r.name, description: r.description, isActive: r.isActive, requiresDataScope: r.requiresDataScope,
      idleTimeoutMinutes: r.idleTimeoutMinutes?.toString() ?? '', absoluteTimeoutHours: r.absoluteTimeoutHours?.toString() ?? '',
      permissions: r.permissions, isSystem: r.isSystem, locked: r.key === 'super-admin' || (r.isSystem && !me?.isSuperAdmin),
    } : { key: '', name: '', description: '', isActive: true, requiresDataScope: false, idleTimeoutMinutes: '', absoluteTimeoutHours: '', permissions: [], isSystem: false, locked: false });
  };

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (!form) return;
    setError(null);
    const body = {
      key: form.key, name: form.name, description: form.description, isActive: form.isActive, requiresDataScope: form.requiresDataScope,
      idleTimeoutMinutes: form.idleTimeoutMinutes ? Number(form.idleTimeoutMinutes) : null,
      absoluteTimeoutHours: form.absoluteTimeoutHours ? Number(form.absoluteTimeoutHours) : null,
      permissions: form.permissions,
    };
    try {
      if (form.id) await api.put(`api/admin/roles/${form.id}`, body); else await api.post('api/admin/roles', body);
      setForm(null);
      await load();
    } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  const remove = async () => {
    if (!form?.id || !window.confirm(t('admin.confirmDeleteRole', 'Delete this role?'))) return;
    try { await api.del(`api/admin/roles/${form.id}`); setForm(null); await load(); }
    catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  const toggle = (key: string) => form && setForm({ ...form, permissions: form.permissions.includes(key) ? form.permissions.filter((p) => p !== key) : [...form.permissions, key] });

  return (
    <div className="split">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('nav.roles', 'Roles')}</h2>
          <button type="button" className="btn primary" onClick={() => open()}><Icon name="plus" size={16} />{t('admin.addRole', 'Add role')}</button>
        </div>
        <div className="scroll-x">
          <table className="table responsive">
            <thead><tr><th>{t('admin.role', 'Role')}</th><th>{t('admin.permissions', 'Permissions')}</th><th>{t('admin.users', 'Users')}</th><th>{t('admin.timeout', 'Session')}</th><th /></tr></thead>
            <tbody>
              {roles.map((r) => (
                <tr key={r.id} className={form?.id === r.id ? 'selected' : ''}>
                  <td data-label={t('admin.role', 'Role')}>
                    <b>{r.name}</b> {r.isSystem ? <span className="badge">{t('admin.system', 'system')}</span> : null}
                    {!r.isActive ? <span className="pill pill-idle">{t('admin.inactive', 'inactive')}</span> : null}
                    {r.requiresDataScope ? <span className="badge">{t('admin.scoped', 'scope required')}</span> : null}
                    <div className="muted small">{r.description}</div>
                  </td>
                  <td data-label={t('admin.permissions', 'Permissions')}>{r.permissions[0] === '*' ? t('admin.everything', 'Everything') : r.permissions.length}</td>
                  <td data-label={t('admin.users', 'Users')}>{r.holders}</td>
                  <td data-label={t('admin.timeout', 'Session')} className="nowrap">
                    {r.idleTimeoutMinutes ? `${r.idleTimeoutMinutes} min` : t('admin.default', 'default')}{' / '}{r.absoluteTimeoutHours ? `${r.absoluteTimeoutHours} h` : t('admin.default', 'default')}
                  </td>
                  <td><button type="button" className="btn sm" onClick={() => open(r)}>{r.key === 'super-admin' ? t('admin.view', 'View') : t('app.edit', 'Edit')}</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {form ? (
        <form className="panel editor stack" onSubmit={save}>
          <div className="panel-hd">
            <h2>{form.id ? form.name : t('admin.addRole', 'Add role')}</h2>
            <button type="button" className="icon-btn" aria-label={t('app.close', 'Close')} onClick={() => setForm(null)}><Icon name="x" /></button>
          </div>
          {error ? <div className="alert error" role="alert">{error}</div> : null}
          {form.locked ? <div className="alert">{form.key === 'super-admin' ? t('admin.superLocked', 'The Super Admin role always has every permission.') : t('admin.systemLocked', 'Only a Super Admin can change system roles.')}</div> : null}
          <fieldset disabled={form.locked} className="stack plain">
            <div className="form-row">
              <label className="field"><span>{t('admin.name', 'Name')}</span><input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required maxLength={100} /></label>
              <label className="field"><span>{t('admin.key', 'Key')}</span>
                <input value={form.key} disabled={!!form.id} pattern="[a-z0-9-]+" onChange={(e) => setForm({ ...form, key: e.target.value })} required maxLength={64} /></label>
            </div>
            <label className="field"><span>{t('admin.description', 'Description')}</span><input value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} maxLength={500} /></label>
            <div className="form-row">
              <label className="field sm"><span>{t('admin.idle', 'Idle timeout (min)')}</span>
                <input type="number" min={1} max={1440} value={form.idleTimeoutMinutes} placeholder="30" onChange={(e) => setForm({ ...form, idleTimeoutMinutes: e.target.value })} /></label>
              <label className="field sm"><span>{t('admin.absolute', 'Max session (h)')}</span>
                <input type="number" min={1} max={720} value={form.absoluteTimeoutHours} placeholder="12" onChange={(e) => setForm({ ...form, absoluteTimeoutHours: e.target.value })} /></label>
            </div>
            <p className="hint">{t('admin.timeoutHint', 'Leave empty for the default. A user with several roles gets the shortest timeout set on any of them. Use long timeouts only for wall displays that show data.')}</p>
            <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />{t('admin.roleActive', 'Active')}</label>
            <label className="check"><input type="checkbox" checked={form.requiresDataScope} onChange={(e) => setForm({ ...form, requiresDataScope: e.target.checked })} />
              {t('admin.requiresScope', 'Holders see only records in their data scope (nothing until a scope is set)')}</label>

            {groups.map((g) => (
              <fieldset key={g.moduleKey} className="fieldset">
                <legend>{g.moduleName}</legend>
                <div className="check-grid wide">
                  {g.permissions.map((p) => (
                    <label key={p.key} className="check" title={p.key}>
                      <input type="checkbox" checked={form.permissions.includes('*') || form.permissions.includes(p.key)} onChange={() => toggle(p.key)} />
                      <span><b>{p.name}</b><span className="muted small block">{p.description}</span></span>
                    </label>
                  ))}
                </div>
              </fieldset>
            ))}
          </fieldset>
          {!form.locked ? (
            <div className="toolbar">
              <button className="btn primary">{t('app.save', 'Save')}</button>
              {form.id && !form.isSystem ? <button type="button" className="btn danger" onClick={() => void remove()}>{t('app.delete', 'Delete')}</button> : null}
            </div>
          ) : null}
        </form>
      ) : null}
    </div>
  );
}
