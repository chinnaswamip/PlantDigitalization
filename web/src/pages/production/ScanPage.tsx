import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../../api/client';
import type { JobMachine, JobsTodayResponse, LiveResponse, MachineDetail, Reason, RejectReasonDto } from '../../api/types';
import { useSession } from '../../auth/Session';
import { KindBadge, useProductionReference } from '../../components/production';
import { localName } from '../../i18n';
import { plantTime } from '../../util/format';

/**
 * What a QR card holds. Plain letters, digits, dot and hyphen only, so any scanner types them the same:
 *   M.HOB-01   the machine        D.BRK-MEC  a downtime reason
 *   R.DIM      a reject reason    Q.5        a quantity of rejected parts
 */
export type ScanCode = { kind: 'M' | 'D' | 'R' | 'Q'; value: string };
export function parseCode(raw: string): ScanCode | null {
  const m = /^([MDRQ])\.(.+)$/i.exec(raw.trim());
  return m ? { kind: m[1].toUpperCase() as ScanCode['kind'], value: m[2].trim().toUpperCase() } : null;
}

type Feedback = { ok: boolean; text: string; undoId?: number };

/** A short beep: high for done, low for a problem. Operators hear it without looking. */
function beep(ok: boolean) {
  try {
    const ctx = new AudioContext();
    const o = ctx.createOscillator();
    const g = ctx.createGain();
    o.frequency.value = ok ? 880 : 220;
    g.gain.value = 0.15;
    o.connect(g); g.connect(ctx.destination);
    o.start(); o.stop(ctx.currentTime + (ok ? 0.15 : 0.45));
  } catch { /* no sound on this device */ }
}

type Detector = { detect: (v: HTMLVideoElement) => Promise<{ rawValue: string }[]> };

/**
 * The tablet at the machine: the operator scans printed cards instead of using menus. A machine card picks the
 * machine; a downtime card gives its latest stop without a reason that reason; a reject card and then a quantity
 * card (or a big number button) record rejected parts against the job running now. Punjabi when chosen.
 */
export function ScanPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const ref = useProductionReference();
  const tz = plant?.timeZone ?? 'UTC';
  const [jobs, setJobs] = useState<JobsTodayResponse | null>(null);
  const [live, setLive] = useState<LiveResponse | null>(null);
  const [machineId, setMachineId] = useState<string | null>(null);
  const [pendingReject, setPendingReject] = useState<RejectReasonDto | null>(null);
  const [other, setOther] = useState('');
  const [feedback, setFeedback] = useState<Feedback | null>(null);
  const [busy, setBusy] = useState(false);
  const [camera, setCamera] = useState(false);
  const [lastCode, setLastCode] = useState('');
  const videoRef = useRef<HTMLVideoElement>(null);
  const state = useRef({ jobs, live, machineId, pendingReject, busy });
  state.current = { jobs, live, machineId, pendingReject, busy };

  const load = useCallback(async () => {
    if (!plant) return;
    try {
      const [j, l] = await Promise.all([
        api.get<JobsTodayResponse>(`api/production/plants/${plant.id}/jobs/today`),
        api.get<LiveResponse>(`api/production/plants/${plant.id}/live`),
      ]);
      setJobs(j); setLive(l);
    } catch { /* keep the last view */ }
  }, [plant]);
  useEffect(() => { void load(); const h = window.setInterval(() => void load(), 20000); return () => window.clearInterval(h); }, [load]);

  const say = (f: Feedback) => { setFeedback(f); beep(f.ok); };
  const machineOf = (id: string | null): JobMachine | undefined => state.current.jobs?.machines.find((m) => m.machine.machineId === id);
  const reasonName = (r: Reason | RejectReasonDto) => localName(r.name, r.localName);

  const recordReject = useCallback(async (reason: RejectReasonDto, qty: number) => {
    const m = machineOf(state.current.machineId);
    if (!plant || !m) return;
    const job = m.orders.find((o) => o.running);
    if (!job) { say({ ok: false, text: t('scan.noJob', '{{m}}: no job is running', { m: m.machine.displayName }) }); setPendingReject(null); return; }
    setBusy(true);
    try {
      const r = await api.post<{ id: number }>(`api/production/plants/${plant.id}/rejections`, { machineId: m.machine.machineId, previousShift: false, orderNumber: job.orderNumber, quantity: qty, reasonCode: reason.code, disposition: 'scrap', remarks: null });
      say({ ok: true, text: t('scan.rejectSaved', '{{m}}: {{q}} parts rejected → {{r}}', { m: m.machine.displayName, q: qty, r: reasonName(reason) }), undoId: r.id });
      void load();
    } catch (e) {
      say({ ok: false, text: `${t('scan.failed', 'Not recorded')}: ${e instanceof ApiError ? Object.values(e.errors)[0]?.[0] ?? e.message : ''}` });
    } finally { setBusy(false); setPendingReject(null); setOther(''); }
  }, [plant, t, load]); // eslint-disable-line react-hooks/exhaustive-deps

  const handle = useCallback(async (raw: string) => {
    if (!plant || state.current.busy) return;
    setLastCode(raw);
    const code = parseCode(raw);
    if (!code) { say({ ok: false, text: `${t('scan.unknown', 'Card not recognised')}: ${raw}` }); return; }
    const s = state.current;

    if (code.kind === 'M') {
      const m = s.jobs?.machines.find((x) => x.machine.displayName.toUpperCase() === code.value);
      if (!m) { say({ ok: false, text: t('scan.notYours', '{{m}} is not one of your machines', { m: code.value }) }); return; }
      setMachineId(m.machine.machineId); setPendingReject(null);
      say({ ok: true, text: t('scan.machineSet', '{{m}} selected', { m: m.machine.displayName }) });
      return;
    }
    if (code.kind === 'Q') {
      const q = Number(code.value);
      if (!s.pendingReject) { say({ ok: false, text: t('scan.rejectFirst', 'Scan the reject reason card first') }); return; }
      if (!(q > 0)) { say({ ok: false, text: `${t('scan.unknown', 'Card not recognised')}: ${raw}` }); return; }
      await recordReject(s.pendingReject, q);
      return;
    }
    const m = machineOf(s.machineId);
    if (!m) { say({ ok: false, text: t('scan.pickMachine', 'Scan the machine card first') }); return; }

    if (code.kind === 'R') {
      const reason = s.jobs?.reasons.find((r) => r.code.toUpperCase() === code.value);
      if (!reason) { say({ ok: false, text: `${t('scan.unknown', 'Card not recognised')}: ${raw}` }); return; }
      setPendingReject(reason);
      say({ ok: true, text: t('scan.rejectPick', '{{r}}: now scan the quantity card or press a number', { r: reasonName(reason) }) });
      return;
    }

    // D: the latest stop of this machine that still needs a reason (the stop going on now counts, however short).
    const reason = ref?.reasons.find((r) => r.code.toUpperCase() === code.value);
    if (!reason) { say({ ok: false, text: `${t('scan.unknown', 'Card not recognised')}: ${raw}` }); return; }
    setBusy(true);
    try {
      const d = await api.get<MachineDetail>(`api/production/plants/${plant.id}/machines/${m.machine.machineId}`);
      const threshold = ref?.reasonThresholdMinutes ?? 2;
      const stop = d.stops.filter((x) => !x.reasonCode && (x.ongoing || x.minutes >= threshold)).sort((a, b) => b.startUtc.localeCompare(a.startUtc))[0];
      if (!stop) { say({ ok: false, text: t('scan.noStop', '{{m}}: no stop is waiting for a reason', { m: m.machine.displayName }) }); return; }
      await api.post(`api/production/plants/${plant.id}/downtime`, { machineId: m.machine.machineId, stopStartUtc: stop.startUtc, reasonCode: reason.code, comment: null });
      say({ ok: true, text: t('scan.reasonSaved', '{{m}}: stop at {{time}} ({{min}} min) → {{r}}', { m: m.machine.displayName, time: plantTime(stop.startUtc, tz), min: Math.max(1, Math.round(stop.minutes)), r: reasonName(reason) }) });
      void load();
    } catch (e) {
      say({ ok: false, text: `${t('scan.failed', 'Not recorded')}: ${e instanceof ApiError ? e.message : ''}` });
    } finally { setBusy(false); }
  }, [plant, ref, t, tz, load, recordReject]); // eslint-disable-line react-hooks/exhaustive-deps

  // A scanner types the card's text and presses Enter. Typing in a box (the "other" quantity) is left alone.
  useEffect(() => {
    let buffer = '';
    const onKey = (e: KeyboardEvent) => {
      if ((e.target as HTMLElement)?.tagName === 'INPUT') return;
      if (e.key === 'Enter') { if (buffer.length >= 3) void handle(buffer); buffer = ''; return; }
      if (e.key.length === 1) buffer = (buffer + e.key).slice(-60);
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [handle]);

  // The tablet's own camera, where the browser can read QR codes.
  useEffect(() => {
    if (!camera) return;
    const BD = (window as unknown as { BarcodeDetector?: new (o: { formats: string[] }) => Detector }).BarcodeDetector;
    if (!BD) { say({ ok: false, text: t('scan.noCamera', 'This device cannot scan with its camera. Use a scanner.') }); setCamera(false); return; }
    let stream: MediaStream | null = null;
    let timer = 0;
    let last = '', lastAt = 0;
    const detector = new BD({ formats: ['qr_code'] });
    void navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }).then((s) => {
      stream = s;
      if (videoRef.current) { videoRef.current.srcObject = s; void videoRef.current.play(); }
      timer = window.setInterval(async () => {
        if (!videoRef.current || videoRef.current.readyState < 2) return;
        try {
          const found = await detector.detect(videoRef.current);
          const v = found[0]?.rawValue;
          if (v && (v !== last || Date.now() - lastAt > 3000)) { last = v; lastAt = Date.now(); void handle(v); }
        } catch { /* next frame */ }
      }, 350);
    }).catch(() => { say({ ok: false, text: t('scan.noCamera', 'This device cannot scan with its camera. Use a scanner.') }); setCamera(false); });
    return () => { window.clearInterval(timer); stream?.getTracks().forEach((tr) => tr.stop()); };
  }, [camera, handle, t]); // eslint-disable-line react-hooks/exhaustive-deps

  const undo = async (id: number) => {
    if (!plant) return;
    try { await api.del(`api/production/plants/${plant.id}/rejections/${id}`); say({ ok: true, text: t('scan.undone', 'Undone') }); void load(); }
    catch { say({ ok: false, text: t('scan.failed', 'Not recorded') }); }
  };

  const m = machineOf(machineId);
  const liveOf = (id: string) => live?.machines.find((x) => x.machine.machineId === id);
  const job = m?.orders.find((o) => o.running);
  const comp = job ? m?.components.find((c) => c.material === job.material) : undefined;

  return (
    <div className="page scan-page">
      <div className="panel scan-hd">
        <div><h2>{t('scan.title', 'Scan station')}</h2><div className="meta">{t('scan.hint', 'Scan the machine card first, then the reason card.')}</div></div>
        <div className="scan-tools">
          <span className="scan-ready"><i />{t('scan.ready', 'Ready to scan')}</span>
          <button type="button" className="btn" onClick={() => setCamera(!camera)}>{camera ? t('scan.cameraOff', 'Stop camera') : t('scan.camera', 'Scan with camera')}</button>
        </div>
      </div>

      {camera ? <video ref={videoRef} className="scan-video" muted playsInline /> : null}

      {feedback ? (
        <div className={`scan-feedback ${feedback.ok ? 'ok' : 'bad'}`}>
          <span>{feedback.text}</span>
          {feedback.undoId ? <button type="button" className="btn" onClick={() => void undo(feedback.undoId!)}>{t('scan.undo', 'Undo')}</button> : null}
        </div>
      ) : null}

      {m ? (
        <div className="panel scan-machine">
          <div className="scan-mname"><b>{m.machine.displayName}</b> <KindBadge kind={m.machine.kind} /> <span className={`pill pill-${liveOf(m.machine.machineId)?.status ?? 'idle'}`}>{t(`status.${liveOf(m.machine.machineId)?.status ?? 'idle'}`)}</span></div>
          <div className="scan-job">{job ? <>{t('scan.job', 'Job')} <b className="mono">{job.orderNumber}</b> · {job.material} {comp?.description ?? job.description}</> : t('scan.noJob', '{{m}}: no job is running', { m: m.machine.displayName })}</div>
          {liveOf(m.machine.machineId)?.untaggedStops ? <div className="scan-open">{t('scan.stopsOpen', '{{n}} stops need a reason', { n: liveOf(m.machine.machineId)!.untaggedStops })}</div> : null}
        </div>
      ) : <div className="panel scan-empty">{t('scan.pickMachine', 'Scan the machine card first')}</div>}

      {pendingReject ? (
        <div className="panel scan-qty">
          <h3>{t('scan.qtyTitle', 'How many parts rejected?')} <span className="muted">· {reasonName(pendingReject)}</span></h3>
          <div className="scan-nums">
            {[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((n) => <button type="button" key={n} disabled={busy} onClick={() => void recordReject(pendingReject, n)}>{n}</button>)}
          </div>
          <div className="scan-other">
            <input type="number" inputMode="numeric" min={1} placeholder={t('scan.other', 'Other')} value={other} onChange={(e) => setOther(e.target.value)} />
            <button type="button" className="btn primary" disabled={busy || !(Number(other) > 0)} onClick={() => void recordReject(pendingReject, Number(other))}>{t('scan.ok', 'OK')}</button>
            <button type="button" className="btn ghost" onClick={() => setPendingReject(null)}>{t('scan.cancel', 'Cancel')}</button>
          </div>
        </div>
      ) : null}

      <div className="scan-grid">
        {(jobs?.machines ?? []).map((x) => {
          const l = liveOf(x.machine.machineId);
          return (
            <button type="button" key={x.machine.machineId} className={`scan-tile${x.machine.machineId === machineId ? ' sel' : ''} st-${l?.status ?? 'idle'}`}
              onClick={() => { setMachineId(x.machine.machineId); setPendingReject(null); }}>
              <b>{x.machine.displayName}</b>
              <span>{t(`status.${l?.status ?? 'idle'}`)}</span>
              {l?.untaggedStops ? <small>{t('scan.stopsOpen', '{{n}} stops need a reason', { n: l.untaggedStops })}</small> : null}
            </button>
          );
        })}
      </div>
      {lastCode ? <div className="meta">{t('scan.lastScan', 'Last scan')}: <span className="mono">{lastCode}</span></div> : null}
    </div>
  );
}
