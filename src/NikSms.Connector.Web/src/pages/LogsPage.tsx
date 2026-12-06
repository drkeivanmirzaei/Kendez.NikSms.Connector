import React from 'react';
import { Download } from 'lucide-react';
import type { LogEntry } from '../api/client';
import { formatDateTime, getTranslations, type Language } from '../i18n/translations';

interface LogsPageProps {
  lang: Language;
  logs: LogEntry[];
}

export function LogsPage({ lang, logs }: LogsPageProps) {
  const t = getTranslations(lang);
  const [minLevel, setMinLevel] = React.useState<'All' | 'Information' | 'Warning' | 'Error'>('All');
  const [query, setQuery] = React.useState('');
  const [autoScroll, setAutoScroll] = React.useState(true);
  const endRef = React.useRef<HTMLDivElement | null>(null);

  const filtered = React.useMemo(() => {
    const rank = (lvl: string) => {
      switch (lvl) {
        case 'Critical':
          return 5;
        case 'Error':
          return 4;
        case 'Warning':
          return 3;
        case 'Information':
          return 2;
        default:
          return 1;
      }
    };
    const minRank = minLevel === 'All' ? 0 : rank(minLevel);
    const q = query.trim().toLowerCase();

    return logs.filter(
      (l) =>
        rank(l.level) >= minRank &&
        (!q || l.message.toLowerCase().includes(q) || l.category.toLowerCase().includes(q))
    );
  }, [logs, minLevel, query]);

  React.useEffect(() => {
    if (autoScroll) {
      endRef.current?.scrollIntoView({ behavior: 'smooth' });
    }
  }, [filtered.length, autoScroll]);

  const levelColor = (lvl: string) => {
    switch (lvl) {
      case 'Error':
      case 'Critical':
        return 'text-rose-400';
      case 'Warning':
        return 'text-amber-400';
      default:
        return 'text-emerald-400';
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-base font-bold">{t.logsPage.title}</h2>
        <a
          href="/api/admin/diagnostics/export"
          download="niksms-connector-diagnostics.json"
          className="inline-flex items-center gap-1.5 px-3 py-2 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-xs font-semibold"
        >
          <Download className="h-3.5 w-3.5" />
          <span>{t.logsPage.downloadDiag}</span>
        </a>
      </div>

      <div className="bg-white dark:bg-slate-900 p-3.5 rounded-md border border-[#e2e8f0] dark:border-slate-800 flex flex-wrap gap-3 items-center text-xs">
        <input
          type="text"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder={t.common.search}
          className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 w-64"
        />

        <select
          value={minLevel}
          onChange={(e) => setMinLevel(e.target.value as typeof minLevel)}
          className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950"
        >
          <option value="All">{t.logsPage.minLevel}: {t.common.all}</option>
          <option value="Information">Information+</option>
          <option value="Warning">Warning+</option>
          <option value="Error">Error+</option>
        </select>

        <label className="flex items-center gap-2 cursor-pointer">
          <input type="checkbox" checked={autoScroll} onChange={(e) => setAutoScroll(e.target.checked)} />
          <span>{t.logsPage.autoScroll}</span>
        </label>
      </div>

      <div className="bg-slate-950 text-slate-200 rounded-md border border-slate-800 p-4 h-[520px] overflow-y-auto font-mono text-[11px] leading-5 space-y-1">
        {filtered.map((entry) => (
          <div key={entry.sequence} className="whitespace-pre-wrap break-all">
            <span className="text-slate-500">[{formatDateTime(entry.timestampUtc, lang)}]</span>{' '}
            <span className={`font-bold ${levelColor(entry.level)}`}>[{entry.level}]</span>{' '}
            <span className="text-sky-400">{entry.category}:</span> {entry.message}
            {entry.exception ? <div className="text-rose-300 ps-4">{entry.exception}</div> : null}
          </div>
        ))}
        <div ref={endRef} />
      </div>
    </div>
  );
}
