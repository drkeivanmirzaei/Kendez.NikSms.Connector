import React from 'react';
import { ArrowLeft, ArrowRight, FileKey2, Globe, Lock, Smartphone } from 'lucide-react';
import { api, ApiError, type RecoveryOptionsResponse } from '../api/client';
import { getTranslations, type Language } from '../i18n/translations';
import { NikSmsBrandLogo } from '../components/NikSmsBrandLogo';

interface LoginPageProps {
  lang: Language;
  onChangeLang: (lang: Language) => void;
  onSuccess: () => Promise<void>;
}

export function LoginPage({ lang, onChangeLang, onSuccess }: LoginPageProps) {
  const t = getTranslations(lang);
  const [mode, setMode] = React.useState<'login' | 'recover'>('login');
  const [password, setPassword] = React.useState('');
  const [error, setError] = React.useState('');
  const [successMsg, setSuccessMsg] = React.useState('');
  const [lockSeconds, setLockSeconds] = React.useState(0);
  const [busy, setBusy] = React.useState(false);

  // Recovery state
  const [options, setOptions] = React.useState<RecoveryOptionsResponse | null>(null);
  const [method, setMethod] = React.useState<'file' | 'otp'>('file');
  const [codeSent, setCodeSent] = React.useState(false);
  const [recoveryHint, setRecoveryHint] = React.useState('');
  const [recoveryCode, setRecoveryCode] = React.useState('');
  const [newPassword, setNewPassword] = React.useState('');
  const [confirmNewPassword, setConfirmNewPassword] = React.useState('');

  React.useEffect(() => {
    if (lockSeconds <= 0) return;
    const id = window.setInterval(() => {
      setLockSeconds((prev) => Math.max(0, prev - 1));
    }, 1000);
    return () => window.clearInterval(id);
  }, [lockSeconds]);

  const openRecovery = async () => {
    setMode('recover');
    setError('');
    setSuccessMsg('');
    setCodeSent(false);
    setRecoveryHint('');
    setRecoveryCode('');
    setNewPassword('');
    setConfirmNewPassword('');
    setMethod('file');

    try {
      const opts = await api.recoveryOptions();
      setOptions(opts);
    } catch {
      setOptions({ fileRecoveryAvailable: true, otpAvailable: false, maskedPhone: null });
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!password || lockSeconds > 0) return;

    setBusy(true);
    setError('');
    setSuccessMsg('');
    try {
      await api.login(password);
      await onSuccess();
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        setLockSeconds(err.retryAfterSeconds ?? 60);
        setError(t.auth.lockedOut);
      } else {
        setError(t.auth.wrongPassword);
      }
    } finally {
      setBusy(false);
    }
  };

  const handleRequestCode = async () => {
    if (lockSeconds > 0) return;
    setBusy(true);
    setError('');
    try {
      const res = await api.requestRecoveryCode(method);
      if (!res.success) {
        setError(res.errorMessage ?? 'Error');
        return;
      }
      setCodeSent(true);
      if (method === 'file') {
        setRecoveryHint(res.recoveryFilePath ?? '');
      } else {
        setRecoveryHint(res.maskedPhone ?? '');
      }
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        setLockSeconds(err.retryAfterSeconds ?? 60);
        setError(t.auth.lockedOut);
      } else {
        setError(err instanceof Error ? err.message : 'Error');
      }
    } finally {
      setBusy(false);
    }
  };

  const handleConfirmReset = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (newPassword.length < 6) {
      setError(t.auth.passwordTooShort);
      return;
    }
    if (newPassword !== confirmNewPassword) {
      setError(t.auth.passwordMismatch);
      return;
    }
    setBusy(true);
    try {
      await api.confirmRecoveryReset(method, recoveryCode.trim(), newPassword);
      setMode('login');
      setPassword('');
      setCodeSent(false);
      setRecoveryCode('');
      setNewPassword('');
      setConfirmNewPassword('');
      setSuccessMsg(t.auth.resetSuccess);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        setLockSeconds(err.retryAfterSeconds ?? 60);
        setError(t.auth.lockedOut);
      } else {
        setError(err instanceof Error ? err.message : 'Error');
      }
    } finally {
      setBusy(false);
    }
  };

  const BackIcon = lang === 'fa' ? ArrowRight : ArrowLeft;

  return (
    <div className="min-h-screen flex items-center justify-center p-4 bg-[#f5f6f8] dark:bg-slate-950">
      <div className="w-full max-w-md bg-white dark:bg-slate-900 rounded-md shadow-sm border border-[#e2e8f0] dark:border-slate-800 border-t-[4px] border-t-[#1ebdff] p-6 md:p-8">
        <div className="flex items-center justify-between mb-6 pb-4 border-b border-[#edf2f7] dark:border-slate-800">
          <NikSmsBrandLogo className="h-9 w-auto" alt={t.appName} />
          <button
            type="button"
            onClick={() => onChangeLang(lang === 'fa' ? 'en' : 'fa')}
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 text-[11px] font-semibold rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white cursor-pointer"
          >
            <Globe className="h-3.5 w-3.5" />
            <span>{lang === 'fa' ? 'English' : 'فارسی'}</span>
          </button>
        </div>

        {mode === 'login' ? (
          <>
            <h1 className="text-lg font-bold text-slate-800 dark:text-slate-100">{t.auth.loginTitle}</h1>
            <p className="text-xs text-slate-500 dark:text-slate-400 mt-1">{t.auth.loginSubtitle}</p>

            {successMsg && (
              <div className="mt-4 text-xs text-emerald-700 dark:text-emerald-300 bg-emerald-50 dark:bg-emerald-950/50 border border-emerald-200 dark:border-emerald-900 rounded px-3 py-2">
                {successMsg}
              </div>
            )}

            <form onSubmit={handleSubmit} className="mt-5 space-y-4">
              <div>
                <label className="block text-xs font-medium mb-1.5 text-slate-700 dark:text-slate-300">
                  {t.auth.password}
                </label>
                <div className="relative">
                  <Lock className="h-4 w-4 text-slate-400 absolute top-2.5 start-3" />
                  <input
                    type="password"
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    autoFocus
                    className="w-full ps-9 pe-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm focus:outline-none focus:ring-2 focus:ring-[#1ebdff]"
                  />
                </div>
              </div>

              {error && (
                <div className="text-xs text-rose-600 dark:text-rose-400 bg-rose-50 dark:bg-rose-950/50 border border-rose-200 dark:border-rose-900 rounded px-3 py-2">
                  {error} {lockSeconds > 0 ? `(${lockSeconds}s)` : ''}
                </div>
              )}

              <button
                type="submit"
                disabled={busy || lockSeconds > 0 || !password}
                className="w-full py-2.5 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold transition-colors disabled:opacity-50 cursor-pointer"
              >
                {busy ? t.common.loading : t.auth.loginBtn}
              </button>

              <div className="text-center pt-1">
                <button
                  type="button"
                  onClick={() => void openRecovery()}
                  className="text-xs text-[#0284c7] dark:text-[#38bdf8] hover:underline cursor-pointer"
                >
                  {t.auth.forgotPassword}
                </button>
              </div>
            </form>
          </>
        ) : (
          <div className="space-y-4">
            <div>
              <h1 className="text-lg font-bold text-slate-800 dark:text-slate-100">{t.auth.recoveryTitle}</h1>
              <p className="text-xs text-slate-500 dark:text-slate-400 mt-1">{t.auth.recoverySubtitle}</p>
            </div>

            {!codeSent ? (
              <div className="space-y-3">
                <button
                  type="button"
                  onClick={() => setMethod('file')}
                  className={`w-full text-start p-3 rounded border transition-colors cursor-pointer ${
                    method === 'file'
                      ? 'border-[#1ebdff] bg-sky-50 dark:bg-sky-950/40'
                      : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/40'
                  }`}
                >
                  <div className="flex items-center gap-2 text-xs font-bold text-slate-800 dark:text-slate-100">
                    <FileKey2 className="h-4 w-4 text-[#00a8e8]" />
                    <span>{t.auth.recoveryMethodFile}</span>
                  </div>
                  <p className="text-[11px] text-slate-500 dark:text-slate-400 mt-1">{t.auth.recoveryMethodFileDesc}</p>
                </button>

                {options?.otpAvailable && (
                  <button
                    type="button"
                    onClick={() => setMethod('otp')}
                    className={`w-full text-start p-3 rounded border transition-colors cursor-pointer ${
                      method === 'otp'
                        ? 'border-[#1ebdff] bg-sky-50 dark:bg-sky-950/40'
                        : 'border-slate-200 dark:border-slate-700 hover:bg-slate-50 dark:hover:bg-slate-800/40'
                    }`}
                  >
                    <div className="flex items-center gap-2 text-xs font-bold text-slate-800 dark:text-slate-100">
                      <Smartphone className="h-4 w-4 text-[#00a8e8]" />
                      <span>{t.auth.recoveryMethodOtp}</span>
                    </div>
                    <p className="text-[11px] text-slate-500 dark:text-slate-400 mt-1">
                      {t.auth.recoveryMethodOtpDesc}
                      {options.maskedPhone ? ` (${options.maskedPhone})` : ''}
                    </p>
                  </button>
                )}

                {error && (
                  <div className="text-xs text-rose-600 dark:text-rose-400 bg-rose-50 dark:bg-rose-950/50 border border-rose-200 dark:border-rose-900 rounded px-3 py-2">
                    {error} {lockSeconds > 0 ? `(${lockSeconds}s)` : ''}
                  </div>
                )}

                <button
                  type="button"
                  onClick={() => void handleRequestCode()}
                  disabled={busy || lockSeconds > 0}
                  className="w-full py-2.5 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {busy ? t.common.loading : t.auth.sendCodeBtn}
                </button>
              </div>
            ) : (
              <form onSubmit={handleConfirmReset} className="space-y-3">
                <div className="text-xs bg-sky-50 dark:bg-sky-950/40 border border-sky-200 dark:border-sky-800 rounded p-3 text-sky-800 dark:text-sky-200">
                  <div>{method === 'file' ? t.auth.recoveryFileHint : t.auth.recoveryOtpHint}</div>
                  <div className="font-mono text-[11px] mt-1 break-all" dir="ltr">
                    {recoveryHint}
                  </div>
                </div>

                <div>
                  <label className="block text-xs font-medium mb-1">{t.auth.recoveryCodeLabel}</label>
                  <input
                    type="text"
                    dir="ltr"
                    value={recoveryCode}
                    onChange={(e) => setRecoveryCode(e.target.value)}
                    autoFocus
                    className="w-full px-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-[#1ebdff]"
                  />
                </div>

                <div>
                  <label className="block text-xs font-medium mb-1">{t.auth.newPasswordLabel}</label>
                  <input
                    type="password"
                    value={newPassword}
                    onChange={(e) => setNewPassword(e.target.value)}
                    className="w-full px-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm focus:outline-none focus:ring-2 focus:ring-[#1ebdff]"
                  />
                </div>

                <div>
                  <label className="block text-xs font-medium mb-1">{t.auth.confirmNewPasswordLabel}</label>
                  <input
                    type="password"
                    value={confirmNewPassword}
                    onChange={(e) => setConfirmNewPassword(e.target.value)}
                    className="w-full px-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm focus:outline-none focus:ring-2 focus:ring-[#1ebdff]"
                  />
                </div>

                {error && (
                  <div className="text-xs text-rose-600 dark:text-rose-400 bg-rose-50 dark:bg-rose-950/50 border border-rose-200 dark:border-rose-900 rounded px-3 py-2">
                    {error} {lockSeconds > 0 ? `(${lockSeconds}s)` : ''}
                  </div>
                )}

                <button
                  type="submit"
                  disabled={busy || lockSeconds > 0 || !recoveryCode || !newPassword}
                  className="w-full py-2.5 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {busy ? t.common.loading : t.auth.resetPasswordBtn}
                </button>
              </form>
            )}

            <button
              type="button"
              onClick={() => {
                setMode('login');
                setError('');
              }}
              className="w-full inline-flex items-center justify-center gap-1.5 text-xs text-slate-600 dark:text-slate-300 hover:underline pt-1 cursor-pointer"
            >
              <BackIcon className="h-3.5 w-3.5" />
              <span>{t.auth.backToLogin}</span>
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
