import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router';
import { api } from '../../api/client';
import { useSession } from '../../auth/Session';
import './approved.css';
import './module.css';
import { CsProvider, uploadPhotos, useCs, useToast, type CsValue } from './context';
import { CATEGORIES, P, currentShift, openRecord, uniq, type Boot, type Tpl } from './model';
import { I, CAT_ICO } from './icons';
import { PageProvider, usePageState } from './page';
import { EntryPage } from './entry/EntryPage';
import { ApprovalsPage, MySubmissionsPage } from './approvals/Approvals';
import { RecordDialogHost } from './approvals/RecordDialog';
import { SettingsPage } from './settings/Settings';
import { SheetPage } from './sheet/SheetPage';
import { ReportPage, type ReportKey } from './reports/Reports';
import { AnalyticsPage, DashboardPage } from './dashboard/Dashboard';

/** Check Sheets, mounted by the portal at /checksheets/*. Design and flow of the approved portal (V-final). */
export default function CheckSheetsModule() {
  const { plant } = useSession();
  const [boot, setBoot] = useState<Boot | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [toastMsg, toast] = useToast();

  const base = plant ? `api/checksheets/plants/${plant.id}` : '';
  const load = useCallback(async () => {
    if (!base) return;
    try { setBoot(await api.get<Boot>(`${base}/bootstrap`)); setError(null); }
    catch { setError('Check Sheets could not be loaded for this plant.'); }
  }, [base]);
  useEffect(() => { setBoot(null); void load(); }, [load]);

  const value = useMemo<CsValue | null>(() => {
    if (!boot || !plant) return null;
    const allowed = new Set(boot.me.templateIds);
    const order = (t: Tpl) => CATEGORIES.indexOf(t.categoryCode as typeof CATEGORIES[number]) * 1000 + t.sortOrder;
    const sheets = boot.templates.filter((t) => allowed.has(t.id)).sort((a, b) => order(a) - order(b));
    return {
      boot, plantId: plant.id, base, sheets,
      tpl: (k) => boot.templates.find((t) => t.id === k || t.key === k),
      can: (p) => boot.me.can.includes(p),
      toast, reload: load,
      uploadPhotos: (id, files) => uploadPhotos(base, id, files),
    };
  }, [boot, plant, base, toast, load]);

  if (!plant) return <div className="panel empty">Choose a plant at the top.</div>;
  if (error) return <div className="panel empty">{error}</div>;
  if (!value) return <div className="boot">Loading check sheets…</div>;

  return (
    <CsProvider value={value}>
      <PageProvider>
        <Shell toastMsg={toastMsg} />
      </PageProvider>
    </CsProvider>
  );
}

function landing(can: (p: string) => boolean): string {
  if (can(P.Dashboard)) return 'dashboard';
  if (can(P.Fill) && !can(P.Approve)) return 'entry';
  if (can(P.Approve)) return 'approvals';
  return 'records';
}

function Shell({ toastMsg }: { toastMsg: string | null }) {
  const cs = useCsSafe();
  const page = usePageState();
  const navigate = useNavigate();
  const location = useLocation();
  const [open, setOpen] = useState<string | null>(null);
  const [drawer, setDrawer] = useState(false);
  const [badge, setBadge] = useState(0);
  const { boot, can, sheets } = cs;
  const path = location.pathname.replace(/^\/checksheets\/?/, '');

  // Approval badge: pending for approvers, sent back for operators.
  useEffect(() => {
    let live = true;
    const run = async () => {
      try {
        if (can(P.Approve)) {
          const r = await api.get<{ counts: { status: string; count: number }[] }>(`${cs.base}/approvals?status=pending`);
          if (live) setBadge(r.counts.find((c) => c.status === 'pending')?.count ?? 0);
        } else if (can(P.Fill)) {
          const r = await api.get<{ status: string }[]>(`${cs.base}/submissions/mine`);
          if (live) setBadge(r.filter((x) => x.status === 'rejected').length);
        }
      } catch { /* badge is optional */ }
    };
    void run();
    return () => { live = false; };
  }, [path, can, cs.base]);

  useEffect(() => { setOpen(null); setDrawer(false); window.scrollTo(0, 0); }, [path]);
  // links in emails: …/approvals?record=<id> opens that record
  useEffect(() => {
    const id = new URLSearchParams(location.search).get('record');
    if (id && /^[0-9a-f-]{36}$/i.test(id)) {
      openRecord(id);
      navigate(location.pathname, { replace: true });
    }
  }, [location.search, location.pathname, navigate]);
  useEffect(() => {
    const close = (e: MouseEvent) => { if (!(e.target as HTMLElement).closest?.('.topnav')) setOpen(null); };
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(null); setDrawer(false); } };
    document.addEventListener('click', close);
    document.addEventListener('keydown', esc);
    return () => { document.removeEventListener('click', close); document.removeEventListener('keydown', esc); };
  }, []);

  const go = (to: string) => { setOpen(null); setDrawer(false); navigate(`/checksheets/${to}`); };
  const firstIn = (cat: string) => sheets.find((t) => t.categoryCode === cat);
  const cats = CATEGORIES.filter((c) => sheets.some((t) => t.categoryCode === c));
  const active = path.split('/')[0] || landing(can);
  const activeCat = (mode: 'entry' | 'sheet') => {
    const key = path.split('/')[1];
    return path.startsWith(mode + '/') && key ? cs.tpl(key)?.categoryCode : undefined;
  };

  const dept = (
    <div className="dd-dept"><span className="dot" /><div><span className="lbl">Department</span>{boot.me.departmentName ?? '—'}</div><span className="n">{sheets.length} sheets</span></div>
  );
  const catItems = (mode: 'entry' | 'sheet') => cats.map((c) => (
    <div key={c} className={`item sub${activeCat(mode) === c ? ' active' : ''}`} role="menuitem" tabIndex={0}
      onClick={() => { const t = firstIn(c); if (t) go(`${mode}/${t.key}`); }}
      onKeyDown={(e) => { if (e.key === 'Enter') { const t = firstIn(c); if (t) go(`${mode}/${t.key}`); } }}>
      <span className="ic">{CAT_ICO[c]}</span>{c}<span className="cnt">{sheets.filter((t) => t.categoryCode === c).length}</span>
    </div>
  ));
  const reports: [string, string, ReactNode][] = [
    ['records', 'All Records', I.list], ['ticks', 'All Ticks Log', I.tick], ['machinewise', 'Machine Wise', I.gear], ['datewise', 'Date Wise', I.cal],
    ['operatorwise', 'Operator Wise', I.user], ['nok', 'NOK / Defects', I.xcircle], ['photos', 'Photo Evidence', I.cam], ['master', 'Breakdown / PM Record', I.book],
  ];
  const nitem = (key: string, label: ReactNode, icon: ReactNode, body?: ReactNode, isActive?: boolean) => (
    <div className={`nitem${open === key ? ' open' : ''}${isActive ? ' active' : ''}`} data-v={key}>
      <div className="nlink" role="button" tabIndex={0} aria-haspopup={body ? 'menu' : undefined} aria-expanded={body ? open === key : undefined}
        onClick={(e) => { e.stopPropagation(); if (body) setOpen(open === key ? null : key); else go(key); }}
        onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); if (body) setOpen(open === key ? null : key); else go(key); } }}>
        {icon}{label}{body ? <span className="caret">▼</span> : null}
      </div>
      {body ? <div className="ddp" role="menu">{body}</div> : null}
    </div>
  );

  const now = useClock();
  const shift = boot.shifts.find((s) => s.code === (boot.me.shiftCode ?? currentShift(boot.shifts)));

  return (
    <div className={`ykk-cs${drawer ? ' drawer' : ''} ${page.bodyClass}`}>
      <div className="shell" id="appShell">
        <div className="cs-mhead">
          <button type="button" className="hamb" aria-label="Open menu" onClick={() => setDrawer(true)}>{I.menu}</button>
          <b>{page.title}</b>
        </div>
        <nav className="topnav" id="topnav" aria-label="Check Sheets">
          <div className="dr-hd"><span className="uav">{boot.me.name.split(/\s+/).map((w) => w[0]).join('').slice(0, 2).toUpperCase()}</span>
            <div><b>{boot.me.name}</b><span>{boot.me.designation ?? ''}</span></div>
            <button type="button" aria-label="Close menu" onClick={() => setDrawer(false)}>✕</button></div>
          {can(P.Dashboard) ? nitem('dashboard', 'Dashboard', I.dash, undefined, active === 'dashboard') : null}
          {can(P.Dashboard) ? nitem('analytics', 'Analytical View', I.chart, undefined, active === 'analytics') : null}
          {can(P.Fill) ? nitem('entry', 'Data Entry', I.pen, <>{dept}<div className="dd-hd">Categories</div>{catItems('entry')}</>, active === 'entry') : null}
          {can(P.View) ? nitem('sheets', 'Check Sheets', I.sheet, <>{dept}<div className="dd-hd">Categories</div>{catItems('sheet')}</>, active === 'sheet') : null}
          {can(P.View) ? nitem('reports', 'Reports', I.list, <>{reports.map(([k, l, ic]) => (
            <div key={k} className={`item${active === k ? ' active' : ''}`} role="menuitem" tabIndex={0} onClick={() => go(k)} onKeyDown={(e) => { if (e.key === 'Enter') go(k); }}>
              <span className="ic">{ic}</span>{l}</div>))}</>, reports.some(([k]) => k === active)) : null}
          {can(P.Approve) || can(P.Fill) ? nitem('apv', <>Approvals {badge ? <span className="nbadge">{badge}</span> : null}</>, I.shield, <>
            {can(P.Approve) ? <div className={`item${active === 'approvals' ? ' active' : ''}`} role="menuitem" tabIndex={0} onClick={() => go('approvals')} onKeyDown={(e) => { if (e.key === 'Enter') go('approvals'); }}>
              <span className="ic">{I.shield}</span>Approval Inbox<span className="cnt">{badge}</span></div> : null}
            {can(P.Fill) ? <div className={`item${active === 'my-submissions' ? ' active' : ''}`} role="menuitem" tabIndex={0} onClick={() => go('my-submissions')} onKeyDown={(e) => { if (e.key === 'Enter') go('my-submissions'); }}>
              <span className="ic">{I.pen}</span>My Submissions</div> : null}
          </>, active === 'approvals' || active === 'my-submissions') : null}
          {can(P.Settings) ? nitem('settings', 'Admin Settings', I.gear, undefined, active === 'settings') : null}
          <div className="nav-r">
            <span className="hchip"><span className="dot" />{now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false })}</span>
            <span className="hchip">{now.toLocaleDateString('en-IN', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' })}</span>
            {shift ? <span className="role-pill">{shift.code}-Shift · {shift.start}–{shift.end}{boot.me.departmentName ? ' · ' + (boot.me.departmentName.match(/\(([^)]+)\)/)?.[1] ?? boot.me.departmentName) : ''}</span> : null}
          </div>
        </nav>
        <div className="main">
          <div className="topbar">
            <div><h1 id="pageTitle">{page.title}</h1><div className="sub" id="pageSub">{page.sub}</div></div>
            <div className="field-row" id="topControls">{page.controls}</div>
            <div className="panel-actions" id="actionsBar">{page.actions}</div>
          </div>
          {page.dfbar}
          <div className="content" id="content">
            <Routes>
              <Route index element={<Navigate to={landing(can)} replace />} />
              <Route path="entry" element={<FirstSheet mode="entry" />} />
              <Route path="entry/:key" element={<EntryPage />} />
              <Route path="approvals" element={can(P.Approve) ? <ApprovalsPage /> : <Navigate to="../my-submissions" replace />} />
              <Route path="my-submissions" element={<MySubmissionsPage />} />
              <Route path="sheet" element={<FirstSheet mode="sheet" />} />
              <Route path="sheet/:key" element={<SheetPage />} />
              <Route path="dashboard" element={can(P.Dashboard) ? <DashboardPage /> : <Navigate to="/checksheets" replace />} />
              <Route path="analytics" element={can(P.Dashboard) ? <AnalyticsPage /> : <Navigate to="/checksheets" replace />} />
              {reports.map(([k]) => <Route key={k} path={k} element={can(P.View) ? <ReportPage key={k} report={k as ReportKey} /> : <Navigate to="/checksheets" replace />} />)}
              <Route path="settings" element={can(P.Settings) ? <SettingsPage /> : <Navigate to="/checksheets" replace />} />
              <Route path="*" element={<Navigate to="." replace />} />
            </Routes>
          </div>
        </div>
      </div>
      <div className="dr-back" onClick={() => setDrawer(false)} />
      <nav className="btab" aria-label="Quick navigation">
        <button type="button" className={active === 'dashboard' ? 'on' : ''} onClick={() => go(landing(can))}>{I.dash}Home</button>
        <button type="button" className={active === 'sheet' ? 'on' : ''} onClick={() => go('sheet')}>{I.sheet}Sheets</button>
        <button type="button" className={active === 'entry' ? 'on' : ''} onClick={() => go('entry')}>{I.pen}Log check</button>
        <button type="button" className={active === 'approvals' || active === 'my-submissions' ? 'on' : ''} onClick={() => go(can(P.Approve) ? 'approvals' : 'my-submissions')}>
          {I.shield}<span className="lbl">{can(P.Approve) ? 'Approvals' : 'My sheets'}</span>{badge ? <span className="bb">{badge}</span> : null}</button>
        <button type="button" onClick={() => setDrawer(true)}>{I.menu}Menu</button>
      </nav>
      <datalist id="csPeople">{uniq([boot.me.name, boot.me.approverName, boot.me.engineerName, ...boot.approvers.map((a) => a.displayName), ...boot.departments.map((d) => d.engineerName)]).map((p) => <option key={p} value={p} />)}</datalist>
      <datalist id="csItems">{boot.items.map((i) => <option key={i} value={i} />)}</datalist>
      <RecordDialogHost />
      {toastMsg ? <div className="toast show" role="status">{toastMsg}</div> : null}
    </div>
  );
}

function FirstSheet({ mode }: { mode: 'entry' | 'sheet' }) {
  const { sheets } = useCsSafe();
  const first = sheets[0];
  if (!first) return <div className="panel"><div className="empty">No check sheets are mapped to your account yet.<br />Ask your admin to map check sheets in <b>Admin Settings</b>.</div></div>;
  return <Navigate to={`/checksheets/${mode}/${first.key}`} replace />;
}

const useCsSafe = useCs;

function useClock() {
  const [now, setNow] = useState(new Date());
  useEffect(() => { const t = window.setInterval(() => setNow(new Date()), 1000); return () => window.clearInterval(t); }, []);
  return now;
}

