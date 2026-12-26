export type DatabaseEngine = 'SqlServer' | 'PostgreSql' | 'MySql' | 'Oracle' | 'Sqlite';
export type WorkerLane = 'Otp' | 'Bulk' | 'Delivery' | 'Recovery';
export type WorkerRunState = 'Stopped' | 'Running' | 'Paused' | 'Draining' | 'AutoPaused';
export type OutboxState = 'Pending' | 'Processing' | 'Sent' | 'Delivered' | 'Undelivered' | 'Failed' | 'Canceled';
export type NikSmsRateCategory = 'Single' | 'Otp' | 'Group' | 'Ptp' | 'Inquiry';

export interface AuthStatusResponse {
  isAuthenticated: boolean;
  hasAdminPassword: boolean;
  isSetupCompleted: boolean;
  uiLanguage: 'fa' | 'en';
}

export interface WorkerSettings {
  groupBatchSize: number;
  ptpBatchSize: number;
  statusBatchSize: number;
  singleRps: number;
  otpRps: number;
  groupRps: number;
  ptpRps: number;
  inquiryRps: number;
  leaseSeconds: number;
  deliveryInitialDelaySeconds: number;
  deliveryMaxTtlHours: number;
}

export interface TestNikSmsResponse {
  success: boolean;
  creditBalance?: number | null;
  currency?: number | null;
  expiresAt?: string | null;
  errorCode?: string | null;
  errorMessage?: string | null;
}

export interface TestDbResponse {
  connection: {
    success: boolean;
    latencyMs: number;
    serverVersion?: string | null;
    errorMessage?: string | null;
  };
  permissions?: {
    tableExists: boolean;
    canSelect: boolean;
    canUpdate: boolean;
    isReadyForRuntime: boolean;
    errorMessage?: string | null;
  } | null;
}

export interface DbaScriptBundle {
  engine: DatabaseEngine;
  qualifiedTable: string;
  createTableSql: string;
  leastPrivilegeGrantSql: string;
}

export interface CircuitBreakerState {
  isOpen: boolean;
  kind: string;
  reasonCode: string;
  reasonFa: string;
  reasonEn: string;
  canAutoRecoverByCreditCheck: boolean;
  canAutoRecoverByExpiryCheck: boolean;
  trippedAtUtc?: string | null;
}

export interface WorkerLaneSnapshot {
  lane: WorkerLane;
  state: WorkerRunState;
  inFlightCount: number;
  note?: string | null;
}

export interface RateCategorySnapshot {
  category: NikSmsRateCategory;
  configuredRps: number;
  effectiveRps: number;
  cooldownUntilUtc?: string | null;
}

export interface RuntimeMetricsSnapshot {
  totalSmsSent: number;
  totalDelivered: number;
  totalFailed: number;
  totalApiRequests: number;
  smsSentLastMinute: number;
  apiRequestsLastMinute: number;
  lastKnownCredit?: number | null;
  lastKnownExpireDateUtc?: string | null;
  lastPanelCheckUtc?: string | null;
}

export interface OutboxQueueStats {
  pendingOtp: number;
  pendingBulk: number;
  totalPending: number;
  processing: number;
  sent: number;
  delivered: number;
  undelivered: number;
  failed: number;
  canceled: number;
}

export interface DashboardResponse {
  isSetupCompleted: boolean;
  uiLanguage: 'fa' | 'en';
  engine: DatabaseEngine;
  qualifiedTable: string;
  circuitBreaker: CircuitBreakerState;
  lanes: WorkerLaneSnapshot[];
  rateLimits: Record<NikSmsRateCategory, RateCategorySnapshot>;
  metrics: RuntimeMetricsSnapshot;
  queueStats?: OutboxQueueStats | null;
}

export interface OutboxMessage {
  id: number;
  recipientPhone: string;
  messageText: string;
  senderNumber?: string | null;
  isOtp: boolean;
  priority: number;
  scheduledAt?: string | null;
  clientRefId?: string | null;
  createdAt: string;
  state: OutboxState;
  nikSmsMessageId?: string | null;
  nikSmsOperationId?: string | null;
  deliveryStatusCode?: number | null;
  deliveryStatusText?: string | null;
  retryCount: number;
  nextRetryAt?: string | null;
  nextDeliveryCheckAt?: string | null;
  sentAt?: string | null;
  deliveredAt?: string | null;
  errorCode?: string | null;
  errorMessage?: string | null;
}

export interface OutboxPageResult {
  items: OutboxMessage[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface SqlTransparencySnapshot {
  engine: DatabaseEngine;
  qualifiedTable: string;
  queries: Record<string, string>;
}

export interface RedactedSettingsResponse {
  isSetupCompleted: boolean;
  uiLanguage: 'fa' | 'en';
  adminUsername: string;
  apiBaseUrl: string;
  hasApiKey: boolean;
  maskedApiKey: string;
  defaultSenderNumber: string;
  omitSenderNumberWhenEmpty: boolean;
  engine: DatabaseEngine;
  hasConnectionString: boolean;
  schemaName: string;
  tableName: string;
  workers: WorkerSettings;
}

export interface RecoveryOptionsResponse {
  fileRecoveryAvailable: boolean;
  otpAvailable: boolean;
  maskedPhone?: string | null;
}

export interface RecoveryRequestResponse {
  success: boolean;
  method: string;
  recoveryFilePath?: string | null;
  maskedPhone?: string | null;
  expiresInSeconds: number;
  errorMessage?: string | null;
}

export interface UpdateCheckResponse {
  currentVersion: string;
  latestVersion?: string | null;
  updateAvailable: boolean;
  canAutoUpdate: boolean;
  runtimeMode: string;
  runtimeIdentifier?: string | null;
  releaseNotesUrl?: string | null;
  errorMessage?: string | null;
}

export interface UpdateApplyResponse {
  started: boolean;
  targetVersion: string;
  message: string;
}

export interface LogEntry {
  sequence: number;
  timestampUtc: string;
  level: string;
  category: string;
  message: string;
  exception?: string | null;
}

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    public readonly retryAfterSeconds?: number
  ) {
    super(message);
  }
}

async function requestJson<T>(url: string, init?: RequestInit): Promise<T> {
  const res = await fetch(url, {
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      ...(init?.headers ?? {})
    },
    ...init
  });

  if (!res.ok) {
    let msg = `HTTP ${res.status}`;
    let retryAfter: number | undefined;
    try {
      const data = await res.json();
      if (data?.error) msg = String(data.error);
      if (typeof data?.retryAfterSeconds === 'number') retryAfter = data.retryAfterSeconds;
    } catch {
      // ignore non-json error body
    }
    throw new ApiError(res.status, msg, retryAfter);
  }

  return (await res.json()) as T;
}

export const api = {
  authStatus: () => requestJson<AuthStatusResponse>('/api/auth/status'),
  login: (password: string) =>
    requestJson<AuthStatusResponse>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ password })
    }),
  logout: () => requestJson<{ success: boolean }>('/api/auth/logout', { method: 'POST' }),
  changePassword: (currentPassword: string, newPassword: string) =>
    requestJson<{ success: boolean }>('/api/auth/change-password', {
      method: 'POST',
      body: JSON.stringify({ currentPassword, newPassword })
    }),
  recoveryOptions: () => requestJson<RecoveryOptionsResponse>('/api/auth/recovery/options'),
  requestRecoveryCode: (method: 'file' | 'otp') =>
    requestJson<RecoveryRequestResponse>('/api/auth/recovery/request', {
      method: 'POST',
      body: JSON.stringify({ method })
    }),
  confirmRecoveryReset: (method: 'file' | 'otp', code: string, newPassword: string) =>
    requestJson<{ success: boolean }>('/api/auth/recovery/confirm', {
      method: 'POST',
      body: JSON.stringify({ method, code, newPassword })
    }),

  initAdmin: (password: string, uiLanguage: 'fa' | 'en', adminUsername?: string) =>
    requestJson<AuthStatusResponse>('/api/setup/init-admin', {
      method: 'POST',
      body: JSON.stringify({ password, uiLanguage, adminUsername: adminUsername || undefined })
    }),
  testNikSms: (apiBaseUrl: string, apiKey: string) =>
    requestJson<TestNikSmsResponse>('/api/setup/test-niksms', {
      method: 'POST',
      body: JSON.stringify({ apiBaseUrl, apiKey })
    }),
  dbaScripts: (payload: {
    engine: DatabaseEngine;
    schemaName?: string;
    tableName: string;
    agentUsername?: string;
  }) =>
    requestJson<DbaScriptBundle>('/api/setup/dba-scripts', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),
  testDb: (payload: {
    engine: DatabaseEngine;
    connectionString: string;
    schemaName?: string;
    tableName: string;
  }) =>
    requestJson<TestDbResponse>('/api/setup/test-db', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),
  createTable: (payload: {
    engine: DatabaseEngine;
    connectionString: string;
    schemaName?: string;
    tableName: string;
  }) =>
    requestJson<TestDbResponse['permissions']>('/api/setup/create-table', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),
  completeSetup: (payload: {
    uiLanguage: 'fa' | 'en';
    apiBaseUrl: string;
    apiKey: string;
    defaultSenderNumber: string;
    omitSenderNumberWhenEmpty: boolean;
    engine: DatabaseEngine;
    connectionString: string;
    schemaName: string;
    tableName: string;
  }) =>
    requestJson<RedactedSettingsResponse>('/api/setup/complete', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),

  dashboard: () => requestJson<DashboardResponse>('/api/admin/dashboard'),
  workerAction: (action: 'start' | 'pause' | 'resume' | 'stop', lane?: WorkerLane) =>
    requestJson<{ lanes: WorkerLaneSnapshot[] }>(`/api/admin/workers/${action}`, {
      method: 'POST',
      body: JSON.stringify(lane ? { lane } : {})
    }),
  resetBreaker: () =>
    requestJson<{ circuitBreaker: CircuitBreakerState; lanes: WorkerLaneSnapshot[] }>(
      '/api/admin/circuit-breaker/reset',
      { method: 'POST' }
    ),

  messages: (params: {
    state?: OutboxState | '';
    isOtp?: boolean | null;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => {
    const qs = new URLSearchParams();
    if (params.state) qs.set('state', params.state);
    if (params.isOtp !== null && params.isOtp !== undefined) qs.set('isOtp', String(params.isOtp));
    if (params.search) qs.set('search', params.search);
    qs.set('page', String(params.page ?? 1));
    qs.set('pageSize', String(params.pageSize ?? 25));
    return requestJson<OutboxPageResult>(`/api/admin/messages?${qs.toString()}`);
  },
  retryMessages: (ids?: number[]) =>
    requestJson<{ affected: number }>('/api/admin/messages/retry', {
      method: 'POST',
      body: JSON.stringify({ ids: ids && ids.length > 0 ? ids : null })
    }),
  cancelMessages: (ids?: number[]) =>
    requestJson<{ affected: number }>('/api/admin/messages/cancel', {
      method: 'POST',
      body: JSON.stringify({ ids: ids && ids.length > 0 ? ids : null })
    }),
  sendTestSms: (payload: {
    recipientPhone: string;
    messageText: string;
    senderNumber?: string;
    isOtp: boolean;
    mode: 'outbox' | 'direct';
  }) =>
    requestJson<{
      accepted: boolean;
      mode: string;
      outboxId?: number | null;
      operationId?: string | null;
      messageId?: string | null;
      errorMessage?: string | null;
    }>('/api/admin/messages/test-sms', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),

  sqlTransparency: () => requestJson<SqlTransparencySnapshot>('/api/admin/sql-transparency'),
  getSettings: () => requestJson<RedactedSettingsResponse>('/api/admin/settings'),
  updateSettings: (payload: Record<string, unknown>) =>
    requestJson<RedactedSettingsResponse>('/api/admin/settings', {
      method: 'PUT',
      body: JSON.stringify(payload)
    }),
  getLogs: (maxCount = 200, minLevel = 'Information') =>
    requestJson<LogEntry[]>(`/api/admin/logs?maxCount=${maxCount}&minLevel=${encodeURIComponent(minLevel)}`),
  checkUpdate: () => requestJson<UpdateCheckResponse>('/api/admin/update/check'),
  applyUpdate: () => requestJson<UpdateApplyResponse>('/api/admin/update/apply', { method: 'POST' })
};
