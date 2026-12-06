import React from 'react';
import { Pause, Play, Square, Wallet, Calendar, Zap, CheckCircle2 } from 'lucide-react';
import {
  api,
  type DashboardResponse,
  type WorkerLane,
  type WorkerRunState
} from '../api/client';
import { formatDateTime, formatNumber, getTranslations, type Language } from '../i18n/translations';

interface DashboardPageProps {
  lang: Language;
  dashboard: DashboardResponse | null;
  onRefresh: () => Promise<void>;
}

export function DashboardPage({ lang, dashboard, onRefresh }: DashboardPageProps) {
  const t = getTranslations(lang);
  const [busyKey, setBusyKey] = React.useState('');

  if (!dashboard) {
    return <div className="text-sm text-slate-500">{t.common.loading}</div>;
  }

  const runAction = async (action: 'start' | 'pause' | 'resume' | 'stop', lane?: WorkerLane) => {
    const key = `${action}-${lane ?? 'all'}`;
    setBusyKey(key);
    try {
      await api.workerAction(action, lane);
      await onRefresh();
    } finally {
      setBusyKey('');
    }
  };

  const stateBadgeClass = (state: WorkerRunState) => {
    switch (state) {
      case 'Running':
        return 'bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/60 dark:text-emerald-300 dark:border-emerald-800';
      case 'Paused':
        return 'bg-amber-50 text-amber-700 border border-amber-200 dark:bg-amber-950/60 dark:text-amber-300 dark:border-amber-800';
      case 'Draining':
        return 'bg-sky-50 text-sky-700 border border-sky-200 dark:bg-sky-950/60 dark:text-sky-300 dark:border-sky-800 animate-pulse';
      case 'AutoPaused':
        return 'bg-rose-50 text-rose-700 border border-rose-200 dark:bg-rose-950/60 dark:text-rose-300 dark:border-rose-800';
      default:
        return 'bg-slate-100 text-slate-700 border border-slate-200 dark:bg-slate-800 dark:text-slate-300 dark:border-slate-700';
    }
  };

  const q = dashboard.queueStats;

  return (
    <div className="space-y-4">
      {/* Top KPI Cards (nikmanager top-strip style) */}
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-3">
        <KpiCard
          icon={<Wallet className="h-4 w-4 text-[#00a8e8]" />}
          label={t.dashboard.credit}
          value={formatNumber(dashboard.metrics.lastKnownCredit, lang)}
          topBorder="border-t-[#1ebdff]"
        />
        <KpiCard
          icon={<Calendar className="h-4 w-4 text-[#8b5cf6]" />}
          label={t.dashboard.expiry}
          value={formatDateTime(dashboard.metrics.lastKnownExpireDateUtc, lang)}
          topBorder="border-t-[#8b5cf6]"
        />
        <KpiCard
          icon={<Zap className="h-4 w-4 text-[#f59e0b]" />}
          label={t.dashboard.sentLastMin}
          value={formatNumber(dashboard.metrics.smsSentLastMinute, lang)}
          sub={`${t.dashboard.apiLastMin}: ${formatNumber(dashboard.metrics.apiRequestsLastMinute, lang)}`}
          topBorder="border-t-[#f59e0b]"
        />
        <KpiCard
          icon={<CheckCircle2 className="h-4 w-4 text-[#10b981]" />}
          label={t.dashboard.totalDelivered}
          value={formatNumber(dashboard.metrics.totalDelivered, lang)}
          sub={`${t.dashboard.totalSent}: ${formatNumber(dashboard.metrics.totalSmsSent, lang)}`}
          topBorder="border-t-[#10b981]"
        />
      </div>

      {/* Queue Counters — Colored Top-Border Cards matching nikmanager */}
      <div className="grid grid-cols-2 sm:grid-cols-4 lg:grid-cols-8 gap-2.5">
        <StatTile label={t.dashboard.pendingOtp} value={q?.pendingOtp} lang={lang} tone="slate" />
        <StatTile label={t.dashboard.pendingBulk} value={q?.pendingBulk} lang={lang} tone="amber" />
        <StatTile label={t.dashboard.processing} value={q?.processing} lang={lang} tone="orange" />
        <StatTile label={t.dashboard.sentWaiting} value={q?.sent} lang={lang} tone="cyan" />
        <StatTile label={t.dashboard.delivered} value={q?.delivered} lang={lang} tone="emerald" />
        <StatTile label={t.dashboard.undelivered} value={q?.undelivered} lang={lang} tone="purple" />
        <StatTile label={t.dashboard.failed} value={q?.failed} lang={lang} tone="rose" />
        <StatTile label={t.dashboard.canceled} value={q?.canceled} lang={lang} tone="muted" />
      </div>

      {/* Worker Controls */}
      <section className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 p-4">
        <div className="flex flex-wrap items-center justify-between gap-3 mb-4 pb-3 border-b border-[#edf2f7] dark:border-slate-800">
          <div>
            <h2 className="text-sm font-bold text-slate-800 dark:text-slate-100">{t.dashboard.workersTitle}</h2>
            <div className="text-[11px] text-slate-500 font-mono mt-0.5">
              {dashboard.engine} · {dashboard.qualifiedTable}
            </div>
          </div>

          <div className="flex flex-wrap gap-1.5">
            <ActionBtn
              onClick={() => runAction('start')}
              busy={busyKey === 'start-all'}
              icon={<Play className="h-3.5 w-3.5" />}
              label={t.dashboard.startAll}
              variant="emerald"
            />
            <ActionBtn
              onClick={() => runAction('pause')}
              busy={busyKey === 'pause-all'}
              icon={<Pause className="h-3.5 w-3.5" />}
              label={t.dashboard.pauseAll}
              variant="amber"
            />
            <ActionBtn
              onClick={() => runAction('resume')}
              busy={busyKey === 'resume-all'}
              icon={<Play className="h-3.5 w-3.5" />}
              label={t.dashboard.resumeAll}
              variant="cyan"
            />
            <ActionBtn
              onClick={() => runAction('stop')}
              busy={busyKey === 'stop-all'}
              icon={<Square className="h-3.5 w-3.5" />}
              label={t.dashboard.stopAll}
              variant="rose"
            />
          </div>
        </div>

        <div className="grid md:grid-cols-2 gap-3">
          {dashboard.lanes.map((lane) => (
            <div
              key={lane.lane}
              className="p-3.5 rounded-md border border-[#e2e8f0] dark:border-slate-800 bg-[#fafafa] dark:bg-slate-950/60 flex flex-col gap-2.5"
            >
              <div className="flex items-start justify-between gap-2">
                <div>
                  <div className="font-bold text-xs text-slate-800 dark:text-slate-100">{t.dashboard.lanes[lane.lane]}</div>
                  <div className="text-[11px] text-slate-500 mt-0.5">
                    {t.dashboard.inFlight}: <span className="font-mono font-bold text-slate-700 dark:text-slate-200">{lane.inFlightCount}</span>
                  </div>
                </div>
                <span className={`px-2 py-0.5 rounded text-[11px] font-semibold ${stateBadgeClass(lane.state)}`}>
                  {t.dashboard.runStates[lane.state]}
                </span>
              </div>

              {lane.note && <div className="text-[11px] text-slate-600 dark:text-slate-400">{lane.note}</div>}

              <div className="flex flex-wrap gap-1.5">
                {lane.state !== 'Running' && (
                  <ActionBtn
                    onClick={() => runAction(lane.state === 'Paused' ? 'resume' : 'start', lane.lane)}
                    busy={busyKey === `resume-${lane.lane}` || busyKey === `start-${lane.lane}`}
                    icon={<Play className="h-3 w-3" />}
                    label={lane.state === 'Paused' ? t.dashboard.resume : t.dashboard.start}
                    variant="emerald"
                  />
                )}
                {lane.state === 'Running' && (
                  <ActionBtn
                    onClick={() => runAction('pause', lane.lane)}
                    busy={busyKey === `pause-${lane.lane}`}
                    icon={<Pause className="h-3 w-3" />}
                    label={t.dashboard.pause}
                    variant="amber"
                  />
                )}
                {lane.state !== 'Stopped' && (
                  <ActionBtn
                    onClick={() => runAction('stop', lane.lane)}
                    busy={busyKey === `stop-${lane.lane}`}
                    icon={<Square className="h-3 w-3" />}
                    label={t.dashboard.stop}
                    variant="rose"
                  />
                )}
              </div>
            </div>
          ))}
        </div>
      </section>
    </div>
  );
}

function KpiCard({
  icon,
  label,
  value,
  sub,
  topBorder
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
  sub?: string;
  topBorder: string;
}) {
  return (
    <div className={`p-3.5 rounded-md bg-white dark:bg-slate-900 border border-[#e2e8f0] dark:border-slate-800 border-t-[3px] ${topBorder}`}>
      <div className="flex items-center justify-between text-[11px] text-slate-500 dark:text-slate-400">
        <span>{label}</span>
        {icon}
      </div>
      <div className="text-lg font-bold mt-1.5 text-slate-800 dark:text-slate-100 truncate">{value}</div>
      {sub && <div className="text-[10px] text-slate-500 mt-1 truncate">{sub}</div>}
    </div>
  );
}

function StatTile({
  label,
  value,
  lang,
  tone
}: {
  label: string;
  value?: number;
  lang: Language;
  tone: 'slate' | 'amber' | 'orange' | 'cyan' | 'emerald' | 'purple' | 'rose' | 'muted';
}) {
  const topBorders = {
    slate: 'border-t-[#64748b]',
    amber: 'border-t-[#eab308]',
    orange: 'border-t-[#f97316]',
    cyan: 'border-t-[#1ebdff]',
    emerald: 'border-t-[#10b981]',
    purple: 'border-t-[#8b5cf6]',
    rose: 'border-t-[#ef4444]',
    muted: 'border-t-[#94a3b8]'
  };
  return (
    <div className={`p-3 rounded-md bg-white dark:bg-slate-900 border border-[#e2e8f0] dark:border-slate-800 border-t-[3px] ${topBorders[tone]} text-center`}>
      <div className="text-lg font-bold text-slate-800 dark:text-slate-100">{formatNumber(value ?? 0, lang)}</div>
      <div className="text-[11px] text-slate-500 dark:text-slate-400 mt-0.5 truncate">{label}</div>
    </div>
  );
}

function ActionBtn({
  onClick,
  busy,
  icon,
  label,
  variant
}: {
  onClick: () => void;
  busy: boolean;
  icon: React.ReactNode;
  label: string;
  variant: 'emerald' | 'amber' | 'cyan' | 'rose';
}) {
  const styles = {
    emerald: 'bg-[#22c55e] hover:bg-[#16a34a] text-white',
    amber: 'bg-[#f59e0b] hover:bg-[#d97706] text-white',
    cyan: 'bg-[#00a8e8] hover:bg-[#0284c7] text-white',
    rose: 'bg-rose-600 hover:bg-rose-700 text-white'
  };
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={busy}
      className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded text-xs font-semibold transition-colors disabled:opacity-50 cursor-pointer ${styles[variant]}`}
    >
      {icon}
      <span>{label}</span>
    </button>
  );
}
