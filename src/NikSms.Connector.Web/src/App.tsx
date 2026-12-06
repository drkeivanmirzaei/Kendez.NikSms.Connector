import React from 'react';
import {
  api,
  type AuthStatusResponse,
  type DashboardResponse,
  type LogEntry
} from './api/client';
import { Layout, type NavTab } from './components/Layout';
import type { Language } from './i18n/translations';
import { DashboardPage } from './pages/DashboardPage';
import { LoginPage } from './pages/LoginPage';
import { LogsPage } from './pages/LogsPage';
import { MessagesPage } from './pages/MessagesPage';
import { SettingsPage } from './pages/SettingsPage';
import { SetupWizardPage } from './pages/SetupWizardPage';
import { SqlTransparencyPage } from './pages/SqlTransparencyPage';

export function App() {
  const [auth, setAuth] = React.useState<AuthStatusResponse | null>(null);
  const [lang, setLang] = React.useState<Language>('fa');
  const [dark, setDark] = React.useState<boolean>(() => localStorage.getItem('niksms-theme') === 'dark');
  const [activeTab, setActiveTab] = React.useState<NavTab>('dashboard');
  const [dashboard, setDashboard] = React.useState<DashboardResponse | null>(null);
  const [logs, setLogs] = React.useState<LogEntry[]>([]);
  const [sseConnected, setSseConnected] = React.useState(false);

  React.useEffect(() => {
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === 'fa' ? 'rtl' : 'ltr';
  }, [lang]);

  React.useEffect(() => {
    document.documentElement.classList.toggle('dark', dark);
    localStorage.setItem('niksms-theme', dark ? 'dark' : 'light');
  }, [dark]);

  const refreshAuthAndInitialData = React.useCallback(async () => {
    const status = await api.authStatus();
    setAuth(status);
    setLang(status.uiLanguage === 'en' ? 'en' : 'fa');

    if (status.isAuthenticated && status.isSetupCompleted) {
      const [dash, recentLogs] = await Promise.all([api.dashboard(), api.getLogs(200, 'Information')]);
      setDashboard(dash);
      setLogs(recentLogs);
    }
  }, []);

  React.useEffect(() => {
    void refreshAuthAndInitialData();
  }, [refreshAuthAndInitialData]);

  React.useEffect(() => {
    if (!auth?.isAuthenticated || !auth.isSetupCompleted) {
      setSseConnected(false);
      return;
    }

    const es = new EventSource('/api/admin/events', { withCredentials: true });
    es.onopen = () => setSseConnected(true);
    es.onerror = () => setSseConnected(false);

    es.addEventListener('snapshot', (ev) => {
      try {
        const snap = JSON.parse((ev as MessageEvent).data) as DashboardResponse;
        setDashboard(snap);
        setSseConnected(true);
      } catch {
        // ignore parse errors
      }
    });

    es.addEventListener('log', (ev) => {
      try {
        const item = JSON.parse((ev as MessageEvent).data) as LogEntry;
        setLogs((prev) => {
          const next = [...prev, item];
          return next.length > 500 ? next.slice(next.length - 500) : next;
        });
      } catch {
        // ignore
      }
    });

    return () => {
      es.close();
      setSseConnected(false);
    };
  }, [auth?.isAuthenticated, auth?.isSetupCompleted]);

  const handleChangeLang = (next: Language) => {
    setLang(next);
    if (auth?.isAuthenticated && auth.isSetupCompleted) {
      void api.updateSettings({ uiLanguage: next });
    }
  };

  if (!auth) {
    return (
      <div className="min-h-screen flex items-center justify-center text-sm text-slate-500">
        Loading NikSms Connector...
      </div>
    );
  }

  if (!auth.hasAdminPassword || (auth.isAuthenticated && !auth.isSetupCompleted)) {
    return (
      <SetupWizardPage
        lang={lang}
        onChangeLang={setLang}
        hasAdminPassword={auth.hasAdminPassword}
        onCompleted={refreshAuthAndInitialData}
      />
    );
  }

  if (!auth.isAuthenticated) {
    return <LoginPage lang={lang} onChangeLang={setLang} onSuccess={refreshAuthAndInitialData} />;
  }

  return (
    <Layout
      lang={lang}
      onChangeLang={handleChangeLang}
      dark={dark}
      onToggleDark={() => setDark((d) => !d)}
      activeTab={activeTab}
      onSelectTab={setActiveTab}
      sseConnected={sseConnected}
      circuitBreaker={dashboard?.circuitBreaker}
      onResetBreaker={async () => {
        await api.resetBreaker();
        const dash = await api.dashboard();
        setDashboard(dash);
      }}
      onLogout={async () => {
        await api.logout();
        setDashboard(null);
        await refreshAuthAndInitialData();
      }}
    >
      {activeTab === 'dashboard' && (
        <DashboardPage
          lang={lang}
          dashboard={dashboard}
          onRefresh={async () => {
            const dash = await api.dashboard();
            setDashboard(dash);
          }}
        />
      )}
      {activeTab === 'messages' && <MessagesPage lang={lang} />}
      {activeTab === 'sql' && <SqlTransparencyPage lang={lang} />}
      {activeTab === 'settings' && <SettingsPage lang={lang} onChangeLang={setLang} />}
      {activeTab === 'logs' && <LogsPage lang={lang} logs={logs} />}
    </Layout>
  );
}
