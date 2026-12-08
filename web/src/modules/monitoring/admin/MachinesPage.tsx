import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../../api/client';
import { LAMP_COLORS, LAMP_SIGNALS, type AdminMachine, type LampColor, type LampSignal, type OrgPlant } from '../../../api/types';
import { useSession } from '../../../auth/Session';

const MIN_LAMPS = 2;
const MAX_LAMPS = 3;

interface LampForm { color: LampColor; signal: LampSignal; topic: string }
type Form = Omit<AdminMachine, 'id' | 'plantId' | 'lamps' | 'heartbeatTopic'> & { id: string | null; lamps: LampForm[]; heartbeatTopic: string };

// A new machine starts as the common two-lamp tower: red for stopped on top, amber for running below.
const empty = (n: number): Form => ({
  id: null, lineId: null, machineNumber: n, displayName: '', sortOrder: n, isActive: true, heartbeatTopic: '',
  lamps: [{ color: 'red', signal: 'stopped', topic: '' }, { color: 'amber', signal: 'running', topic: '' }],
});

const fromMachine = (m: AdminMachine): Form => ({
  ...m, heartbeatTopic: m.heartbeatTopic ?? '',
  lamps: [...m.lamps].sort((a, b) => a.position - b.position).map((l) => ({ color: l.color, signal: l.signal, topic: l.topic })),
});

/** "Tracium/MC0005/lamp1/status" suggests "Tracium/MC0005/lamp{n}/status" for the other lamps. */
function suggestTopic(lamps: LampForm[], index: number): string {
  const known = lamps.map((l) => l.topic.trim()).find((t) => /^[^/]+\/[^/]+\//.test(t));
  const prefix = known?.split('/').slice(0, 2).join('/') ?? 'Tracium/MC0001';
  return `${prefix}/lamp${index + 1}/status`;
}

export function MiniTower({ lamps }: { lamps: { color: LampColor }[] }) {
  return <span className="mini-tower" aria-hidden="true">{lamps.map((l, i) => <i key={i} className={`dot dot-${l.color}`} />)}</span>;
}

export function MachinesPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [rows, setRows] = useState<AdminMachine[]>([]);
  const [lines, setLines] = useState<{ id: string; name: string }[]>([]);
  const [form, setForm] = useState<Form | null>(null);
  const [errors, setErrors] = useState<Record<string, string[]>>({});

  const load = useCallback(async () => {
    if (!plant) return;
    setRows(await api.get<AdminMachine[]>(`api/monitoring/admin/plants/${plant.id}/machines`));
    const org = await api.get<OrgPlant[]>('api/admin/plants');
    setLines(org.find((p) => p.id === plant.id)?.sections.flatMap((s) => s.lines.map((l) => ({ id: l.id, name: `${s.name} / ${l.name}` }))) ?? []);
  }, [plant]);
  useEffect(() => { void load(); }, [load]);

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (!plant || !form) return;
    setErrors({});
    try {
      const body = { ...form, plantId: plant.id, lineId: form.lineId || null, heartbeatTopic: form.heartbeatTopic || null };
      if (form.id) await api.put(`api/monitoring/admin/plants/${plant.id}/machines/${form.id}`, body);
      else await api.post(`api/monitoring/admin/plants/${plant.id}/machines`, body);
      setForm(null);
      await load();
    } catch (err) {
      if (err instanceof ApiError) setErrors(Object.keys(err.errors).length ? err.errors : { form: [err.message] });
    }
  };

  const set = <K extends keyof Form>(k: K, v: Form[K]) => setForm((f) => (f ? { ...f, [k]: v } : f));
  const setLamps = (fn: (lamps: LampForm[]) => LampForm[]) => setForm((f) => (f ? { ...f, lamps: fn(f.lamps) } : f));
  const setLamp = (i: number, patch: Partial<LampForm>) => setLamps((ls) => ls.map((l, j) => (j === i ? { ...l, ...patch } : l)));
  const move = (i: number, by: -1 | 1) => setLamps((ls) => {
    const next = [...ls];
    [next[i], next[i + by]] = [next[i + by], next[i]];
    return next;
  });
  // The added lamp takes a meaning and a colour no other lamp has yet.
  const addLamp = () => setLamps((ls) => [...ls, {
    color: LAMP_COLORS.find((c) => !ls.some((l) => l.color === c)) ?? 'green',
    signal: LAMP_SIGNALS.find((s) => !ls.some((l) => l.signal === s)) ?? 'warning',
    topic: '',
  }]);

  const err = (k: string) => (errors[k] ? <em className="err">{errors[k][0]}</em> : null);
  const nextNumber = rows.reduce((m, r) => Math.max(m, r.machineNumber), 0) + 1;

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('admin.machines.title')}</h2>
          <button type="button" className="btn primary" onClick={() => { setForm(empty(nextNumber)); setErrors({}); }}>+ {t('admin.machines.new')}</button>
        </div>
        <div className="scroll-x">
          <table className="table">
            <thead><tr>
              <th className="num">{t('admin.machines.number')}</th><th>{t('admin.machines.name')}</th><th>{t('admin.machines.lamps')}</th>
              <th>{t('admin.machines.topics')}</th><th className="num">{t('admin.machines.sortOrder')}</th>
              <th>{t('admin.machines.active')}</th><th />
            </tr></thead>
            <tbody>
              {rows.map((m) => {
                const tower = [...m.lamps].sort((a, b) => a.position - b.position);
                return (
                  <tr key={m.id} className={m.isActive ? '' : 'row-offline'}>
                    <td className="num">{m.machineNumber}</td><td><b>{m.displayName}</b></td>
                    <td><div className="tower-list">{tower.map((l) => (
                      <span key={l.position} className="lamp-tag"><i className={`dot dot-${l.color}`} />{t(`lampSignal.${l.signal}`)}</span>
                    ))}</div></td>
                    <td className="mono small">{tower.map((l) => <div key={l.position}>{l.topic}</div>)}</td>
                    <td className="num">{m.sortOrder}</td><td>{m.isActive ? t('app.yes') : t('app.no')}</td>
                    <td><button type="button" className="btn sm ghost" onClick={() => { setForm(fromMachine(m)); setErrors({}); }}>{t('app.edit')}</button></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>

      {form ? (
        <form className="panel" onSubmit={save}>
          <h3>{form.id ? form.displayName : t('admin.machines.new')}</h3>
          {errors.form ? <div className="alert error">{errors.form[0]}</div> : null}
          <div className="form-row">
            <label className="field sm"><span>{t('admin.machines.number')}</span>
              <input type="number" min={1} value={form.machineNumber} onChange={(e) => set('machineNumber', Number(e.target.value))} />{err('machineNumber')}</label>
            <label className="field"><span>{t('admin.machines.name')}</span>
              <input value={form.displayName} onChange={(e) => set('displayName', e.target.value)} required maxLength={200} />{err('displayName')}</label>
            <label className="field sm"><span>{t('admin.machines.sortOrder')}</span>
              <input type="number" value={form.sortOrder} onChange={(e) => set('sortOrder', Number(e.target.value))} /></label>
            <label className="field"><span>{t('admin.machines.line')}</span>
              <select value={form.lineId ?? ''} onChange={(e) => set('lineId', e.target.value || null)}>
                <option value="">—</option>{lines.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
              </select></label>
            <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => set('isActive', e.target.checked)} /><span>{t('admin.machines.active')}</span></label>
          </div>

          <h4 className="lamp-editor-title">{t('admin.machines.tower')} <MiniTower lamps={form.lamps} /></h4>
          <p className="hint">{t('admin.machines.towerHint')}</p>
          {err('lamps')}
          <div className="lamp-editor">
            {form.lamps.map((l, i) => (
              <div className="lamp-row" key={i}>
                <div className="lamp-row-hd">
                  <i className={`dot big dot-${l.color}`} />
                  <b>{t('admin.machines.lamp', { n: i + 1 })}{i === 0 ? ` (${t('admin.machines.top')})` : ''}</b>
                  <span className="muted">{t(`lampColor.${l.color}`)} · {t(`lampSignal.${l.signal}`)}</span>
                  <span className="spacer" />
                  <button type="button" className="btn sm ghost" disabled={i === 0} onClick={() => move(i, -1)} aria-label={t('admin.machines.moveUp')} title={t('admin.machines.moveUp')}>↑</button>
                  <button type="button" className="btn sm ghost" disabled={i === form.lamps.length - 1} onClick={() => move(i, 1)} aria-label={t('admin.machines.moveDown')} title={t('admin.machines.moveDown')}>↓</button>
                  <button type="button" className="btn sm ghost" disabled={form.lamps.length <= MIN_LAMPS} onClick={() => setLamps((ls) => ls.filter((_, j) => j !== i))}>{t('admin.machines.removeLamp')}</button>
                </div>
                <div className="form-row">
                  <div className="field"><span>{t('admin.machines.color')}</span>
                    <div className="swatches" role="radiogroup" aria-label={t('admin.machines.color')}>
                      {LAMP_COLORS.map((c) => (
                        <button type="button" key={c} role="radio" aria-checked={l.color === c} title={t(`lampColor.${c}`)}
                          className={`swatch dot-${c}${l.color === c ? ' selected' : ''}`} onClick={() => setLamp(i, { color: c })} />
                      ))}
                    </div>
                  </div>
                  <label className="field sm"><span>{t('admin.machines.meaning')}</span>
                    <select value={l.signal} onChange={(e) => setLamp(i, { signal: e.target.value as LampSignal })}>
                      {LAMP_SIGNALS.map((s) => <option key={s} value={s}>{t(`lampSignal.${s}`)}</option>)}
                    </select></label>
                  <label className="field mono grow"><span>{t('admin.machines.topic')}</span>
                    <input value={l.topic} onChange={(e) => setLamp(i, { topic: e.target.value })} placeholder={suggestTopic(form.lamps, i)} required maxLength={256} /></label>
                </div>
                {err(`lamps.${i}`)}
              </div>
            ))}
            {form.lamps.length < MAX_LAMPS ? (
              <button type="button" className="btn ghost add-lamp" onClick={addLamp}>+ {t('admin.machines.addLamp')}</button>
            ) : null}
          </div>

          <div className="form-row">
            <label className="field mono grow"><span>{t('admin.machines.heartbeatTopic')}</span>
              <input value={form.heartbeatTopic} onChange={(e) => set('heartbeatTopic', e.target.value)} placeholder={suggestTopic(form.lamps, 0).replace(/\/lamp1\/status$/, '/heartbeat')} />{err('heartbeatTopic')}</label>
          </div>
          <div className="toolbar">
            <button className="btn primary">{t('app.save')}</button>
            <button type="button" className="btn ghost" onClick={() => setForm(null)}>{t('app.cancel')}</button>
          </div>
        </form>
      ) : null}
    </div>
  );
}
