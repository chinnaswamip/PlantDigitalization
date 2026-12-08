import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';

interface Summary { counts: { status: string; count: number }[]; awaitingMyDecision: number }

/** Home summary for Sample Requests: counts by status in the user's scope, and what waits for their decision. */
export default function SampleHomeWidget() {
  const { t } = useTranslation();
  const [s, setS] = useState<Summary | null>(null);
  useEffect(() => { void api.get<Summary>('api/sample/requests/summary').then(setS).catch(() => setS(null)); }, []);
  if (!s) return <p className="muted">{t('app.loading', 'Loading…')}</p>;
  const n = (status: string) => s.counts.find((c) => c.status === status)?.count ?? 0;
  return (
    <div className="stats">
      <div className="stat"><b>{n('draft')}</b><span>{t('sample.drafts', 'drafts')}</span></div>
      <div className="stat stat-warning"><b>{n('submitted')}</b><span>{t('sample.submitted', 'submitted')}</span></div>
      <div className="stat stat-running"><b>{n('approved')}</b><span>{t('sample.approved', 'approved')}</span></div>
      {s.awaitingMyDecision ? <Link className="stats-foot" to="/sample?status=submitted">{t('sample.awaiting', '{{n}} waiting for your decision', { n: s.awaitingMyDecision })}</Link> : null}
    </div>
  );
}
