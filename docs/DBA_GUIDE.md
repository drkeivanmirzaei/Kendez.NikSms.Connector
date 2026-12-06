# NikSms Connector — DBA & Database Integration Guide

🌐 [نسخه فارسی (DBA_GUIDE.fa.md)](DBA_GUIDE.fa.md) · [← Back to README](../README.md)

---

## 1. Integration Model (Transactional Outbox)

NikSms Connector integrates cleanly with your database through a single table (`niksms_outbox` by default; configurable schema and table name in Setup Wizard).

- **Your application** only performs `INSERT` statements (inside its normal business transaction if desired).
- **NikSms Connector** polls `niksms_outbox`, atomically claims ready rows, sends them to NikSms WebService, and updates status/delivery columns.
- **Least-Privilege Guarantee:** The connector's database user only needs `SELECT` and `UPDATE` on `niksms_outbox` — **never** `CREATE`, `ALTER`, `DROP`, or `DELETE`, and **never** `GRANT ALL`.

You can generate the exact `CREATE TABLE`, index, and `GRANT` DDL for SQL Server, PostgreSQL, MySQL/MariaDB, Oracle, or SQLite directly inside the Setup Wizard (or later on the **SQL Transparency & DBA** page in the admin UI).

---

## 2. Outbox Table Schema (`niksms_outbox`)

Every dialect defines the exact same **24 columns**:

### Columns Written by Your Application

| Column | Required | Type (Conceptual) | Purpose & Rules |
|---|---|---|---|
| `recipient_phone` | **Yes** | `VARCHAR(32)` | Iranian mobile number (`09...`, `989...`, `+989...`, `00989...`, or 10 digits `9...`). Normalized by connector before send; invalid numbers are immediately marked `Failed` (`state = 5`). |
| `message_text` | **Yes** | `NVARCHAR(2000)` | SMS body text (cannot be empty/whitespace). |
| `sender_number` | No | `VARCHAR(32)` | Custom dedicated sender number for this row. If `NULL`/empty, uses Default Sender Number configured in Connector Settings (or omits field if `OmitSenderNumberWhenEmpty = true`). |
| `is_otp` | No | `BOOLEAN / TINYINT(1) / BIT` (default `0`) | Set to `1` (`true`) for one-time passwords/urgent verification codes. Routed exclusively to the isolated fast **OTP** lane (`/sms/send/otp`). |
| `priority` | No | `INT / SMALLINT` (default `0`) | Higher integer values are claimed first (`ORDER BY priority DESC, id ASC`). |
| `scheduled_at` | No | `UTC DATETIME / TIMESTAMP` (default `NULL`) | If set to a future **UTC** timestamp, the connector will not claim the row until `UTC_NOW >= scheduled_at`. |
| `client_ref_id` | No | `VARCHAR(100)` (default `NULL`) | Optional correlation ID from your business domain (order ID, user ID, invoice ID). Indexed/searchable in the Admin UI. |

### Columns Managed Automatically by NikSms Connector

> **Do not modify these columns manually** (except via the Admin UI Retry/Cancel actions).

| Column | Purpose |
|---|---|
| `id` | Auto-increment `BIGINT` / `NUMBER(19)` primary key. |
| `created_at` | UTC creation timestamp (defaults to current UTC timestamp at insert time). |
| `state` | Processing lifecycle state (`0..6`, see table below). Defaults to `0` (`Pending`). |
| `niksms_message_id` | Deterministic GUID assigned at claim time and reused across crash recovery to prevent duplicate sends. |
| `niksms_operation_id` | Operation ID returned by NikSms WebService upon accepted send. |
| `delivery_status_code` | Raw byte code returned by NikSms `/sms/status/niksms` (e.g. `3 = Sent/Delivered`, `10 = BlackList`). |
| `delivery_status_text` | Localized description (`fa` or `en` depending on UI language setting). |
| `retry_count` | Number of transient send failures so far (max `8` retries with exponential backoff up to `300s`). Not incremented by HTTP `429` or account blocks. |
| `next_retry_at` | Earliest UTC time the connector may re-claim a `Pending` row after a transient/rate-limit error. |
| `next_delivery_check_at` | Next UTC timestamp for delivery polling (`state = 2`). |
| `locked_until` | Lease expiration UTC timestamp while `state = 1` (`Processing`). |
| `worker_id` | Identifier of the connector worker holding the lease. |
| `sent_at` | UTC timestamp when NikSms accepted the message. |
| `delivered_at` | UTC timestamp when final delivery (`state = 3`) was confirmed. |
| `updated_at` | Last update UTC timestamp written by the connector. |
| `error_code` | Machine-readable failure code (e.g. `INVALID_PHONE`, `HTTP_503`, `CIRCUIT_OPEN`). |
| `error_message` | Redacted diagnostic message explaining retry or failure. |

---

## 3. Message Lifecycle States (`state`)

| Value | Name | Meaning | Terminal? |
|---|---|---|---|
| `0` | `Pending` | Ready to claim (or waiting for `scheduled_at` / `next_retry_at`). | No |
| `1` | `Processing` | Currently leased to a connector worker (`worker_id`, `locked_until`). | No |
| `2` | `Sent` | Accepted by NikSms API; queued for delivery status polling. | No |
| `3` | `Delivered` | Delivery confirmed (`delivery_status_code = 3`). | **Yes** |
| `4` | `Undelivered` | Operator/carrier returned a terminal non-delivery code (e.g. blacklist, canceled, unreachable). | **Yes** |
| `5` | `Failed` | Permanent validation error, API rejection, or exhausted `8` transient retries. Can be retried from Admin UI. | **Yes** |
| `6` | `Canceled` | Canceled manually from Admin UI while `Pending`. | **Yes** |

---

## 4. Automatic Send-Mode Selection (OTP / Group / PTP / Single)

You do **not** specify `Group`, `PTP`, or `Single` in the table. Each worker cycle claims pending rows and `SmartBatchCoalescer` automatically picks the most efficient NikSms WebService endpoint:

1. **`is_otp = 1` (OTP Lane):** Always sent individually via `/api/v1/web-service/sms/send/otp` on an isolated worker lane so OTP codes never queue behind bulk batches.
2. **`is_otp = 0` (Bulk Lane):**
   - Multiple rows sharing the same `(EffectiveSenderNumber, MessageText)` → coalesced into `/api/v1/web-service/sms/send/group` (chunks up to `GroupBatchSize`, default `50`).
   - Multiple rows sharing the same `EffectiveSenderNumber` with **different** `MessageText` → coalesced into `/api/v1/web-service/sms/send/ptp` (chunks up to `PtpBatchSize`, default `20`).
   - Only 1 isolated row remaining for an `(EffectiveSenderNumber, MessageText)` → sent via `/api/v1/web-service/sms/send/single`.

---

## 5. Copy-Paste `INSERT` Examples by Engine

### SQL Server

```sql
-- 1) High-priority OTP
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', N'کد ورود شما: 482910', 1, 10, 'auth-login-991');

-- 2) Bulk Group (identical message_text for multiple recipients -> automatically sent as Group)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, is_otp, client_ref_id)
VALUES
  ('09120000002', N'جشنواره فروش ویژه آغاز شد.', 0, 'camp-101'),
  ('09120000003', N'جشنواره فروش ویژه آغاز شد.', 0, 'camp-101');

-- 3) Bulk PTP (personalized texts -> automatically sent as PTP)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, sender_number, is_otp, client_ref_id)
VALUES
  ('09120000004', N'سفارش #1001 تایید شد.', '50004001', 0, 'ord-1001'),
  ('09120000005', N'سفارش #1002 تایید شد.', '50004001', 0, 'ord-1002');

-- 4) Scheduled future message (UTC!)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000006', N'یادآوری نوبت فردا', DATEADD(HOUR, 2, SYSUTCDATETIME()), 'appt-55');
```

### PostgreSQL

```sql
-- 1) OTP
INSERT INTO public.niksms_outbox (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'Your OTP code is 482910', TRUE, 10, 'auth-login-991');

-- 2) Bulk Group
INSERT INTO public.niksms_outbox (recipient_phone, message_text, is_otp, client_ref_id)
VALUES
  ('09120000002', 'Monthly statement is ready.', FALSE, 'stmt-2026-12'),
  ('09120000003', 'Monthly statement is ready.', FALSE, 'stmt-2026-12');

-- 3) Scheduled future message (UTC)
INSERT INTO public.niksms_outbox (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000004', 'Appointment reminder', NOW() AT TIME ZONE 'UTC' + INTERVAL '2 hours', 'appt-55');
```

### MySQL / MariaDB

```sql
-- 1) OTP
INSERT INTO `niksms_outbox` (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'کد تایید: 482910', 1, 10, 'auth-991');

-- 2) Scheduled future message (UTC!)
INSERT INTO `niksms_outbox` (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000002', 'یادآوری پرداخت', UTC_TIMESTAMP() + INTERVAL 2 HOUR, 'inv-77');
```

### Oracle

```sql
-- 1) OTP
INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', N'کد تایید: 482910', 1, 10, 'auth-991');

-- 2) Scheduled future message (UTC!)
INSERT INTO "niksms_outbox" (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000002', N'یادآوری نوبت', SYS_EXTRACT_UTC(SYSTIMESTAMP) + NUMTODSINTERVAL(2, 'HOUR'), 'appt-55');
COMMIT;
```

### SQLite

```sql
-- Note: Enable WAL mode in SQLite for smooth concurrent access
PRAGMA journal_mode = WAL;

INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'Your OTP code is 482910', 1, 10, 'auth-991');
```

> **Important (Timezones):** Always write `scheduled_at` in **UTC** across all 5 engines.

---

## 6. Indexing, Delivery Polling TTL & Table Maintenance

- **Delivery Sync TTL:** After sending (`state = 2`), the connector schedules `next_delivery_check_at` progressively up to `DeliveryMaxTtlHours` (default **48 hours**). Once past TTL, polling stops automatically so aged rows do not consume API inquiry quota.
- **Built-in Indexes:** The generated DDL creates:
  - `ix_<table>_pending` covering `(state, is_otp, priority DESC, scheduled_at, next_retry_at, id)`
  - `ix_<table>_delivery` covering `(next_delivery_check_at, sent_at)`
- **Archiving / Purging Completed Rows:** Because the connector account intentionally lacks `DELETE` permission, a scheduled DBA maintenance job should periodically archive or purge old terminal rows (`state IN (3, 4, 5, 6)`):

```sql
-- Example (SQL Server / PostgreSQL / MySQL): delete terminal rows older than 90 days in batches
DELETE FROM niksms_outbox
WHERE state IN (3, 4, 5, 6)
  AND created_at < DATEADD(DAY, -90, SYSUTCDATETIME()); -- adapt date function per engine
```
