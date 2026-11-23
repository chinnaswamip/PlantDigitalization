import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { api, refreshAntiforgery, setUnauthorizedHandler } from '../api/client';
import type { Branding, Me, PlantAccess } from '../api/types';

interface SessionValue {
  branding: Branding | null;
  me: Me | null;
  loading: boolean;
  plant: PlantAccess | null;
  setPlantId: (id: string) => void;
  can: (permission: string) => boolean;
  login: (userName: string, password: string, rememberMe: boolean) => Promise<void>;
  logout: () => Promise<void>;
  reload: () => Promise<void>;
}

const SessionContext = createContext<SessionValue | null>(null);
const PLANT_KEY = 'pd.plant';

function readStoredPlant(): string | null {
  try { return localStorage.getItem(PLANT_KEY); } catch { return null; }
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [branding, setBranding] = useState<Branding | null>(null);
  const [me, setMe] = useState<Me | null>(null);
  const [loading, setLoading] = useState(true);
  const [plantId, setPlantIdState] = useState<string | null>(readStoredPlant());

  const loadMe = useCallback(async () => {
    try { setMe(await api.get<Me>('api/auth/me')); } catch { setMe(null); }
  }, []);

  useEffect(() => {
    setUnauthorizedHandler(() => setMe(null));
    (async () => {
      await refreshAntiforgery();
      try {
        const b = await api.get<Branding>('api/branding');
        setBranding(b);
        if (b.customer.primaryColor) document.documentElement.style.setProperty('--brand', b.customer.primaryColor);
        document.title = `${b.customer.shortName || b.customer.name} · ${b.productName}`;
      } catch { /* the login page still works without branding */ }
      await loadMe();
      setLoading(false);
    })();
  }, [loadMe]);

  const plant = useMemo(() => {
    if (!me || me.plants.length === 0) return null;
    return me.plants.find((p) => p.id === plantId) ?? me.plants[0];
  }, [me, plantId]);

  const setPlantId = useCallback((id: string) => {
    setPlantIdState(id);
    try { localStorage.setItem(PLANT_KEY, id); } catch { /* private mode */ }
  }, []);

  // Permissions are per plant; the screen follows the plant that is selected.
  const can = useCallback((permission: string) => !!plant?.permissions.includes(permission), [plant]);

  const login = useCallback(async (userName: string, password: string, rememberMe: boolean) => {
    await api.post('api/auth/login', { userName, password, rememberMe });
    await refreshAntiforgery();
    await loadMe();
  }, [loadMe]);

  const logout = useCallback(async () => {
    try { await api.post('api/auth/logout'); } finally {
      await refreshAntiforgery();
      setMe(null);
    }
  }, []);

  const value = useMemo<SessionValue>(() => ({
    branding, me, loading, plant, setPlantId, can, login, logout, reload: loadMe,
  }), [branding, me, loading, plant, setPlantId, can, login, logout, loadMe]);

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionValue {
  const ctx = useContext(SessionContext);
  if (!ctx) throw new Error('useSession must be used inside SessionProvider');
  return ctx;
}
