import React from 'react';
import { Check, Copy, Database, Globe, KeyRound, Rocket } from 'lucide-react';
import {
  api,
  type DatabaseEngine,
  type DbaScriptBundle,
  type TestDbResponse,
  type TestNikSmsResponse
} from '../api/client';
import { formatDateTime, formatNumber, getTranslations, type Language } from '../i18n/translations';
import { NikSmsBrandLogo } from '../components/NikSmsBrandLogo';

interface SetupWizardPageProps {
  lang: Language;
  onChangeLang: (lang: Language) => void;
  hasAdminPassword: boolean;
  onCompleted: () => Promise<void>;
}

const DB_ENGINES: { id: DatabaseEngine; label: string; sample: string; defaultSchema: string }[] = [
  {
    id: 'SqlServer',
    label: 'SQL Server',
    sample: 'Server=127.0.0.1;Database=AppDb;User Id=niksms_agent;Password=StrongPass;TrustServerCertificate=True;',
    defaultSchema: 'dbo'
  },
  {
    id: 'PostgreSql',
    label: 'PostgreSQL',
    sample: 'Host=127.0.0.1;Port=5432;Database=appdb;Username=niksms_agent;Password=StrongPass;',
    defaultSchema: 'public'
  },
  {
    id: 'MySql',
    label: 'MySQL / MariaDB',
    sample: 'Server=127.0.0.1;Port=3306;Database=appdb;User=niksms_agent;Password=StrongPass;',
    defaultSchema: ''
  },
  {
    id: 'Oracle',
    label: 'Oracle',
    sample: 'Data Source=127.0.0.1:1521/XEPDB1;User Id=niksms_agent;Password=StrongPass;',
    defaultSchema: ''
  },
  {
    id: 'Sqlite',
    label: 'SQLite',
    sample: 'Data Source=/data/niksms_outbox.db;Mode=ReadWriteCreate;',
    defaultSchema: ''
  }
];

export function SetupWizardPage({ lang, onChangeLang, hasAdminPassword, onCompleted }: SetupWizardPageProps) {
  const t = getTranslations(lang);
  const [step, setStep] = React.useState(hasAdminPassword ? 2 : 1);
  const [error, setError] = React.useState('');
  const [busy, setBusy] = React.useState(false);

  // Step 1
  const [password, setPassword] = React.useState('');
  const [confirmPassword, setConfirmPassword] = React.useState('');
  const [adminUsername, setAdminUsername] = React.useState('');

  // Step 2
  const [apiBaseUrl, setApiBaseUrl] = React.useState('https://webservice.niksms.com');
  const [apiKey, setApiKey] = React.useState('');
  const [defaultSenderNumber, setDefaultSenderNumber] = React.useState('');
  const [omitSenderNumberWhenEmpty, setOmitSenderNumberWhenEmpty] = React.useState(true);
  const [nikTest, setNikTest] = React.useState<TestNikSmsResponse | null>(null);

  // Step 3 & 4
  const [engine, setEngine] = React.useState<DatabaseEngine>('SqlServer');
  const [connectionString, setConnectionString] = React.useState('');
  const [schemaName, setSchemaName] = React.useState('dbo');
  const [tableName, setTableName] = React.useState('niksms_outbox');
  const [agentUsername, setAgentUsername] = React.useState('niksms_agent');
  const [dbTest, setDbTest] = React.useState<TestDbResponse | null>(null);
  const [scripts, setScripts] = React.useState<DbaScriptBundle | null>(null);
  const [copiedKey, setCopiedKey] = React.useState('');

  const loadScripts = React.useCallback(async () => {
    try {
      const res = await api.dbaScripts({
        engine,
        schemaName: engine === 'Sqlite' ? undefined : schemaName,
        tableName,
        agentUsername
      });
      setScripts(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to generate scripts');
    }
  }, [engine, schemaName, tableName, agentUsername]);

  React.useEffect(() => {
    if (step === 4) {
      void loadScripts();
    }
  }, [step, loadScripts]);

  const handleEngineSelect = (next: DatabaseEngine) => {
    setEngine(next);
    setDbTest(null);
    const meta = DB_ENGINES.find((e) => e.id === next);
    if (meta) setSchemaName(meta.defaultSchema);
  };

  const copyText = async (key: string, text: string) => {
    await navigator.clipboard.writeText(text);
    setCopiedKey(key);
    window.setTimeout(() => setCopiedKey(''), 1500);
  };

  const handleStep1Next = async () => {
    setError('');
    if (password.length < 6) {
      setError(t.wizard.passwordTooShort);
      return;
    }
    if (password !== confirmPassword) {
      setError(t.wizard.passwordMismatch);
      return;
    }
    setBusy(true);
    try {
      await api.initAdmin(password, lang, adminUsername.trim() || undefined);
      setStep(2);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed');
    } finally {
      setBusy(false);
    }
  };

  const handleTestNikSms = async () => {
    setError('');
    setBusy(true);
    try {
      const res = await api.testNikSms(apiBaseUrl, apiKey);
      setNikTest(res);
      if (!res.success) setError(res.errorMessage || res.errorCode || 'API test failed');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed');
    } finally {
      setBusy(false);
    }
  };

  const handleTestDb = async () => {
    setError('');
    setBusy(true);
    try {
      const res = await api.testDb({
        engine,
        connectionString,
        schemaName: engine === 'Sqlite' ? undefined : schemaName,
        tableName
      });
      setDbTest(res);
      if (!res.connection.success) setError(res.connection.errorMessage ?? 'Connection failed');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed');
    } finally {
      setBusy(false);
    }
  };

  const handleCreateTable = async () => {
    setError('');
    setBusy(true);
    try {
      const perms = await api.createTable({
        engine,
        connectionString,
        schemaName: engine === 'Sqlite' ? undefined : schemaName,
        tableName
      });
      setDbTest((prev) => ({
        connection: prev?.connection ?? { success: true, latencyMs: 0 },
        permissions: perms
      }));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed');
    } finally {
      setBusy(false);
    }
  };

  const handleComplete = async () => {
    setError('');
    setBusy(true);
    try {
      await api.completeSetup({
        uiLanguage: lang,
        apiBaseUrl,
        apiKey,
        defaultSenderNumber,
        omitSenderNumberWhenEmpty,
        engine,
        connectionString,
        schemaName: engine === 'Sqlite' ? '' : schemaName,
        tableName
      });
      await onCompleted();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed');
    } finally {
      setBusy(false);
    }
  };

  const steps = [
    { num: 1, title: t.wizard.step1Title },
    { num: 2, title: t.wizard.step2Title },
    { num: 3, title: t.wizard.step3Title },
    { num: 4, title: t.wizard.step4Title },
    { num: 5, title: t.wizard.step5Title }
  ];

  const selectedDbMeta = DB_ENGINES.find((d) => d.id === engine)!;

  return (
    <div className="min-h-screen py-8 px-4 bg-[#f5f6f8] dark:bg-slate-950">
      <div className="max-w-4xl mx-auto">
        <div className="flex items-center justify-between mb-6 bg-white dark:bg-slate-900 px-5 py-3.5 rounded-md border border-[#e2e8f0] dark:border-slate-800 border-t-[4px] border-t-[#1ebdff]">
          <div className="flex items-center gap-4">
            <NikSmsBrandLogo className="h-9 w-auto shrink-0" alt={t.appName} />
            <div className="border-s border-slate-200 dark:border-slate-700 ps-4">
              <h1 className="text-base md:text-lg font-bold text-slate-800 dark:text-slate-100">{t.wizard.title}</h1>
              <p className="text-xs text-slate-500 dark:text-slate-400">{t.wizard.subtitle}</p>
            </div>
          </div>
          <button
            onClick={() => onChangeLang(lang === 'fa' ? 'en' : 'fa')}
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 text-[11px] font-semibold rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white cursor-pointer"
          >
            <Globe className="h-3.5 w-3.5" />
            <span>{lang === 'fa' ? 'English' : 'فارسی'}</span>
          </button>
        </div>

        {/* Stepper */}
        <div className="grid grid-cols-5 gap-2 mb-5">
          {steps.map((s) => (
            <div
              key={s.num}
              className={`p-2.5 rounded-md border text-center transition-colors ${
                step === s.num
                  ? 'border-[#1ebdff] border-t-[3px] bg-sky-50 dark:bg-sky-950/50 text-[#0284c7] dark:text-[#38bdf8]'
                  : step > s.num
                  ? 'border-emerald-300 border-t-[3px] border-t-emerald-500 dark:border-emerald-800 bg-emerald-50/70 dark:bg-emerald-950/30 text-emerald-700 dark:text-emerald-300'
                  : 'border-[#e2e8f0] dark:border-slate-800 bg-white dark:bg-slate-900 text-slate-400'
              }`}
            >
              <div className="text-xs font-bold">{s.num}</div>
              <div className="text-[11px] font-medium truncate mt-0.5">{s.title}</div>
            </div>
          ))}
        </div>

        {/* Body */}
        <div className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-6">
          {error && (
            <div className="mb-4 p-3 rounded-xl bg-rose-50 dark:bg-rose-950/50 border border-rose-200 dark:border-rose-900 text-xs text-rose-700 dark:text-rose-300">
              {error}
            </div>
          )}

          {step === 1 && (
            <div className="space-y-4">
              <div>
                <label className="block text-xs font-medium mb-2">{t.wizard.chooseLang}</label>
                <div className="grid grid-cols-2 gap-3 max-w-sm">
                  <button
                    type="button"
                    onClick={() => onChangeLang('fa')}
                    className={`py-2.5 px-4 rounded-xl border text-sm font-medium cursor-pointer ${
                      lang === 'fa'
                        ? 'border-[#1ebdff] bg-sky-50 dark:bg-sky-950/60 text-[#0284c7] dark:text-[#38bdf8]'
                        : 'border-slate-200 dark:border-slate-700'
                    }`}
                  >
                    فارسی (RTL + شمسی)
                  </button>
                  <button
                    type="button"
                    onClick={() => onChangeLang('en')}
                    className={`py-2.5 px-4 rounded-xl border text-sm font-medium cursor-pointer ${
                      lang === 'en'
                        ? 'border-[#1ebdff] bg-sky-50 dark:bg-sky-950/60 text-[#0284c7] dark:text-[#38bdf8]'
                        : 'border-slate-200 dark:border-slate-700'
                    }`}
                  >
                    English (LTR)
                  </button>
                </div>
              </div>

              <div className="grid md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.setAdminPass}</label>
                  <input
                    type="password"
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.confirmPass}</label>
                  <input
                    type="password"
                    value={confirmPassword}
                    onChange={(e) => setConfirmPassword(e.target.value)}
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-medium mb-1.5">{t.wizard.adminUsernameLabel}</label>
                <input
                  type="text"
                  dir="ltr"
                  placeholder="09123456789"
                  value={adminUsername}
                  onChange={(e) => setAdminUsername(e.target.value)}
                  className="w-full max-w-sm px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                />
                <p className="text-[11px] text-slate-500 dark:text-slate-400 mt-1">{t.wizard.adminUsernameHint}</p>
              </div>

              <div className="pt-2 flex justify-end">
                <button
                  onClick={handleStep1Next}
                  disabled={busy}
                  className="px-5 py-2 rounded-xl bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {busy ? t.common.loading : t.common.next}
                </button>
              </div>
            </div>
          )}

          {step === 2 && (
            <div className="space-y-4">
              <div className="grid md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.apiBaseUrl}</label>
                  <input
                    type="text"
                    dir="ltr"
                    value={apiBaseUrl}
                    onChange={(e) => setApiBaseUrl(e.target.value)}
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.defaultSender}</label>
                  <input
                    type="text"
                    dir="ltr"
                    value={defaultSenderNumber}
                    onChange={(e) => setDefaultSenderNumber(e.target.value)}
                    placeholder="50004001"
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-medium mb-1.5">{t.wizard.apiKey}</label>
                <div className="relative">
                  <KeyRound className="h-4 w-4 text-slate-400 absolute top-2.5 start-3" />
                  <input
                    type="password"
                    dir="ltr"
                    value={apiKey}
                    onChange={(e) => setApiKey(e.target.value)}
                    placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
                    className="w-full ps-9 pe-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                  />
                </div>
              </div>

              <label className="flex items-center gap-2 text-xs text-slate-700 dark:text-slate-300 cursor-pointer">
                <input
                  type="checkbox"
                  checked={omitSenderNumberWhenEmpty}
                  onChange={(e) => setOmitSenderNumberWhenEmpty(e.target.checked)}
                  className="rounded"
                />
                <span>{t.wizard.omitEmptySender}</span>
              </label>

              <div className="flex flex-wrap items-center gap-3">
                <button
                  type="button"
                  onClick={handleTestNikSms}
                  disabled={busy || !apiKey}
                  className="px-4 py-2 rounded-xl border border-[#00a8e8] text-[#0284c7] dark:text-[#38bdf8] hover:bg-sky-50 dark:hover:bg-sky-950/40 text-xs font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {t.wizard.testNikSmsBtn}
                </button>
              </div>

              {nikTest?.success && (
                <div className="p-3.5 rounded-xl bg-emerald-50 dark:bg-emerald-950/40 border border-emerald-200 dark:border-emerald-800 text-xs flex flex-wrap gap-6">
                  <div className="font-semibold text-emerald-700 dark:text-emerald-300">{t.wizard.nikSmsOk}</div>
                  <div>
                    <span className="text-slate-500">{t.wizard.creditRial}: </span>
                    <span className="font-bold">{formatNumber(nikTest.creditBalance, lang)}</span>
                  </div>
                  <div>
                    <span className="text-slate-500">{t.wizard.expireDate}: </span>
                    <span className="font-bold">{formatDateTime(nikTest.expiresAt, lang)}</span>
                  </div>
                </div>
              )}

              <div className="pt-2 flex justify-between">
                <button
                  type="button"
                  disabled={hasAdminPassword}
                  onClick={() => setStep(1)}
                  className="px-4 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-sm disabled:opacity-40 cursor-pointer"
                >
                  {t.common.back}
                </button>
                <button
                  type="button"
                  onClick={() => setStep(3)}
                  disabled={!apiKey}
                  className="px-5 py-2 rounded-xl bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {t.common.next}
                </button>
              </div>
            </div>
          )}

          {step === 3 && (
            <div className="space-y-4">
              <div>
                <label className="block text-xs font-medium mb-2">{t.wizard.dbEngine}</label>
                <div className="grid grid-cols-2 sm:grid-cols-5 gap-2">
                  {DB_ENGINES.map((db) => (
                    <button
                      key={db.id}
                      type="button"
                      onClick={() => handleEngineSelect(db.id)}
                      className={`p-2.5 rounded-xl border text-xs font-semibold flex items-center justify-center gap-1.5 cursor-pointer ${
                        engine === db.id
                          ? 'border-[#1ebdff] bg-sky-50 dark:bg-sky-950/60 text-[#0284c7] dark:text-[#38bdf8]'
                          : 'border-slate-200 dark:border-slate-700'
                      }`}
                    >
                      <Database className="h-3.5 w-3.5" />
                      <span>{db.label}</span>
                    </button>
                  ))}
                </div>
              </div>

              <div className="grid md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.schemaName}</label>
                  <input
                    type="text"
                    dir="ltr"
                    disabled={engine === 'Sqlite'}
                    value={engine === 'Sqlite' ? '' : schemaName}
                    onChange={(e) => setSchemaName(e.target.value)}
                    placeholder={selectedDbMeta.defaultSchema || 'optional'}
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono disabled:opacity-50"
                  />
                </div>
                <div>
                  <label className="block text-xs font-medium mb-1.5">{t.wizard.tableName}</label>
                  <input
                    type="text"
                    dir="ltr"
                    value={tableName}
                    onChange={(e) => setTableName(e.target.value)}
                    className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-medium mb-1.5">{t.wizard.connString}</label>
                <textarea
                  rows={2}
                  dir="ltr"
                  value={connectionString}
                  onChange={(e) => setConnectionString(e.target.value)}
                  placeholder={selectedDbMeta.sample}
                  className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
                />
              </div>

              <button
                type="button"
                onClick={handleTestDb}
                disabled={busy || !connectionString}
                className="px-4 py-2 rounded-xl border border-[#00a8e8] text-[#0284c7] dark:text-[#38bdf8] hover:bg-sky-50 dark:hover:bg-sky-950/40 text-xs font-semibold disabled:opacity-50 cursor-pointer"
              >
                {t.wizard.testDbBtn}
              </button>

              {dbTest?.connection.success && (
                <div className="p-3 rounded-xl bg-emerald-50 dark:bg-emerald-950/40 border border-emerald-200 dark:border-emerald-800 text-xs">
                  <span className="font-semibold text-emerald-700 dark:text-emerald-300">{t.wizard.dbConnected}</span>
                  <span className="mx-2 text-slate-500">({dbTest.connection.latencyMs} ms)</span>
                  {dbTest.connection.serverVersion && (
                    <span className="font-mono text-slate-600 dark:text-slate-300">{dbTest.connection.serverVersion}</span>
                  )}
                </div>
              )}

              <div className="pt-2 flex justify-between">
                <button
                  type="button"
                  onClick={() => setStep(2)}
                  className="px-4 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-sm cursor-pointer"
                >
                  {t.common.back}
                </button>
                <button
                  type="button"
                  onClick={() => setStep(4)}
                  disabled={!connectionString}
                  className="px-5 py-2 rounded-xl bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {t.common.next}
                </button>
              </div>
            </div>
          )}

          {step === 4 && (
            <div className="space-y-4">
              <div className="flex flex-wrap items-end gap-3">
                <div>
                  <label className="block text-xs font-medium mb-1">{t.wizard.agentUser}</label>
                  <input
                    type="text"
                    dir="ltr"
                    value={agentUsername}
                    onChange={(e) => setAgentUsername(e.target.value)}
                    className="px-3 py-1.5 rounded-lg border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
                  />
                </div>
                <button
                  type="button"
                  onClick={loadScripts}
                  className="px-3 py-1.5 rounded-lg border border-slate-300 dark:border-slate-700 text-xs font-medium cursor-pointer"
                >
                  {t.wizard.generateScriptsBtn}
                </button>
                <button
                  type="button"
                  onClick={handleCreateTable}
                  disabled={busy || !connectionString}
                  className="px-4 py-1.5 rounded-lg bg-emerald-600 hover:bg-emerald-700 text-white text-xs font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {t.wizard.createTableBtn}
                </button>
                <button
                  type="button"
                  onClick={handleTestDb}
                  disabled={busy || !connectionString}
                  className="px-3 py-1.5 rounded-lg border border-[#00a8e8] text-[#0284c7] dark:text-[#38bdf8] text-xs font-medium cursor-pointer"
                >
                  {t.wizard.testDbBtn}
                </button>
              </div>

              {dbTest?.permissions && (
                <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-xs">
                  <PermissionChip label={t.wizard.tableExists} ok={dbTest.permissions.tableExists} />
                  <PermissionChip label={t.wizard.canSelect} ok={dbTest.permissions.canSelect} />
                  <PermissionChip label={t.wizard.canUpdate} ok={dbTest.permissions.canUpdate} />
                  <PermissionChip label={t.wizard.readyForRuntime} ok={dbTest.permissions.isReadyForRuntime} />
                </div>
              )}

              {scripts && (
                <div className="space-y-3">
                  <SqlBlock
                    title={t.wizard.ddlLabel}
                    code={scripts.createTableSql}
                    copied={copiedKey === 'ddl'}
                    copyLabel={copiedKey === 'ddl' ? t.common.copied : t.common.copy}
                    onCopy={() => copyText('ddl', scripts.createTableSql)}
                  />
                  <SqlBlock
                    title={t.wizard.grantLabel}
                    code={scripts.leastPrivilegeGrantSql}
                    copied={copiedKey === 'grant'}
                    copyLabel={copiedKey === 'grant' ? t.common.copied : t.common.copy}
                    onCopy={() => copyText('grant', scripts.leastPrivilegeGrantSql)}
                  />
                </div>
              )}

              {!dbTest?.permissions?.isReadyForRuntime && (
                <div className="p-3 rounded-xl bg-amber-50 dark:bg-amber-950/40 border border-amber-200 dark:border-amber-800 text-xs text-amber-800 dark:text-amber-200">
                  {t.wizard.tableRequiredWarning}
                </div>
              )}

              <div className="pt-2 flex justify-between">
                <button
                  type="button"
                  onClick={() => setStep(3)}
                  className="px-4 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-sm cursor-pointer"
                >
                  {t.common.back}
                </button>
                <button
                  type="button"
                  onClick={() => setStep(5)}
                  disabled={!dbTest?.permissions?.isReadyForRuntime}
                  className="px-5 py-2 rounded-xl bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer"
                >
                  {t.common.next}
                </button>
              </div>
            </div>
          )}

          {step === 5 && (
            <div className="space-y-5">
              <div className="grid sm:grid-cols-2 gap-3 text-xs bg-slate-50 dark:bg-slate-950 p-4 rounded-xl border border-slate-200 dark:border-slate-800">
                <div><span className="text-slate-500">{t.wizard.apiBaseUrl}: </span><span className="font-mono">{apiBaseUrl}</span></div>
                <div><span className="text-slate-500">{t.wizard.dbEngine}: </span><span className="font-bold">{engine}</span></div>
                <div><span className="text-slate-500">{t.wizard.tableName}: </span><span className="font-mono">{schemaName && engine !== 'Sqlite' ? `${schemaName}.${tableName}` : tableName}</span></div>
                <div><span className="text-slate-500">{t.wizard.defaultSender}: </span><span className="font-mono">{defaultSenderNumber || '—'}</span></div>
              </div>

              <div className="text-xs text-slate-600 dark:text-slate-400">{t.wizard.summaryNote}</div>

              <div className="pt-2 flex justify-between">
                <button
                  type="button"
                  onClick={() => setStep(4)}
                  className="px-4 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-sm cursor-pointer"
                >
                  {t.common.back}
                </button>
                <button
                  type="button"
                  onClick={handleComplete}
                  disabled={busy}
                  className="inline-flex items-center gap-2 px-6 py-2.5 rounded-xl bg-[#00a8e8] hover:bg-[#0284c7] text-white text-sm font-semibold disabled:opacity-50 cursor-pointer"
                >
                  <Rocket className="h-4 w-4" />
                  <span>{busy ? t.common.loading : t.wizard.completeBtn}</span>
                </button>
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

function PermissionChip({ label, ok }: { label: string; ok: boolean }) {
  return (
    <div
      className={`px-3 py-2 rounded-lg border font-medium flex items-center gap-1.5 ${
        ok
          ? 'bg-emerald-50 dark:bg-emerald-950/40 border-emerald-200 dark:border-emerald-800 text-emerald-700 dark:text-emerald-300'
          : 'bg-amber-50 dark:bg-amber-950/40 border-amber-200 dark:border-amber-800 text-amber-700 dark:text-amber-300'
      }`}
    >
      <Check className={`h-3.5 w-3.5 ${ok ? 'opacity-100' : 'opacity-30'}`} />
      <span>{label}</span>
    </div>
  );
}

export function SqlBlock({
  title,
  code,
  copied,
  copyLabel,
  onCopy
}: {
  title: string;
  code: string;
  copied: boolean;
  copyLabel: string;
  onCopy: () => void;
}) {
  return (
    <div className="border border-slate-200 dark:border-slate-800 rounded-xl overflow-hidden">
      <div className="px-3 py-2 bg-slate-100 dark:bg-slate-800/70 flex items-center justify-between text-xs font-medium">
        <span>{title}</span>
        <button
          type="button"
          onClick={onCopy}
          className="inline-flex items-center gap-1 px-2 py-1 rounded bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-700 cursor-pointer"
        >
          {copied ? <Check className="h-3 w-3 text-emerald-500" /> : <Copy className="h-3 w-3" />}
          <span>{copyLabel}</span>
        </button>
      </div>
      <pre className="p-3 text-[11px] leading-5 overflow-x-auto bg-slate-950 text-slate-100 font-mono">{code}</pre>
    </div>
  );
}
