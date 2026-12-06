# راهنمای DBA و اتصال نرم‌افزار به دیتابیس (NikSms Connector)

🌐 [English Version (DBA_GUIDE.md)](DBA_GUIDE.md) · [← بازگشت به صفحه اصلی](../README.fa.md)

---

## ۱. الگوی اتصال (Transactional Outbox)

اتصال نرم‌افزار شما به **NikSms Connector** صرفاً از طریق یک جدول در دیتابیس (`niksms_outbox` به‌صورت پیش‌فرض؛ با قابلیت تغییر نام اسکیما و جدول در ویزارد نصب) انجام می‌شود:

- **برنامه شما** فقط ردیف جدید را `INSERT` می‌کند (حتی داخل همان تراکنش بیزنس مثل ثبت فاکتور یا ثبت‌نام کاربر).
- **NikSms Connector** به‌صورت مداوم جدول را بررسی کرده، ردیف‌های آماده را به‌صورت اتمیک و بدون تداخل قفل می‌کند، به وب‌سرویس نیک‌اس‌ام‌اس می‌فرستد و ستون‌های وضعیت و دلیوری را به‌روزرسانی می‌کند.
- **اصل حداقل دسترسی (Least-Privilege):** حساب دیتابیسی کانکتور فقط به `SELECT` و `UPDATE` روی جدول `niksms_outbox` نیاز دارد — هیچ نیازی به `CREATE`، `ALTER`، `DROP`، `DELETE` یا `GRANT ALL` ندارد.

اسکریپت دقیق ساخت جدول، ایندکس‌ها و `GRANT` برای هر ۵ موتور (**SQL Server**، **PostgreSQL**، **MySQL/MariaDB**، **Oracle** و **SQLite**) داخل ویزارد راه‌اندازی اولیه و صفحه **شفافیت SQL و DBA** در پنل مدیریت قابل دریافت و کپی است.

---

## ۲. ساختار کامل جدول `niksms_outbox` (۲۴ ستون)

### الف) ستون‌هایی که برنامه شما مقداردهی (`INSERT`) می‌کند

| نام ستون | اجباری؟ | نوع مفهومی | توضیح و قوانین |
|---|---|---|---|
| `recipient_phone` | **بله** | `VARCHAR(32)` | شماره موبایل گیرنده (`09...`، `989...`، `+989...`، `00989...` یا ۱۰ رقمی `9...`). قبل از ارسال نرمال‌سازی می‌شود و شماره‌های نامعتبر سریعاً به وضعیت `Failed (5)` می‌روند. |
| `message_text` | **بله** | `NVARCHAR(2000)` | متن پیامک (نباید خالی یا فقط فاصله باشد). |
| `sender_number` | خیر | `VARCHAR(32)` | خط اختصاصی فرستنده برای همین ردیف. در صورت `NULL` یا خالی بودن، از خط پیش‌فرض تنظیمات کانکتور استفاده می‌شود. |
| `is_otp` | خیر | `BIT / BOOLEAN / TINYINT(1)` (پیش‌فرض `0`) | برای پیامک‌های رمز یکبارمصرف و کد تایید فوری مقدار `1` (`true`) بگذارید تا در صف ایزوله و سریع **OTP** ارسال شود. |
| `priority` | خیر | `INT / SMALLINT` (پیش‌فرض `0`) | اعداد بزرگ‌تر اولویت بالاتری دارند (`ORDER BY priority DESC, id ASC`). |
| `scheduled_at` | خیر | `UTC DATETIME / TIMESTAMP` (پیش‌فرض `NULL`) | اگر زمان آینده (**حتماً به وقت UTC**) ثبت شود، تا قبل از رسیدن آن زمان ارسال نمی‌شود. |
| `client_ref_id` | خیر | `VARCHAR(100)` (پیش‌فرض `NULL`) | شناسه ارجاع اختیاری سیستم شما (مثل شماره سفارش یا فاکتور) برای جستجو در پنل کانکتور. |

### ب) ستون‌هایی که کانکتور مدیریت و پر می‌کند

> **این ستون‌ها را به‌صورت دستی تغییر ندهید** (برای تلاش مجدد یا لغو از دکمه‌های پنل وب کانکتور استفاده کنید).

| نام ستون | کاربرد |
|---|---|
| `id` | کلید اصلی خودکار (`BIGINT` / `NUMBER(19)`). |
| `created_at` | زمان ایجاد ردیف (به‌صورت خودکار بر حسب UTC پر می‌شود). |
| `state` | وضعیت چرخه حیات پیام (`0` تا `6`؛ جدول بخش ۳ را ببینید). پیش‌فرض `0` (`Pending`). |
| `niksms_message_id` | شناسه GUID یکتا که هنگام برداشتن ردیف تخصیص می‌یابد و در بازیابی پس از کرش برای جلوگیری از ارسال تکراری استفاده می‌شود. |
| `niksms_operation_id` | شناسه عملیات دریافت‌شده از وب‌سرویس نیک‌اس‌ام‌اس پس از ثبت موفق. |
| `delivery_status_code` | کد عددی خام وضعیت تحویل دریافت‌شده از `sms/status/niksms` (مثلاً `3 = ارسال و تحویل شد`، `10 = بلک‌لیست مخابرات`). |
| `delivery_status_text` | متن خوانای وضعیت دلیوری (فارسی یا انگلیسی بر اساس زبان پنل). |
| `retry_count` | تعداد خطاهای موقت تا این لحظه (حداکثر `8` بار با تاخیر نمایی تا ۳۰۰ ثانیه). خطای `429` و قطعی حساب باعث افزایش این شمارنده نمی‌شود. |
| `next_retry_at` | زمان UTC بعدی مجاز برای تلاش مجدد پس از خطای موقت یا Rate Limit. |
| `next_delivery_check_at` | زمان UTC بعدی استعلام دلیوری برای ردیف‌های `Sent`. |
| `locked_until` | زمان انقضای قفل (Lease) هنگام پردازش (`state = 1`). |
| `worker_id` | نام ورکری که ردیف را برداشته است. |
| `sent_at` | زمان UTC تحویل پیام به وب‌سرویس. |
| `delivered_at` | زمان UTC تایید تحویل نهایی (`state = 3`). |
| `updated_at` | آخرین زمان به‌روزرسانی ردیف توسط کانکتور (UTC). |
| `error_code` | کد خطای ماشینی (مانند `INVALID_PHONE`، `HTTP_503`، `CIRCUIT_OPEN`). |
| `error_message` | توضیح سانسورشده خطا برای بررسی در پنل. |

---

## ۳. مقادیر وضعیت (`state`)

| مقدار | نام وضعیت | توضیح | نهایی است؟ |
|---|---|---|---|
| `0` | `Pending` | آماده برداشتن توسط کانکتور (یا در انتظار زمان `scheduled_at` / `next_retry_at`). | خیر |
| `1` | `Processing` | در حال پردازش توسط یکی از ورکرها (`worker_id` و `locked_until`). | خیر |
| `2` | `Sent` | به وب‌سرویس نیک‌اس‌ام‌اس تحویل شده و منتظر همگام‌سازی دلیوری است. | خیر |
| `3` | `Delivered` | تحویل موفق تایید شده (`delivery_status_code = 3`). | **بله** |
| `4` | `Undelivered` | وضعیت نهایی عدم تحویل از مخابرات/اپراتور (مثلاً بلک‌لیست، لغو، خاموش/خارج از دسترس). | **بله** |
| `5` | `Failed` | خطای دائمی (شماره نامعتبر، رد درخواست توسط API یا پایان ۸ بار Retry). از پنل قابل Retry است. | **بله** |
| `6` | `Canceled` | لغوشده توسط ادمین از پنل کانکتور پیش از ارسال. | **بله** |

---

## ۴. نحوه تشخیص خودکار نوع ارسال (OTP / Group / PTP / Single)

در جدول نیازی به مشخص کردن روش ارسال ندارید؛ کانکتور (`SmartBatchCoalescer`) به‌صورت خودکار بهترین متد API را انتخاب می‌کند:

۱. **`is_otp = 1` (لاین OTP):** همیشه در لاین مجزا و فوری از طریق متد `/api/v1/web-service/sms/send/otp` ارسال می‌شود تا هرگز پشت پیام‌های تبلیغاتی یا انبوه نماند.
۲. **`is_otp = 0` (لاین Bulk):**
   - چند پیام با **فرستنده و متن کاملاً یکسان** ← ادغام و ارسال در قالب **Group** (`/sms/send/group` تا سقف `GroupBatchSize`، پیش‌فرض ۵۰).
   - چند پیام با **فرستنده یکسان ولی متن‌های متفاوت** ← ادغام و ارسال در قالب **PTP** (`/sms/send/ptp` تا سقف `PtpBatchSize`، پیش‌فرض ۲۰).
   - اگر فقط یک ردیف منفرد با فرستنده و متن خاص وجود داشته باشد ← ارسال از طریق **Single** (`/sms/send/single`).

---

## ۵. نمونه‌های آماده `INSERT` برای ۵ دیتابیس

### SQL Server

```sql
-- ۱) پیامک فوری OTP
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', N'کد ورود شما: 482910', 1, 10, 'auth-login-991');

-- ۲) ارسال گروهی خودکار (متن یکسان برای چند گیرنده -> تبدیل خودکار به Group)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, is_otp, client_ref_id)
VALUES
  ('09120000002', N'جشنواره فروش ویژه آغاز شد.', 0, 'camp-101'),
  ('09120000003', N'جشنواره فروش ویژه آغاز شد.', 0, 'camp-101');

-- ۳) ارسال نظیربه‌نظیر خودکار (متن متفاوت -> تبدیل خودکار به PTP)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, sender_number, is_otp, client_ref_id)
VALUES
  ('09120000004', N'سفارش #1001 تایید شد.', '50004001', 0, 'ord-1001'),
  ('09120000005', N'سفارش #1002 تایید شد.', '50004001', 0, 'ord-1002');

-- ۴) ارسال زمان‌بندی‌شده (حتماً بر حسب UTC)
INSERT INTO [dbo].[niksms_outbox] (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000006', N'یادآوری نوبت فردا', DATEADD(HOUR, 2, SYSUTCDATETIME()), 'appt-55');
```

### PostgreSQL

```sql
-- ۱) پیامک OTP
INSERT INTO public.niksms_outbox (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'کد ورود شما: 482910', TRUE, 10, 'auth-login-991');

-- ۲) ارسال گروهی خودکار
INSERT INTO public.niksms_outbox (recipient_phone, message_text, is_otp, client_ref_id)
VALUES
  ('09120000002', 'صورت‌حساب ماهانه آماده است.', FALSE, 'stmt-2026-12'),
  ('09120000003', 'صورت‌حساب ماهانه آماده است.', FALSE, 'stmt-2026-12');

-- ۳) ارسال زمان‌بندی‌شده (UTC)
INSERT INTO public.niksms_outbox (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000004', 'یادآوری نوبت', NOW() AT TIME ZONE 'UTC' + INTERVAL '2 hours', 'appt-55');
```

### MySQL / MariaDB

```sql
INSERT INTO `niksms_outbox` (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'کد تایید: 482910', 1, 10, 'auth-991');

-- ارسال زمان‌بندی‌شده (UTC)
INSERT INTO `niksms_outbox` (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000002', 'یادآوری پرداخت', UTC_TIMESTAMP() + INTERVAL 2 HOUR, 'inv-77');
```

### Oracle

```sql
INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', N'کد تایید: 482910', 1, 10, 'auth-991');

-- ارسال زمان‌بندی‌شده (UTC)
INSERT INTO "niksms_outbox" (recipient_phone, message_text, scheduled_at, client_ref_id)
VALUES ('09120000002', N'یادآوری نوبت', SYS_EXTRACT_UTC(SYSTIMESTAMP) + NUMTODSINTERVAL(2, 'HOUR'), 'appt-55');
COMMIT;
```

### SQLite

```sql
-- فعال‌سازی حالت WAL برای همزمانی بهتر توصیه می‌شود
PRAGMA journal_mode = WAL;

INSERT INTO "niksms_outbox" (recipient_phone, message_text, is_otp, priority, client_ref_id)
VALUES ('09120000001', 'کد تایید: 482910', 1, 10, 'auth-991');
```

> **نکته مهم ساعت (Timezone):** ستون `scheduled_at` را در تمام دیتابیس‌ها حتماً بر مبنای **UTC** درج کنید.

---

## ۶. نگهداری جدول، ایندکس‌ها و آرشیو کردن ردیف‌های قدیمی

- **سقف زمانی استعلام دلیوری (TTL):** پس از ارسال (`state = 2`)، کانکتور طبق تنظیم `DeliveryMaxTtlHours` (پیش‌فرض **۴۸ ساعت**) وضعیت دلیوری را استعلام می‌گیرد و پس از اتمام این بازه، استعلام آن ردیف به‌صورت خودکار متوقف می‌شود تا سهمیه استعلام مصرف نشود.
- **ایندکس‌های پیش‌فرض:** اسکریپت ایجاد جدول به‌صورت خودکار ایندکس `ix_<table>_pending` و `ix_<table>_delivery` را می‌سازد تا کوئری‌های برداشت و دلیوری حتی در میلیون‌ها ردیف سریع بمانند.
- **پاک‌سازی یا آرشیو دوره‌ای:** چون کاربر دیتابیس کانکتور مجوز `DELETE` ندارد، توصیه می‌شود DBA هر شب یا هفته ردیف‌های نهایی قدیمی (مثلاً بیش از ۹۰ روز) را آرشیو یا حذف کند:

```sql
-- نمونه برای SQL Server (برای سایر موتورها تابع تاریخ را متناسب تغییر دهید)
DELETE FROM [dbo].[niksms_outbox]
WHERE state IN (3, 4, 5, 6)
  AND created_at < DATEADD(DAY, -90, SYSUTCDATETIME());
```
