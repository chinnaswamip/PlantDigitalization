import { useId, type ReactNode } from 'react';

export const PALETTE = ['#0072BC', '#7CC6F2', '#2E7D8C', '#8E6FCE', '#D0342C', '#17924A', '#4A5A73', '#00A3E0'];

/** The compliance gauge of the dashboard hero widget. */
export function Gauge({ pct, size = 124, color = '#7CC6F2' }: { pct: number | null; size?: number; color?: string }) {
  const gid = useId().replace(/:/g, '');
  const r = size / 2 - 10, C = 2 * Math.PI * r, v = Math.max(0, Math.min(100, pct || 0));
  return (
    <svg className="gauge" width={size} height={size} viewBox={`0 0 ${size} ${size}`} aria-hidden="true">
      <defs><linearGradient id={gid} x1="0" x2="1"><stop offset="0" stopColor="#4FB3F4" /><stop offset="1" stopColor={color} /></linearGradient></defs>
      <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="rgba(255,255,255,.14)" strokeWidth="11" />
      <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke={`url(#${gid})`} strokeWidth="11" strokeLinecap="round" strokeDasharray={`${(C * v / 100).toFixed(1)} ${C.toFixed(1)}`} transform={`rotate(-90 ${size / 2} ${size / 2})`} />
      <text x={size / 2} y={size / 2 + 4} textAnchor="middle" fill="#fff" fontSize={size / 6.2} fontWeight="800">{pct == null ? '—' : v.toFixed(1) + '%'}</text>
      <text x={size / 2} y={size / 2 + 20} textAnchor="middle" fill="rgba(255,255,255,.6)" fontSize="9.5" fontWeight="700">OK RATE</text>
    </svg>
  );
}

export function Spark({ vals, color }: { vals: number[]; color: string }) {
  const W = 220, H = 42, n = vals.length; if (!n) return null;
  const max = Math.max(1, ...vals), x = (i: number) => (n > 1 ? i * (W - 4) / (n - 1) + 2 : W / 2), y = (v: number) => H - 4 - (v / max) * (H - 10);
  const pts = vals.map((v, i) => `${x(i).toFixed(1)},${y(v).toFixed(1)}`);
  return (
    <svg className="spark" viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" aria-hidden="true">
      <path d={`M${x(0)},${H} L${pts.join(' L')} L${x(n - 1)},${H}Z`} fill={color} opacity=".12" />
      <polyline points={pts.join(' ')} fill="none" stroke={color} strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" />
      <circle cx={x(n - 1)} cy={y(vals[n - 1])} r="3" fill={color} />
    </svg>
  );
}

export interface Seg { label: string; value: number; color: string }

export function Donut({ segs, size = 140 }: { segs: Seg[]; size?: number }) {
  const total = segs.reduce((a, s) => a + s.value, 0);
  let cum = 0;
  const stops = segs.map((s) => { const a = total ? cum / total * 360 : 0; cum += s.value; const b = total ? cum / total * 360 : 0; return `${s.color} ${a}deg ${b}deg`; }).join(',');
  const hole = Math.round(size * 0.62);
  return (
    <div className="donut" style={{ width: size, height: size, background: total === 0 ? '#EEF2F7' : `conic-gradient(${stops})` }}>
      <div className="donut-hole" style={{ inset: (size - hole) / 2 }}><div className="v">{+total.toFixed(2)}</div><div className="l">TOTAL</div></div>
    </div>
  );
}

export function Legend({ segs }: { segs: Seg[] }) {
  const total = segs.reduce((a, s) => a + s.value, 0);
  return <div className="legend">{segs.map((s) => <div key={s.label} className="legend-row"><span className="legend-sw" style={{ background: s.color }} />{s.label}<span className="legend-pct">{total > 0 ? Math.round(s.value / total * 100) : 0}%</span><b>{s.value}</b></div>)}</div>;
}

export function DonutCard({ title, segs, size, empty }: { title: ReactNode; segs: Seg[]; size?: number; empty: string }) {
  return <div className="chart-card"><div className="chart-card-title">{title}</div><div className="donut-wrap">{segs.length ? <><Donut segs={segs} size={size} /><Legend segs={segs} /></> : <div className="note">{empty}</div>}</div></div>;
}

export function Trend({ labels, series, width = 600, height = 190 }: { labels: string[]; series: { color: string; values: number[] }[]; width?: number; height?: number }) {
  const pad = { l: 30, r: 12, t: 12, b: 22 }, w = width - pad.l - pad.r, h = height - pad.t - pad.b;
  const maxV = Math.max(1, ...series.flatMap((s) => s.values)), n = labels.length, xStep = n > 1 ? w / (n - 1) : 0;
  const yFor = (v: number) => pad.t + h - (v / maxV) * h, xFor = (i: number) => pad.l + i * xStep;
  return (
    <svg className="trend-svg" viewBox={`0 0 ${width} ${height}`} role="img" aria-label="Daily trend">
      {[0, 0.5, 1].map((f) => { const y = pad.t + h - f * h; return <g key={f}><line x1={pad.l} y1={y} x2={width - pad.r} y2={y} stroke="#EBF0F5" strokeWidth="1" /><text x="1" y={y + 3} fontSize="9" fill="#6B7385">{Math.round(maxV * f)}</text></g>; })}
      {series.map((s, k) => {
        const pts = s.values.map((v, i) => `${xFor(i)},${yFor(v)}`);
        return (
          <g key={k}>
            {n > 1 ? <path d={`M${xFor(0)},${pad.t + h} L${pts.join(' L')} L${xFor(n - 1)},${pad.t + h}Z`} fill={s.color} opacity=".08" /> : null}
            <polyline points={pts.join(' ')} fill="none" stroke={s.color} strokeWidth="2.2" strokeLinejoin="round" strokeLinecap="round" />
            {s.values.map((v, i) => <circle key={i} cx={xFor(i)} cy={yFor(v)} r="2.6" fill="#fff" stroke={s.color} strokeWidth="1.6" />)}
          </g>
        );
      })}
      {labels.map((l, i) => (i % Math.ceil(n / 7 || 1) === 0 ? <text key={i} x={xFor(i)} y={height - 5} fontSize="9" fill="#6B7385" textAnchor="middle">{l}</text> : null))}
    </svg>
  );
}

export function Bars({ rows, warn }: { rows: { label: string; value: number; text?: string; warn?: boolean }[]; warn?: boolean }) {
  const max = Math.max(1, ...rows.map((r) => r.value));
  return <div className="bar-chart">{rows.map((r) => <div key={r.label} className="bar-row"><div className="bar-label" title={r.label}>{r.label}</div><div className="bar-track"><div className={`bar-fill ${warn || r.warn ? 'warn' : ''}`} style={{ width: `${Math.round(r.value / max * 100)}%` }} /></div><div className="bar-pct">{r.text ?? r.value}</div></div>)}</div>;
}

/** Widget icons of the dashboard. */
const s = (...d: ReactNode[]) => <svg className="i" viewBox="0 0 24 24" aria-hidden="true">{d}</svg>;
export const WI = {
  sheet: s(<rect key="a" x="5" y="4" width="14" height="17" rx="2" />, <path key="b" d="M9 11l2 2 4-4" />, <path key="c" d="M9 17h6" />),
  clock: s(<circle key="a" cx="12" cy="12" r="9" />, <path key="b" d="M12 7v5l3 2" />),
  trash: s(<path key="a" d="M3 6h18M8 6V4h8v2M6 6l1 15h10l1-15" />),
  cam: s(<path key="a" d="M4 8h3l2-3h6l2 3h3v12H4z" />, <circle key="b" cx="12" cy="13" r="3.5" />),
  cover: s(<rect key="a" x="3" y="3" width="18" height="18" rx="3" />, <path key="b" d="M8 12l3 3 5-6" />),
  wrench: s(<path key="a" d="M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.5 2.5-2.4-.6-.6-2.4z" />),
  ruler: s(<path key="a" d="M3 17L17 3l4 4L7 21z" />, <path key="b" d="M7 13l2 2M10 10l2 2M13 7l2 2" />),
  shield: s(<path key="a" d="M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z" />, <path key="b" d="M9 12l2 2 4-4" />),
};
