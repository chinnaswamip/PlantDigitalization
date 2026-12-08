import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import { Permissions, type AdminUser, type Role, type ScopeRule, type ScopeTypes, type ScopeValue } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Icon } from '../../components/Icon';
import { plantDateTime, localZone } from '../../util/format';

interface Grant { roleId: string; plantId: string | null }
interface Form {
  id?: string; userName: string; email: string; displayName: string; isActive: boolean; password: string; preferredLanguage: string; roles: Grant[];
}

const empty: Form = { userName: '', email: '', displayName: '', isActive: true, password: '', preferredLanguage: 'en', roles: [] };

const scopeTypeLabel: Record<string, string> = {
  plant: 'Plants', section: 'Sections', line: 'Lines', machine: 'Machines', own: 'Only their own records',
};

export function UsersPage() {
  const { t } = useTranslation();
  const { me, plant, canAnywhere } = useSession();
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [roles, setRoles] = useState<Role[]>([]);
  const [search, setSearch] = useState('');
  const [form, setForm] = useState<Form | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const manageUsers = canAnywhere(Permissions.UsersManage);
  const manageScopes = canAnywhere(Permissions.ScopesManage);
  const plants = me?.plants ?? [];
  const tz = plant?.timeZone ?? localZone;

  const load = useCallback(async () => {
    if (!manageUsers) return;
    const [u, r] = await Promise.all([api.get<AdminUser[]>('api/admin/users'), api.get<Role[]>('api/admin/roles')]);
    setUsers(u);
    setRoles(r);
  }, [manageUsers]);
  useEffect(() => { void load(); }, [load]);

  const plantName = (id: string | null) => (id ? plants.find((p) => p.id === id)?.name ?? '—' : t('admin.allPlants', 'All plants'));
  const roleById = useMemo(() => new Map(roles.map((r) => [r.id, r])), [roles]);

  // On narrow screens the editor sits under the list; bring it into view when a user is opened.
  useEffect(() => {
    if (form && window.innerWidth < 1100) document.querySelector('.editor')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [form?.id, form === null]); // eslint-disable-line react-hooks/exhaustive-deps

  const filtered = users.filter((u) => !search || `${u.userName} ${u.displayName} ${u.email ?? ''}`.toLowerCase().includes(search.toLowerCase()));

  const edit = (u: AdminUser) => {
    setError(null); setNotice(null);
    setForm({ id: u.id, userName: u.userName, email: u.email ?? '', displayName: u.displayName, isActive: u.isActive, password: '',
      preferredLanguage: u.preferredLanguage, roles: u.roles.map((r) => ({ roleId: r.roleId, plantId: r.plantId })) });
  };

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (!form) return;
    setError(null);
    const body = { ...form, email: form.email || null, password: form.id ? null : form.password, id: undefined };
    try {
      const r = form.id ? await api.put<{ id: string }>(`api/admin/users/${form.id}`, body) : await api.post<{ id: string }>('api/admin/users', body);
      setNotice(t('admin.saved', 'Saved.'));
      await load();
      setForm({ ...form, id: r.id, password: '' });
    } catch (err) {
      setError(err instanceof ApiError ? err.text : t('app.error', 'Something went wrong.'));
    }
  };

  const resetPassword = async () => {
    if (!form?.id) return;
    const pw = window.prompt(t('admin.newPasswordPrompt', 'New temporary password (at least 12 characters). The user must change it at next sign-in.'));
    if (!pw) return;
    try {
      await api.post(`api/admin/users/${form.id}/reset-password`, { newPassword: pw });
      setNotice(t('admin.passwordReset', 'Password reset. The user has been signed out everywhere.'));
    } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  const endSessions = async () => {
    if (!form?.id) return;
    try {
      const r = await api.post<{ revoked: number }>(`api/admin/users/${form.id}/sessions/revoke-all`);
      setNotice(t('admin.sessionsEnded', '{{n}} session(s) ended.', { n: r.revoked }));
      await load();
    } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  if (!manageUsers) {
    return <div className="panel empty">{t('admin.scopesOnly', 'You can set data scope from a user’s page; ask an administrator with user management for the list.')}</div>;
  }

  return (
    <div className="split">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('nav.users', 'Users')} <span className="muted">({users.length})</span></h2>
          <div className="toolbar">
            <input type="search" placeholder={t('admin.search', 'Search')} aria-label={t('admin.search', 'Search')} value={search} onChange={(e) => setSearch(e.target.value)} />
            <button type="button" className="btn primary" onClick={() => { setForm({ ...empty, roles: [] }); setError(null); setNotice(null); }}>
              <Icon name="plus" size={16} />{t('admin.addUser', 'Add user')}
            </button>
          </div>
        </div>
        <div className="scroll-x">
          <table className="table responsive">
            <thead><tr><th>{t('admin.user', 'User')}</th><th>{t('admin.roles', 'Roles')}</th><th>{t('admin.status', 'Status')}</th><th>{t('admin.lastSignIn', 'Last sign-in')}</th><th /></tr></thead>
            <tbody>
              {filtered.map((u) => (
                <tr key={u.id} className={form?.id === u.id ? 'selected' : ''}>
                  <td data-label={t('admin.user', 'User')}><b>{u.displayName}</b><div className="muted mono">{u.userName}</div></td>
                  <td data-label={t('admin.roles', 'Roles')}>
                    <div className="chips">{u.roles.map((r) => <span key={r.roleId + (r.plantId ?? '')} className="badge">{r.roleName} · {plantName(r.plantId)}</span>)}</div>
                  </td>
                  <td data-label={t('admin.status', 'Status')}>
                    {!u.isActive ? <span className="pill pill-idle">{t('admin.inactive', 'inactive')}</span>
                      : u.lockedOut ? <span className="pill pill-stopped">{t('admin.locked', 'locked')}</span>
                      : u.mustChangePassword ? <span className="pill pill-warning">{t('admin.mustChange', 'must change password')}</span>
                      : <span className="pill pill-running">{t('admin.active', 'active')}</span>}
                    {u.activeSessions ? <span className="muted small"> · {u.activeSessions} {t('admin.sessionsShort', 'session(s)')}</span> : null}
                  </td>
                  <td data-label={t('admin.lastSignIn', 'Last sign-in')} className="nowrap">{u.lastSignInUtc ? plantDateTime(u.lastSignInUtc, tz) : '—'}</td>
                  <td><button type="button" className="btn sm" onClick={() => edit(u)}>{t('app.edit', 'Edit')}</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {form ? (
        <div className="panel editor" aria-label={t('admin.userEditor', 'User details')}>
          <div className="panel-hd">
            <h2>{form.id ? form.displayName || form.userName : t('admin.addUser', 'Add user')}</h2>
            <button type="button" className="icon-btn" aria-label={t('app.close', 'Close')} onClick={() => setForm(null)}><Icon name="x" /></button>
          </div>
          {error ? <div className="alert error" role="alert">{error}</div> : null}
          {notice ? <div className="alert ok" role="status">{notice}</div> : null}
          <form onSubmit={save} className="stack">
            <div className="form-row">
              <label className="field"><span>{t('admin.userName', 'User name')}</span>
                <input value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} required minLength={3} maxLength={100} autoComplete="off" /></label>
              <label className="field"><span>{t('admin.displayName', 'Name')}</span>
                <input value={form.displayName} onChange={(e) => setForm({ ...form, displayName: e.target.value })} required maxLength={200} /></label>
            </div>
            <div className="form-row">
              <label className="field"><span>{t('admin.email', 'Email (optional)')}</span>
                <input type="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} maxLength={256} /></label>
              {!form.id ? (
                <label className="field"><span>{t('admin.firstPassword', 'First password (they must change it)')}</span>
                  <input type="password" value={form.password} onChange={(e) => setForm({ ...form, password: e.target.value })} required minLength={12} maxLength={128} autoComplete="new-password" /></label>
              ) : null}
            </div>
            <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />{t('admin.isActive', 'Active (can sign in)')}</label>

            <fieldset className="fieldset">
              <legend>{t('admin.roles', 'Roles')}</legend>
              {form.roles.map((g, i) => {
                const role = roleById.get(g.roleId);
                return (
                  <div className="form-row tight" key={i}>
                    <select aria-label={t('admin.role', 'Role')} value={g.roleId} onChange={(e) => {
                      const r = roleById.get(e.target.value);
                      const next = [...form.roles];
                      next[i] = { roleId: e.target.value, plantId: r?.isGlobal ? null : g.plantId ?? plants[0]?.id ?? null };
                      setForm({ ...form, roles: next });
                    }}>
                      {roles.filter((r) => r.isActive || r.id === g.roleId).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
                    </select>
                    {role?.isGlobal ? <span className="muted">{t('admin.allPlants', 'All plants')}</span> : (
                      <select aria-label={t('app.plant', 'Plant')} value={g.plantId ?? ''} onChange={(e) => {
                        const next = [...form.roles];
                        next[i] = { ...g, plantId: e.target.value };
                        setForm({ ...form, roles: next });
                      }}>
                        {plants.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                      </select>
                    )}
                    <button type="button" className="icon-btn" aria-label={t('app.delete', 'Remove')} onClick={() => setForm({ ...form, roles: form.roles.filter((_, j) => j !== i) })}><Icon name="x" size={16} /></button>
                  </div>
                );
              })}
              <button type="button" className="btn sm" disabled={roles.length === 0} onClick={() => {
                const r = roles.find((x) => x.isActive && !x.isGlobal) ?? roles[0];
                setForm({ ...form, roles: [...form.roles, { roleId: r.id, plantId: r.isGlobal ? null : plant?.id ?? plants[0]?.id ?? null }] });
              }}><Icon name="plus" size={14} />{t('admin.addRole', 'Add role')}</button>
              <p className="hint">{t('admin.rolesHint', 'A user can open a module when one of their roles gives any of its permissions. Roles hold for one plant, except global ones.')}</p>
            </fieldset>

            <div className="toolbar">
              <button className="btn primary">{t('app.save', 'Save')}</button>
              {form.id ? <button type="button" className="btn" onClick={() => void resetPassword()}><Icon name="key" size={16} />{t('admin.resetPassword', 'Reset password')}</button> : null}
              {form.id && canAnywhere(Permissions.SessionsManage) ? <button type="button" className="btn danger" onClick={() => void endSessions()}><Icon name="logout" size={16} />{t('admin.endSessions', 'Sign out everywhere')}</button> : null}
            </div>
          </form>

          {form.id && manageScopes ? <ScopeEditor userId={form.id} /> : null}
        </div>
      ) : null}
    </div>
  );
}

/** Data scope per module: which records the user reaches. Empty = everything in their plants (unless their role requires scope). */
function ScopeEditor({ userId }: { userId: string }) {
  const { t } = useTranslation();
  const [types, setTypes] = useState<ScopeTypes[]>([]);
  const [rules, setRules] = useState<ScopeRule[]>([]);
  const [values, setValues] = useState<Record<string, ScopeValue[]>>({});
  const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);

  const load = useCallback(async () => {
    const [ty, ru] = await Promise.all([api.get<ScopeTypes[]>('api/admin/scopes/types'), api.get<ScopeRule[]>(`api/admin/users/${userId}/scopes`)]);
    setTypes(ty);
    setRules(ru);
    const all: Record<string, ScopeValue[]> = {};
    for (const m of ty)
      for (const type of m.types.filter((x) => x !== 'own'))
        all[`${m.moduleKey}:${type}`] = await api.get<ScopeValue[]>(`api/admin/scopes/values?moduleKey=${encodeURIComponent(m.moduleKey)}&type=${encodeURIComponent(type)}`);
    setValues(all);
  }, [userId]);
  useEffect(() => { void load(); }, [load]);

  const toggle = (moduleKey: string, type: string, value: string) => {
    const has = rules.some((r) => r.moduleKey === moduleKey && r.type === type && r.value === value);
    setRules(has ? rules.filter((r) => !(r.moduleKey === moduleKey && r.type === type && r.value === value)) : [...rules, { moduleKey, type, value }]);
  };

  const save = async (moduleKey: string) => {
    setMessage(null);
    try {
      await api.put(`api/admin/users/${userId}/scopes`, { moduleKey, rules: rules.filter((r) => r.moduleKey === moduleKey).map((r) => ({ type: r.type, value: r.value })) });
      setMessage({ ok: true, text: t('admin.scopeSaved', 'Data scope saved.') });
    } catch (err) {
      setMessage({ ok: false, text: err instanceof ApiError ? err.text : t('app.error') });
    }
  };

  return (
    <section className="scope-editor">
      <h3><Icon name="shield" size={18} /> {t('admin.dataScope', 'Data scope')}</h3>
      <p className="hint">{t('admin.scopeHint', 'Limit which records this user reaches in each module. Nothing ticked: everything in their plants. Different kinds combine (line AND own); several values of one kind are alternatives.')}</p>
      {message ? <div className={`alert ${message.ok ? 'ok' : 'error'}`} role="status">{message.text}</div> : null}
      {types.map((m) => (
        <details key={m.moduleKey} className="scope-module">
          <summary><b>{m.moduleName}</b> <span className="muted">({rules.filter((r) => r.moduleKey === m.moduleKey).length} {t('admin.rules', 'rules')})</span></summary>
          {m.types.map((type) => type === 'own' ? (
            <label key={type} className="check">
              <input type="checkbox" checked={rules.some((r) => r.moduleKey === m.moduleKey && r.type === 'own')}
                onChange={() => toggle(m.moduleKey, 'own', '')} />{scopeTypeLabel.own}
            </label>
          ) : (
            <fieldset key={type} className="fieldset">
              <legend>{scopeTypeLabel[type] ?? type}</legend>
              <div className="check-grid">
                {(values[`${m.moduleKey}:${type}`] ?? []).map((v) => (
                  <label key={v.value} className="check">
                    <input type="checkbox" checked={rules.some((r) => r.moduleKey === m.moduleKey && r.type === type && r.value === v.value)}
                      onChange={() => toggle(m.moduleKey, type, v.value)} />{v.label}
                  </label>
                ))}
                {(values[`${m.moduleKey}:${type}`] ?? []).length === 0 ? <span className="muted">{t('admin.noValues', 'Nothing to choose yet.')}</span> : null}
              </div>
            </fieldset>
          ))}
          <button type="button" className="btn sm primary" onClick={() => void save(m.moduleKey)}>{t('admin.saveScope', 'Save scope for {{m}}', { m: m.moduleName })}</button>
        </details>
      ))}
    </section>
  );
}
