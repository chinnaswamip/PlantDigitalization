import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api } from '../api/client';
import type { FloorLayout, FloorMachine, FloorResponse, LiveMachine, LiveResponse, MachineState, MachineStatus } from '../api/types';
import { Permissions } from '../api/types';
import { MachinePanel } from '../components/MachinePanel';
import { useSession } from '../auth/Session';
import { TowerTile } from '../components/TowerTile';
import { useMonitoringHub } from '../live/useMonitoringHub';
import { plantTime } from '../util/format';

const STATUSES: MachineStatus[] = ['running', 'warning', 'stopped', 'idle', 'offline'];
interface LogEntry { at: string; name: string; status: MachineStatus }

export function FloorPage() {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const [prod, setProd] = useState<Map<string, LiveMachine>>(new Map());
  const [open, setOpen] = useState<string | null>(null);
  const withProduction = can(Permissions.ProductionView);
  const [machines, setMachines] = useState<FloorMachine[]>([]);
  const [layouts, setLayouts] = useState<FloorLayout[]>([]);
  const [board, setBoard] = useState<string>('');
  const [filter, setFilter] = useState<MachineStatus | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [nowMs, setNowMs] = useState(Date.now());
  const [log, setLog] = useState<LogEntry[]>([]);
  const [fullscreen, setFullscreen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const plantId = plant?.id;

  const load = useCallback(async () => {
    if (!plantId) return;
    const data = await api.get<FloorResponse>(`api/monitoring/plants/${plantId}/floor`);
    setMachines(data.machines);
    const sorted = [...data.layouts].sort((a, b) => Number(b.isDefault) - Number(a.isDefault) || a.sortOrder - b.sortOrder || a.name.localeCompare(b.name));
    setLayouts(sorted);
    setBoard((current) => (current && sorted.some((l) => l.id === current) ? current : sorted[0]?.id ?? ''));
    setLoaded(true);
  }, [plantId]);

  useEffect(() => { void load(); }, [load]);

  // Part counts and OEE for the tiles, refreshed while the board is on screen.
  useEffect(() => {
    if (!plantId || !withProduction) return;
    const get = () => void api.get<LiveResponse>(`api/production/plants/${plantId}/live`)
      .then((r) => setProd(new Map(r.machines.map((m) => [m.machine.machineId, m])))).catch(() => undefined);
    get();
    const id = setInterval(get, 15000);
    return () => clearInterval(id);
  }, [plantId, withProduction]);
  useEffect(() => { const id = setInterval(() => setNowMs(Date.now()), 1000); return () => clearInterval(id); }, []);

  const machinesRef = useRef(machines);
  machinesRef.current = machines;

  const onMachineState = useCallback((s: MachineState) => {
    const current = machinesRef.current.find((m) => m.id === s.machineId);
    if (!current) return;
    if (current.state.status !== s.status) {
      setLog((l) => [{ at: s.statusSinceUtc ?? new Date().toISOString(), name: current.displayName, status: s.status }, ...l].slice(0, 4));
    }
    setMachines((list) => list.map((m) => (m.id === s.machineId ? { ...m, state: s } : m)));
  }, []);

  const { connected } = useMonitoringHub({
    onMachineState,
    onLayoutsChanged: (id) => { if (id === plantId) void load(); },
    onMachinesChanged: () => void load(),
    onResync: () => void load(),
  }, !!plantId);

  // Keep a wall tablet awake while the live board is on screen.
  useEffect(() => {
    let lock: WakeLockSentinel | null = null;
    const request = async () => { try { lock = await navigator.wakeLock?.request('screen'); } catch { /* not supported or denied */ } };
    void request();
    const onVisible = () => { if (document.visibilityState === 'visible') void request(); };
    document.addEventListener('visibilitychange', onVisible);
    return () => { document.removeEventListener('visibilitychange', onVisible); void lock?.release(); };
  }, []);

  useEffect(() => {
    const onChange = () => setFullscreen(!!document.fullscreenElement);
    document.addEventListener('fullscreenchange', onChange);
    return () => document.removeEventListener('fullscreenchange', onChange);
  }, []);
  const toggleFullscreen = () => {
    if (document.fullscreenElement) void document.exitFullscreen();
    else void rootRef.current?.requestFullscreen?.();
  };

  const byId = useMemo(() => new Map(machines.map((m) => [m.id, m])), [machines]);
  const layout = layouts.find((l) => l.id === board);
  const shown = layout ? layout.cells.filter((c) => c.machineId && byId.has(c.machineId)).map((c) => byId.get(c.machineId!)!) : [];
  const counts = useMemo(() => {
    const c: Record<MachineStatus, number> = { running: 0, warning: 0, stopped: 0, idle: 0, offline: 0 };
    shown.forEach((m) => { c[m.state.status] += 1; });
    return c;
  }, [shown]);
  // Machines the user may see that sit on none of their boards.
  const onAnyBoard = useMemo(() => new Set(layouts.flatMap((l) => l.cells.map((c) => c.machineId).filter(Boolean))), [layouts]);
  const notOnBoard = machines.filter((m) => !onAnyBoard.has(m.id)).length;
  // Only offer the statuses this board's towers can show: no warning lamp, no warning chip.
  const canWarn = shown.some((m) => m.lamps.some((l) => l.signal === 'warning'));
  const offered = (s: MachineStatus) => (s === 'warning' ? canWarn || counts.warning > 0 : s !== 'idle' || counts.idle > 0);
  const tz = plant?.timeZone ?? 'UTC';

  if (!loaded) return <div className="panel empty">{t('app.loading')}</div>;
  if (machines.length === 0) return <div className="panel empty">{t('floor.empty')}</div>;
  if (layouts.length === 0) return <div className="panel empty">{t('floor.noBoards')}</div>;

  const dim = (m: FloorMachine) => (filter && m.state.status !== filter ? ' dim' : '');

  return (
    <div className={`wall${fullscreen ? ' is-fullscreen' : ''}`} ref={rootRef}>
      <div className="wall-head">
        <div className="wall-title">
          <b>{plant?.name}{layout ? ` · ${layout.name}` : ''}</b>
          <span className={`live${connected ? '' : ' down'}`}>{connected ? t('floor.live') : t('floor.reconnecting')}</span>
          <span className="clock">{plantTime(new Date(nowMs).toISOString(), tz, { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })}</span>
        </div>
        <div className="wall-kpis">
          {STATUSES.filter(offered).map((s) => (
            <button type="button" key={s} className={`kpi-chip k-${s}${filter === s ? ' active' : ''}`} onClick={() => setFilter(filter === s ? null : s)}>
              <i />{counts[s]} {t(`status.${s}`)}
            </button>
          ))}
          <button type="button" className="kpi-chip plain" onClick={toggleFullscreen}>{fullscreen ? t('floor.exitFullscreen') : t('floor.fullscreen')}</button>
        </div>
      </div>

      {layouts.length > 1 ? (
        <div className="board-tabs">
          {layouts.map((l) => <button type="button" key={l.id} className={board === l.id ? 'active' : ''} onClick={() => setBoard(l.id)}>{l.name}</button>)}
        </div>
      ) : null}

      {layout ? (
        // Fixed, tower-sized columns: the board keeps its floor shape on any screen and scrolls sideways if it is wider.
        <div className="wall-scroll"><div className="wall-grid" style={{ gridTemplateColumns: `repeat(${layout.columns}, var(--tile-w))` }}>
          {layout.cells.map((c) => {
            const m = c.machineId ? byId.get(c.machineId) : undefined;
            const pos = { gridRow: c.row + 1, gridColumn: c.column + 1 };
            if (m) return <div key={`${c.row}-${c.column}`} style={pos} className={`cell${dim(m)}`}><TowerTile machine={m} nowMs={nowMs} prod={prod.get(m.id)} onOpen={withProduction ? () => setOpen(m.id) : undefined} /></div>;
            if (c.label) return <div key={`${c.row}-${c.column}`} style={pos} className="cell label-cell">{c.label}</div>;
            return null;
          })}
          {/* Holds the full grid height even when the last rows are empty. */}
          <div style={{ gridRow: layout.rows, gridColumn: 1, visibility: 'hidden', minHeight: 1 }} />
        </div></div>
      ) : null}

      <div className="wall-foot">
        <div className="wall-log">
          {log.map((e, i) => (
            <span key={i}>{plantTime(e.at, tz, { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })} <b>{e.name}</b> {t(`status.${e.status}`).toLowerCase()}</span>
          ))}
          {notOnBoard > 0 ? <span className="muted">{t('floor.notOnBoard', { count: notOnBoard })}</span> : null}
        </div>
        {open ? <MachinePanel machineId={open} onClose={() => setOpen(null)} /> : null}
        <div className="legend">
          {(['running', 'warning', 'stopped', 'offline'] as MachineStatus[]).filter(offered).map((s) => <span key={s} className={`lg lg-${s}`}>{t(`status.${s}`)}</span>)}
        </div>
      </div>
    </div>
  );
}
