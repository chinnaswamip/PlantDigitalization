import type { ReactNode } from 'react';

/** The approved portal's line icons (class "i": 16 px, stroke = currentColor). */
const s = (...d: ReactNode[]) => <svg className="i" viewBox="0 0 24 24" aria-hidden="true">{d}</svg>;

export const I = {
  dash: s(<rect key="a" x="3" y="3" width="7" height="9" rx="1.5" />, <rect key="b" x="14" y="3" width="7" height="5" rx="1.5" />, <rect key="c" x="14" y="12" width="7" height="9" rx="1.5" />, <rect key="d" x="3" y="16" width="7" height="5" rx="1.5" />),
  chart: s(<path key="a" d="M3 3v18h18" />, <path key="b" d="M7 15l4-4 3 3 5-6" />),
  pen: s(<path key="a" d="M4 20h4L19 9l-4-4L4 16z" />, <path key="b" d="M13 7l4 4" />),
  sheet: s(<rect key="a" x="5" y="4" width="14" height="17" rx="2" />, <path key="b" d="M9 4V3h6v1" />, <path key="c" d="M9 11l2 2 4-4" />, <path key="d" d="M9 17h6" />),
  list: s(<path key="a" d="M8 6h13M8 12h13M8 18h13" />, <circle key="b" cx="4" cy="6" r="1" />, <circle key="c" cx="4" cy="12" r="1" />, <circle key="d" cx="4" cy="18" r="1" />),
  tick: s(<rect key="a" x="3" y="3" width="18" height="18" rx="3" />, <path key="b" d="M8 12l3 3 5-6" />),
  gear: s(<circle key="a" cx="12" cy="12" r="3" />, <path key="b" d="M12 2v3M12 19v3M4.2 4.2l2.1 2.1M17.7 17.7l2.1 2.1M2 12h3M19 12h3M4.2 19.8l2.1-2.1M17.7 6.3l2.1-2.1" />),
  cal: s(<rect key="a" x="3" y="5" width="18" height="16" rx="2" />, <path key="b" d="M3 10h18M8 3v4M16 3v4" />),
  user: s(<circle key="a" cx="12" cy="8" r="4" />, <path key="b" d="M4 21c1.5-4 4.5-6 8-6s6.5 2 8 6" />),
  xcircle: s(<circle key="a" cx="12" cy="12" r="9" />, <path key="b" d="M9 9l6 6M15 9l-6 6" />),
  cam: s(<path key="a" d="M4 8h3l2-3h6l2 3h3v12H4z" />, <circle key="b" cx="12" cy="13" r="3.5" />),
  img: s(<rect key="a" x="3" y="4" width="18" height="16" rx="2" />, <circle key="b" cx="9" cy="10" r="2" />, <path key="c" d="M21 16l-5-5-9 9" />),
  book: s(<path key="a" d="M4 4h10a4 4 0 0 1 4 4v12H8a4 4 0 0 1-4-4z" />, <path key="b" d="M8 8h6M8 12h6" />),
  shield: s(<path key="a" d="M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z" />, <path key="b" d="M9 12l2 2 4-4" />),
  menu: s(<path key="a" d="M4 6h16M4 12h16M4 18h16" />),
  arr: s(<path key="a" d="M5 12h14M13 6l6 6-6 6" />),
  print: s(<path key="a" d="M6 9V3h12v6" />, <rect key="b" x="3" y="9" width="18" height="8" rx="2" />, <path key="c" d="M7 14h10v7H7z" />),
  dl: s(<path key="a" d="M12 3v12M7 10l5 5 5-5M4 21h16" />),
  sign: s(<path key="a" d="M3 17c3 0 4-8 7-8s1 8 4 8 3-4 7-4" />, <path key="b" d="M3 21h18" />),
};

export const CAT_ICO: Record<string, ReactNode> = {
  QUALITY: s(<rect key="a" x="5" y="4" width="14" height="17" rx="2" />, <path key="b" d="M9 11l2 2 4-4" />, <path key="c" d="M9 17h6" />),
  ATTRIBUTE: s(<path key="a" d="M4 7h16M4 12h10M4 17h7" />, <circle key="b" cx="18" cy="16" r="3" />),
  INSPECTION: s(<circle key="a" cx="11" cy="11" r="6" />, <path key="b" d="M20 20l-4.5-4.5" />),
  BREAKDOWN: s(<path key="a" d="M12 3l10 18H2z" />, <path key="b" d="M12 10v5M12 18h.01" />),
  WASTE: s(<path key="a" d="M3 6h18M8 6V4h8v2M6 6l1 15h10l1-15" />),
};
