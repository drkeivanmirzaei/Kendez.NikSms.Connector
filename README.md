# NikSms Connector

**Zero-code Transactional Outbox SMS Gateway for NikSms WebService**

🌐 [فارسی (README.fa.md)](README.fa.md) · 🗄️ [DBA & Database Integration Guide](docs/DBA_GUIDE.md) · 🚀 [Deployment & Operations Guide](docs/DEPLOYMENT_AND_OPERATIONS.md)

---

## Overview

**NikSms Connector** lets any application send SMS reliably without writing HTTP or retry code. Your application inserts rows into a dedicated database outbox table (`niksms_outbox`) as part of its normal business transaction; NikSms Connector claims pending rows safely, coalesces batches, talks to the NikSms WebService API, handles rate limits and transient errors, recovers cleanly after crashes without duplicate sends, and syncs final delivery statuses back into the outbox table.

Built as a self-contained `.NET 9` single-file binary with an embedded, completely offline bilingual (`fa` / `en`) React admin panel — no external CDN, Redis, or message broker required.

---

## Key Features

- **5 Supported Databases (Dapper):** SQL Server, PostgreSQL, MySQL / MariaDB, Oracle, and SQLite.
- **Smart Batch Coalescing & Routing:**
  - `is_otp = 1` → dedicated fast **OTP** lane (`/api/v1/web-service/sms/send/otp`) so time-sensitive codes never wait behind bulk campaigns.
  - `is_otp = 0` → grouped by `(EffectiveSenderNumber, MessageText)` into **Group** (`/sms/send/group`), remaining items with same sender into **PTP** (`/sms/send/ptp`), or a single isolated item via **Single** (`/sms/send/single`).
- **Crash-Safe, Zero-Duplicate Claiming:** Uses single-statement `UPDLOCK, READPAST` / `FOR UPDATE SKIP LOCKED` CTEs on SQL Server & PostgreSQL, transactional `FOR UPDATE SKIP LOCKED` on MySQL/Oracle, and WAL-safe lease transactions on SQLite, plus crash recovery verification via `sms/status/niksms` before ever retrying an expired in-flight lease.
- **Adaptive Rate Limiting (AIMD) & Account Circuit Breaker:** Automatically lowers RPS on HTTP `429` + `Retry-After` and probes upward gently on consecutive successes; pauses send lanes on credit exhaustion / account blocks and auto-recovers when credit or panel expiration is resolved.
- **Least-Privilege Security:** Connector DB account needs only `SELECT` and `UPDATE` on `niksms_outbox`. Secrets (NikSms API Key and DB connection string) are encrypted at rest with **AES-256-GCM** (`config.json` + `master.key`), passwords use **PBKDF2-SHA256**, and live logs/diagnostics redact sensitive tokens automatically.
- **Embedded Offline Admin Panel:** Bound to `http://127.0.0.1:5080` by default with live SSE telemetry (`/api/admin/events`), SQL transparency viewer, test SMS sender, and redacted diagnostics export.

---

## Architecture at a Glance

```text
[Customer App] ──INSERT──▶ [niksms_outbox] ◀──Claim (SELECT + UPDATE)── [NikSms Connector]
                                 ▲                                             │
                                 │                                  Smart Batch Coalescer
                        Delivery Sync (2..48h)                      AIMD Rate Limiter + Breaker
                                 │                                             │
                                 └──────────── Status Updates ◀──── [NikSms WebService API]
```

---

## Quick Start

### 1. Run Published Binary Directly

1. Extract the release folder for your OS/architecture (`win-x64`, `linux-x64`, or `linux-arm64`).
2. Start the executable (`niksms-connector.exe` on Windows, `./niksms-connector` on Linux).
3. Open `http://127.0.0.1:5080` in a browser on the host.
4. Complete the 4-step Setup Wizard:
   - Create an admin password (choose **English** or **فارسی**).
   - Enter your NikSms WebService URL (`https://webservice.niksms.com`) and API Key, then test the connection.
   - Select your database engine and either paste a connection string or export the generated DBA `CREATE TABLE` + `GRANT` script for your DBA.
   - Start sending by inserting rows into `niksms_outbox`.

### 2. Windows Service

Run from an elevated PowerShell prompt inside the extracted `win-x64` package directory:

```powershell
.\install-windows.ps1
```

Optional parameters: `-BinaryPath`, `-InstallDir`, `-DataDir`, `-BindUrl`, `-ServiceName`.
To uninstall (preserves `C:\ProgramData\NikSmsConnector` unless `-PurgeData` is passed):

```powershell
.\uninstall-windows.ps1
```

### 3. Linux `systemd` Service

Run as root inside the extracted `linux-x64` or `linux-arm64` package directory:

```bash
sudo ./install-linux.sh
```

To uninstall (`--purge-data` also deletes `/var/lib/niksms-connector`):

```bash
sudo ./install-linux.sh --uninstall
```

### 4. Rootless Docker Compose

```bash
docker compose up -d
```

The container runs as non-root UID/GID `10001`, mounts a read-only root filesystem, stores encrypted state in the `niksms_connector_data` volume (`/data`), and binds `127.0.0.1:5080`.

---

## Configuration & CLI Options

| Variable / Flag | Purpose | Default |
|---|---|---|
| `NIKSMS_CONNECTOR_DATA_DIR` / `--data-dir` | Directory for `config.json`, `master.key`, and `logs/` | Portable: `<exe-dir>/data`<br>Windows Service: `%ProgramData%\NikSmsConnector`<br>Linux `systemd`: `/var/lib/niksms-connector` |
| `ASPNETCORE_URLS` / `--urls` | Listening HTTP endpoints | `http://127.0.0.1:5080` |
| `NIKSMS_CONNECTOR_MASTER_KEY` | Optional Base64-encoded 32-byte AES-256 key (overrides file `master.key`) | Auto-generated in `master.key` |
| `TZ` | Container/process timezone for logs | Host timezone (e.g. `Asia/Tehran`) |
| `--version`, `-v` | Print version (`NikSms Connector 1.0.0`) and exit | — |

Health probe endpoint (unauthenticated): `GET /healthz` → HTTP `200` with `status`, `version`, and `utc`.

---

## Building & Testing from Source

Prerequisites: **.NET 9 SDK** (`9.0+`) and **Node.js** (`20+`, for the React SPA).

```powershell
# Run full test suite
dotnet test Kendez.NikSms.Connector.sln --configuration Release

# Build React UI + publish single-file binaries for win-x64, linux-x64, linux-arm64
.\scripts\publish.ps1
```

On Linux/macOS:

```bash
dotnet test Kendez.NikSms.Connector.sln --configuration Release
./scripts/publish.sh
```

Artifacts and `SHA256SUMS.txt` are written under `artifacts/`.

---

## Documentation Index

| Document | Language | Audience |
|---|---|---|
| [DBA & Database Integration Guide](docs/DBA_GUIDE.md) | English | DBAs & Backend Developers |
| [راهنمای DBA و اتصال به دیتابیس](docs/DBA_GUIDE.fa.md) | فارسی | مدیران دیتابیس و برنامه‌نویسان |
| [Deployment & Operations Guide](docs/DEPLOYMENT_AND_OPERATIONS.md) | English | DevOps & System Administrators |
| [راهنمای استقرار، امنیت و نگهداری](docs/DEPLOYMENT_AND_OPERATIONS.fa.md) | فارسی | تیم زیرساخت و عملیات |
