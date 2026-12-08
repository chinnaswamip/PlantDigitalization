import { useEffect, useState } from 'react';
import { ApiError } from '../../../api/client';
import { I } from '../icons';

/** A table as rows of text, spans expanded, as the approved portal exported it. */
export function tableToAOA(tbl: HTMLTableElement): string[][] {
  const grid: (string | undefined)[][] = [];
  [...tbl.rows].forEach((tr, ri) => {
    grid[ri] = grid[ri] || []; let ci = 0;
    [...tr.cells].forEach((td) => {
      while (grid[ri][ci] !== undefined) ci++;
      let txt = td.dataset.x !== undefined ? td.dataset.x : td.innerText.replace(/\s+/g, ' ').trim();
      if (td.querySelector('.cat-badges')) txt = [...td.querySelectorAll('.cat-badge.on')].map((b) => b.textContent).join('/');
      const cs = td.colSpan || 1, rs = td.rowSpan || 1;
      for (let r = 0; r < rs; r++) { grid[ri + r] = grid[ri + r] || []; for (let c = 0; c < cs; c++) grid[ri + r][ci + c] = r === 0 && c === 0 ? txt : ''; }
      ci += cs;
    });
  });
  return grid.map((r) => Array.from(r, (v) => (v === undefined ? '' : v)));
}

/** Cells starting with = + - @ (or tab / CR) would run as formulas in Excel; they are prefixed with an apostrophe. */
const isNumber = (v: string) => v.trim() !== '' && v.trim() === v && Number.isFinite(Number(v));
const safe = (v: string) => (/^[=+\-@\t\r]/.test(v) && !isNumber(v) ? "'" + v : v);
const fileBase = (name: string) => name.replace(/[^\w-]+/g, '_').replace(/_+/g, '_').slice(0, 60) || 'export';

function download(blob: Blob, name: string) {
  const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = name; document.body.appendChild(a); a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 500);
}

function xsrf() { const m = document.cookie.split('; ').find((c) => c.startsWith('XSRF-TOKEN=')); return m ? decodeURIComponent(m.slice(11)) : ''; }

/** Exports every table.x of the page: CSV in the browser, Excel built by the server (no script from outside the portal). */
export async function exportTables(base: string, name: string, kind: 'csv' | 'xlsx'): Promise<string | null> {
  const tbls = [...document.querySelectorAll<HTMLTableElement>('.ykk-cs #content table.x')];
  if (!tbls.length) return 'No exportable table on this view — open a check sheet or report to export.';
  if (kind === 'csv') {
    const q = (v: string) => `"${safe(String(v)).replace(/"/g, '""')}"`;
    const parts = tbls.map((t) => { const a = tableToAOA(t); return (tbls.length > 1 ? q(t.dataset.name || '') + '\n' : '') + a.map((r) => r.map(q).join(',')).join('\n'); });
    download(new Blob(['\uFEFF' + parts.join('\n\n')], { type: 'text/csv;charset=utf-8' }), fileBase(name) + '.csv');
    return null;
  }
  const used = new Set<string>();
  const sheets = tbls.map((t, i) => {
    let n = (t.dataset.name || 'Sheet' + (i + 1)).replace(/[\\/?*[\]:]/g, '-').slice(0, 28);
    while (used.has(n)) n = n.slice(0, 25) + '_' + i;
    used.add(n);
    return { name: n, rows: tableToAOA(t) };
  });
  const res = await fetch(`${base}/export/xlsx`, {
    method: 'POST', credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', 'X-XSRF-TOKEN': xsrf() },
    body: JSON.stringify({ fileName: fileBase(name), sheets }),
  });
  if (!res.ok) { try { const p = await res.json(); return new ApiError(res.status, p.title ?? 'Export failed', p.errors ?? {}).text; } catch { return 'Export failed.'; } }
  download(await res.blob(), fileBase(name) + '.xlsx');
  return null;
}

/** "Export ▾" with CSV and Excel, as on the approved pages. */
export function ExportMenu({ base, name, toast }: { base: string; name: string; toast: (m: string) => void }) {
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => { if (!(e.target as HTMLElement).closest?.('.dd-wrap')) setOpen(false); };
    document.addEventListener('click', close);
    return () => document.removeEventListener('click', close);
  }, [open]);
  const run = async (k: 'csv' | 'xlsx') => { setOpen(false); const err = await exportTables(base, name, k); if (err) toast(err); };
  return (
    <div className="dd-wrap">
      <button type="button" className="btn amber" aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen(!open)}>{I.dl} Export ▾</button>
      <div className={`dd-menu ${open ? 'open' : ''}`} id="exportMenu" role="menu">
        <a role="menuitem" tabIndex={0} onClick={() => void run('csv')} onKeyDown={(e) => { if (e.key === 'Enter') void run('csv'); }}>CSV</a>
        <a role="menuitem" tabIndex={0} onClick={() => void run('xlsx')} onKeyDown={(e) => { if (e.key === 'Enter') void run('xlsx'); }}>Excel (.xlsx)</a>
      </div>
    </div>
  );
}
