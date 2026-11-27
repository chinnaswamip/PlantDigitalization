import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import QRCode from 'qrcode';
import { api } from '../../api/client';
import type { JobsTodayResponse } from '../../api/types';
import { useSession } from '../../auth/Session';
import { useProductionReference } from '../../components/production';

type Card = { code: string; main: string; sub: string; group: string };

/** One printed card: the QR code, the words in Punjabi (large) and English, and the code itself. */
function QrCard({ card }: { card: Card }) {
  const [svg, setSvg] = useState('');
  useEffect(() => { void QRCode.toString(card.code, { type: 'svg', margin: 1, errorCorrectionLevel: 'M' }).then(setSvg); }, [card.code]);
  return (
    <div className={`qr-card g-${card.group}`}>
      <div className="qr-img" dangerouslySetInnerHTML={{ __html: svg }} />
      <div className="qr-main" lang="pa">{card.main}</div>
      <div className="qr-sub">{card.sub}</div>
      <div className="qr-code">{card.code}</div>
    </div>
  );
}

/**
 * The QR cards for the Scan Station, to print and laminate: one per machine (stuck on the machine), one per downtime
 * reason and reject reason (Punjabi and English), and quantity cards for rejected parts.
 */
export function QrCardsPage() {
  const { t } = useTranslation();
  const { plant } = useSession();
  const ref = useProductionReference();
  const [jobs, setJobs] = useState<JobsTodayResponse | null>(null);
  const [show, setShow] = useState({ machines: true, downtime: true, reject: true, qty: true });
  useEffect(() => { if (plant) void api.get<JobsTodayResponse>(`api/production/plants/${plant.id}/jobs/today`).then(setJobs).catch(() => undefined); }, [plant]);

  const sections: { key: keyof typeof show; title: string; cards: Card[] }[] = [
    { key: 'machines', title: t('qr.machines', 'Machine cards (stick one on each machine)'),
      cards: (jobs?.machines ?? []).map((m) => ({ code: `M.${m.machine.displayName}`, main: m.machine.displayName, sub: m.machine.process, group: 'm' })) },
    { key: 'downtime', title: t('qr.downtime', 'Downtime reason cards'),
      cards: (ref?.reasons ?? []).map((r) => ({ code: `D.${r.code}`, main: r.localName || r.name, sub: r.name, group: 'd' })) },
    { key: 'reject', title: t('qr.reject', 'Reject reason cards'),
      cards: (jobs?.reasons ?? []).map((r) => ({ code: `R.${r.code}`, main: r.localName || r.name, sub: r.name, group: 'r' })) },
    { key: 'qty', title: t('qr.qty', 'Quantity cards (rejected parts)'),
      cards: [1, 2, 3, 4, 5, 10, 20].map((n) => ({ code: `Q.${n}`, main: `${n} ਪੀਸ`, sub: `${n} ${n === 1 ? 'part' : 'parts'}`, group: 'q' })) },
  ];

  return (
    <div className="page">
      <div className="panel no-print">
        <div className="panel-hd">
          <div className="hd-title"><h2>{t('qr.title', 'QR cards for the Scan Station')}</h2>
            <span className="meta">{t('qr.hint', 'Print on A4, cut and laminate. Operators scan the machine card, then a reason card; for rejected parts, the reject reason card and then a quantity card.')}</span></div>
          <button type="button" className="btn primary" onClick={() => window.print()}>{t('reports.print')}</button>
        </div>
        <div className="chips">
          {sections.map((s) => (
            <label key={s.key} className="check"><input type="checkbox" checked={show[s.key]} onChange={(e) => setShow({ ...show, [s.key]: e.target.checked })} />{s.title} ({s.cards.length})</label>
          ))}
        </div>
      </div>
      {sections.filter((s) => show[s.key]).map((s) => (
        <div key={s.key} className="qr-section">
          <h3>{s.title}</h3>
          <div className="qr-grid">{s.cards.map((c) => <QrCard key={c.code} card={c} />)}</div>
        </div>
      ))}
    </div>
  );
}
