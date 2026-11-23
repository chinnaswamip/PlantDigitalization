import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { OrgPlant } from '../../api/types';
import { useSession } from '../../auth/Session';

export function OrganisationPage() {
  const { t } = useTranslation();
  const { me, reload } = useSession();
  const [plants, setPlants] = useState<OrgPlant[]>([]);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => setPlants(await api.get<OrgPlant[]>('api/admin/plants')), []);
  useEffect(() => { void load(); }, [load]);

  const run = async (fn: () => Promise<unknown>) => {
    setError(null);
    try { await fn(); await load(); await reload(); }
    catch (e) { setError(e instanceof ApiError ? Object.values(e.errors).flat()[0] ?? e.message : t('app.error')); }
  };

  const addPlant = () => {
    const code = window.prompt(`${t('admin.org.code')} (e.g. YKK-PUNE)`);
    if (!code) return;
    const name = window.prompt(t('admin.org.name')) ?? code;
    const timeZone = window.prompt(t('admin.org.timeZone'), 'Asia/Kolkata') ?? 'Asia/Kolkata';
    void run(() => api.post('api/admin/plants', { code, name, timeZone, isActive: true }));
  };
  const editPlant = (p: OrgPlant) => {
    const name = window.prompt(t('admin.org.name'), p.name);
    if (!name) return;
    const timeZone = window.prompt(t('admin.org.timeZone'), p.timeZone) ?? p.timeZone;
    void run(() => api.put(`api/admin/plants/${p.id}`, { code: p.code, name, timeZone, isActive: p.isActive }));
  };
  const addSection = (p: OrgPlant) => {
    const name = window.prompt(t('admin.org.newSection'));
    if (name) void run(() => api.post(`api/admin/plants/${p.id}/sections`, { name, sortOrder: p.sections.length }));
  };
  const addLine = (p: OrgPlant, sectionId: string, count: number) => {
    const name = window.prompt(t('admin.org.newLine'));
    if (name) void run(() => api.post(`api/admin/plants/${p.id}/lines`, { sectionId, code: '', name, sortOrder: count }));
  };

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('admin.org.title')}</h2>
          {me?.isSuperAdmin ? <button type="button" className="btn primary" onClick={addPlant}>+ {t('admin.org.newPlant')}</button> : null}
        </div>
        {error ? <div className="alert error">{error}</div> : null}
        {plants.map((p) => (
          <div className="org-plant" key={p.id}>
            <div className="org-head">
              <b>{p.name}</b><span className="mono">{p.code}</span><span className="muted">{p.timeZone}</span>
              <button type="button" className="btn sm ghost" onClick={() => editPlant(p)}>{t('app.edit')}</button>
              <button type="button" className="btn sm ghost" onClick={() => addSection(p)}>+ {t('admin.org.newSection')}</button>
            </div>
            {p.sections.map((s) => (
              <div className="org-section" key={s.id}>
                <span>{s.name}</span>
                <div className="chips">
                  {s.lines.map((l) => <span className="chip" key={l.id}>{l.name}</span>)}
                  <button type="button" className="btn sm ghost" onClick={() => addLine(p, s.id, s.lines.length)}>+ {t('admin.org.newLine')}</button>
                </div>
              </div>
            ))}
          </div>
        ))}
      </div>
    </div>
  );
}
