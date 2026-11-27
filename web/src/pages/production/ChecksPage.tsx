import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { api } from '../../api/client';
import type { CheckTodayResponse, MachineChecks, SlotRow } from '../../api/types';
import { Permissions } from '../../api/types';
import { useSession } from '../../auth/Session';
import { EntryDrawer, FillDrawer, ResultBadge, slotLabel, StatusPill } from '../../components/checks';
import { KindBadge } from '../../components/production';
import { plantTime } from '../../util/format';
import { localName } from '../../i18n';

/** The running shift's check sheets per machine: what is due, overdue and done, and the form to fill one in. */
export function ChecksPage() {
  const { t } = useTranslation();
  const { plant, can } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const [r, setR] = useState<CheckTodayResponse | null>(null);
  const [sheet, setSheet] = useState('');
  const [onlyOpen, setOnlyOpen] = useState(false);
  const [filling, setFilling] = useState<{ m: MachineChecks; s: SlotRow } | null>(null);
  const [viewing, setViewing] = useState<number | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const canFill = can(Permissions.ChecksFill);

  const load = useCallback(async () => {
    if (!plant) return;
    try { setR(await api.get<CheckTodayResponse>(`api/production/plants/${plant.id}/checks/today`)); } catch { /* keep the last view */ }
  }, [plant]);
  useEffect(() => { void load(); const h = window.setInterval(() => void load(), 30000); return () => window.clearInterval(h); }, [load]);

  const open = (s: SlotRow) => s.status === 'due' || s.status === 'overdue';
  const sheetName = (id: string, name: string) => { const x = r?.templates.find((tp) => tp.id === id); return x ? localName(x.name, x.localName) : name; };
  // Of the checks still to come, only the next one per sheet is shown.
  const nextOnly = (slots: SlotRow[]) => slots.filter((s) => s.status !== 'upcoming' || slots.find((x) => x.templateId === s.templateId && x.status === 'upcoming') === s);
  const machines = useMemo(() => (r?.machines ?? []).map((m) => ({ ...m, slots: nextOnly(m.slots).filter((s) => (!sheet || s.templateId === sheet) && (!onlyOpen || open(s))) }))
    .filter((m) => m.slots.length > 0), [r, sheet, onlyOpen]);

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <div className="hd-title">
            <h2>{t('checks.title', 'Check sheets')}</h2>
            <span className="meta">{r?.shift ? `${r.shift.name} · ${plantTime(r.shift.startUtc, tz, { weekday: 'short', day: '2-digit', month: 'short' })}` : t('app.loading')}</span>
          </div>
          <div className="status-chips">
            <span className="kpi-chip light"><i className="cs-dot s-due" />{t('checks.cDue', '{{n}} due now', { n: r?.counts.due ?? 0 })}</span>
            <span className="kpi-chip light"><i className="cs-dot s-overdue" />{t('checks.cOverdue', '{{n}} overdue', { n: r?.counts.overdue ?? 0 })}</span>
            <span className="kpi-chip light"><i className="cs-dot s-done" />{t('checks.cDone', '{{n}} done', { n: r?.counts.done ?? 0 })}</span>
            <span className="kpi-chip light"><i className="cs-dot s-missed" />{t('checks.cFailed', '{{n}} with NOT OK', { n: r?.counts.failed ?? 0 })}</span>
            <Link className="btn" to="/checks/report">{t('checks.reports', 'Check sheet reports')}</Link>
          </div>
        </div>
        <div className="filters no-print">
          <div className="presets">
            <button type="button" className={`chip${sheet === '' ? ' active' : ''}`} onClick={() => setSheet('')}>{t('checks.allSheets', 'All check sheets')}</button>
            {(r?.templates ?? []).map((x) => <button type="button" key={x.id} className={`chip${sheet === x.id ? ' active' : ''}`} onClick={() => setSheet(x.id)}>{localName(x.name, x.localName)}</button>)}
          </div>
          <label className="check"><input type="checkbox" checked={onlyOpen} onChange={(e) => setOnlyOpen(e.target.checked)} />{t('checks.onlyOpen', 'Only checks waiting to be filled in')}</label>
        </div>
        <div className="meta">
          {(r?.templates ?? []).map((x) => <div key={x.id}><b>{x.name}:</b> {x.frequency === 'shift' ? t('checks.everyShift', 'once per shift, within {{g}} min of the start', { g: x.graceMinutes }) : t('checks.everyN', 'every {{h}} hours through the shift, within {{g}} min', { h: x.intervalMinutes / 60, g: x.graceMinutes })}{x.processes.length ? ` · ${x.processes.join(', ')}` : ` · ${t('checks.allMachines', 'all machines')}`}</div>)}
        </div>
        {notice ? <div className="alert ok">{notice}</div> : null}
      </div>

      {r && !r.shift ? <div className="panel empty">{t('prod.noShift', 'No shift is running.')}</div> : null}
      {r && r.shift && machines.length === 0 ? <div className="panel empty">{t('checks.nothing', 'Nothing waiting to be filled in.')}</div> : null}

      <div className="cs-grid">
        {machines.map((m) => (
          <div key={m.machine.machineId} className={`panel cs-card${m.slots.some((s) => s.status === 'overdue') ? ' has-overdue' : m.slots.some((s) => s.status === 'due') ? ' has-due' : ''}`}>
            <div className="cs-card-hd"><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /><span className="muted small">{m.machine.process}</span></div>
            {m.slots.map((s) => (
              <div key={`${s.templateId}${s.slotKey}`} className={`cs-slot s-${s.status}`}>
                <div className="cs-slot-main">
                  <span className="cs-sheet">{sheetName(s.templateId, s.templateName)}</span>
                  <span className="small">{slotLabel(s, tz, t)} · {s.entryId ? t('checks.filledAt', '{{who}} at {{time}}', { who: s.submittedBy, time: plantTime(s.submittedUtc, tz) }) : t('checks.dueByTime', 'due by {{time}}', { time: plantTime(s.dueUtc, tz) })}</span>
                </div>
                <div className="cs-slot-act">
                  <StatusPill status={s.status} />
                  {s.entryId ? <><ResultBadge failed={s.failedItems} /><button type="button" className="btn sm" onClick={() => setViewing(s.entryId)}>{t('checks.view', 'View')}</button></>
                    : open(s) && canFill ? <button type="button" className="btn sm primary" onClick={() => { setNotice(null); setFilling({ m, s }); }}>{t('checks.fill', 'Fill in')}</button> : null}
                </div>
              </div>
            ))}
          </div>
        ))}
      </div>

      {filling && r ? (
        <FillDrawer machine={filling.m.machine} slot={filling.s} template={r.templates.find((x) => x.id === filling.s.templateId)!}
          onClose={() => setFilling(null)}
          onSaved={(failed) => {
            setNotice(failed > 0
              ? t('checks.savedBad', '{{sheet}} for {{m}} saved with {{n}} NOT OK. The supervisor sees it in the check sheet reports.', { sheet: filling.s.templateName, m: filling.m.machine.displayName, n: failed })
              : t('checks.savedOk', '{{sheet}} for {{m}} saved: all OK.', { sheet: filling.s.templateName, m: filling.m.machine.displayName }));
            setFilling(null); void load();
          }} />
      ) : null}
      {viewing ? <EntryDrawer entryId={viewing} onClose={() => setViewing(null)} /> : null}
    </div>
  );
}
