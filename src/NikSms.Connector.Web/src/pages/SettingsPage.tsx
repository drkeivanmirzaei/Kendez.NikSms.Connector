import React from 'react';
import { RefreshCw, Download } from 'lucide-react';
import {
  api,
  type DatabaseEngine,
  type RedactedSettingsResponse,
  type UpdateCheckResponse
} from '../api/client';
import { getTranslations, type Language } from '../i18n/translations';

interface SettingsPageProps {
  lang: Language;
  onChangeLang: (lang: Language) => void;
}

const ENGINES: DatabaseEngine[] = ['SqlServer', 'PostgreSql', 'MySql', 'Oracle', 'Sqlite'];

export function SettingsPage({ lang, onChangeLang }: SettingsPageProps) {
  const t = getTranslations(lang);
  const [settings, setSettings] = React.useState<RedactedSettingsResponse | null>(null);
  const [newApiKey, setNewApiKey] = React.useState('');
  const [newConnString, setNewConnString] = React.useState('');
  const [statusMsg, setStatusMsg] = React.useState('');
  const [busy, setBusy] = React.useState(false);

  const [currentPassword, setCurrentPassword] = React.useState('');
  const [newPassword, setNewPassword] = React.useState('');
  const [passMsg, setPassMsg] = React.useState('');

  const [updateInfo, setUpdateInfo] = React.useState<UpdateCheckResponse | null>(null);
  const [updateBusy, setUpdateBusy] = React.useState(false);
  const [updateStatus, setUpdateStatus] = React.useState('');
  const [updateError, setUpdateError] = React.useState('');

  React.useEffect(() => {
    void api.getSettings().then(setSettings);
    void api.checkUpdate().then(setUpdateInfo).catch(() => {});
  }, []);

  if (!settings) {
    return <div className="text-sm text-slate-500">{t.common.loading}</div>;
  }

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setStatusMsg('');
    try {
      const updated = await api.updateSettings({
        uiLanguage: lang,
        adminUsername: settings.adminUsername,
        apiBaseUrl: settings.apiBaseUrl,
        apiKey: newApiKey || undefined,
        defaultSenderNumber: settings.defaultSenderNumber,
        omitSenderNumberWhenEmpty: settings.omitSenderNumberWhenEmpty,
        engine: settings.engine,
        connectionString: newConnString || undefined,
        schemaName: settings.schemaName,
        tableName: settings.tableName,
        workers: settings.workers
      });
      setSettings(updated);
      setNewApiKey('');
      setNewConnString('');
      setStatusMsg(t.common.saved);
      onChangeLang(updated.uiLanguage);
    } catch (err) {
      setStatusMsg(err instanceof Error ? err.message : 'Error');
    } finally {
      setBusy(false);
    }
  };

  const handlePasswordChange = async (e: React.FormEvent) => {
    e.preventDefault();
    setPassMsg('');
    try {
      await api.changePassword(currentPassword, newPassword);
      setCurrentPassword('');
      setNewPassword('');
      setPassMsg(t.common.saved);
    } catch (err) {
      setPassMsg(err instanceof Error ? err.message : 'Error');
    }
  };

  const updateWorker = (field: keyof RedactedSettingsResponse['workers'], val: number) => {
    setSettings((prev) => (prev ? { ...prev, workers: { ...prev.workers, [field]: val } } : prev));
  };

  const handleCheckUpdate = async () => {
    setUpdateBusy(true);
    setUpdateError('');
    setUpdateStatus('');
    try {
      const info = await api.checkUpdate();
      setUpdateInfo(info);
      if (info.errorMessage) {
        setUpdateError(info.errorMessage);
      } else if (!info.updateAvailable) {
        setUpdateStatus(t.settingsPage.upToDate);
      }
    } catch (err) {
      setUpdateError(err instanceof Error ? err.message : 'Error');
    } finally {
      setUpdateBusy(false);
    }
  };

  const handleApplyUpdate = async () => {
    if (!updateInfo?.latestVersion) return;
    setUpdateBusy(true);
    setUpdateError('');
    setUpdateStatus(t.settingsPage.updateApplying);
    try {
      const res = await api.applyUpdate();
      if (!res.started) {
        setUpdateError(res.message);
        setUpdateStatus('');
        setUpdateBusy(false);
        return;
      }
      setUpdateStatus(t.settingsPage.updateRestarting);

      const targetVersion = res.targetVersion;
      const startedAt = Date.now();
      const poll = window.setInterval(async () => {
        if (Date.now() - startedAt > 90_000) {
          window.clearInterval(poll);
          setUpdateBusy(false);
          setUpdateError('Timed out waiting for service restart.');
          return;
        }
        try {
          const r = await fetch('/healthz', { cache: 'no-store' });
          if (r.ok) {
            const data = (await r.json()) as { version?: string };
            if (data.version && data.version !== updateInfo.currentVersion) {
              window.clearInterval(poll);
              setUpdateStatus(t.settingsPage.updateDone);
              window.setTimeout(() => window.location.reload(), 1200);
            } else if (Date.now() - startedAt > 20_000 && data.version === targetVersion) {
              window.clearInterval(poll);
              setUpdateStatus(t.settingsPage.updateDone);
              window.setTimeout(() => window.location.reload(), 1200);
            }
          }
        } catch {
          // service restarting
        }
      }, 2000);
    } catch (err) {
      setUpdateError(err instanceof Error ? err.message : 'Error');
      setUpdateStatus('');
      setUpdateBusy(false);
    }
  };

  return (
    <div className="space-y-6 max-w-4xl">
      <form onSubmit={handleSave} className="space-y-6">
        {/* NikSms */}
        <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
          <h2 className="text-sm font-bold">{t.settingsPage.nikSmsSection}</h2>
          <div className="grid md:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-medium mb-1">{t.wizard.apiBaseUrl}</label>
              <input
                type="text"
                dir="ltr"
                value={settings.apiBaseUrl}
                onChange={(e) => setSettings({ ...settings, apiBaseUrl: e.target.value })}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
              />
            </div>
            <div>
              <label className="block text-xs font-medium mb-1">
                {t.wizard.apiKey} ({settings.maskedApiKey})
              </label>
              <input
                type="password"
                dir="ltr"
                value={newApiKey}
                onChange={(e) => setNewApiKey(e.target.value)}
                placeholder={t.settingsPage.keepEmptySecret}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
              />
            </div>
            <div>
              <label className="block text-xs font-medium mb-1">{t.wizard.defaultSender}</label>
              <input
                type="text"
                dir="ltr"
                value={settings.defaultSenderNumber}
                onChange={(e) => setSettings({ ...settings, defaultSenderNumber: e.target.value })}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
              />
            </div>
            <label className="flex items-center gap-2 text-xs pt-5 cursor-pointer">
              <input
                type="checkbox"
                checked={settings.omitSenderNumberWhenEmpty}
                onChange={(e) => setSettings({ ...settings, omitSenderNumberWhenEmpty: e.target.checked })}
              />
              <span>{t.wizard.omitEmptySender}</span>
            </label>
          </div>
          <div className="pt-2 border-t border-slate-100 dark:border-slate-800">
            <label className="block text-xs font-medium mb-1">{t.settingsPage.adminUsernameLabel}</label>
            <input
              type="text"
              dir="ltr"
              placeholder="09123456789"
              value={settings.adminUsername ?? ''}
              onChange={(e) => setSettings({ ...settings, adminUsername: e.target.value })}
              className="w-full max-w-sm px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
            />
            <p className="text-[11px] text-slate-500 dark:text-slate-400 mt-1">{t.settingsPage.adminUsernameHint}</p>
          </div>
        </section>

        {/* Database */}
        <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
          <h2 className="text-sm font-bold">{t.settingsPage.dbSection}</h2>
          <div className="grid md:grid-cols-3 gap-4">
            <div>
              <label className="block text-xs font-medium mb-1">{t.wizard.dbEngine}</label>
              <select
                value={settings.engine}
                onChange={(e) => setSettings({ ...settings, engine: e.target.value as DatabaseEngine })}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
              >
                {ENGINES.map((e) => (
                  <option key={e} value={e}>{e}</option>
                ))}
              </select>
            </div>
            <div>
              <label className="block text-xs font-medium mb-1">{t.wizard.schemaName}</label>
              <input
                type="text"
                dir="ltr"
                disabled={settings.engine === 'Sqlite'}
                value={settings.schemaName}
                onChange={(e) => setSettings({ ...settings, schemaName: e.target.value })}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
              />
            </div>
            <div>
              <label className="block text-xs font-medium mb-1">{t.wizard.tableName}</label>
              <input
                type="text"
                dir="ltr"
                value={settings.tableName}
                onChange={(e) => setSettings({ ...settings, tableName: e.target.value })}
                className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
              />
            </div>
          </div>
          <div>
            <label className="block text-xs font-medium mb-1">{t.wizard.connString}</label>
            <input
              type="password"
              dir="ltr"
              value={newConnString}
              onChange={(e) => setNewConnString(e.target.value)}
              placeholder={t.settingsPage.keepEmptySecret}
              className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
            />
          </div>
        </section>

        {/* Workers */}
        <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
          <h2 className="text-sm font-bold">{t.settingsPage.workersSection}</h2>
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 text-xs">
            <NumField label={t.settingsPage.groupBatch} val={settings.workers.groupBatchSize} onChange={(v) => updateWorker('groupBatchSize', v)} />
            <NumField label={t.settingsPage.ptpBatch} val={settings.workers.ptpBatchSize} onChange={(v) => updateWorker('ptpBatchSize', v)} />
            <NumField label={t.settingsPage.statusBatch} val={settings.workers.statusBatchSize} onChange={(v) => updateWorker('statusBatchSize', v)} />
          </div>
        </section>

        <div className="flex items-center gap-3">
          <button
            type="submit"
            disabled={busy}
            className="px-6 py-2 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-xs font-semibold disabled:opacity-50 cursor-pointer"
          >
            {busy ? t.common.loading : t.common.save}
          </button>
          {statusMsg && <span className="text-xs font-medium text-emerald-600 dark:text-emerald-400">{statusMsg}</span>}
        </div>
      </form>

      {/* Change Password */}
      <form onSubmit={handlePasswordChange} className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
        <h2 className="text-sm font-bold">{t.settingsPage.passwordSection}</h2>
        <div className="grid sm:grid-cols-2 gap-4">
          <div>
            <label className="block text-xs font-medium mb-1">{t.settingsPage.currentPass}</label>
            <input
              type="password"
              value={currentPassword}
              onChange={(e) => setCurrentPassword(e.target.value)}
              className="w-full px-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
            />
          </div>
          <div>
            <label className="block text-xs font-medium mb-1">{t.settingsPage.newPass}</label>
            <input
              type="password"
              value={newPassword}
              onChange={(e) => setNewPassword(e.target.value)}
              className="w-full px-3 py-2 rounded border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
            />
          </div>
        </div>
        <div className="flex items-center gap-3">
          <button
            type="submit"
            className="px-4 py-2 rounded border border-[#00a8e8] text-[#0284c7] dark:text-[#38bdf8] text-xs font-semibold cursor-pointer hover:bg-sky-50 dark:hover:bg-sky-950/40"
          >
            {t.settingsPage.changePassBtn}
          </button>
          {passMsg && <span className="text-xs text-slate-600 dark:text-slate-300">{passMsg}</span>}
        </div>
      </form>

      {/* Software Update */}
      <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
        <div className="flex items-center justify-between gap-3">
          <h2 className="text-sm font-bold">{t.settingsPage.updateSection}</h2>
          <span className="text-[11px] font-mono px-2 py-0.5 rounded bg-slate-100 dark:bg-slate-800 text-slate-600 dark:text-slate-300">
            v{updateInfo?.currentVersion ?? '—'}
          </span>
        </div>

        <div className="grid sm:grid-cols-2 gap-3 text-xs">
          <div className="p-3 rounded border border-slate-200 dark:border-slate-800">
            <div className="text-slate-500 dark:text-slate-400">{t.settingsPage.currentVersion}</div>
            <div className="font-mono font-bold mt-1" dir="ltr">v{updateInfo?.currentVersion ?? '—'}</div>
          </div>
          <div className="p-3 rounded border border-slate-200 dark:border-slate-800">
            <div className="text-slate-500 dark:text-slate-400">{t.settingsPage.latestVersion}</div>
            <div className="font-mono font-bold mt-1" dir="ltr">
              {updateInfo?.latestVersion ? `v${updateInfo.latestVersion}` : '—'}
            </div>
          </div>
        </div>

        {updateInfo?.updateAvailable && (
          <div className="text-xs bg-sky-50 dark:bg-sky-950/40 border border-sky-200 dark:border-sky-800 rounded p-3 text-sky-800 dark:text-sky-200">
            {t.settingsPage.updateAvailable} (<span className="font-mono">v{updateInfo.latestVersion}</span>)
          </div>
        )}

        {updateInfo && !updateInfo.canAutoUpdate && (
          <div className="text-[11px] text-amber-700 dark:text-amber-300 bg-amber-50 dark:bg-amber-950/40 border border-amber-200 dark:border-amber-900 rounded p-2.5">
            {updateInfo.runtimeMode === 'docker' ? t.settingsPage.updateDockerHint : t.settingsPage.updateManualHint}
          </div>
        )}

        {updateStatus && (
          <div className="text-xs text-emerald-700 dark:text-emerald-300 bg-emerald-50 dark:bg-emerald-950/40 border border-emerald-200 dark:border-emerald-900 rounded p-2.5">
            {updateStatus}
          </div>
        )}

        {updateError && (
          <div className="text-xs text-rose-700 dark:text-rose-300 bg-rose-50 dark:bg-rose-950/40 border border-rose-200 dark:border-rose-900 rounded p-2.5">
            {updateError}
          </div>
        )}

        <div className="flex flex-wrap items-center gap-3">
          <button
            type="button"
            onClick={() => void handleCheckUpdate()}
            disabled={updateBusy}
            className="inline-flex items-center gap-1.5 px-4 py-2 rounded border border-slate-300 dark:border-slate-700 text-xs font-semibold cursor-pointer hover:bg-slate-50 dark:hover:bg-slate-800 disabled:opacity-50"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${updateBusy ? 'animate-spin' : ''}`} />
            <span>{t.settingsPage.checkUpdateBtn}</span>
          </button>

          {updateInfo?.updateAvailable && updateInfo.canAutoUpdate && (
            <button
              type="button"
              onClick={() => void handleApplyUpdate()}
              disabled={updateBusy}
              className="inline-flex items-center gap-1.5 px-5 py-2 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-xs font-semibold cursor-pointer disabled:opacity-50"
            >
              <Download className="h-3.5 w-3.5" />
              <span>{t.settingsPage.updateNowBtn}</span>
            </button>
          )}
        </div>
      </section>
    </div>
  );
}

function NumField({ label, val, onChange }: { label: string; val: number; onChange: (v: number) => void }) {
  return (
    <div>
      <label className="block font-medium mb-1 text-slate-600 dark:text-slate-400 truncate">{label}</label>
      <input
        type="number"
        min={1}
        dir="ltr"
        value={val}
        onChange={(e) => onChange(Math.max(1, Number(e.target.value) || 1))}
        className="w-full px-3 py-1.5 rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 font-mono"
      />
    </div>
  );
}
