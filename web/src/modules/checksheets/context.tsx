import { createContext, useCallback, useContext, useState, type ReactNode } from 'react';
import { api, ApiError } from '../../api/client';
import type { Boot, Tpl } from './model';

export interface CsValue {
  boot: Boot;
  plantId: string;
  base: string;
  tpl: (idOrKey: string) => Tpl | undefined;
  /** Sheets this user may use, in menu order (category order, then the approved order). */
  sheets: Tpl[];
  can: (permission: string) => boolean;
  toast: (msg: string) => void;
  reload: () => Promise<void>;
  /** Client-side compressed JPEG upload of photos for a record. */
  uploadPhotos: (recordId: string, files: File[]) => Promise<number>;
}

export const CsContext = createContext<CsValue | null>(null);

export function useCs(): CsValue {
  const v = useContext(CsContext);
  if (!v) throw new Error('useCs outside Check Sheets');
  return v;
}

/** Shrinks a photo to 1280 px JPEG (quality .78), as the approved portal did, before it is sent. */
export function compressImage(file: File): Promise<Blob> {
  return new Promise((res, rej) => {
    const url = URL.createObjectURL(file);
    const img = new Image();
    img.onerror = () => { URL.revokeObjectURL(url); rej(new Error('image')); };
    img.onload = () => {
      const max = 1280;
      let { width: w, height: h } = img;
      if (w > max || h > max) { const k = max / Math.max(w, h); w = Math.round(w * k); h = Math.round(h * k); }
      const c = document.createElement('canvas');
      c.width = w; c.height = h;
      c.getContext('2d')!.drawImage(img, 0, 0, w, h);
      URL.revokeObjectURL(url);
      c.toBlob((b) => (b ? res(b) : rej(new Error('encode'))), 'image/jpeg', 0.78);
    };
    img.src = url;
  });
}

export function useToast(): [string | null, (m: string) => void] {
  const [msg, setMsg] = useState<string | null>(null);
  const show = useCallback((m: string) => {
    setMsg(m);
    window.clearTimeout((show as unknown as { t?: number }).t);
    (show as unknown as { t?: number }).t = window.setTimeout(() => setMsg(null), 3800);
  }, []);
  return [msg, show];
}

export function CsProvider({ value, children }: { value: CsValue; children: ReactNode }) {
  return <CsContext.Provider value={value}>{children}</CsContext.Provider>;
}

export async function uploadPhotos(base: string, recordId: string, files: File[]): Promise<number> {
  let n = 0;
  for (const f of files) {
    try {
      const blob = await compressImage(f);
      await api.upload(`${base}/submissions/${recordId}/photos`, new File([blob], (f.name || 'photo').replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' }));
      n++;
    } catch (e) { if (e instanceof ApiError) throw e; }
  }
  return n;
}
