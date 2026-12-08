import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react';
import { Link, Route, Routes, useNavigate, useParams } from 'react-router';
import { useTranslation } from 'react-i18next';
import { api, ApiError, qs } from '../../api/client';
import type { OrgPlant } from '../../api/types';
import { useSession } from '../../auth/Session';
import { Icon } from '../../components/Icon';
import { plantDateTime, localZone } from '../../util/format';

/**
 * Sample Requests: the reference module. Read this folder (and SampleModule.cs on the server) to build a new one:
 * pages under /<key>/*, data only from /api/<key>/..., buttons shown by permission, every rule enforced by the server.
 */
export const SampleP = { View: 'sample.requests.view', Create: 'sample.requests.create', Approve: 'sample.requests.approve' } as const;

export interface SampleRequest {
  id: string; plantId: string; lineId: string | null; title: string; details: string; status: 'draft' | 'submitted' | 'approved' | 'rejected';
  createdBy: string; createdByName: string; createdUtc: string; updatedUtc: string; attachmentId: string | null; attachmentName: string | null;
  decidedBy: string | null; decidedUtc: string | null; decisionNote: string | null;
}

const statusPill: Record<SampleRequest['status'], string> = { draft: 'pill-idle', submitted: 'pill-warning', approved: 'pill-running', rejected: 'pill-stopped' };

export default function SampleModule() {
  return (
    <Routes>
      <Route index element={<RequestList />} />
      <Route path="new" element={<RequestForm />} />
      <Route path=":id" element={<RequestDetail />} />
    </Routes>
  );
}

function RequestList() {
  const { t } = useTranslation();
  const { canAnywhere, plant } = useSession();
  const [rows, setRows] = useState<SampleRequest[]>([]);
  const [status, setStatus] = useState('');
  const tz = plant?.timeZone ?? localZone;

  useEffect(() => { void api.get<SampleRequest[]>(`api/sample/requests${qs({ status })}`).then(setRows); }, [status]);

  return (
    <div className="page">
      <div className="panel">
        <div className="panel-hd">
          <h2>{t('sample.title', 'Requests')}</h2>
          <div className="toolbar">
            <select aria-label={t('admin.status', 'Status')} value={status} onChange={(e) => setStatus(e.target.value)}>
              <option value="">{t('app.all', 'All')}</option>
              {(['draft', 'submitted', 'approved', 'rejected'] as const).map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
            {canAnywhere(SampleP.Create) ? <Link to="/sample/new" className="btn primary"><Icon name="plus" size={16} />{t('sample.new', 'New request')}</Link> : null}
          </div>
        </div>
        <div className="scroll-x">
          <table className="table responsive">
            <thead><tr><th>{t('sample.titleCol', 'Title')}</th><th>{t('admin.status', 'Status')}</th><th>{t('sample.by', 'By')}</th><th>{t('sample.updated', 'Updated')}</th></tr></thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td data-label={t('sample.titleCol', 'Title')}><Link to={`/sample/${r.id}`}>{r.title}</Link>{r.attachmentName ? <span className="muted"> 📎</span> : null}</td>
                  <td data-label={t('admin.status', 'Status')}><span className={`pill ${statusPill[r.status]}`}>{r.status}</span></td>
                  <td data-label={t('sample.by', 'By')}>{r.createdByName}</td>
                  <td data-label={t('sample.updated', 'Updated')} className="nowrap">{plantDateTime(r.updatedUtc, tz)}</td>
                </tr>
              ))}
              {rows.length === 0 ? <tr><td colSpan={4} className="empty">{t('sample.none', 'No requests you can see.')}</td></tr> : null}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}

function RequestForm() {
  const { t } = useTranslation();
  const { me, plant } = useSession();
  const navigate = useNavigate();
  const [org, setOrg] = useState<OrgPlant[]>([]);
  const [plantId, setPlantId] = useState(plant?.id ?? '');
  const [lineId, setLineId] = useState('');
  const [title, setTitle] = useState('');
  const [details, setDetails] = useState('');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => { void api.get<OrgPlant[]>('api/admin/plants').then(setOrg); }, []);
  const creatable = useMemo(() => (me?.plants ?? []).filter((p) => p.permissions.includes(SampleP.Create)), [me]);
  const lines = org.find((p) => p.id === plantId)?.sections.flatMap((s) => s.lines) ?? [];

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      const r = await api.post<SampleRequest>('api/sample/requests', { plantId, lineId: lineId || null, title, details });
      navigate(`/sample/${r.id}`);
    } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  return (
    <form className="panel narrow stack" onSubmit={submit}>
      <h2>{t('sample.new', 'New request')}</h2>
      {error ? <div className="alert error" role="alert">{error}</div> : null}
      <div className="form-row">
        <label className="field"><span>{t('app.plant', 'Plant')}</span>
          <select value={plantId} onChange={(e) => { setPlantId(e.target.value); setLineId(''); }} required>
            {creatable.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select></label>
        <label className="field"><span>{t('sample.line', 'Line (optional)')}</span>
          <select value={lineId} onChange={(e) => setLineId(e.target.value)}>
            <option value="">—</option>
            {lines.map((l) => <option key={l.id} value={l.id}>{l.code ? `${l.code} ${l.name}` : l.name}</option>)}
          </select></label>
      </div>
      <label className="field"><span>{t('sample.titleCol', 'Title')}</span><input value={title} onChange={(e) => setTitle(e.target.value)} required minLength={3} maxLength={200} /></label>
      <label className="field"><span>{t('sample.details', 'Details')}</span><textarea rows={5} value={details} onChange={(e) => setDetails(e.target.value)} maxLength={4000} /></label>
      <div className="toolbar"><button className="btn primary">{t('app.save', 'Save')}</button><Link to="/sample" className="btn ghost">{t('app.cancel', 'Cancel')}</Link></div>
    </form>
  );
}

function RequestDetail() {
  const { t } = useTranslation();
  const { id } = useParams();
  const { me, plant } = useSession();
  const [r, setR] = useState<SampleRequest | null>(null);
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const tz = plant?.timeZone ?? localZone;

  const load = useCallback(async () => {
    try { setR(await api.get<SampleRequest>(`api/sample/requests/${id}`)); }
    catch (err) { if (err instanceof ApiError && err.status === 404) setError(t('sample.notFound', 'This request does not exist or is outside your access.')); }
  }, [id, t]);
  useEffect(() => { void load(); }, [load]);

  const act = async (fn: () => Promise<SampleRequest>) => {
    setError(null);
    try { setR(await fn()); } catch (err) { setError(err instanceof ApiError ? err.text : t('app.error')); }
  };

  if (!r) return <div className="panel">{error ? <div className="alert error">{error}</div> : t('app.loading', 'Loading…')}</div>;
  const mine = r.createdBy === me?.id;
  const perms = me?.plants.find((p) => p.id === r.plantId)?.permissions ?? [];
  const editable = mine && (r.status === 'draft' || r.status === 'rejected') && perms.includes(SampleP.Create);
  const decidable = !mine && r.status === 'submitted' && perms.includes(SampleP.Approve);

  return (
    <div className="page narrow">
      <div className="panel stack">
        <Link to="/sample" className="link-btn"><Icon name="back" size={14} /> {t('sample.back', 'All requests')}</Link>
        <div className="panel-hd"><h2>{r.title}</h2><span className={`pill ${statusPill[r.status]}`}>{r.status}</span></div>
        {error ? <div className="alert error" role="alert">{error}</div> : null}
        <p className="prewrap">{r.details || '—'}</p>
        <dl className="facts">
          <dt>{t('sample.by', 'By')}</dt><dd>{r.createdByName}, {plantDateTime(r.createdUtc, tz)}</dd>
          {r.decidedUtc ? <><dt>{t('sample.decision', 'Decision')}</dt><dd>{r.status} {plantDateTime(r.decidedUtc, tz)}{r.decisionNote ? ` — ${r.decisionNote}` : ''}</dd></> : null}
          <dt>{t('sample.attachment', 'Attachment')}</dt>
          <dd>{r.attachmentId ? <a href={`api/sample/requests/${r.id}/attachment`}><Icon name="download" size={14} /> {r.attachmentName}</a> : '—'}</dd>
        </dl>

        {editable ? (
          <div className="toolbar">
            <label className="btn">
              <Icon name="upload" size={16} />{t('sample.attach', 'Attach file (PDF, PNG, JPG, XLSX, CSV · max 5 MB)')}
              <input type="file" className="visually-hidden" accept=".pdf,.png,.jpg,.jpeg,.xlsx,.csv"
                onChange={(e) => { const f = e.target.files?.[0]; if (f) void act(() => api.upload<SampleRequest>(`api/sample/requests/${r.id}/attachment`, f)); e.target.value = ''; }} />
            </label>
            <button type="button" className="btn primary" onClick={() => void act(() => api.post<SampleRequest>(`api/sample/requests/${r.id}/submit`))}>{t('sample.submit', 'Submit for approval')}</button>
          </div>
        ) : null}

        {decidable ? (
          <div className="stack">
            <label className="field"><span>{t('sample.note', 'Note (optional)')}</span><input value={note} onChange={(e) => setNote(e.target.value)} maxLength={1000} /></label>
            <div className="toolbar">
              <button type="button" className="btn primary" onClick={() => void act(() => api.post<SampleRequest>(`api/sample/requests/${r.id}/decision`, { approve: true, note }))}>
                <Icon name="check" size={16} />{t('sample.approve', 'Approve')}</button>
              <button type="button" className="btn danger" onClick={() => void act(() => api.post<SampleRequest>(`api/sample/requests/${r.id}/decision`, { approve: false, note }))}>
                <Icon name="x" size={16} />{t('sample.reject', 'Reject')}</button>
            </div>
          </div>
        ) : mine && r.status === 'submitted' ? <p className="hint">{t('sample.waiting', 'Waiting for someone else to decide. Nobody can approve their own request.')}</p> : null}
      </div>
    </div>
  );
}
