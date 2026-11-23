import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { AdminMachine, AdminUser, RoleDefinition } from '../../api/types';
import { useSession } from '../../auth/Session';
import { plantDateTime } from '../../util/format';

interface Form {
  id: string | null; userName: string; email: string; displayName: string; isActive: boolean; password: string;
  preferredLanguage: string; roles: { roleKey: string; plantId: string | null }[]; machineIds: string[];
}

export function UsersPage() {
  const { t } = useTranslation();
  const { plant, me } = useSession();
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [roles, setRoles] = useState<RoleDefinition[]>([]);
  const [machines, setMachines] = useState<AdminMachine[]>([]);
  const [form, setForm] = useState<Form | null>(null);
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  const [notice, setNotice] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!plant) return;
    const [u, r, m] = await Promise.all([
      api.get<AdminUser[]>('api/admin/users'),
      api.get<RoleDefinition[]>('api/admin/roles'),
      api.get<AdminMachine[]>(`api/admin/plants/${plant.id}/machines`).catch(() => [] as AdminMachine[]),
    ]);
    setUsers(u); setRoles(r); setMachines(m.filter((x) => x.isActive));
  }, [plant]);
  useEffect(() => { void load(); }, [load]);

  const roleName = (k: string) => roles.find((r) => r.key === k)?.name ?? k;
  const plantName = (id: string | null) => (id ? me?.plants.find((p) => p.id === id)?.name ?? '' : 'all plants');

  // The form edits roles for the selected plant; roles elsewhere are kept untouched by the server.
  const roleHere = form?.roles.find((r) => r.plantId === plant?.id)?.roleKey ?? '';
  const isSuper = !!form?.roles.some((r) => r.roleKey === 'super-admin');
  const setRoleHere = (key: string) => setForm((f) => f && ({
    ...f,
    roles: [...f.roles.filter((r) => r.plantId !== plant?.id && r.roleKey !== 'super-admin'), ...(isSuper ? [{ roleKey: 'super-admin', plantId: null }] : []), ...(key ? [{ roleKey: key, plantId: plant!.id }] : [])],
  }));
  const setSuper = (on: boolean) => setForm((f) => f && ({ ...f, roles: [...f.roles.filter((r) => r.roleKey !== 'super-admin'), ...(on ? [{ roleKey: 'super-admin', plantId: null }] : [])] }));

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (!form) return;
    setErrors({});
    try {
      const body = { ...form, email: form.email || null, password: form.id ? null : form.password };
      if (form.id) await api.put(`api/admin/users/${form.id}`, body); else await api.post('api/admin/users', body);
      setForm(null);
      await load();
    } catch (err) {
      if (err instanceof ApiError) setErrors(Object.keys(err.errors).length ? err.errors : { form: [err.message] });
    }
  };

  const resetPassword = async (u: AdminUser) => {
    const pw = window.prompt(t('admin.users.newPassword'));
    if (!pw) return;
    try {
      await api.post(`api/admin/users/${u.id}/reset-password`, { newPassword: pw });
      setNotice(`${u.userName}: ${t('admin.users.mustChange')}`);
      await load();
    } catch (err) {
      if (err instanceof ApiError) setNotice(Object.values(err.errors).flat().join(' ') || err.message);
    }
  };

  const err = (k: string) => (errors[k] ? <em className="err">{errors[k].join(' ')}</em> : null);
  const assignable = roles.filter((r) => !r.globalScope);

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('admin.users.title')}</h2>
          <button type="button" className="btn primary" onClick={() => { setErrors({}); setForm({ id: null, userName: '', email: '', displayName: '', isActive: true, password: '', preferredLanguage: 'en', roles: [], machineIds: [] }); }}>+ {t('admin.users.new')}</button>
        </div>
        {notice ? <div className="alert ok">{notice}</div> : null}
        <div className="scroll-x">
          <table className="table">
            <thead><tr><th>{t('admin.users.userName')}</th><th>{t('admin.users.displayName')}</th><th>{t('admin.users.roles')}</th><th>{t('admin.users.lastSignIn')}</th><th>{t('admin.users.active')}</th><th /></tr></thead>
            <tbody>
              {users.map((u) => (
                <tr key={u.id} className={u.isActive ? '' : 'row-offline'}>
                  <td><b>{u.userName}</b>{u.lockedOut ? <span className="pill pill-stopped">{t('admin.users.locked')}</span> : null}</td>
                  <td>{u.displayName}</td>
                  <td>{u.roles.map((r) => `${roleName(r.roleKey)}${r.plantId ? ` · ${plantName(r.plantId)}` : ''}`).join(', ') || '—'}</td>
                  <td>{u.lastSignInUtc ? plantDateTime(u.lastSignInUtc, plant?.timeZone ?? 'UTC') : '—'}</td>
                  <td>{u.isActive ? t('app.yes') : t('app.no')}</td>
                  <td className="nowrap">
                    <button type="button" className="btn sm ghost" onClick={() => { setErrors({}); setForm({ id: u.id, userName: u.userName, email: u.email ?? '', displayName: u.displayName, isActive: u.isActive, password: '', preferredLanguage: u.preferredLanguage, roles: u.roles, machineIds: u.machineIds }); }}>{t('app.edit')}</button>
                    <button type="button" className="btn sm ghost" onClick={() => void resetPassword(u)}>{t('admin.users.resetPassword')}</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {form ? (
        <form className="panel" onSubmit={save}>
          <h3>{form.id ? form.userName : t('admin.users.new')}</h3>
          {errors.form ? <div className="alert error">{errors.form[0]}</div> : null}
          {errors.roles ? <div className="alert error">{errors.roles[0]}</div> : null}
          <div className="form-row">
            <label className="field"><span>{t('admin.users.userName')}</span><input value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })} required autoComplete="off" />{err('userName')}</label>
            <label className="field"><span>{t('admin.users.displayName')}</span><input value={form.displayName} onChange={(e) => setForm({ ...form, displayName: e.target.value })} required />{err('displayName')}</label>
            <label className="field"><span>{t('admin.users.email')}</span><input type="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} />{err('email')}</label>
            {!form.id ? <label className="field"><span>{t('admin.users.password')}</span><input type="password" minLength={10} value={form.password} onChange={(e) => setForm({ ...form, password: e.target.value })} required autoComplete="new-password" />{err('password')}</label> : null}
            <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /><span>{t('admin.users.active')}</span></label>
          </div>
          <div className="form-row">
            <label className="field"><span>{t('admin.users.roles')} · {plant?.name}</span>
              <select value={roleHere} onChange={(e) => setRoleHere(e.target.value)}>
                <option value="">—</option>
                {assignable.map((r) => <option key={r.key} value={r.key}>{r.name}</option>)}
              </select>
              <em className="hint">{assignable.find((r) => r.key === roleHere)?.description}</em>
            </label>
            {me?.isSuperAdmin ? <label className="check"><input type="checkbox" checked={isSuper} onChange={(e) => setSuper(e.target.checked)} /><span>Super Admin (all plants)</span></label> : null}
          </div>
          {roleHere === 'operator' ? (
            <div className="field">
              <span>{t('admin.users.machines')}</span>
              <p className="hint">{t('admin.users.machinesHint')}</p>
              <div className="check-grid">
                {machines.map((m) => (
                  <label className="check" key={m.id}>
                    <input type="checkbox" checked={form.machineIds.includes(m.id)}
                      onChange={(e) => setForm({ ...form, machineIds: e.target.checked ? [...form.machineIds, m.id] : form.machineIds.filter((x) => x !== m.id) })} />
                    <span>{m.displayName}</span>
                  </label>
                ))}
              </div>
            </div>
          ) : null}
          <div className="toolbar">
            <button className="btn primary">{t('app.save')}</button>
            <button type="button" className="btn ghost" onClick={() => setForm(null)}>{t('app.cancel')}</button>
          </div>
        </form>
      ) : null}
    </div>
  );
}
