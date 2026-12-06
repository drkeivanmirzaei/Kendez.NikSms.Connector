import React from 'react';
import { Globe, Lock } from 'lucide-react';
import { api, ApiError } from '../api/client';
import { getTranslations, type Language } from '../i18n/translations';
import { NikSmsBrandLogo } from '../components/NikSmsBrandLogo';

interface LoginPageProps {
  lang: Language;
  onChangeLang: (lang: Language) => void;
  onSuccess: () => Promise<void>;
}

export function LoginPage({ lang, onChangeLang, onSuccess }: LoginPageProps) {
  const t = getTranslations(lang);
  const [password, setPassword] = React.useState('');
  const [error, setError] = React.useState('');
  const [lockSeconds, setLockSeconds] = React.useState(0);
  const [busy, setBusy] = React.useState(false);

  React.useEffect(() => {
    if (lockSeconds <= 0) return;
    const id = window.setInterval(() => {
      setLockSeconds((prev) => Math.max(0, prev - 1));
    }, 1000);
    return () => window.clearInterval(id);
  }, [lockSeconds]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!password || lockSeconds > 0) return;

    setBusy(true);
    setError('');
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

        <h1 className="text-lg font-bold text-slate-800 dark:text-slate-100">{t.auth.loginTitle}</h1>
        <p className="text-xs text-slate-500 dark:text-slate-400 mt-1">{t.auth.loginSubtitle}</p>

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
        </form>
      </div>
    </div>
  );
}
