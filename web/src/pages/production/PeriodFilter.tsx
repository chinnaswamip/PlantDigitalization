import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { api, qs } from '../../api/client';
import type { FloorResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { MultiSelect, type Option } from '../../components/MultiSelect';
import { useProductionReference } from '../../components/production';
import { addDays, plantToday } from '../../util/format';

const isDate = (v: string | null): v is string => !!v && /^\d{4}-\d{2}-\d{2}$/.test(v);

/** Period, shift and machines, kept in the address so a view can be bookmarked or shared. */
export function usePeriod() {
  const { plant } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const today = plantToday(tz);
  const [params, setParams] = useSearchParams();
  const from = isDate(params.get('from')) ? params.get('from')! : addDays(today, -6);
  const to = isDate(params.get('to')) && params.get('to')! >= from ? params.get('to')! : today;
  const shift = params.get('shift') ?? '';
  const machines = useMemo(() => (params.get('machines') ?? '').split(',').filter(Boolean), [params]);
  const set = (patch: Record<string, string | null>) => {
    const next = new URLSearchParams(params);
    for (const [k, v] of Object.entries(patch)) { if (v) next.set(k, v); else next.delete(k); }
    setParams(next);
  };
  const query = qs({ from, to, shift: shift || undefined, machineIds: machines });
  return { from, to, shift, machines, set, query, today, tz, params };
}

export function PeriodFilter({ p }: { p: ReturnType<typeof usePeriod> }) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const ref = useProductionReference();
  const [floor, setFloor] = useState<FloorResponse | null>(null);
  useEffect(() => { if (plant) void api.get<FloorResponse>(`api/monitoring/plants/${plant.id}/floor`).then(setFloor).catch(() => undefined); }, [plant]);
  const options: Option[] = useMemo(() => (floor?.machines ?? []).sort((a, b) => a.machineNumber - b.machineNumber).map((m) => ({ id: m.id, label: m.displayName })), [floor]);
  const presets = [
    { key: 'today', label: t('reports.preset.today'), from: p.today, to: p.today },
    { key: 'yesterday', label: t('reports.preset.yesterday'), from: addDays(p.today, -1), to: addDays(p.today, -1) },
    { key: 'last7', label: t('reports.preset.last7'), from: addDays(p.today, -6), to: p.today },
    { key: 'last30', label: t('reports.preset.last30'), from: addDays(p.today, -29), to: p.today },
  ];
  return (
    <div className="filters no-print">
      <div className="filter-dates">
        <label className="date-field"><small>{t('reports.from')}</small><input type="date" value={p.from} max={p.today} onChange={(e) => e.target.value && p.set({ from: e.target.value })} /></label>
        <label className="date-field"><small>{t('reports.to')}</small><input type="date" value={p.to} min={p.from} max={p.today} onChange={(e) => e.target.value && p.set({ to: e.target.value })} /></label>
      </div>
      <div className="presets">
        {presets.map((x) => <button type="button" key={x.key} className={`chip${x.from === p.from && x.to === p.to ? ' active' : ''}`} onClick={() => p.set({ from: x.from, to: x.to })}>{x.label}</button>)}
      </div>
      <div className="presets" role="group" aria-label={t('prod.shift', 'Shift')}>
        <button type="button" className={`chip${p.shift === '' ? ' active' : ''}`} onClick={() => p.set({ shift: null })}>{t('prod.allShifts', 'All shifts')}</button>
        {(ref?.shifts ?? []).map((s) => <button type="button" key={s.code} className={`chip${p.shift === s.code ? ' active' : ''}`} onClick={() => p.set({ shift: s.code })} title={s.name}>{t('prod.shiftN', 'Shift {{c}}', { c: s.code })}</button>)}
      </div>
      <div className="filter-picks">
        <MultiSelect label={t('reports.filter.machines')} allLabel={t('reports.filter.allMachines')} options={options} selected={p.machines} onChange={(v) => p.set({ machines: v.join(',') || null })} searchable />
      </div>
    </div>
  );
}
