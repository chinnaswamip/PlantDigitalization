import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';

/** What a page puts in the approved header band: title, subtitle, top controls, actions, date bar and wrapper classes. */
export interface PageState {
  title: string;
  sub: ReactNode;
  controls?: ReactNode;
  actions?: ReactNode;
  dfbar?: ReactNode;
  bodyClass: string;
}

const Ctx = createContext<{ state: PageState; set: (s: Partial<PageState>) => void } | null>(null);

export function PageProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<PageState>({ title: 'Check Sheets', sub: '', bodyClass: '' });
  const value = useMemo(() => ({ state, set: (s: Partial<PageState>) => setState((x) => ({ ...x, ...s })) }), [state]);
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function usePageState(): PageState {
  return useContext(Ctx)!.state;
}

/** Sets the header band for the page that calls it; deps decide when it is refreshed. */
export function usePage(s: Partial<PageState>, deps: unknown[]) {
  const ctx = useContext(Ctx)!;
  useEffect(() => {
    ctx.set({ controls: undefined, actions: undefined, dfbar: undefined, bodyClass: '', ...s });
    document.title = `${s.title ?? 'Check Sheets'} · Check Sheets`;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
}
