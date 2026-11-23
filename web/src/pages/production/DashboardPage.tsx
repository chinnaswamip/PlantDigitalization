import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { api } from '../../api/client';
import type { LiveMachine, LiveResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { MachinePanel } from '../../components/MachinePanel';
import { Apq, Gauge, HourlyChart, KindBadge, Progress, ReasonPareto, num, oeeBand, pct } from '../../components/production';
import { StatusPill } from '../../components/TowerTile';
import { duration, elapsed, plantTime } from '../../util/format';

type Sort = 'oee' | 'name' | 'output' | 'downtime';

/** The shift as it stands: OEE and its three factors, output against target hour by hour, every machine, and why time was lost. */
export function DashboardPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const [data, setData] = useState<LiveResponse | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const [sort, setSort] = useState<Sort>('oee');
  const [kind, setKind] = useState<'all' | 'cnc' | 'conventional'>('all');
  const [nowMs, setNowMs] = useState(Date.now());
  const tz = plant?.timeZone ?? 'UTC';

  const load = useCallback(async () => {
    if (!plant) return;
    setData(await api.get<LiveResponse>(`api/production/plants/${plant.id}/live`));
  }, [plant]);
  useEffect(() => { void load(); const id = setInterval(() => void load(), 15000); return () => clearInterval(id); }, [load]);
  useEffect(() => { const id = setInterval(() => setNowMs(Date.now()), 1000); return () => clearInterval(id); }, []);

  const rows = useMemo(() => {
    const list = (data?.machines ?? []).filter((m) => kind === 'all' || m.machine.kind === kind);
    const by: Record<Sort, (m: LiveMachine) => number | string> = {
      oee: (m) => m.figures.oee ?? 2,
      name: (m) => m.machine.machineNumber,
      output: (m) => (m.figures.targetParts > 0 ? m.figures.good / m.figures.targetParts : 2),
      downtime: (m) => -m.figures.downtimeMinutes,
    };
    return [...list].sort((a, b) => (by[sort](a) as number) - (by[sort](b) as number));
  }, [data, sort, kind]);

  if (!data) return <div className="panel empty">{t('app.loading')}</div>;
  const f = data.totals;
  const counts = data.machines.reduce<Record<string, number>>((acc, m) => { acc[m.status] = (acc[m.status] ?? 0) + 1; return acc; }, {});
  const attainment = f.targetParts > 0 ? f.good / f.targetParts : null;
  const shiftLeft = data.shift ? Math.max(0, (Date.parse(data.shift.endUtc) - nowMs) / 60000) : 0;

  return (
    <div className="page dash">
      <div className="panel dash-head">
        <div>
          <h2>{t('prod.dashTitle', 'Production dashboard')}</h2>
          <div className="meta">
            {data.shift ? `${data.shift.name} · ${plantTime(data.shift.startUtc, tz, { weekday: 'short', day: '2-digit', month: 'short' })} · ${t('prod.shiftLeft', '{{time}} left in the shift', { time: duration(shiftLeft) })}` : t('prod.noShift', 'No shift is running.')}
            {' · '}{t('prod.refresh', 'updates every 15 s')}
          </div>
        </div>
        <div className="status-chips">
          {(['running', 'warning', 'stopped', 'idle', 'offline'] as const).filter((s) => counts[s]).map((s) => <span key={s} className={`kpi-chip light k-${s}`}><i />{counts[s]} {t(`status.${s}`)}</span>)}
          {data.untaggedStops > 0 ? <Link className="kpi-chip light k-alert" to="/downtime?untagged=1">{t('prod.untaggedChip', '{{n}} stops need a reason', { n: data.untaggedStops })}</Link> : null}
        </div>
      </div>

      <div className="dash-top">
        <div className="panel gauges">
          <Gauge value={f.oee} label="OEE" size={150} sub={t('prod.oeeSub', 'Shift so far')} />
          <Gauge value={f.availability} label={t('prod.availability', 'Availability')} sub={`${t('prod.run', 'Run')} ${duration(f.runMinutes)} / ${duration(f.plannedMinutes)}`} />
          <Gauge value={f.performance} label={t('prod.performance', 'Performance')} sub={t('prod.perfSub', 'vs standard cycle time')} />
          <Gauge value={f.quality} label={t('prod.quality', 'Quality')} sub={`${num(f.reject)} ${t('prod.rejectsLower', 'rejects')}`} />
        </div>
        <div className="panel output-card">
          <div className="l">{t('prod.goodVsTarget', 'Good parts vs target')}</div>
          <div className="big">{num(f.good)} <small>/ {num(f.targetParts)}</small></div>
          <Progress value={f.good} total={Math.max(1, f.targetParts)} />
          <div className={`attain ${attainment === null ? '' : attainment >= 0.85 ? 'good' : attainment >= 0.65 ? 'mid' : 'bad'}`}>{pct(attainment, 0)} {t('prod.ofTarget', 'of target')}</div>
          <div className="meta">{t('prod.downtime', 'Downtime')} <b>{duration(f.downtimeMinutes)}</b> · {t('prod.plannedStops', 'Planned stops')} {duration(f.plannedStopMinutes)}</div>
        </div>
      </div>

      <div className="panel">
        <h3>{t('prod.targetVsActual', 'Target vs actual, hour by hour')}</h3>
        <HourlyChart hours={data.hours} tz={tz} nowUtc={new Date(nowMs).toISOString()} />
      </div>

      <div className="grid-2 dash-mid">
        <div className="panel">
          <div className="panel-hd tight">
            <h3>{t('prod.machinesNow', 'Machines this shift')}</h3>
            <div className="chips">
              {(['all', 'cnc', 'conventional'] as const).map((k) => <button type="button" key={k} className={`chip${kind === k ? ' active' : ''}`} onClick={() => setKind(k)}>{t(`prod.filter.${k}`, k === 'all' ? 'All' : k === 'cnc' ? 'CNC' : 'Conventional')}</button>)}
              <select value={sort} onChange={(e) => setSort(e.target.value as Sort)} aria-label={t('prod.sort', 'Sort')}>
                <option value="oee">{t('prod.sortOee', 'Lowest OEE first')}</option>
                <option value="output">{t('prod.sortOutput', 'Furthest behind target')}</option>
                <option value="downtime">{t('prod.sortDowntime', 'Most downtime')}</option>
                <option value="name">{t('prod.sortName', 'Machine')}</option>
              </select>
            </div>
          </div>
          <div className="scroll-x">
            <table className="table machine-table">
              <thead><tr>
                <th>{t('reports.machine')}</th><th>{t('prod.status', 'Status')}</th><th>{t('prod.order', 'SAP order')}</th>
                <th>{t('prod.goodVsTargetShort', 'Good / target')}</th><th>OEE</th><th>A · P · Q</th>
              </tr></thead>
              <tbody>
                {rows.map((m) => (
                  <tr key={m.machine.machineId} className="clickable" onClick={() => setOpen(m.machine.machineId)}>
                    <td><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /><div className="sub">{m.machine.process}</div></td>
                    <td><StatusPill status={m.status} /><div className="sub mono">{elapsed(m.statusSinceUtc, nowMs)}</div></td>
                    <td>{m.order ? <><span className="mono">{m.order.orderNumber}</span><div className="sub">{m.order.material} · {num(m.order.produced)}/{num(m.order.plannedQuantity)}</div></> : '—'}</td>
                    <td><Progress value={m.figures.good} total={Math.max(1, m.figures.targetParts)} /></td>
                    <td><span className={`oee-pill ${oeeBand(m.figures.oee)}`}>{pct(m.figures.oee, 0)}</span>{m.untaggedStops > 0 ? <div className="sub warn-text">{t('prod.needReason', '{{n}} without reason', { n: m.untaggedStops })}</div> : null}</td>
                    <td><Apq f={m.figures} compact /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
        <div className="panel">
          <h3>{t('prod.whyLost', 'Why time was lost this shift')}</h3>
          <div className="meta">{t('prod.whyLostHint', 'Stops by reason, longest first. Reasons are entered by operators on the tablet.')}</div>
          <ReasonPareto reasons={data.reasons} />
        </div>
      </div>

      {open ? <MachinePanel machineId={open} onClose={() => { setOpen(null); void load(); }} /> : null}
    </div>
  );
}
