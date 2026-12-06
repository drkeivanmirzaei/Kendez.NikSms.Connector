import React from 'react';
import { api, type DatabaseEngine, type DbaScriptBundle, type SqlTransparencySnapshot } from '../api/client';
import { getTranslations, type Language } from '../i18n/translations';
import { SqlBlock } from './SetupWizardPage';

interface SqlTransparencyPageProps {
  lang: Language;
}

const ENGINES: DatabaseEngine[] = ['SqlServer', 'PostgreSql', 'MySql', 'Oracle', 'Sqlite'];

export function SqlTransparencyPage({ lang }: SqlTransparencyPageProps) {
  const t = getTranslations(lang);
  const [transparency, setTransparency] = React.useState<SqlTransparencySnapshot | null>(null);
  const [engine, setEngine] = React.useState<DatabaseEngine>('SqlServer');
  const [schemaName, setSchemaName] = React.useState('dbo');
  const [tableName, setTableName] = React.useState('niksms_outbox');
  const [agentUser, setAgentUser] = React.useState('niksms_agent');
  const [scripts, setScripts] = React.useState<DbaScriptBundle | null>(null);
  const [copiedKey, setCopiedKey] = React.useState('');

  React.useEffect(() => {
    void api.sqlTransparency().then((res) => {
      setTransparency(res);
      setEngine(res.engine);
    });
  }, []);

  const fetchScripts = React.useCallback(async () => {
    const res = await api.dbaScripts({
      engine,
      schemaName: engine === 'Sqlite' ? undefined : schemaName,
      tableName,
      agentUsername: agentUser
    });
    setScripts(res);
  }, [engine, schemaName, tableName, agentUser]);

  React.useEffect(() => {
    void fetchScripts();
  }, [fetchScripts]);

  const copy = async (k: string, text: string) => {
    await navigator.clipboard.writeText(text);
    setCopiedKey(k);
    window.setTimeout(() => setCopiedKey(''), 1500);
  };

  return (
    <div className="space-y-4">
      <div className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4">
        <h2 className="text-sm font-bold text-slate-800 dark:text-slate-100">{t.sqlPage.title}</h2>
        <p className="text-xs text-slate-500 dark:text-slate-400 mt-1">{t.sqlPage.subtitle}</p>
        {transparency && (
          <div className="mt-2.5 text-xs font-mono text-[#0284c7] dark:text-[#38bdf8]">
            {t.sqlPage.activeTable}: {transparency.engine} · {transparency.qualifiedTable}
          </div>
        )}
      </div>

      {/* Script Generator */}
      <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-4">
        <h3 className="text-sm font-bold">{t.sqlPage.scriptGenTitle}</h3>
        <div className="grid sm:grid-cols-4 gap-3">
          <select
            value={engine}
            onChange={(e) => setEngine(e.target.value as DatabaseEngine)}
            className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
          >
            {ENGINES.map((e) => (
              <option key={e} value={e}>{e}</option>
            ))}
          </select>
          <input
            type="text"
            dir="ltr"
            disabled={engine === 'Sqlite'}
            value={engine === 'Sqlite' ? '' : schemaName}
            onChange={(e) => setSchemaName(e.target.value)}
            placeholder="schema"
            className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono disabled:opacity-50"
          />
          <input
            type="text"
            dir="ltr"
            value={tableName}
            onChange={(e) => setTableName(e.target.value)}
            placeholder="table"
            className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
          />
          <input
            type="text"
            dir="ltr"
            value={agentUser}
            onChange={(e) => setAgentUser(e.target.value)}
            placeholder="niksms_agent"
            className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs font-mono"
          />
        </div>

        {scripts && (
          <div className="space-y-3">
            <SqlBlock
              title={t.wizard.ddlLabel}
              code={scripts.createTableSql}
              copied={copiedKey === 'gen-ddl'}
              copyLabel={copiedKey === 'gen-ddl' ? t.common.copied : t.common.copy}
              onCopy={() => copy('gen-ddl', scripts.createTableSql)}
            />
            <SqlBlock
              title={t.wizard.grantLabel}
              code={scripts.leastPrivilegeGrantSql}
              copied={copiedKey === 'gen-grant'}
              copyLabel={copiedKey === 'gen-grant' ? t.common.copied : t.common.copy}
              onCopy={() => copy('gen-grant', scripts.leastPrivilegeGrantSql)}
            />
          </div>
        )}
      </section>

      {/* Runtime Queries */}
      {transparency && (
        <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4 space-y-3">
          <h3 className="text-sm font-bold">{t.sqlPage.runtimeQueries}</h3>
          {Object.entries(transparency.queries).map(([name, sql]) => (
            <SqlBlock
              key={name}
              title={name}
              code={sql}
              copied={copiedKey === name}
              copyLabel={copiedKey === name ? t.common.copied : t.common.copy}
              onCopy={() => copy(name, sql)}
            />
          ))}
        </section>
      )}
    </div>
  );
}
