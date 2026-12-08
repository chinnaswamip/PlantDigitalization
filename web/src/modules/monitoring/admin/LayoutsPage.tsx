import { useCallback, useEffect, useMemo, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../../api/client';
import type { AdminMachine, FloorLayout, LayoutCell } from '../../../api/types';
import { useSession } from '../../../auth/Session';

interface Draft { id: string | null; name: string; rows: number; columns: number; isDefault: boolean; sortOrder: number; version: number | null; cells: LayoutCell[] }
type Pick = { kind: 'machine'; machineId: string; from: { row: number; column: number } | null } | null;

const key = (r: number, c: number) => `${r}:${c}`;
const blank = (sortOrder: number): Draft => ({ id: null, name: '', rows: 4, columns: 10, isDefault: false, sortOrder, version: null, cells: [] });

/**
 * Board editor. Drag a machine onto a cell or, on a tablet, tap the machine then
 * tap the cell. Drag or tap a placed machine back to the list to take it off.
 */
export function LayoutsPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [layouts, setLayouts] = useState<FloorLayout[]>([]);
  const [machines, setMachines] = useState<AdminMachine[]>([]);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [pick, setPick] = useState<Pick>(null);
  const [message, setMessage] = useState<{ kind: 'ok' | 'error'; text: string } | null>(null);
  const [errors, setErrors] = useState<Record<string, string[]>>({});

  const load = useCallback(async () => {
    if (!plant) return;
    const [l, m] = await Promise.all([
      api.get<FloorLayout[]>(`api/monitoring/admin/plants/${plant.id}/layouts`),
      api.get<AdminMachine[]>(`api/monitoring/admin/plants/${plant.id}/machines`),
    ]);
    setLayouts(l);
    setMachines(m.filter((x) => x.isActive));
    return l;
  }, [plant]);

  useEffect(() => { void load().then((l) => { if (l && l.length && !draft) edit(l[0]); }); }, [load]); // eslint-disable-line react-hooks/exhaustive-deps

  const edit = (l: FloorLayout) => {
    setDraft({ id: l.id, name: l.name, rows: l.rows, columns: l.columns, isDefault: l.isDefault, sortOrder: l.sortOrder, version: l.version, cells: l.cells.map((c) => ({ ...c })) });
    setPick(null); setErrors({}); setMessage(null);
  };

  const byId = useMemo(() => new Map(machines.map((m) => [m.id, m])), [machines]);
  const cellAt = useMemo(() => new Map((draft?.cells ?? []).map((c) => [key(c.row, c.column), c])), [draft]);
  const placed = useMemo(() => new Set((draft?.cells ?? []).filter((c) => c.machineId).map((c) => c.machineId!)), [draft]);
  // A machine stands on one board only: those on another board are not offered here.
  const elsewhere = useMemo(() => {
    const map = new Map<string, string>();
    for (const l of layouts) if (l.id !== draft?.id) for (const c of l.cells) if (c.machineId) map.set(c.machineId, l.name);
    return map;
  }, [layouts, draft?.id]);
  const unplaced = machines.filter((m) => !placed.has(m.id) && !elsewhere.has(m.id));
  const onOtherBoards = machines.filter((m) => elsewhere.has(m.id));

  const update = (fn: (d: Draft) => Draft) => setDraft((d) => (d ? fn(d) : d));

  const place = (machineId: string, row: number, column: number, from: { row: number; column: number } | null) => update((d) => {
    let cells = d.cells.filter((c) => c.machineId !== machineId);
    const target = cells.find((c) => c.row === row && c.column === column);
    cells = cells.filter((c) => !(c.row === row && c.column === column));
    // Dropping onto an occupied cell swaps the two machines.
    if (target?.machineId && from) cells.push({ row: from.row, column: from.column, machineId: target.machineId, label: null });
    cells.push({ row, column, machineId, label: null });
    return { ...d, cells };
  });

  const removeAt = (row: number, column: number) => update((d) => ({ ...d, cells: d.cells.filter((c) => !(c.row === row && c.column === column)) }));

  const onCellClick = (row: number, column: number) => {
    const existing = cellAt.get(key(row, column));
    if (pick?.kind === 'machine') { place(pick.machineId, row, column, pick.from); setPick(null); return; }
    if (existing?.machineId) { setPick({ kind: 'machine', machineId: existing.machineId, from: { row, column } }); return; }
    if (existing?.label) { removeAt(row, column); return; }
    const label = window.prompt(t('admin.layouts.labelPrompt'));
    if (label?.trim()) update((d) => ({ ...d, cells: [...d.cells, { row, column, machineId: null, label: label.trim().slice(0, 60) }] }));
  };

  const onDragStart = (e: DragEvent, machineId: string, from: { row: number; column: number } | null) => {
    e.dataTransfer.setData('text/plain', JSON.stringify({ machineId, from }));
    e.dataTransfer.effectAllowed = 'move';
  };
  const readDrag = (e: DragEvent) => { try { return JSON.parse(e.dataTransfer.getData('text/plain')) as { machineId: string; from: { row: number; column: number } | null }; } catch { return null; } };

  const resize = (rows: number, columns: number) => update((d) => ({
    ...d, rows, columns,
    cells: d.cells.filter((c) => c.row < rows && c.column < columns),
  }));

  const autoFill = () => update((d) => {
    const taken = new Set(d.cells.map((c) => key(c.row, c.column)));
    const cells = [...d.cells];
    const queue = [...unplaced];
    for (let r = 0; r < d.rows && queue.length; r++)
      for (let c = 0; c < d.columns && queue.length; c++)
        if (!taken.has(key(r, c))) cells.push({ row: r, column: c, machineId: queue.shift()!.id, label: null });
    return { ...d, cells };
  });

  const save = async () => {
    if (!plant || !draft) return;
    setErrors({}); setMessage(null);
    const body = { ...draft, plantId: plant.id, cells: draft.cells };
    try {
      const saved = draft.id
        ? await api.put<FloorLayout>(`api/monitoring/admin/plants/${plant.id}/layouts/${draft.id}`, body)
        : await api.post<FloorLayout>(`api/monitoring/admin/plants/${plant.id}/layouts`, body);
      setMessage({ kind: 'ok', text: t('admin.layouts.saved') });
      await load();
      edit(saved);
      setMessage({ kind: 'ok', text: t('admin.layouts.saved') });
    } catch (e) {
      if (e instanceof ApiError) {
        if (e.status === 409) setMessage({ kind: 'error', text: t('admin.layouts.conflict') });
        else { setErrors(e.errors); setMessage({ kind: 'error', text: Object.values(e.errors).flat()[0] ?? e.message }); }
      }
    }
  };

  const remove = async () => {
    if (!plant || !draft?.id || !window.confirm(t('admin.layouts.confirmDelete'))) return;
    await api.del(`api/monitoring/admin/plants/${plant.id}/layouts/${draft.id}`);
    const l = await load();
    if (l && l.length) edit(l[0]); else setDraft(null);
  };

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div><h2>{t('admin.layouts.title')}</h2><p className="meta">{t('admin.layouts.intro')}</p></div>
          <div className="toolbar">
            {layouts.map((l) => <button type="button" key={l.id} className={`btn${draft?.id === l.id ? ' primary' : ''}`} onClick={() => edit(l)}>{l.name}{l.isDefault ? ' ★' : ''}</button>)}
            <button type="button" className="btn" onClick={() => { setDraft(blank(layouts.length)); setPick(null); }}>+ {t('admin.layouts.new')}</button>
          </div>
        </div>
      </div>

      {draft ? (
        <div className="layout-editor">
          <div className="panel">
            <div className="form-row">
              <label className="field"><span>{t('admin.layouts.name')}</span>
                <input value={draft.name} onChange={(e) => update((d) => ({ ...d, name: e.target.value }))} maxLength={100} />
                {errors.name ? <em className="err">{errors.name[0]}</em> : null}</label>
              <label className="field sm"><span>{t('admin.layouts.rows')}</span>
                <input type="number" min={1} max={40} value={draft.rows} onChange={(e) => resize(Math.max(1, Math.min(40, Number(e.target.value) || 1)), draft.columns)} /></label>
              <label className="field sm"><span>{t('admin.layouts.columns')}</span>
                <input type="number" min={1} max={40} value={draft.columns} onChange={(e) => resize(draft.rows, Math.max(1, Math.min(40, Number(e.target.value) || 1)))} /></label>
              <label className="check"><input type="checkbox" checked={draft.isDefault} onChange={(e) => update((d) => ({ ...d, isDefault: e.target.checked }))} /><span>{t('admin.layouts.default')}</span></label>
              <div className="toolbar right">
                <button type="button" className="btn" onClick={autoFill} disabled={unplaced.length === 0}>{t('admin.layouts.autoFill')}</button>
                <button type="button" className="btn" onClick={() => update((d) => ({ ...d, cells: [] }))}>{t('admin.layouts.clear')}</button>
                {draft.id ? <button type="button" className="btn danger" onClick={() => void remove()}>{t('app.delete')}</button> : null}
                <button type="button" className="btn primary" onClick={() => void save()}>{t('app.save')}</button>
              </div>
            </div>
            {message ? <div className={`alert ${message.kind === 'ok' ? 'ok' : 'error'}`}>{message.text}</div> : null}
            {errors.cells ? <div className="alert error">{errors.cells.join(' ')}</div> : null}

            <div className="editor-grid" style={{ gridTemplateColumns: `repeat(${draft.columns}, minmax(64px, 1fr))` }}>
              {Array.from({ length: draft.rows * draft.columns }, (_, i) => {
                const row = Math.floor(i / draft.columns);
                const column = i % draft.columns;
                const cell = cellAt.get(key(row, column));
                const m = cell?.machineId ? byId.get(cell.machineId) : undefined;
                const picked = pick?.from?.row === row && pick?.from?.column === column;
                return (
                  <div key={key(row, column)}
                    className={`ecell${m ? ' has-machine' : cell?.label ? ' has-label' : ''}${picked ? ' picked' : ''}${pick ? ' target' : ''}`}
                    onClick={() => onCellClick(row, column)}
                    onDragOver={(e) => e.preventDefault()}
                    onDrop={(e) => { e.preventDefault(); const d = readDrag(e); if (d) place(d.machineId, row, column, d.from); }}
                    draggable={!!m}
                    onDragStart={(e) => m && onDragStart(e, m.id, { row, column })}
                    title={m ? `${m.displayName} (${row + 1}, ${column + 1})` : `(${row + 1}, ${column + 1})`}>
                    {m ? <><b>{m.displayName}</b><small>#{m.machineNumber}</small></> : cell?.label ? <span className="lbl">{cell.label}</span> : <span className="plus">+</span>}
                  </div>
                );
              })}
            </div>
          </div>

          <div className="panel palette"
            onDragOver={(e) => e.preventDefault()}
            onDrop={(e) => { e.preventDefault(); const d = readDrag(e); if (d?.from) removeAt(d.from.row, d.from.column); }}
            onClick={() => { if (pick?.from) { removeAt(pick.from.row, pick.from.column); setPick(null); } }}>
            <h3>{t('admin.layouts.palette')} ({unplaced.length})</h3>
            <div className="palette-list">
              {unplaced.map((m) => (
                <button type="button" key={m.id} draggable onDragStart={(e) => onDragStart(e, m.id, null)}
                  className={`chip${pick?.machineId === m.id && !pick.from ? ' active' : ''}`}
                  onClick={(e) => { e.stopPropagation(); setPick(pick?.machineId === m.id ? null : { kind: 'machine', machineId: m.id, from: null }); }}>
                  {m.displayName}
                </button>
              ))}
              {unplaced.length === 0 ? <span className="muted small">{t('admin.layouts.allPlaced')}</span> : null}
            </div>
            {onOtherBoards.length > 0 ? (
              <details className="other-boards">
                <summary>{t('admin.layouts.onOtherBoards', { count: onOtherBoards.length })}</summary>
                <ul>
                  {onOtherBoards.map((m) => <li key={m.id}><b>{m.displayName}</b> <span className="muted">· {elsewhere.get(m.id)}</span></li>)}
                </ul>
                <p className="hint">{t('admin.layouts.onOtherBoardsHint')}</p>
              </details>
            ) : null}
          </div>
        </div>
      ) : null}
    </div>
  );
}
