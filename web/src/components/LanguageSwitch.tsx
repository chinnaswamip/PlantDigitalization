import { useTranslation } from 'react-i18next';
import { Languages, setLanguage } from '../i18n';

/** English / ਪੰਜਾਬੀ: the language of this device, remembered. */
export function LanguageSwitch({ className = '' }: { className?: string }) {
  const { i18n } = useTranslation();
  return (
    <div className={`lang-switch ${className}`} role="group" aria-label="Language">
      {Languages.map((l) => (
        <button type="button" key={l.code} className={i18n.language === l.code ? 'active' : ''} onClick={() => setLanguage(l.code)} lang={l.code}>{l.label}</button>
      ))}
    </div>
  );
}
