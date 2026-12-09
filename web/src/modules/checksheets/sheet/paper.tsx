// Each check sheet shown and printed on its own original paper form (A4 landscape), the filled values written into
// the same boxes — the layout and behaviour of the approved portal (V14), built as React components. The form
// drawings (lines, shading, fixed labels) are static data in paper.json.
import { Children, memo, type CSSProperties, type ReactNode } from 'react';
import { countRes, dimOf, ini, sum, uniq, type PS, type PT, type Signs } from './proto';
import { StaticMarkup } from './StaticMarkup';

export interface PaperData {
  W: number; H: number;
  forms: Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any
  vec: Record<string, { lines?: (number | string)[][]; fills?: (number | string)[][]; texts?: (number | string)[][] }>;
}

let cache: Promise<PaperData> | null = null;
/** The drawings of the paper forms (about 200 KB), loaded the first time a monthly sheet is opened. */
export const loadPaper = () => (cache ??= import('./paper.json').then((m) => m.default as unknown as PaperData));

export const paperKey = (t: PT) => (t.printLayout.startsWith('paper:') ? t.printLayout.slice(6) : '');
export const hasPaper = (P: PaperData, t: PT) => !!paperKey(t) && !!P.forms[paperKey(t)] && !!P.vec[paperKey(t)];

const Ok = () => <b className="pk ok">✓</b>;
const Ng = () => <b className="pk ng">✗</b>;

export function makePaper(P: PaperData) {
  const PX = (x: number) => (x / P.W * 100).toFixed(3) + '%', PY = (y: number) => (y / P.H * 100).toFixed(3) + '%';
  const box = (x0: number, y0: number, x1: number, y1: number): CSSProperties => ({ left: PX(x0), top: PY(y0), width: PX(x1 - x0), height: PY(y1 - y0) });
  const bx = (x0: number, y0: number, x1: number, y1: number, h: ReactNode, cls = ''): ReactNode =>
    (h === '' || h == null || h === false ? null : <div className={`po ${cls}`} style={box(x0, y0, x1, y1)}>{h}</div>);
  // maxX: where the next printed label starts, so a long value (e.g. a long M/C code) shrinks instead of running into it.
  const txt = (x: number, y: number, h: string, maxX?: number): ReactNode => (h
    ? <div className={`po pt${maxX ? ' fit' : ''}${maxX && h.length > (maxX - x - 16) / 9 ? ' tight' : ''}`}
      style={{ left: PX(x + 16), top: PY(y - 17), height: PY(19), ...(maxX ? { width: PX(maxX - x - 16) } : {}) }} title={h}>{h}</div>
    : null);
  const pv = (v: ReactNode, cls = 'sm') => <span className={`pv ${cls}`}>{v}</span>;
  const mkRes = (list: ({ result: string } | undefined)[]) => {
    const r = list.filter((x): x is { result: string } => !!x && !!x.result && x.result !== 'na');
    if (!r.length) return null; return r.some((x) => x.result !== 'ok') ? <Ng /> : <Ok />;
  };
  const chunk = <T,>(a: T[], n: number) => { const o: T[][] = []; for (let i = 0; i < a.length; i += n) o.push(a.slice(i, i + n)); return o.length ? o : [[]]; };
  const dd = (iso: string) => (iso ? iso.slice(8, 10) + '/' + iso.slice(5, 7) : '');
  const fmtD = (iso: string) => (iso ? iso.slice(0, 10).split('-').reverse().join('-') : '');
  const so = (s: Signs, roles: string[], boxes: number[][]) => roles.map((r, i) => (boxes[i] && s[r]
    ? bx(boxes[i][0], boxes[i][1], boxes[i][2], boxes[i][3], <><span className="pn">{s[r].name}</span><span className="pd">{fmtD(s[r].date)}</span></>, 'col') : null));

  /** The drawing of one paper form; it never changes, so it is drawn once per form. */
  const Form = memo(function Form({ id }: { id: string }) {
    const S = P.vec[id]; if (!S) return null;
    const k = 1122 / P.W; const out: ReactNode[] = [];
    (S.fills || []).forEach(([x0, y0, x1, y1, c]) => out.push(<i className={`ff ${c}`} style={box(+x0, +y0, +x1, +y1)} />));
    (S.lines || []).forEach((l) => {
      const [x0, y0, x1, y1, th] = l.slice(0, 5).map(Number); const st = l[5];
      const dot = th < 1 || st === 'd', tk = th >= 2 ? ' fk' : '', w = dot ? 1 : (th >= 2 ? Math.max(1.6, th * k * 1.1) : 1);
      if (y0 === y1) out.push(<i className={`fl${tk} ${dot ? 'dt' : ''}`} style={{ left: PX(x0), top: `calc(${PY(y0)} - ${w / 2}px)`, width: PX(x1 - x0 + (dot ? 0 : th / 2)), ...(dot ? {} : { height: w + 'px' }) }} />);
      else out.push(<i className={`fl v${tk} ${dot ? 'dt' : ''}`} style={{ left: `calc(${PX(x0)} - ${w / 2}px)`, top: PY(y0), height: PY(y1 - y0 + (dot ? 0 : th / 2)), ...(dot ? {} : { width: w + 'px' }) }} />);
    });
    (S.texts || []).forEach(([x0, y0, x1, y1, t, c, al, rot, fs]) => {
      const st: CSSProperties = { ...box(+x0, +y0, +x1, +y1), ...(fs ? { fontSize: fs + 'px' } : {}) };
      if (rot) out.push(<div className={`ft ${c} rot`} style={st}><span style={{ width: ((+y1 - +y0) * k).toFixed(1) + 'px' }}><StaticMarkup html={String(t)} /></span></div>);
      else out.push(<div className={`ft ${c} a${al || 'l'}`} style={st}><span><StaticMarkup html={String(t)} /></span></div>);
    });
    return <div className="pform dig">{Children.toArray(out)}</div>;
  });

  const page = (id: string, body: ReactNode[]) => <div className="ppage"><Form id={id} />{Children.toArray(body)}</div>;

  // ---------------------------------------------------------------- grid sheets (one page per machine)
  function gridPage(t: PT, subs: PS[], mk: string, mc: string, signs: Signs) {
    const id = paperKey(t), f = P.forms[id]; if (!f) return null;
    const D: number[] = f.days, dim = dimOf(mk), R: Record<string, number[]> = f.rows; const o: ReactNode[] = [];
    const byDay: Record<number, PS[]> = {}; for (let d = 1; d <= 31; d++) byDay[d] = [];
    subs.forEach((s) => byDay[+s.date.slice(8, 10)].push(s));
    const cell = (d: number, k: string, h: ReactNode, cls?: string) => (R[k] && d <= dim ? bx(D[d - 1], R[k][0], D[d], R[k][1], h, cls) : null);
    const H = f.hdr || {};
    const items = uniq(subs.map((s) => s.item));
    if (H.item) o.push(txt(H.item[0], H.item[1], t.item || (items.length > 1 ? items[0] + ' +' + (items.length - 1) : items.join(''))));
    // The next label on the same line ("M/C NO. :" or "MONTH :") starts about 60 units before its value.
    const nextOnLine = [H.mcno, H.month].filter((p): p is [number, number] => !!p && !!H.mc && Math.abs(p[1] - H.mc[1]) < 15 && p[0] > H.mc[0])
      .map((p) => p[0]).sort((x, y) => x - y)[0];
    const mcMax = nextOnLine ? nextOnLine - 62 : undefined;
    const mcText = mc || uniq(subs.map((s) => s.mc)).join(', ');
    if (H.mc && !t.mc) o.push(txt(H.mc[0], H.mc[1], mcText, mcMax));
    // Forms with a pre-printed prefix ("M/C NAME : F"): write only the rest, as the operator does ("F" + "64").
    else if (H.mc && t.mc) {
      const pre = t.mc.toUpperCase();
      const rest = mcText.split(', ').map((m) => (m.toUpperCase().startsWith(pre) ? m.slice(pre.length).replace(/^[-\s]+/, '') : m)).join(', ');
      o.push(txt(H.mc[0] + 4, H.mc[1], rest, mcMax));
    }
    if (H.mcno) o.push(txt(H.mcno[0], H.mcno[1], uniq(subs.map((s) => s.mcNo)).join(', ')));
    if (H.month) o.push(txt(H.month[0], H.month[1], new Date(mk + '-01T00:00:00').toLocaleDateString('en-IN', { month: 'short', year: 'numeric' })));
    o.push(...so(signs, t.signoff, f.so || []));
    if (t.spec) {
      const sp = t.spec, n = Object.keys(R).filter((k) => /^s\d+$/.test(k)).length;
      const hasOut = !!R.out_lo, cnt: Record<string, number> = {}, grid: Record<number, Record<string, boolean>> = {};
      subs.forEach((s) => {
        const d = +s.date.slice(8, 10);
        s.readings.forEach((v) => {
          const i = Math.round((v - sp.scaleMin) / sp.step);
          const k = i < 0 ? (hasOut ? 'out_lo' : 's0') : i >= n ? (hasOut ? 'out_hi' : 's' + (n - 1)) : 's' + i;
          const bad = v < sp.min - 1e-9 || v > sp.max + 1e-9; cnt[k] = (cnt[k] || 0) + 1;
          grid[d] = grid[d] || {}; grid[d][k] = !!grid[d][k] || bad;
        });
      });
      Object.entries(grid).forEach(([d, m]) => Object.entries(m).forEach(([k, bad]) => o.push(cell(+d, k, bad ? <Ng /> : <Ok />, 'mk'))));
      const mx = Math.max(1, ...Object.values(cnt));
      Object.entries(cnt).forEach(([k, c]) => {
        const r = R[k]; if (!r) return;
        if (f.n) o.push(bx(f.n[0], r[0], f.n[1], r[1], <span className="pv">{c}</span>));
        if (f.hist) {
          const w = (f.hist[1] - f.hist[0] - 6) * c / mx;
          const bad = /out/.test(k) || (() => { const v = sp.scaleMin + (+k.slice(1)) * sp.step; return v < sp.min - 1e-9 || v > sp.max + 1e-9; })();
          o.push(<div className={`po hb ${bad ? 'bad' : ''}`} style={{ left: PX(f.hist[0] + 3), top: PY(r[0] + (r[1] - r[0]) * 0.22), width: PX(Math.max(4, w)), height: PY((r[1] - r[0]) * 0.56) }} />);
        }
      });
    }
    if (R.item) for (let d = 1; d <= dim; d++) { const v = uniq(byDay[d].map((s) => s.item)).join('/'); if (v) o.push(cell(d, 'item', pv(v))); }
    t.sections.forEach((sec) => sec.points.forEach((p, j) => {
      const k = sec.key + ':' + j; if (!R[k]) return;
      const resp = (s: PS) => s.responses.find((x) => x.sec === sec.key && x.point === p.name);
      const bl: number[] | undefined = (f.blocks || {})[k];
      if ((p.freq || 'daily') !== 'daily' && bl && bl.length < 20) {
        const idx = bl.map((x) => { let b = 0, bd = 1e9; D.forEach((dx, i) => { const e = Math.abs(dx - x); if (e < bd) { bd = e; b = i; } }); return b; });
        for (let q = 0; q + 1 < idx.length; q++) {
          const a = idx[q] + 1, b = idx[q + 1];
          const l = subs.filter((s) => { const d = +s.date.slice(8, 10); const r = resp(s); return d >= a && d <= b && r && r.result && r.result !== 'na'; });
          if (!l.length) continue; const s = l[l.length - 1], r = resp(s)!;
          o.push(bx(bl[q], R[k][0], bl[q + 1], R[k][1], <>{r.result === 'ok' ? <Ok /> : <Ng />}{pv(`${dd(s.date)} ${ini(s.engineerName || s.e1Sign || s.checkedBy)}`)}</>, 'row'));
        }
        return;
      }
      for (let d = 1; d <= dim; d++) {
        const l = byDay[d].map(resp).filter((x): x is NonNullable<typeof x> => !!x);
        if (p.type === 'number') { const r = l.filter((x) => x.value !== '' && x.value != null).pop(); if (r) o.push(cell(d, k, pv(r.value, r.result === 'nok' ? 'sm ng' : 'sm'))); }
        else o.push(cell(d, k, mkRes(l), 'mk'));
      }
    }));
    ['A', 'B', 'C'].forEach((sh) => {
      if (!R['chk:' + sh]) return;
      for (let d = 1; d <= dim; d++) { const n = ini(byDay[d].filter((s) => s.shift === sh).map((s) => s.checkedBy).filter(Boolean)[0] || '').slice(0, 4); if (n) o.push(cell(d, 'chk:' + sh, pv(n))); }
    });
    if (R['prod:A']) {
      const prod = (l: PS[], sh?: string) => sum(l.filter((s) => !sh || s.shift === sh).map((s) => s.production ?? 0));
      const has = (l: PS[], sh?: string) => l.some((s) => (!sh || s.shift === sh) && s.production != null);
      const last = Math.max(0, ...subs.map((s) => +s.date.slice(8, 10))); let cum = 0;
      for (let d = 1; d <= dim; d++) {
        const l = byDay[d];
        ['A', 'B', 'C'].forEach((sh) => { if (has(l, sh)) o.push(cell(d, 'prod:' + sh, pv(+prod(l, sh).toFixed(2), 'xs num'))); });
        const v = prod(l); cum += v; if (has(l)) o.push(cell(d, 'prod:T', pv(+v.toFixed(2), 'xs num')));
        if (d <= last && cum) o.push(cell(d, 'prod:CUM', pv(+cum.toFixed(1), 'xs num')));
      }
    }
    if (R.sign) for (let d = 1; d <= dim; d++) { const n = ini(byDay[d].map((s) => s.e1Sign).filter(Boolean)[0] || '').slice(0, 4); if (n) o.push(cell(d, 'sign', pv(n))); }
    if (f.rem) {
      const rem: string[] = [];
      subs.forEach((s) => {
        const tag = dd(s.date) + (s.shift ? ' ' + s.shift : '');
        s.readingsMeta.filter((m) => m.status !== 'ok').forEach((m) => rem.push(`${tag}: ${(+m.value).toFixed(2)} ${m.reason || 'out of std'}`));
        s.responses.forEach((r) => { const why = r.reason || r.remark; if (r.result === 'nok' || r.remark) rem.push(`${tag}: ${r.point}${why ? ' – ' + why : ''}`); });
        if (s.remarks) rem.push(`${tag}: ${s.remarks}`);
      });
      if (rem.length) {
        const [x0, y0, x1, y1] = f.rem as number[], ys: number[] | null = f.remys && f.remys.length > 1 ? f.remys : null;
        if (ys) {
          const cpl = Math.max(18, Math.floor((x1 - x0) * 1122 / P.W / 4.4)), lines: string[] = [];
          rem.forEach((plain) => { let cur = ''; plain.split(/\s+/).forEach((w) => { if (cur && (cur + ' ' + w).length > cpl) { lines.push(cur); cur = w; } else cur = cur ? cur + ' ' + w : w; }); if (cur) lines.push(cur); });
          for (let i = 0; i + 1 < ys.length && i < lines.length; i++) o.push(<div className="po prow" style={box(x0, ys[i], x1, ys[i + 1])}>{lines[i]}</div>);
        } else o.push(<div className="po prem" style={box(x0, y0, x1, y1)}>{rem.map((r, i) => <div key={i}>{r}</div>)}</div>);
      }
    }
    return page(id, o);
  }

  function gridPages(t: PT, subs: PS[], mk: string, mc: string, signsFor: (subject: string) => Signs) {
    const all = subs.slice().sort((a, b) => (a.date + a.shift).localeCompare(b.date + b.shift));
    if (mc) return [gridPage(t, all, mk, mc, signsFor(mc))];
    const mcs = uniq(all.map((s) => s.mc));
    if (mcs.length <= 1) return [gridPage(t, all, mk, mcs[0] || '', signsFor(mcs[0] || ''))];
    return mcs.map((m) => gridPage(t, all.filter((s) => s.mc === m), mk, m, signsFor(m)));
  }

  // ---------------------------------------------------------------- 5S daily inspection
  function fiveSPage(t: PT, subs0: PS[], mk: string, signs: Signs) {
    const id = paperKey(t), f = P.forms[id], dim = dimOf(mk), o: ReactNode[] = [];
    const subs = subs0.slice().sort((a, b) => (a.date + a.shift).localeCompare(b.date + b.shift));
    const get = (d: number, sh: string) => subs.filter((s) => +s.date.slice(8, 10) === d && s.shift === sh).pop();
    const pts = t.sections[0]?.points ?? [], sw = f.gw / 3;
    for (let d = 1; d <= dim; d++) {
      const b = d <= 15 ? 0 : d <= 30 ? 1 : 2, gx = f.x0[b] + (d - [1, 16, 31][b]) * f.gw, Y = f.rows[b];
      const day = subs.filter((s) => +s.date.slice(8, 10) === d);
      ['A', 'B', 'C'].forEach((sh, k) => {
        const s = get(d, sh); if (!s) return; const x0 = gx + k * sw, x1 = x0 + sw;
        pts.forEach((p, i) => o.push(bx(x0, Y[i], x1, Y[i + 1], mkRes([s.responses.find((r) => r.point === p.name)]), 'mk')));
        o.push(bx(x0, Y[5], x1, Y[6], pv(ini(s.checkedBy), 'xs')));
      });
      if (day.length) {
        const ng = day.some((s) => countRes(s).nok);
        o.push(bx(gx, Y[4], gx + f.gw, Y[5], <b className={`pk ${ng ? 'ng' : 'ok'} tx`}>{ng ? 'NG' : 'OK'}</b>));
        const li = uniq(day.map((s) => s.lineIncharge)).map(ini).join(' ');
        if (li) o.push(bx(gx, Y[6], gx + f.gw, Y[7], pv(li)));
      }
    }
    o.push(...so(signs, t.signoff, f.so));
    return [page(id, o)];
  }

  // ---------------------------------------------------------------- slider changing record (11 per page, per machine)
  function sliderPages(t: PT, all: PS[], mcFilter: string) {
    const mcs = uniq(all.map((s) => s.mc));
    return (mcs.length ? mcs : ['']).flatMap((m) => sliderMcPages(t, all.filter((s) => s.mc === m), m || mcFilter));
  }
  function sliderMcPages(t: PT, list: PS[], mcNo: string) {
    const id = paperKey(t), f = P.forms[id];
    const pts = t.sections.flatMap((s) => s.points.map((p) => p.name));
    const X = (c: number, y: number) => f.xs[c] + (y - f.yref) * f.shear;
    const C = (c0: number, c1: number, y0: number, y1: number, h: ReactNode, cls?: string) => { const ym = (y0 + y1) / 2; return bx(X(c0, ym), y0, X(c1, ym), y1, h, cls); };
    return chunk(list, 11).map((pg, pi) => {
      const o: ReactNode[] = [txt(f.mc[0], f.mc[1], mcNo)];
      pg.forEach((s, k) => {
        const y0 = f.ys[2 * k], y1 = f.ys[2 * k + 1], y2 = f.ys[2 * k + 2];
        o.push(C(0, 1, y0, y1, pv(pi * 11 + k + 1)), C(1, 2, y0, y1, pv(fmtD(s.date), 'xs')), C(2, 3, y0, y1, pv(s.time)));
        o.push(C(4, 5, y0, y1, pv(s.from, 'sm wrap')), C(5, 6, y0, y1, pv(s.to, 'sm wrap')));
        pts.forEach((p, i) => {
          if (6 + i >= 17) return; const c = s.checks.find((x) => x.point === p);
          o.push(C(6 + i, 7 + i, y0, y1, mkRes([c ? { result: c.op } : undefined]), 'mk'), C(6 + i, 7 + i, y1, y2, mkRes([c ? { result: c.li } : undefined]), 'mk'));
        });
        o.push(C(17, 18, y0, y1, pv(s.operator)), C(17, 18, y1, y2, pv(s.lineIncharge || s.sign)));
      });
      return page(id, o);
    });
  }

  // ---------------------------------------------------------------- machine breakdown (8 per page)
  function bdPages(t: PT, rows: PS[], mcFilter: string, catCodes: string[]) {
    const id = paperKey(t), f = P.forms[id], X: number[] = f.xs, Y: number[] = f.ys;
    const item = uniq(rows.map((r) => r.item)).join(', '), mc = mcFilter || uniq(rows.map((r) => r.mc)).join(', ');
    return chunk(rows, 8).map((pg, pi) => {
      const o: ReactNode[] = [txt(f.item[0], f.item[1], item), txt(f.mc[0], f.mc[1], mc)];
      pg.forEach((r, k) => {
        const y0 = Y[k], y1 = Y[k + 1], c = (i: number, h: ReactNode, cls?: string) => bx(X[i], y0, X[i + 1], y1, h, cls);
        o.push(c(0, pv(pi * 8 + k + 1)), c(1, pv(fmtD(r.date))), c(2, pv(r.stopTime)), c(3, pv(r.desc, 'sm wrap'), 'tl'));
        catCodes.forEach((ct, i) => { if (r.cats.includes(ct)) o.push(c(4 + i, <Ok />, 'mk')); });
        o.push(c(10, pv(r.min + ' min')), c(11, pv(r.type)), c(12, pv(r.spare, 'sm wrap'), 'tl'), c(13, pv(r.corrective, 'sm wrap'), 'tl'),
          c(14, pv(r.logRemarks, 'sm wrap'), 'tl'), c(15, pv(r.doneBy, 'sm wrap')), c(16, pv(r.verifiedBy, 'sm wrap')));
      });
      return page(id, o);
    });
  }

  // ---------------------------------------------------------------- daily waste record (per item and shift, 29 rows per page)
  function wastePages(t: PT, list0: PS[], itemFilter: string, shiftFilter: string) {
    const id = paperKey(t), f = P.forms[id];
    const list = list0.slice().sort((a, b) => (a.date + a.shift).localeCompare(b.date + b.shift));
    const groups: Record<string, PS[]> = {}; list.forEach((w) => { const k = w.item + '|' + w.shift; (groups[k] = groups[k] || []).push(w); });
    const keys = Object.keys(groups); if (!keys.length) keys.push(itemFilter + '|' + shiftFilter);
    const pages: ReactNode[] = [];
    keys.forEach((gk) => {
      const [item, shift] = gk.split('|'), g = groups[gk] || [], ch = chunk(g, 29);
      ch.forEach((pg, pi) => {
        const o: ReactNode[] = [bx(f.item[0], f.item[1], f.item[2], f.item[3], item ? pv(item) : null), bx(f.shift[0], f.shift[1], f.shift[2], f.shift[3], shift ? pv(shift) : null)];
        pg.forEach((w, k) => {
          const y0 = f.ys[k], y1 = f.ys[k + 1], c = (i: number, h: ReactNode) => bx(f.xs[i], y0, f.xs[i + 1], y1, h);
          o.push(c(0, pv(+w.date.slice(8, 10))), c(1, pv(new Date(w.date + 'T00:00:00').toLocaleDateString('en-IN', { month: 'short' }))));
          w.qty.forEach((v, i) => { if (+v) o.push(c(2 + i, pv(+(+v).toFixed(2)))); });
          o.push(c(12, pv(w.sign)));
        });
        if (pi === ch.length - 1) {
          const tot = (ix: number[]) => sum(g.map((w) => ix.reduce((a, i) => a + (+w.qty[i - 1] || 0), 0)));
          [[1, 6, 7, 8, 10], [4, 5, 9], [2, 3]].forEach((ix, j) => { const v = tot(ix); if (v) o.push(bx(f.tot[j][0], f.tot[j][1], f.tot[j][2], f.tot[j][3], pv(<b>{+v.toFixed(2)}</b>))); });
        }
        pages.push(page(id, o));
      });
    });
    return pages;
  }

  return { gridPages, fiveSPage, sliderPages, bdPages, wastePages };
}
