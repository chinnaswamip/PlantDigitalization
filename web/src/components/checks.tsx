import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import i18n, { localName } from '../i18n';
import { api, ApiError } from '../api/client';
import type { CheckEntryDto, CheckItemDto, CheckTemplateDto, MachineInfo, SlotRow, SlotStatus } from '../api/types';
import { useSession } from '../auth/Session';
import { plantTime } from '../util/format';
import { KindBadge } from './production';

export function StatusPill({ status }: { status: SlotStatus }) {
  const { t } = useTranslation();
  const label: Record<SlotStatus, string> = {
    done: t('checks.st.done', 'On time'), late: t('checks.st.late', 'Late'), missed: t('checks.st.missed', 'Missed'),
    overdue: t('checks.st.overdue', 'Overdue'), due: t('checks.st.due', 'Due now'), upcoming: t('checks.st.upcoming', 'Later'),
  };
  return <span className={`cs-pill s-${status}`}>{label[status]}</span>;
}

export function ResultBadge({ failed }: { failed: number | null }) {
  const { t } = useTranslation();
  if (failed == null) return null;
  return failed > 0 ? <span className="cs-result bad">{t('checks.notOkN', '{{n}} NOT OK', { n: failed })}</span> : <span className="cs-result ok">{t('checks.allOk', 'All OK')}</span>;
}

/** "Start of shift" or "Check 2 · 10:00". */
export function slotLabel(s: { index: number; opensUtc: string }, tz: string, t: (k: string, d: string, o?: Record<string, unknown>) => string) {
  return s.index === 0 ? t('checks.startOfShift', 'Start of shift') : t('checks.checkN', 'Check {{n}} · {{time}}', { n: s.index, time: plantTime(s.opensUtc, tz) });
}

export function limitsText(i: { lower: number | null; upper: number | null; unit: string | null }) {
  const u = i.unit ? ` ${i.unit}` : '';
  if (i.lower != null && i.upper != null) return `${i.lower} to ${i.upper}${u}`;
  if (i.upper != null) return `max ${i.upper}${u}`;
  if (i.lower != null) return `min ${i.lower}${u}`;
  return '';
}

const inLimits = (i: CheckItemDto, v: number) => (i.lower == null || v >= i.lower) && (i.upper == null || v <= i.upper);

/** The check sheet as the operator fills it in on the tablet: OK / NOT OK per line, values checked against their limits as they are typed. */
export function FillDrawer({ machine, slot, template, onClose, onSaved }: {
  machine: MachineInfo; slot: SlotRow; template: CheckTemplateDto; onClose: () => void; onSaved: (failed: number) => void;
}) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const [oks, setOks] = useState<Record<string, boolean | undefined>>({});
  const [values, setValues] = useState<Record<string, string>>({});
  const [remarks, setRemarks] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const state = useMemo(() => template.items.map((i) => {
    if (i.kind === 'number') {
      const raw = values[i.id]?.trim() ?? '';
      const v = raw === '' ? null : Number(raw);
      const valid = v != null && Number.isFinite(v);
      return { item: i, answered: valid, ok: valid ? inLimits(i, v!) : null, value: valid ? v : null };
    }
    const o = oks[i.id];
    return { item: i, answered: o !== undefined, ok: o ?? null, value: null };
  }), [template, oks, values]);
  const answered = state.filter((s) => s.answered).length;
  const failed = state.filter((s) => s.ok === false).length;

  const submit = async () => {
    if (!plant) return;
    if (answered < state.length) { setError(t('checks.answerAll', 'Answer every line before submitting.')); return; }
    setSaving(true);
    try {
      await api.post(`api/production/plants/${plant.id}/checks/entries`, {
        templateId: template.id, machineId: machine.machineId, slotKey: slot.slotKey, remarks: remarks || null,
        results: state.map((s) => ({ itemId: s.item.id, ok: s.item.kind === 'ok' ? s.ok : null, value: s.value })),
      });
      onSaved(failed);
    } catch (e) {
      setError(e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : t('app.error'));
    } finally { setSaving(false); }
  };

  return (
    <div className="drawer-back" onClick={onClose}>
      <div className="drawer cs-form" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-hd">
          <div>
            <h2>{localName(template.name, template.localName)}</h2>
            <div className="meta"><b>{machine.displayName}</b> <KindBadge kind={machine.kind} /> · {machine.process} · {slotLabel(slot, tz, t)} · {t('checks.dueBy', 'due by {{time}}', { time: plantTime(slot.dueUtc, tz) })} <StatusPill status={slot.status} /></div>
          </div>
          <button type="button" className="btn ghost" onClick={onClose}>{t('checks.close', 'Close')}</button>
        </div>
        <div className="panel">
          {template.description ? <p className="meta">{template.description}</p> : null}
          <div className="cs-items">
            {state.map(({ item, ok }, n) => (
              <div key={item.id} className={`cs-item${ok === false ? ' bad' : ok === true ? ' good' : ''}`}>
                <div className="cs-q">
                  <b>{n + 1}. {localName(item.text, item.localText)}</b>{i18n.language !== 'en' && item.localText ? <small className="muted">{item.text}</small> : null}
                  <small className="muted">{item.method}{item.kind === 'number' ? ` · ${t('checks.limits', 'limits')} ${limitsText(item)}` : ''}</small>
                </div>
                {item.kind === 'ok' ? (
                  <div className="cs-ok">
                    <button type="button" className={`btn${oks[item.id] === true ? ' sel-ok' : ''}`} onClick={() => setOks({ ...oks, [item.id]: true })}>OK</button>
                    <button type="button" className={`btn${oks[item.id] === false ? ' sel-bad' : ''}`} onClick={() => setOks({ ...oks, [item.id]: false })}>NOT OK</button>
                  </div>
                ) : (
                  <div className="cs-num">
                    <input type="number" inputMode="decimal" step="any" value={values[item.id] ?? ''} placeholder={item.nominal != null ? String(item.nominal) : ''}
                      onChange={(e) => setValues({ ...values, [item.id]: e.target.value })} />
                    <span className="muted">{item.unit}</span>
                    {ok === false ? <span className="cs-result bad">{t('checks.outOfLimits', 'Out of limits')}</span> : ok === true ? <span className="cs-result ok">OK</span> : null}
                  </div>
                )}
              </div>
            ))}
          </div>
          <label className="field mt"><small>{t('checks.remarks', 'Remarks / action taken')}</small>
            <textarea rows={2} value={remarks} maxLength={500} onChange={(e) => setRemarks(e.target.value)} placeholder={failed > 0 ? t('checks.remarksHint', 'What was done about the NOT OK lines?') : ''} /></label>
          {error ? <div className="alert error">{error}</div> : null}
          <div className="cs-submit">
            <span className="meta">{t('checks.progress', '{{a}} of {{n}} answered', { a: answered, n: state.length })}{failed > 0 ? <> · <b className="warn-text">{t('checks.notOkN', '{{n}} NOT OK', { n: failed })}</b></> : null}</span>
            <button type="button" className="btn primary" disabled={saving} onClick={() => void submit()}>{t('checks.submit', 'Submit check sheet')}</button>
          </div>
        </div>
      </div>
    </div>
  );
}

/** A filled-in check sheet, read-only. */
export function EntryDrawer({ entryId, onClose }: { entryId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const { plant } = useSession();
  const tz = plant?.timeZone ?? 'UTC';
  const [e, setE] = useState<CheckEntryDto | null>(null);
  useEffect(() => { if (plant) void api.get<CheckEntryDto>(`api/production/plants/${plant.id}/checks/entries/${entryId}`).then(setE).catch(() => undefined); }, [plant, entryId]);
  return (
    <div className="drawer-back" onClick={onClose}>
      <div className="drawer" onClick={(ev) => ev.stopPropagation()}>
        <div className="drawer-hd">
          <div>
            <h2>{e?.templateName ?? t('app.loading')}</h2>
            {e ? <div className="meta"><b>{e.machineName}</b> · {t('prod.shiftN', 'Shift {{c}}', { c: e.shiftCode })} {plantTime(e.opensUtc, tz, { day: '2-digit', month: 'short' })} · {slotLabel(e, tz, t)}</div> : null}
          </div>
          <button type="button" className="btn ghost" onClick={onClose}>{t('checks.close', 'Close')}</button>
        </div>
        {e ? (
          <div className="panel">
            <div className="cs-facts">
              <span>{t('checks.filledBy', 'Filled in by')} <b>{e.submittedBy}</b></span>
              <span>{t('checks.at', 'at')} <b>{plantTime(e.submittedUtc, tz, { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false })}</b></span>
              <span>{t('checks.dueByShort', 'due by')} {plantTime(e.dueUtc, tz)} <StatusPill status={e.late ? 'late' : 'done'} /></span>
              <ResultBadge failed={e.failedItems} />
              {e.orderNumber ? <span>{t('prod.order', 'Job')} <b className="mono">{e.orderNumber}</b></span> : null}
            </div>
            <table className="table compact mt">
              <thead><tr><th>{t('checks.item', 'Check')}</th><th>{t('checks.method', 'Method')}</th><th className="num">{t('checks.value', 'Value')}</th><th>{t('checks.limits', 'Limits')}</th><th>{t('checks.result', 'Result')}</th></tr></thead>
              <tbody>
                {e.results.map((r) => (
                  <tr key={r.itemId} className={r.ok ? '' : 'needs-reason'}>
                    <td>{r.text}</td><td className="small muted">{r.method}</td>
                    <td className="num">{r.value != null ? `${r.value} ${r.unit ?? ''}` : ''}</td>
                    <td className="small">{limitsText(r)}</td>
                    <td>{r.ok ? <span className="cs-result ok">OK</span> : <span className="cs-result bad">NOT OK</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {e.remarks ? <p className="mt"><b>{t('checks.remarks', 'Remarks / action taken')}:</b> {e.remarks}</p> : null}
          </div>
        ) : null}
      </div>
    </div>
  );
}
