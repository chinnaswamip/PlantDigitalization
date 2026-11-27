import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { api, ApiError, refreshAntiforgery } from '../api/client';
import { VendorCredit } from '../components/VendorCredit';
import { LanguageSwitch } from '../components/LanguageSwitch';

export function LoginPage() {
  const { t } = useTranslation();
  const { branding, login } = useSession();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [remember, setRemember] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await login(userName, password, remember);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('login.failed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="login">
      <form className="login-card" onSubmit={submit}>
        {branding?.customer.logoUrl ? <img src={branding.customer.logoUrl} alt="" className="login-logo" /> : null}
        <h1>{branding?.customer.name}</h1>
        <p className="muted">{[branding?.customer.site, branding?.productName].filter(Boolean).join(' — ')}</p>

        {error ? <div className="alert error" role="alert">{error}</div> : null}

        <label className="field">
          <span>{t('login.userName')}</span>
          <input autoFocus autoComplete="username" value={userName} onChange={(e) => setUserName(e.target.value)} required />
        </label>
        <label className="field">
          <span>{t('login.password')}</span>
          <input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
        </label>
        <label className="check">
          <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
          <span>{t('login.remember')}</span>
        </label>
        <button className="btn primary block" disabled={busy}>{busy ? t('app.loading') : t('login.submit')}</button>

        <LanguageSwitch className="center" />
        <div className="login-foot"><VendorCredit /></div>
      </form>
    </div>
  );
}

export function ChangePasswordPage() {
  const { t } = useTranslation();
  const { reload, logout } = useSession();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (next !== confirm) { setError(t('password.mismatch')); return; }
    setBusy(true);
    setError(null);
    try {
      await api.post('api/auth/change-password', { currentPassword: current, newPassword: next });
      await refreshAntiforgery();
      await reload();
    } catch (err) {
      setError(err instanceof ApiError ? Object.values(err.errors).flat().join(' ') || err.message : t('app.error'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="login">
      <form className="login-card" onSubmit={submit}>
        <h1>{t('password.title')}</h1>
        <p className="muted">{t('password.intro')}</p>
        {error ? <div className="alert error" role="alert">{error}</div> : null}
        <label className="field"><span>{t('password.current')}</span>
          <input type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} required /></label>
        <label className="field"><span>{t('password.new')}</span>
          <input type="password" autoComplete="new-password" minLength={10} value={next} onChange={(e) => setNext(e.target.value)} required /></label>
        <label className="field"><span>{t('password.confirm')}</span>
          <input type="password" autoComplete="new-password" minLength={10} value={confirm} onChange={(e) => setConfirm(e.target.value)} required /></label>
        <p className="hint">{t('password.rule')}</p>
        <button className="btn primary block" disabled={busy}>{t('password.submit')}</button>
        <button type="button" className="btn ghost block" onClick={() => void logout()}>{t('app.logout')}</button>
      </form>
    </div>
  );
}
