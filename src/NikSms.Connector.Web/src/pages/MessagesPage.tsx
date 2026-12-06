import React from 'react';
import { RefreshCw, RotateCcw, Send, X, XCircle } from 'lucide-react';
import { api, type OutboxMessage, type OutboxState } from '../api/client';
import { formatDateTime, formatNumber, getTranslations, type Language } from '../i18n/translations';

interface MessagesPageProps {
  lang: Language;
}

const STATES: OutboxState[] = ['Pending', 'Processing', 'Sent', 'Delivered', 'Undelivered', 'Failed', 'Canceled'];

export function MessagesPage({ lang }: MessagesPageProps) {
  const t = getTranslations(lang);
  const [items, setItems] = React.useState<OutboxMessage[]>([]);
  const [totalCount, setTotalCount] = React.useState(0);
  const [page, setPage] = React.useState(1);
  const pageSize = 25;

  const [stateFilter, setStateFilter] = React.useState<OutboxState | ''>('');
  const [otpFilter, setOtpFilter] = React.useState<'all' | 'otp' | 'bulk'>('all');
  const [search, setSearch] = React.useState('');
  const [selectedIds, setSelectedIds] = React.useState<number[]>([]);
  const [loading, setLoading] = React.useState(false);

  const [showTestModal, setShowTestModal] = React.useState(false);
  const [testPhone, setTestPhone] = React.useState('');
  const [testText, setTestText] = React.useState('تست سرویس نیک‌اس‌ام‌اس کانکتور');
  const [testSender, setTestSender] = React.useState('');
  const [testIsOtp, setTestIsOtp] = React.useState(false);
  const [testMode, setTestMode] = React.useState<'outbox' | 'direct'>('outbox');
  const [testFeedback, setTestFeedback] = React.useState('');
  const [testBusy, setTestBusy] = React.useState(false);

  const loadMessages = React.useCallback(async () => {
    setLoading(true);
    try {
      const res = await api.messages({
        state: stateFilter,
        isOtp: otpFilter === 'all' ? null : otpFilter === 'otp',
        search: search.trim() || undefined,
        page,
        pageSize
      });
      setItems(res.items);
      setTotalCount(res.totalCount);
      setSelectedIds([]);
    } finally {
      setLoading(false);
    }
  }, [stateFilter, otpFilter, search, page]);

  React.useEffect(() => {
    void loadMessages();
  }, [loadMessages]);

  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));

  const toggleAll = () => {
    if (selectedIds.length === items.length) {
      setSelectedIds([]);
    } else {
      setSelectedIds(items.map((i) => i.id));
    }
  };

  const toggleOne = (id: number) => {
    setSelectedIds((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));
  };

  const handleRetry = async (ids?: number[]) => {
    await api.retryMessages(ids);
    await loadMessages();
  };

  const handleCancel = async (ids?: number[]) => {
    await api.cancelMessages(ids);
    await loadMessages();
  };

  const handleSendTest = async (e: React.FormEvent) => {
    e.preventDefault();
    setTestBusy(true);
    setTestFeedback('');
    try {
      const res = await api.sendTestSms({
        recipientPhone: testPhone,
        messageText: testText,
        senderNumber: testSender || undefined,
        isOtp: testIsOtp,
        mode: testMode
      });
      if (res.accepted) {
        setTestFeedback(
          res.mode === 'outbox'
            ? `OK (outbox id = ${res.outboxId})`
            : `OK (op = ${res.operationId}, msgId = ${res.messageId})`
        );
        await loadMessages();
      } else {
        setTestFeedback(res.errorMessage || 'Failed');
      }
    } catch (err) {
      setTestFeedback(err instanceof Error ? err.message : 'Failed');
    } finally {
      setTestBusy(false);
    }
  };

  const stateBadge = (st: OutboxState) => {
    switch (st) {
      case 'Delivered':
        return 'bg-emerald-100 text-emerald-800 dark:bg-emerald-950 dark:text-emerald-300';
      case 'Sent':
        return 'bg-sky-100 text-sky-800 dark:bg-sky-950 dark:text-sky-300';
      case 'Pending':
      case 'Processing':
        return 'bg-sky-50 text-[#0284c7] dark:bg-sky-950/60 dark:text-[#38bdf8]';
      case 'Undelivered':
        return 'bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300';
      case 'Failed':
        return 'bg-rose-100 text-rose-800 dark:bg-rose-950 dark:text-rose-300';
      default:
        return 'bg-slate-200 text-slate-700 dark:bg-slate-800 dark:text-slate-300';
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-base font-bold">{t.messages.title}</h2>
        <div className="flex flex-wrap gap-2">
          <button
            onClick={() => setShowTestModal(true)}
            className="inline-flex items-center gap-1.5 px-3 py-2 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-xs font-semibold cursor-pointer"
          >
            <Send className="h-3.5 w-3.5" />
            <span>{t.messages.sendTestBtn}</span>
          </button>
          <button
            onClick={() => handleRetry()}
            className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl border border-amber-500 text-amber-600 dark:text-amber-400 text-xs font-semibold cursor-pointer"
          >
            <RotateCcw className="h-3.5 w-3.5" />
            <span>{t.messages.retryAllFailed}</span>
          </button>
          {selectedIds.length > 0 && (
            <>
              <button
                onClick={() => handleRetry(selectedIds)}
                className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl bg-amber-500 text-white text-xs font-semibold cursor-pointer"
              >
                <RotateCcw className="h-3.5 w-3.5" />
                <span>{t.messages.retrySelected} ({selectedIds.length})</span>
              </button>
              <button
                onClick={() => handleCancel(selectedIds)}
                className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl bg-rose-600 text-white text-xs font-semibold cursor-pointer"
              >
                <XCircle className="h-3.5 w-3.5" />
                <span>{t.messages.cancelSelected} ({selectedIds.length})</span>
              </button>
            </>
          )}
        </div>
      </div>

      {/* Filters */}
      <div className="bg-white dark:bg-slate-900 p-3.5 rounded-md border border-[#e2e8f0] dark:border-slate-800 flex flex-wrap gap-2.5 items-center">
        <input
          type="text"
          value={search}
          onChange={(e) => {
            setPage(1);
            setSearch(e.target.value);
          }}
          placeholder={t.common.search}
          className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs w-60"
        />

        <select
          value={stateFilter}
          onChange={(e) => {
            setPage(1);
            setStateFilter(e.target.value as OutboxState | '');
          }}
          className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
        >
          <option value="">{t.messages.stateFilter}: {t.common.all}</option>
          {STATES.map((st) => (
            <option key={st} value={st}>{t.messages.states[st]}</option>
          ))}
        </select>

        <select
          value={otpFilter}
          onChange={(e) => {
            setPage(1);
            setOtpFilter(e.target.value as 'all' | 'otp' | 'bulk');
          }}
          className="px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-xs"
        >
          <option value="all">{t.messages.typeFilter}: {t.common.all}</option>
          <option value="otp">{t.messages.otpOnly}</option>
          <option value="bulk">{t.messages.bulkOnly}</option>
        </select>

        <button
          onClick={loadMessages}
          disabled={loading}
          className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-xs cursor-pointer"
        >
          <RefreshCw className={`h-3.5 w-3.5 ${loading ? 'animate-spin' : ''}`} />
          <span>{t.common.refresh}</span>
        </button>
      </div>

      {/* Table */}
      <div className="bg-white dark:bg-slate-900 rounded-md border border-[#e2e8f0] dark:border-slate-800 overflow-hidden">
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead className="bg-[#f4f5f7] dark:bg-slate-950 border-b border-[#e2e8f0] dark:border-slate-800 text-slate-600 dark:text-slate-400">
              <tr>
                <th className="p-3 text-start">
                  <input type="checkbox" checked={items.length > 0 && selectedIds.length === items.length} onChange={toggleAll} />
                </th>
                <th className="p-3 text-start">{t.messages.id}</th>
                <th className="p-3 text-start">{t.messages.phone}</th>
                <th className="p-3 text-start">{t.messages.message}</th>
                <th className="p-3 text-start">{t.messages.type}</th>
                <th className="p-3 text-start">{t.messages.state}</th>
                <th className="p-3 text-start">{t.messages.delivery}</th>
                <th className="p-3 text-start">{t.messages.refId}</th>
                <th className="p-3 text-start">{t.messages.createdAt}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 dark:divide-slate-800">
              {items.length === 0 ? (
                <tr>
                  <td colSpan={9} className="p-8 text-center text-slate-400">
                    {t.messages.noRows}
                  </td>
                </tr>
              ) : (
                items.map((row) => (
                  <tr key={row.id} className="hover:bg-slate-50/70 dark:hover:bg-slate-800/40">
                    <td className="p-3">
                      <input type="checkbox" checked={selectedIds.includes(row.id)} onChange={() => toggleOne(row.id)} />
                    </td>
                    <td className="p-3 font-mono">{row.id}</td>
                    <td className="p-3 font-mono" dir="ltr">{row.recipientPhone}</td>
                    <td className="p-3 max-w-xs truncate" title={row.messageText}>{row.messageText}</td>
                    <td className="p-3">
                      <span className={`px-2 py-0.5 rounded font-semibold ${row.isOtp ? 'bg-purple-100 text-purple-800 dark:bg-purple-950 dark:text-purple-300' : 'bg-slate-100 text-slate-700 dark:bg-slate-800 dark:text-slate-300'}`}>
                        {row.isOtp ? 'OTP' : 'Bulk'}
                      </span>
                    </td>
                    <td className="p-3">
                      <span className={`px-2 py-0.5 rounded-full font-semibold ${stateBadge(row.state)}`}>
                        {t.messages.states[row.state]}
                      </span>
                    </td>
                    <td className="p-3">
                      {row.deliveryStatusText
                        ? `${row.deliveryStatusText} (${row.deliveryStatusCode})`
                        : row.errorMessage
                        ? <span className="text-rose-600 dark:text-rose-400">{row.errorMessage}</span>
                        : '—'}
                    </td>
                    <td className="p-3 font-mono">{row.clientRefId || '—'}</td>
                    <td className="p-3 whitespace-nowrap">{formatDateTime(row.createdAt, lang)}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>

        <div className="px-4 py-3 border-t border-slate-200 dark:border-slate-800 flex items-center justify-between text-xs">
          <span>
            {t.messages.page} {formatNumber(page, lang)} {t.messages.of} {formatNumber(totalPages, lang)} ({formatNumber(totalCount, lang)})
          </span>
          <div className="flex gap-2">
            <button
              disabled={page <= 1}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
              className="px-3 py-1 rounded-lg border border-slate-300 dark:border-slate-700 disabled:opacity-40 cursor-pointer"
            >
              {t.messages.prev}
            </button>
            <button
              disabled={page >= totalPages}
              onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
              className="px-3 py-1 rounded-lg border border-slate-300 dark:border-slate-700 disabled:opacity-40 cursor-pointer"
            >
              {t.messages.next}
            </button>
          </div>
        </div>
      </div>

      {/* Test SMS Modal */}
      {showTestModal && (
        <div className="fixed inset-0 z-50 bg-black/50 flex items-center justify-center p-4">
          <div className="w-full max-w-lg bg-white dark:bg-slate-900 rounded-2xl border border-slate-200 dark:border-slate-800 p-6 shadow-xl">
            <div className="flex items-center justify-between mb-4">
              <h3 className="font-bold text-base">{t.messages.testModalTitle}</h3>
              <button onClick={() => setShowTestModal(false)} className="p-1 rounded-lg hover:bg-slate-100 dark:hover:bg-slate-800 cursor-pointer">
                <X className="h-4 w-4" />
              </button>
            </div>

            <form onSubmit={handleSendTest} className="space-y-3">
              <div>
                <label className="block text-xs font-medium mb-1">{t.messages.testPhone}</label>
                <input
                  type="text"
                  dir="ltr"
                  value={testPhone}
                  onChange={(e) => setTestPhone(e.target.value)}
                  required
                  className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                />
              </div>

              <div>
                <label className="block text-xs font-medium mb-1">{t.messages.testSender}</label>
                <input
                  type="text"
                  dir="ltr"
                  value={testSender}
                  onChange={(e) => setTestSender(e.target.value)}
                  className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm font-mono"
                />
              </div>

              <div>
                <label className="block text-xs font-medium mb-1">{t.messages.testText}</label>
                <textarea
                  rows={3}
                  value={testText}
                  onChange={(e) => setTestText(e.target.value)}
                  required
                  className="w-full px-3 py-2 rounded-xl border border-slate-300 dark:border-slate-700 bg-white dark:bg-slate-950 text-sm"
                />
              </div>

              <div className="flex flex-wrap gap-4 text-xs">
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="checkbox" checked={testIsOtp} onChange={(e) => setTestIsOtp(e.target.checked)} />
                  <span>{t.messages.testIsOtp}</span>
                </label>
              </div>

              <div className="space-y-1 text-xs">
                <div className="font-medium">{t.messages.testMode}</div>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="radio" checked={testMode === 'outbox'} onChange={() => setTestMode('outbox')} />
                  <span>{t.messages.modeOutbox}</span>
                </label>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input type="radio" checked={testMode === 'direct'} onChange={() => setTestMode('direct')} />
                  <span>{t.messages.modeDirect}</span>
                </label>
              </div>

              {testFeedback && (
                <div className="p-2.5 rounded-xl bg-slate-100 dark:bg-slate-800 text-xs font-mono">{testFeedback}</div>
              )}

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setShowTestModal(false)}
                  className="px-4 py-2 rounded-xl border border-slate-300 dark:border-slate-700 text-xs cursor-pointer"
                >
                  {t.common.close}
                </button>
                <button
                  type="submit"
                  disabled={testBusy}
                  className="px-4 py-2 rounded bg-[#00a8e8] hover:bg-[#0284c7] text-white text-xs font-semibold disabled:opacity-50 cursor-pointer"
                >
                  {testBusy ? t.common.loading : t.messages.sendNow}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
