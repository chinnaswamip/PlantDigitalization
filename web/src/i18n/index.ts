import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './en.json';
import pa from './pa.json';

// English ships first. Other languages are extra JSON files with the same keys; anything missing
// falls back to English, so no screen is ever blank. Punjabi (Gurmukhi) covers the operators' pages.
export const Languages = [
  { code: 'en', label: 'English' },
  { code: 'pa', label: 'ਪੰਜਾਬੀ' },
] as const;

const KEY = 'pd.language';
function saved(): string {
  try { const v = localStorage.getItem(KEY); return v && Languages.some((l) => l.code === v) ? v : 'en'; } catch { return 'en'; }
}

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, pa: { translation: pa } },
  lng: saved(),
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
});
document.documentElement.lang = i18n.language;

/** Switches the language on this device and remembers it. */
export function setLanguage(code: string) {
  try { localStorage.setItem(KEY, code); } catch { /* private window: this visit only */ }
  void i18n.changeLanguage(code);
  document.documentElement.lang = code;
}

/** A name from the plant's data in the chosen language: its local (Punjabi) name when there is one. */
export function localName(name: string, local?: string | null): string {
  return i18n.language !== 'en' && local ? local : name;
}

export default i18n;
