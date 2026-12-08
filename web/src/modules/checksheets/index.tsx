import { useEffect, useState } from 'react';
import { Route, Routes } from 'react-router';
import { useTranslation } from 'react-i18next';
import { api } from '../../api/client';
import { Icon } from '../../components/Icon';

/** Check Sheets' permissions (declared on the server in CheckSheetPermissions). */
export const CheckSheetPermissions = {
  View: 'checksheets.sheets.view',
  Fill: 'checksheets.sheets.fill',
  Review: 'checksheets.sheets.review',
  TemplatesManage: 'checksheets.templates.manage',
  ReportsExport: 'checksheets.reports.export',
} as const;

interface Overview { plants: { id: string; code: string; name: string }[]; can: string[] }

const labels: Record<string, string> = {
  [CheckSheetPermissions.View]: 'View check sheets',
  [CheckSheetPermissions.Fill]: 'Fill check sheets',
  [CheckSheetPermissions.Review]: 'Review check sheets',
  [CheckSheetPermissions.TemplatesManage]: 'Manage templates',
  [CheckSheetPermissions.ReportsExport]: 'Export reports',
};

/** Check Sheets, mounted by the portal at /checksheets/*. Pages are added here as the features are built. */
export default function CheckSheetsModule() {
  return (
    <Routes>
      <Route index element={<StartPage />} />
    </Routes>
  );
}

function StartPage() {
  const { t } = useTranslation();
  const [overview, setOverview] = useState<Overview | null>(null);
  useEffect(() => { void api.get<Overview>('api/checksheets/overview').then(setOverview); }, []);

  return (
    <div className="page narrow">
      <div className="panel stack">
        <div className="panel-hd tight">
          <h2><Icon name="clipboard" size={22} /> {t('checksheets.title', 'Check Sheets')}</h2>
        </div>
        <p className="muted">{t('checksheets.soon', 'This module is being prepared. Its screens will appear here.')}</p>
        {overview ? (
          <dl className="facts">
            <dt>{t('checksheets.plants', 'Your plants')}</dt>
            <dd>{overview.plants.map((p) => p.name).join(', ') || '—'}</dd>
            <dt>{t('checksheets.can', 'You can')}</dt>
            <dd>{overview.can.map((c) => labels[c] ?? c).join(', ')}</dd>
          </dl>
        ) : null}
      </div>
    </div>
  );
}
