/** Line icons drawn inline (no icon font, nothing fetched). Module icons use these names. */
const paths: Record<string, string> = {
  grid: 'M4 4h4v4H4zM10 4h4v4h-4zM16 4h4v4h-4zM4 10h4v4H4zM10 10h4v4h-4zM16 10h4v4h-4zM4 16h4v4H4zM10 16h4v4h-4zM16 16h4v4h-4z',
  home: 'M3 11l9-7 9 7M5 10v10h5v-6h4v6h5V10',
  monitor: 'M3 4h18v12H3zM8 20h8M12 16v4M7 12l3-3 2 2 4-4',
  checklist: 'M6 3h12a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM8.5 8.5l1.5 1.5 3-3M15 9h1M8.5 15l1.5 1.5 3-3M15 15.5h1',
  clipboard: 'M9 4h6v3H9zM7 5H5v16h14V5h-2M8 11h8M8 15h5',
  chart: 'M4 20V10M10 20V4M16 20v-8M22 20H2',
  file: 'M6 2h8l5 5v15H6zM14 2v5h5M9 13h6M9 17h6',
  box: 'M3 7l9-4 9 4-9 4zM3 7v10l9 4 9-4V7M12 11v10',
  users: 'M9 11a4 4 0 100-8 4 4 0 000 8zM2 21c0-4 3-6 7-6s7 2 7 6M17 3a4 4 0 010 8M22 21c0-3-2-5-4-6',
  user: 'M12 12a5 5 0 100-10 5 5 0 000 10zM3 22c0-5 4-8 9-8s9 3 9 8',
  shield: 'M12 2l8 4v6c0 5-3.5 8.5-8 10-4.5-1.5-8-5-8-10V6z',
  key: 'M15 7a4 4 0 11-3.9 5H3v3h3v3h3v-3h2.1A4 4 0 0115 7z',
  logout: 'M15 4h4v16h-4M10 8l-4 4 4 4M6 12h11',
  settings: 'M12 15a3 3 0 100-6 3 3 0 000 6zM19.4 13a7.5 7.5 0 000-2l2-1.6-2-3.4-2.4 1a7 7 0 00-1.7-1L15 3h-4l-.3 2.6a7 7 0 00-1.7 1l-2.4-1-2 3.4 2 1.6a7.5 7.5 0 000 2l-2 1.6 2 3.4 2.4-1a7 7 0 001.7 1L11 21h4l.3-2.6a7 7 0 001.7-1l2.4 1 2-3.4z',
  layers: 'M12 3l9 5-9 5-9-5zM3 13l9 5 9-5M3 17l9 5 9-5',
  activity: 'M2 12h4l3-8 6 16 3-8h4',
  lock: 'M5 11h14v10H5zM8 11V7a4 4 0 018 0v4',
  alert: 'M12 3l10 18H2zM12 10v5M12 18v.5',
  check: 'M4 12l5 5L20 6',
  x: 'M5 5l14 14M19 5L5 19',
  plus: 'M12 5v14M5 12h14',
  chevron: 'M6 9l6 6 6-6',
  back: 'M15 5l-7 7 7 7',
  menu: 'M3 6h18M3 12h18M3 18h18',
  building: 'M4 21V5l8-3v19M12 9h8v12M7 8h2M7 12h2M7 16h2M15 13h2M15 17h2M2 21h20',
  clock: 'M12 22a10 10 0 100-20 10 10 0 000 20zM12 6v6l4 2',
  upload: 'M12 16V4M7 9l5-5 5 5M4 20h16',
  download: 'M12 4v12M7 11l5 5 5-5M4 20h16',
};

export const iconNames = Object.keys(paths);

export function Icon({ name, size = 20, title }: { name: string; size?: number; title?: string }) {
  const d = paths[name] ?? paths.box;
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.8}
      strokeLinecap="round" strokeLinejoin="round" aria-hidden={title ? undefined : true} role={title ? 'img' : undefined}
      aria-label={title} focusable="false" className="icon">
      <path d={d} />
    </svg>
  );
}
