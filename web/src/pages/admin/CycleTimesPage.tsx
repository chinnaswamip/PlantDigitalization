import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { CycleTimesResponse, MachineCycles } from '../../api/types';
import { useSession } from '../../auth/Session';
import { KindBadge } from '../../components/production';
import { plantTime } from '../../util/format';

const perHour = (s: number) => (s > 0 ? Math.floor(3600 / s) : 0);

/** One machine: its default cycle time and the cycle time of each component it makes. */
function MachineCard({ m, materials, onChanged }: { m: MachineCycles; materials: { material: string; description: string }[]; onChanged: () => void }) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const [edits, setEdits] = useState<Record<string, string>>({});
  const [def, setDef] = useState(String(m.defaultCycleSeconds));
  const [newMat, setNewMat] = useState('');
  const [newCycle, setNewCycle] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const base = `api/production/plants/${plant?.id}/cycle-times`;

  const run = async (fn: () => Promise<unknown>) => {
    setBusy(true); setError(null);
    try { await fn(); onChanged(); }
    catch (e) { setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error')); }
    finally { setBusy(false); }
  };
  const save = (material: string, value: string, description?: string) => run(async () => {
    await api.put(base, { machineId: m.machine.machineId, material, description: description ?? null, cycleSeconds: Number(value) });
    setEdits((x) => { const n = { ...x }; delete n[material]; return n; });
  });
  const used = new Set(m.components.map((c) => c.material));

  return (
    <div className="panel ct-card">
      <div className="ct-hd">
        <div><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /> <span className="muted small">{m.machine.process}{m.machine.workCenter ? ` · ${t('prod.workCenter', 'SAP work centre')} ${m.machine.workCenter}` : ''}</span></div>
        <label className="ct-default">{t('ct.default', 'Default cycle when no component is set')}
          <input type="number" min={1} step="any" value={def} onChange={(e) => setDef(e.target.value)} /> s
          {Number(def) !== m.defaultCycleSeconds ? <button type="button" className="btn sm" disabled={busy} onClick={() => void run(() => api.put(`${base}/${m.machine.machineId}/default`, { cycleSeconds: Number(def) }))}>{t('ct.save', 'Save')}</button> : null}
        </label>
      </div>
      <table className="table compact">
        <thead><tr><th>{t('ct.component', 'Component')}</th><th>{t('ct.description', 'Description')}</th><th className="num">{t('ct.cycle', 'Cycle time (s)')}</th><th className="num">{t('ct.perHour', 'Parts / hour')}</th><th>{t('ct.updated', 'Last changed')}</th><th /></tr></thead>
        <tbody>
          {m.components.map((c) => {
            const v = edits[c.material] ?? String(c.cycleSeconds);
            const changed = Number(v) !== c.cycleSeconds;
            return (
              <tr key={c.material}>
                <td className="mono"><b>{c.material}</b></td>
                <td>{c.description}</td>
                <td className="num"><input className="ct-input" type="number" min={1} step="any" value={v} onChange={(e) => setEdits({ ...edits, [c.material]: e.target.value })}
                  onKeyDown={(e) => { if (e.key === 'Enter' && changed) void save(c.material, v); }} /></td>
                <td className="num">{perHour(Number(v))}</td>
                <td className="small muted">{c.updatedBy} · {plantTime(c.updatedUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</td>
                <td className="nowrap">
                  {changed ? <button type="button" className="btn sm primary" disabled={busy} onClick={() => void save(c.material, v)}>{t('ct.save', 'Save')}</button> : null}
                  <button type="button" className="btn sm ghost" disabled={busy} title={t('ct.remove', 'Remove')} onClick={() => { if (window.confirm(t('ct.confirmRemove', 'Remove {{c}} from {{m}}? Its target falls back to the SAP routing time.', { c: c.material, m: m.machine.displayName }))) void run(() => api.del(`${base}/${m.machine.machineId}/${encodeURIComponent(c.material)}`)); }}>✕</button>
                </td>
              </tr>
            );
          })}
          <tr className="ct-add">
            <td colSpan={2}>
              <select value={newMat} onChange={(e) => setNewMat(e.target.value)}>
                <option value="">{t('ct.addComponent', 'Add a component…')}</option>
                {materials.filter((x) => !used.has(x.material)).map((x) => <option key={x.material} value={x.material}>{x.material} – {x.description}</option>)}
              </select>
            </td>
            <td className="num"><input className="ct-input" type="number" min={1} step="any" placeholder="s" value={newCycle} onChange={(e) => setNewCycle(e.target.value)} /></td>
            <td className="num">{newCycle ? perHour(Number(newCycle)) : ''}</td>
            <td colSpan={2}><button type="button" className="btn sm" disabled={busy || !newMat || !(Number(newCycle) > 0)} onClick={() => void save(newMat, newCycle).then(() => { setNewMat(''); setNewCycle(''); })}>{t('ct.add', 'Add')}</button></td>
          </tr>
        </tbody>
      </table>
      {error ? <div className="alert error">{error}</div> : null}
    </div>
  );
}

/** Cycle time of each component on each machine: what the shift target and performance are measured against. */
export function CycleTimesPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [r, setR] = useState<CycleTimesResponse | null>(null);
  const [q, setQ] = useState('');
  const load = useCallback(async () => { if (plant) setR(await api.get<CycleTimesResponse>(`api/production/plants/${plant.id}/cycle-times`)); }, [plant]);
  useEffect(() => { void load(); }, [load]);
  const machines = useMemo(() => (r?.machines ?? []).filter((m) => !q || `${m.machine.displayName} ${m.machine.process} ${m.components.map((c) => `${c.material} ${c.description}`).join(' ')}`.toLowerCase().includes(q.toLowerCase())), [r, q]);
  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('ct.title', 'Cycle times')}</h2>
            <span className="meta">{t('ct.hint', 'The time one part of a component takes on a machine. The shift target and performance use the cycle time of the component running on the machine; without one, the SAP routing time, then the machine default.')}</span></div>
          <input type="search" placeholder={t('ct.search', 'Machine or component…')} value={q} onChange={(e) => setQ(e.target.value)} />
        </div>
        <div className="ct-rule"><b>{t('ct.ruleTitle', 'Target for a shift')}</b> = {t('ct.rule', 'planned production time (shift − break − planned stops) ÷ cycle time of the component')}</div>
      </div>
      <div className="ct-grid">
        {machines.map((m) => <MachineCard key={m.machine.machineId} m={m} materials={r?.materials ?? []} onChanged={() => void load()} />)}
      </div>
    </div>
  );
}
