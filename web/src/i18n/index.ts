import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './en.json';

// English ships first. National and state languages are added as extra JSON files
// with the same keys; anything missing falls back to English, so no screen is ever blank.
void i18n.use(initReactI18next).init({
  resources: { en: { translation: en } },
  lng: 'en',
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
});

export default i18n;
