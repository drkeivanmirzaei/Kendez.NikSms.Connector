import React from 'react';
import {
  Activity,
  AlertTriangle,
  ChevronLeft,
  ChevronRight,
  Database,
  Globe,
  LogOut,
  MessageSquare,
  Moon,
  ScrollText,
  Settings,
  Sun
} from 'lucide-react';
import type { CircuitBreakerState } from '../api/client';
import { getTranslations, type Language } from '../i18n/translations';
import { NikSmsBrandLogo } from './NikSmsBrandLogo';

export type NavTab = 'dashboard' | 'messages' | 'sql' | 'settings' | 'logs';

interface LayoutProps {
  lang: Language;
  onChangeLang: (lang: Language) => void;
  dark: boolean;
  onToggleDark: () => void;
  activeTab: NavTab;
  onSelectTab: (tab: NavTab) => void;
  sseConnected: boolean;
  circuitBreaker?: CircuitBreakerState | null;
  onResetBreaker: () => Promise<void>;
  onLogout: () => Promise<void>;
  children: React.ReactNode;
}

export function Layout({
  lang,
  onChangeLang,
  dark,
  onToggleDark,
  activeTab,
  onSelectTab,
  sseConnected,
  circuitBreaker,
  onResetBreaker,
  onLogout,
  children
}: LayoutProps) {
  const t = getTranslations(lang);
  const [resetting, setResetting] = React.useState(false);

  const navItems: { id: NavTab; label: string; icon: React.ReactNode }[] = [
    { id: 'dashboard', label: t.nav.dashboard, icon: <Activity className="h-4 w-4" /> },
    { id: 'messages', label: t.nav.messages, icon: <MessageSquare className="h-4 w-4" /> },
    { id: 'sql', label: t.nav.sql, icon: <Database className="h-4 w-4" /> },
    { id: 'settings', label: t.nav.settings, icon: <Settings className="h-4 w-4" /> },
    { id: 'logs', label: t.nav.logs, icon: <ScrollText className="h-4 w-4" /> }
  ];

  const activeLabel = navItems.find((n) => n.id === activeTab)?.label ?? '';

  const handleReset = async () => {
    setResetting(true);
    try {
      await onResetBreaker();
    } finally {
      setResetting(false);
    }
  };

  return (
    <div className="min-h-screen flex flex-col bg-[#f7f7f7] dark:bg-slate-950 text-[#334155] dark:text-slate-100">
      {/* Top Admin Header Bar matching nikmanager */}
      <header className="h-14 px-4 bg-white dark:bg-slate-900 border-b border-[#e5e5e5] dark:border-slate-800 flex items-center justify-between gap-3 sticky top-0 z-20">
        <div className="flex items-center gap-3 min-w-0">
          <NikSmsBrandLogo className="h-8 w-auto shrink-0" alt={t.appName} />
          <div className="hidden sm:flex flex-col border-s border-slate-200 dark:border-slate-700 ps-3 min-w-0">
            <span className="font-bold text-xs text-slate-800 dark:text-slate-100 truncate">{t.appName}</span>
            <span className="text-[10px] text-slate-500 dark:text-slate-400 truncate">{t.appSubtitle}</span>
          </div>
        </div>

        {/* Colored NikSms Header Pills */}
        <div className="flex items-center gap-1.5 flex-wrap justify-end">
          <div
            className={`inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded text-[11px] font-semibold text-white shadow-xs ${
              sseConnected ? 'bg-[#22c55e]' : 'bg-[#f59e0b]'
            }`}
          >
            <span className={`h-1.5 w-1.5 rounded-full bg-white ${sseConnected ? 'animate-pulse' : ''}`} />
            <span className="hidden sm:inline">{sseConnected ? t.common.liveConnected : t.common.liveReconnecting}</span>
          </div>

          <button
            onClick={() => onChangeLang(lang === 'fa' ? 'en' : 'fa')}
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 text-[11px] font-semibold rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white transition-colors cursor-pointer shadow-xs"
            title="Switch Language"
          >
            <Globe className="h-3.5 w-3.5" />
            <span>{lang === 'fa' ? 'English' : 'فارسی'}</span>
          </button>

          <button
            onClick={onToggleDark}
            className="inline-flex items-center justify-center p-1.5 rounded bg-[#8b5cf6] hover:bg-[#7c3aed] text-white transition-colors cursor-pointer shadow-xs"
            title={dark ? t.common.light : t.common.dark}
          >
            {dark ? <Sun className="h-3.5 w-3.5" /> : <Moon className="h-3.5 w-3.5" />}
          </button>

          <button
            onClick={onLogout}
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 text-[11px] font-semibold rounded bg-rose-600 hover:bg-rose-700 text-white transition-colors cursor-pointer shadow-xs"
          >
            <LogOut className="h-3.5 w-3.5" />
            <span>{t.nav.logout}</span>
          </button>
        </div>
      </header>

      {/* Breadcrumb Bar */}
      <div className="bg-white dark:bg-slate-900/70 border-b border-[#eaeaea] dark:border-slate-800 px-4 py-1.5 text-[11px] text-slate-500 dark:text-slate-400 flex items-center gap-1.5">
        <span>{lang === 'fa' ? 'صفحه اصلی' : 'Home'}</span>
        {lang === 'fa' ? <ChevronLeft className="h-3 w-3 opacity-60" /> : <ChevronRight className="h-3 w-3 opacity-60" />}
        <span className="text-slate-700 dark:text-slate-200 font-medium">{activeLabel}</span>
      </div>

      {/* Main Shell: Sidebar + Content */}
      <div className="flex-1 flex flex-col md:flex-row min-w-0">
        {/* Flat Light-Gray Sidebar matching nikmanager */}
        <aside className="w-full md:w-56 shrink-0 bg-[#f2f2f2] dark:bg-slate-900 border-b md:border-b-0 md:border-e border-[#e0e0e0] dark:border-slate-800">
          <nav className="flex md:flex-col divide-x md:divide-x-0 md:divide-y divide-[#e4e4e4] dark:divide-slate-800 overflow-x-auto">
            {navItems.map((item) => {
              const active = activeTab === item.id;
              return (
                <button
                  key={item.id}
                  onClick={() => onSelectTab(item.id)}
                  className={`flex items-center gap-2.5 px-4 py-3 text-xs font-medium whitespace-nowrap transition-colors cursor-pointer text-start ${
                    active
                      ? 'bg-white dark:bg-slate-800 text-[#0284c7] dark:text-[#38bdf8] font-bold border-b-2 md:border-b-0 md:border-s-[3px] border-[#1ebdff]'
                      : 'text-[#475569] dark:text-slate-300 hover:bg-[#e8eaed] dark:hover:bg-slate-800/70'
                  }`}
                >
                  <span className={active ? 'text-[#1ebdff]' : 'text-slate-400 dark:text-slate-500'}>{item.icon}</span>
                  <span>{item.label}</span>
                </button>
              );
            })}
          </nav>
        </aside>

        {/* Main Workspace */}
        <div className="flex-1 flex flex-col min-w-0">
          {circuitBreaker?.isOpen && (
            <div className="mx-4 mt-4 p-3.5 rounded-md border border-rose-300 dark:border-rose-800 bg-rose-50 dark:bg-rose-950/60 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
              <div className="flex items-start gap-2.5">
                <AlertTriangle className="h-5 w-5 text-rose-600 dark:text-rose-400 shrink-0 mt-0.5" />
                <div>
                  <div className="font-bold text-xs text-rose-800 dark:text-rose-200">
                    {t.common.breakerTitle} ({circuitBreaker.reasonCode})
                  </div>
                  <div className="text-[11px] text-rose-700 dark:text-rose-300 mt-0.5">
                    {lang === 'fa' ? circuitBreaker.reasonFa : circuitBreaker.reasonEn}
                  </div>
                </div>
              </div>
              <button
                onClick={handleReset}
                disabled={resetting}
                className="px-3 py-1.5 rounded bg-rose-600 hover:bg-rose-700 text-white text-xs font-semibold shrink-0 disabled:opacity-50 cursor-pointer"
              >
                {t.common.breakerReset}
              </button>
            </div>
          )}

          <main className="flex-1 p-4 md:p-5 overflow-x-hidden">{children}</main>
        </div>
      </div>
    </div>
  );
}
