# Graph Report - .  (2026-12-14)

## Corpus Check
- 133 files · ~62,758 words
- Verdict: corpus is large enough that graph structure adds value.

## Summary
- 1203 nodes · 2095 edges · 63 communities (48 shown, 15 thin omitted)
- Extraction: 100% EXTRACTED · 0% INFERRED · 0% AMBIGUOUS · INFERRED: 5 edges (avg confidence: 0.8)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- [[_COMMUNITY_Community 0|Community 0]]
- [[_COMMUNITY_Community 1|Community 1]]
- [[_COMMUNITY_Community 2|Community 2]]
- [[_COMMUNITY_Community 3|Community 3]]
- [[_COMMUNITY_Community 4|Community 4]]
- [[_COMMUNITY_Community 5|Community 5]]
- [[_COMMUNITY_Community 6|Community 6]]
- [[_COMMUNITY_Community 7|Community 7]]
- [[_COMMUNITY_Community 8|Community 8]]
- [[_COMMUNITY_Community 9|Community 9]]
- [[_COMMUNITY_Community 10|Community 10]]
- [[_COMMUNITY_Community 11|Community 11]]
- [[_COMMUNITY_Community 12|Community 12]]
- [[_COMMUNITY_Community 13|Community 13]]
- [[_COMMUNITY_Community 14|Community 14]]
- [[_COMMUNITY_Community 15|Community 15]]
- [[_COMMUNITY_Community 16|Community 16]]
- [[_COMMUNITY_Community 17|Community 17]]
- [[_COMMUNITY_Community 18|Community 18]]
- [[_COMMUNITY_Community 19|Community 19]]
- [[_COMMUNITY_Community 20|Community 20]]
- [[_COMMUNITY_Community 21|Community 21]]
- [[_COMMUNITY_Community 22|Community 22]]
- [[_COMMUNITY_Community 23|Community 23]]
- [[_COMMUNITY_Community 24|Community 24]]
- [[_COMMUNITY_Community 25|Community 25]]
- [[_COMMUNITY_Community 26|Community 26]]
- [[_COMMUNITY_Community 27|Community 27]]
- [[_COMMUNITY_Community 28|Community 28]]
- [[_COMMUNITY_Community 29|Community 29]]
- [[_COMMUNITY_Community 30|Community 30]]
- [[_COMMUNITY_Community 31|Community 31]]
- [[_COMMUNITY_Community 32|Community 32]]
- [[_COMMUNITY_Community 33|Community 33]]
- [[_COMMUNITY_Community 34|Community 34]]
- [[_COMMUNITY_Community 35|Community 35]]
- [[_COMMUNITY_Community 36|Community 36]]
- [[_COMMUNITY_Community 37|Community 37]]
- [[_COMMUNITY_Community 38|Community 38]]
- [[_COMMUNITY_Community 39|Community 39]]
- [[_COMMUNITY_Community 40|Community 40]]
- [[_COMMUNITY_Community 41|Community 41]]
- [[_COMMUNITY_Community 42|Community 42]]
- [[_COMMUNITY_Community 43|Community 43]]
- [[_COMMUNITY_Community 44|Community 44]]
- [[_COMMUNITY_Community 45|Community 45]]
- [[_COMMUNITY_Community 46|Community 46]]
- [[_COMMUNITY_Community 47|Community 47]]
- [[_COMMUNITY_Community 48|Community 48]]
- [[_COMMUNITY_Community 49|Community 49]]
- [[_COMMUNITY_Community 50|Community 50]]
- [[_COMMUNITY_Community 51|Community 51]]
- [[_COMMUNITY_Community 52|Community 52]]
- [[_COMMUNITY_Community 53|Community 53]]
- [[_COMMUNITY_Community 54|Community 54]]
- [[_COMMUNITY_Community 55|Community 55]]
- [[_COMMUNITY_Community 56|Community 56]]

## God Nodes (most connected - your core abstractions)
1. `NikSmsApiResult` - 49 edges
2. `DbDialectBase` - 40 edges
3. `IDbDialect` - 32 edges
4. `OutboxRepository` - 32 edges
5. `NikSmsSendResult` - 28 edges
6. `IOutboxRepository` - 26 edges
7. `WorkerOrchestrator` - 26 edges
8. `NikSmsApiClient` - 20 edges
9. `AdminSessionService` - 18 edges
10. `RuntimeMetricsTracker` - 18 edges

## Surprising Connections (you probably didn't know these)
- `ConcurrencyAndLoadTests` --references--> `OutboxRepository`  [EXTRACTED]
  tests/NikSms.Connector.Tests/ConcurrencyAndLoadTests.cs → src/NikSms.Connector.Data/Repositories/OutboxRepository.cs
- `EndToEndPipelineTests` --references--> `OutboxRepository`  [EXTRACTED]
  tests/NikSms.Connector.Tests/EndToEndPipelineTests.cs → src/NikSms.Connector.Data/Repositories/OutboxRepository.cs
- `SqliteOutboxRepositoryTests` --references--> `OutboxRepository`  [EXTRACTED]
  tests/NikSms.Connector.Tests/SqliteOutboxRepositoryTests.cs → src/NikSms.Connector.Data/Repositories/OutboxRepository.cs
- `WorkerProcessorsIntegrationTests` --references--> `OutboxRepository`  [EXTRACTED]
  tests/NikSms.Connector.Tests/WorkerProcessorsIntegrationTests.cs → src/NikSms.Connector.Data/Repositories/OutboxRepository.cs
- `ConcurrencyAndLoadTests` --references--> `RuntimeContextSnapshot`  [EXTRACTED]
  tests/NikSms.Connector.Tests/ConcurrencyAndLoadTests.cs → src/NikSms.Connector.Host/Workers/Orchestration/ConnectorRuntimeContext.cs

## Import Cycles
- None detected.

## Communities (63 total, 15 thin omitted)

### Community 0 - "Community 0"
Cohesion: 0.07
Nodes (43): HttpClient, CancellationToken, IReadOnlyList, Task, INikSmsApiClient, CancellationToken, HttpResponseMessage, IReadOnlyList (+35 more)

### Community 1 - "Community 1"
Cohesion: 0.07
Nodes (31): OutboxMessage, CountSql, PageSql, CancellationToken, DateTime, IEnumerable, IReadOnlyList, Task (+23 more)

### Community 2 - "Community 2"
Cohesion: 0.06
Nodes (56): Program, api, ApiError, AuthStatusResponse, CircuitBreakerState, DashboardResponse, DatabaseEngine, DbaScriptBundle (+48 more)

### Community 3 - "Community 3"
Cohesion: 0.08
Nodes (25): IResult, WorkerLane, WorkerRunState, CancellationToken, Func, HttpContext, HttpRequest, IEndpointRouteBuilder (+17 more)

### Community 4 - "Community 4"
Cohesion: 0.04
Nodes (36): Am, av, Bf, bv, cv, De, dv, ev (+28 more)

### Community 5 - "Community 5"
Cohesion: 0.05
Nodes (30): BackgroundService, ConnectorWorkersHostedService, CancellationToken, Func, string, Task, TimeSpan, ConnectorRuntimeContext (+22 more)

### Community 6 - "Community 6"
Cohesion: 0.06
Nodes (30): bool, EventId, Exception, ILoggerProvider, ConnectorLogger, ConnectorLoggerProvider, ConcurrentDictionary, Func (+22 more)

### Community 7 - "Community 7"
Cohesion: 0.06
Nodes (21): IDisposable, AdminApiIntegrationTests, Fact, JsonSerializerOptions, string, WebApplicationFactory, Fact, string (+13 more)

### Community 8 - "Community 8"
Cohesion: 0.06
Nodes (26): byte, AesGcmSecretProtector, int, string, ISecretProtector, AuthStatusResponse, ChangePasswordRequest, CompleteSetupRequest (+18 more)

### Community 9 - "Community 9"
Cohesion: 0.07
Nodes (17): DatabaseEngine, DbDialectFactory, IOutboxRepositoryFactory, OutboxRepositoryFactory, Fact, GeneratedRegex, InlineData, JsonSerializerOptions (+9 more)

### Community 10 - "Community 10"
Cohesion: 0.08
Nodes (19): AdaptiveRateLimiterAndCircuitBreakerTests, AdjustableTimeProvider, DateTimeOffset, Fact, Task, TimeSpan, AdjustableClock, ConcurrencyAndLoadTests (+11 more)

### Community 11 - "Community 11"
Cohesion: 0.07
Nodes (26): coverlet.collector (6.0.2), Dapper (2.1.66), Microsoft.AspNetCore.Mvc.Testing (9.0.5), Microsoft.Data.SqlClient (6.0.2), Microsoft.Data.Sqlite (9.0.5), Microsoft.Extensions.FileProviders.Embedded (9.0.5), Microsoft.Extensions.Hosting.Systemd (9.0.5), Microsoft.Extensions.Hosting.WindowsServices (9.0.5) (+18 more)

### Community 12 - "Community 12"
Cohesion: 0.10
Nodes (18): WorkerSettings, NikSmsRateCategory, AdaptiveRateLimiter, CategoryBucket, CancellationToken, DateTimeOffset, Dictionary, int (+10 more)

### Community 13 - "Community 13"
Cohesion: 0.09
Nodes (19): T, RawCallResult, WireAuthResult, WireOperationResult, WirePanelRequest, WireSendResponse, WireSendResult, WireStatusResponse (+11 more)

### Community 14 - "Community 14"
Cohesion: 0.11
Nodes (19): decimal, Queue, ValidatedOutboxItem, DateTime, DateTimeOffset, Lock, long, TimeProvider (+11 more)

### Community 15 - "Community 15"
Cohesion: 0.06
Nodes (4): DbConnection, IReadOnlyDictionary, IReadOnlyList, IDbDialect

### Community 16 - "Community 16"
Cohesion: 0.12
Nodes (3): IReadOnlyDictionary, string, DbDialectBase

### Community 17 - "Community 17"
Cohesion: 0.09
Nodes (12): HttpResponse, AdminSessionService, ConcurrentDictionary, DateTimeOffset, HttpContext, HttpRequest, int, Lock (+4 more)

### Community 18 - "Community 18"
Cohesion: 0.18
Nodes (12): CancellationToken, Func, Task, IConfigStore, CancellationToken, Func, JsonSerializerOptions, SemaphoreSlim (+4 more)

### Community 19 - "Community 19"
Cohesion: 0.09
Nodes (22): dependencies, @fontsource/inter, @fontsource/vazirmatn, lucide-react, react, react-dom, devDependencies, tailwindcss (+14 more)

### Community 20 - "Community 20"
Cohesion: 0.19
Nodes (12): AdjustableClock, CancellationToken, DateTimeOffset, Fact, HttpRequestMessage, HttpResponseMessage, HttpStatusCode, string (+4 more)

### Community 21 - "Community 21"
Cohesion: 0.11
Nodes (12): DatabaseSettings, NikSmsSettings, CoalescedSendPlan, IEnumerable, GroupBatch, InvalidOutboxItem, PtpBatch, SingleItem (+4 more)

### Community 22 - "Community 22"
Cohesion: 0.11
Nodes (8): DbCommand, IsolationLevel, BindByNameOracleConnection, CancellationToken, DbConnection, DbTransaction, Task, ValueTask

### Community 23 - "Community 23"
Cohesion: 0.11
Nodes (17): compilerOptions, allowImportingTsExtensions, isolatedModules, jsx, lib, module, moduleDetection, moduleResolution (+9 more)

### Community 24 - "Community 24"
Cohesion: 0.20
Nodes (10): HttpMessageHandler, CancellationToken, Fact, HttpRequestMessage, HttpResponseMessage, HttpStatusCode, string, Task (+2 more)

### Community 25 - "Community 25"
Cohesion: 0.13
Nodes (15): ASPNETCORE_ENVIRONMENT, applicationUrl, commandName, dotnetRunMessages, environmentVariables, launchBrowser, applicationUrl, commandName (+7 more)

### Community 26 - "Community 26"
Cohesion: 0.19
Nodes (3): DbConnection, IReadOnlyList, SqlServerDialect

### Community 28 - "Community 28"
Cohesion: 0.15
Nodes (3): DbConnection, IReadOnlyList, SqliteDialect

### Community 29 - "Community 29"
Cohesion: 0.18
Nodes (14): _b(), Cb(), Db(), Em, f(), kf(), M, Mb() (+6 more)

### Community 30 - "Community 30"
Cohesion: 0.20
Nodes (3): DbConnection, IReadOnlyList, MySqlDialect

### Community 31 - "Community 31"
Cohesion: 0.24
Nodes (3): DbConnection, IReadOnlyList, PostgreSqlDialect

### Community 32 - "Community 32"
Cohesion: 0.21
Nodes (12): ea(), fl(), fv, iv, Ji(), jv, qv, ta() (+4 more)

### Community 33 - "Community 33"
Cohesion: 0.42
Nodes (4): GeneratedRegex, Regex, string, SecretRedactor

### Community 34 - "Community 34"
Cohesion: 0.31
Nodes (4): GeneratedRegex, Regex, string, SqlIdentifierGuard

### Community 35 - "Community 35"
Cohesion: 0.31
Nodes (4): Fact, InlineData, Theory, DeliveryStatusTests

### Community 36 - "Community 36"
Cohesion: 0.32
Nodes (4): Fact, InlineData, Theory, PhoneNumberValidatorTests

### Community 37 - "Community 37"
Cohesion: 0.32
Nodes (4): Fact, InlineData, Theory, SqlIdentifierGuardTests

### Community 38 - "Community 38"
Cohesion: 0.29
Nodes (5): EndpointFilterDelegate, EndpointFilterInvocationContext, IEndpointFilter, AdminAuthEndpointFilter, ValueTask

### Community 39 - "Community 39"
Cohesion: 0.33
Nodes (3): FrozenDictionary, NikSmsDeliveryStatus, NikSmsDeliveryStatusInfo

### Community 40 - "Community 40"
Cohesion: 0.33
Nodes (3): int, string, PasswordHasher

### Community 42 - "Community 42"
Cohesion: 0.47
Nodes (3): Fact, Task, WorkerOrchestratorTests

### Community 43 - "Community 43"
Cohesion: 0.40
Nodes (3): IEndpointRouteBuilder, JsonSerializerOptions, MessagesAndDiagnosticsEndpoints

## Knowledge Gaps
- **152 isolated node(s):** `install-linux.sh script`, `install.sh script`, `publish.sh script`, `NikSmsDeliveryStatus`, `OutboxState` (+147 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **15 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `EndToEndPipelineTests` connect `Community 20` to `Community 1`, `Community 5`, `Community 7`?**
  _High betweenness centrality (0.164) - this node is a cross-community bridge._
- **Why does `OutboxRepository` connect `Community 1` to `Community 10`, `Community 20`, `Community 7`, `Community 15`?**
  _High betweenness centrality (0.154) - this node is a cross-community bridge._
- **Why does `IOutboxRepository` connect `Community 1` to `Community 9`, `Community 14`?**
  _High betweenness centrality (0.131) - this node is a cross-community bridge._
- **What connects `install-linux.sh script`, `install.sh script`, `publish.sh script` to the rest of the system?**
  _152 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Community 0` be split into smaller, more focused modules?**
  _Cohesion score 0.07129499766245909 - nodes in this community are weakly interconnected._
- **Should `Community 1` be split into smaller, more focused modules?**
  _Cohesion score 0.07465108730931516 - nodes in this community are weakly interconnected._
- **Should `Community 2` be split into smaller, more focused modules?**
  _Cohesion score 0.06491228070175438 - nodes in this community are weakly interconnected._