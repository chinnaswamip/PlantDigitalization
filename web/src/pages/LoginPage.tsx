import { useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';
import { api, ApiError, refreshAntiforgery } from '../api/client';
import { VendorCredit } from '../components/VendorCredit';

/** Sign-in. The server decides where to go next (a permitted page, the only module, or Home). */
export function LoginPage({ returnUrl }: { returnUrl?: string }) {
  const { t } = useTranslation();
  const { branding, login, reload } = useSession();
  const navigate = useNavigate();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [forgot, setForgot] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const to = await login(userName, password, returnUrl);
      navigate(to, { replace: true });
      await reload();
    } catch (err) {
      setError(err instanceof ApiError && err.status !== 400 ? err.message : t('login.failed', 'Incorrect user name or password.'));
      setPassword('');
    } finally {
      setBusy(false);
    }
  };

  const requestReset = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await refreshAntiforgery('sign-in');
      const r = await api.post<{ message: string }>('api/auth/forgot-password', { userName });
      setInfo(r.message);
      setForgot(false);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : t('app.error', 'Something went wrong.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="login">
      <form className="login-card" onSubmit={forgot ? requestReset : submit} noValidate={false}>
        {branding?.customer.logoUrl ? <img src={branding.customer.logoUrl} alt="" className="login-logo" /> : null}
        <h1>{branding?.productName ?? 'Plant Digitalization'}</h1>
        <p className="muted">{[branding?.customer.name, branding?.customer.site].filter(Boolean).join(' — ')}</p>

        {error ? <div className="alert error" role="alert">{error}</div> : null}
        {info ? <div className="alert ok" role="status">{info}</div> : null}

        <label className="field">
          <span>{t('login.userName', 'User name')}</span>
          <input autoFocus autoComplete="username" value={userName} onChange={(e) => setUserName(e.target.value)} required maxLength={256} />
        </label>
        {forgot ? (
          <>
            <p className="hint">{t('login.forgotHint', 'Enter your user name. Your administrator will be asked to reset your password.')}</p>
            <button className="btn primary block" disabled={busy || !userName}>{t('login.requestReset', 'Request a password reset')}</button>
            <button type="button" className="btn ghost block" onClick={() => setForgot(false)}>{t('app.cancel', 'Cancel')}</button>
          </>
        ) : (
          <>
            <label className="field">
              <span>{t('login.password', 'Password')}</span>
              <input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required maxLength={128} />
            </label>
            <button className="btn primary block" disabled={busy}>{busy ? t('app.loading', 'Loading…') : t('login.submit', 'Sign in')}</button>
            <button type="button" className="link-btn" onClick={() => { setForgot(true); setError(null); setInfo(null); }}>{t('login.forgot', 'Forgot password?')}</button>
          </>
        )}

        <div className="login-foot"><VendorCredit /></div>
      </form>
    </div>
  );
}

/** Shown until a user replaces a password an administrator set. */
export function ChangePasswordPage() {
  const { t } = useTranslation();
  const { reload, logout } = useSession();
  return (
    <div className="login">
      <div className="login-card">
        <h1>{t('password.title', 'Choose your own password')}</h1>
        <p className="muted">{t('password.intro', 'Your administrator set your password. Choose a new one to continue.')}</p>
        <ChangePasswordForm onDone={() => void reload()} />
        <button type="button" className="btn ghost block" onClick={() => void logout()}>{t('app.logout', 'Sign out')}</button>
      </div>
    </div>
  );
}

export function ChangePasswordForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (next !== confirm) { setError(t('password.mismatch', 'The two new passwords are not the same.')); return; }
    setBusy(true);
    setError(null);
    try {
      await api.post('api/auth/change-password', { currentPassword: current, newPassword: next });
      await refreshAntiforgery();
      setCurrent(''); setNext(''); setConfirm('');
      setDone(true);
      onDone();
    } catch (err) {
      setError(err instanceof ApiError ? err.text : t('app.error', 'Something went wrong.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="stack" onSubmit={submit}>
      {error ? <div className="alert error" role="alert">{error}</div> : null}
      {done ? <div className="alert ok" role="status">{t('password.changed', 'Password changed. Your other sessions have been signed out.')}</div> : null}
      <label className="field"><span>{t('password.current', 'Current password')}</span>
        <input type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} required maxLength={128} /></label>
      <label className="field"><span>{t('password.new', 'New password')}</span>
        <input type="password" autoComplete="new-password" minLength={12} maxLength={128} value={next} onChange={(e) => setNext(e.target.value)} required /></label>
      <label className="field"><span>{t('password.confirm', 'Repeat the new password')}</span>
        <input type="password" autoComplete="new-password" minLength={12} maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} required /></label>
      <p className="hint">{t('password.rule12', 'At least 12 characters. A short sentence is easy to remember and hard to guess. Common passwords and your user name are not accepted.')}</p>
      <button className="btn primary block" disabled={busy}>{t('password.submit', 'Change password')}</button>
    </form>
  );
}
