# نیک‌اس‌ام‌اس کانکتور (NikSms Connector)

**درگاه ارسال پیامک بدون نیاز به کدنویسی با الگوی Transactional Outbox برای وب‌سرویس نیک‌اس‌ام‌اس**

🌐 [English (README.md)](README.md) · 🗄️ [راهنمای DBA و اتصال به دیتابیس](docs/DBA_GUIDE.fa.md) · 🚀 [راهنمای استقرار، امنیت و نگهداری](docs/DEPLOYMENT_AND_OPERATIONS.fa.md)

---

## معرفی

**NikSms Connector** به تمام نرم‌افزارها امکان می‌دهد بدون نوشتن هیچ‌گونه کد HTTP، مدیریت Retry یا منطق Rate Limit، پیامک ارسال کنند. برنامه شما فقط یک ردیف در جدول واسط دیتابیس (`niksms_outbox`) درج (`INSERT`) می‌کند؛ کانکتور به‌صورت خودکار و ایمن پیام‌ها را برمی‌دارد، دسته‌بندی بهینه انجام می‌دهد، به وب‌سرویس نیک‌اس‌ام‌اس ارسال می‌کند، خطاهای موقت و محدودیت نرخ را مدیریت کرده و وضعیت نهایی تحویل (Delivery) را در همین جدول به‌روزرسانی می‌کند.

این سرویس به‌صورت یک فایل اجرایی مستقل روی `.NET 9` همراه با پنل وب مدیریت دوزبانه (**فارسی / انگلیسی**) و کاملاً آفلاین عرضه می‌شود و به هیچ سرویس خارجی (مانند Redis یا بروکر صف) نیازی ندارد.

---

## قابلیت‌های کلیدی

- **پشتیبانی از ۵ موتور پایگاه‌داده:** SQL Server، PostgreSQL، MySQL / MariaDB، Oracle و SQLite.
- **دسته‌بندی و مسیریابی هوشمند ارسال (Smart Batch Coalescing):**
  - پیام‌های `is_otp = 1` از مسیر سریع و ایزوله **OTP** ارسال می‌شوند تا پشت صف پیام‌های انبوه معطل نمانند.
  - پیام‌های عادی (`is_otp = 0`) بر اساس متن و خط فرستنده به‌صورت خودکار به شکل **Group** (متن و خط مشترک)، **PTP** (متن‌های متفاوت روی یک خط) یا **Single** ارسال می‌شوند.
- **مقاوم در برابر کرش و بدون ارسال تکراری (Zero-Duplicate):** برداشتن ردیف‌ها با کوئری‌های قفل‌گذار تک‌عبارتی و اتمیک (`UPDLOCK, READPAST` / `FOR UPDATE SKIP LOCKED`) انجام می‌شود و در صورت قطع ناگهانی سرویس، قبل از تلاش مجدد، وضعیت شناسه یکتا (`niksms_message_id`) از وب‌سرویس استعلام می‌شود تا پیام تکراری ارسال نشود.
- **کنترل نرخ تطبیقی (AIMD Rate Limiting) و قطع‌کننده مدار (Circuit Breaker):** با دریافت `429` و `Retry-After` سرعت ارسال به‌صورت پویا تنظیم می‌شود و در صورت اتمام شارژ یا مسدودیت حساب، ورکرها به‌صورت خودکار متوقف (Auto-Paused) شده و پس از شارژ مجدد بدون دخالت کاربر ادامه می‌دهند.
- **امنیت با حداقل دسترسی (Least-Privilege):** حساب دیتابیس کانکتور فقط به `SELECT` و `UPDATE` روی جدول `niksms_outbox` نیاز دارد (حتی بدون نیاز به `CREATE TABLE` یا `DELETE`). کلید وب‌سرویس و رشته اتصال دیتابیس با **AES-256-GCM** رمزنگاری و در لاگ‌ها به‌طور خودکار سانسور می‌شوند.
- **پنل مدیریت آفلاین و شفافیت SQL:** اجرا به‌صورت پیش‌فرض روی `http://127.0.0.1:5080` همراه با نمایش زنده لاگ‌ها، مانیتورینگ صف، ارسال پیام تست و خروجی عیب‌یابی سانسورشده.

---

## معماری سیستم در یک نگاه

```text
[برنامه مشتری] ──INSERT──▶ [niksms_outbox] ◀──برداشت اتمیک (SELECT + UPDATE)── [NikSms Connector]
                                 ▲                                                   │
                                 │                                       دسته‌بندی هوشمند + کنترل نرخ
                     همگام‌سازی دلیوری (تا ۴۸ ساعت)                      مدار شکن خطای حساب و بازیابی کرش
                                 │                                                   │
                                 └──────────── بروزرسانی وضعیت ◀─────── [وب‌سرویس NikSms]
```

---

## شروع سریع

### ۱. اجرای مستقیم فایل باینری (Portable)

۱. بسته متناسب با سیستم‌عامل خود (`win-x64`، `linux-x64` یا `linux-arm64`) را استخراج کنید.
۲. فایل اجرایی (`niksms-connector.exe` در ویندوز یا `./niksms-connector` در لینوکس) را اجرا کنید.
۳. آدرس `http://127.0.0.1:5080` را روی همان سرور در مرورگر باز کنید.
۴. ویزارد راه‌اندازی اولیه را تکمیل کنید:
   - انتخاب زبان (فارسی / English) و تعیین رمز عبور ادمین.
   - وارد کردن نشانی وب‌سرویس (`https://webservice.niksms.com`) و `ApiKey` و تست اتصال.
   - انتخاب موتور دیتابیس و دریافت/اجرای اسکریپت `CREATE TABLE` و `GRANT` برای DBA.
   - درج اولین پیامک در `niksms_outbox`.

### ۲. نصب به‌عنوان سرویس ویندوز (Windows Service)

در PowerShell با دسترسی Administrator داخل پوشه استخراج‌شده `win-x64` اجرا کنید:

```powershell
.\install-windows.ps1
```

پارامترهای اختیاری: `-BinaryPath`، `-InstallDir`، `-DataDir`، `-BindUrl`، `-ServiceName`.
برای حذف سرویس (داده‌های `C:\ProgramData\NikSmsConnector` حفظ می‌شوند مگر اینکه `-PurgeData` بدهید):

```powershell
.\uninstall-windows.ps1
```

### ۳. نصب به‌عنوان سرویس لینوکس (`systemd`)

با دسترسی `root` داخل پوشه استخراج‌شده `linux-x64` یا `linux-arm64` اجرا کنید:

```bash
sudo ./install-linux.sh
```

برای حذف سرویس (پارامتر `--purge-data` پوشه `/var/lib/niksms-connector` را هم پاک می‌کند):

```bash
sudo ./install-linux.sh --uninstall
```

### ۴. اجرا با Docker Compose (بدون دسترسی Root)

```bash
docker compose up -d
```

کانتینر با کاربر غیرروت `10001`، فایل‌سیستم فقط‌خواندنی و ذخیره تنظیمات رمزنگاری‌شده در ولوم `niksms_connector_data` (`/data`) بالا می‌آید.

---

## متغیرهای محیطی و سوئیچ‌های اجرا

| متغیر / سوئیچ | کاربرد | مقدار پیش‌فرض |
|---|---|---|
| `NIKSMS_CONNECTOR_DATA_DIR` یا `--data-dir` | مسیر ذخیره `config.json`، کلید `master.key` و `logs/` | اجرای مستقیم: پوشه `data` کنار فایل<br>سرویس ویندوز: `%ProgramData%\NikSmsConnector`<br>سرویس لینوکس: `/var/lib/niksms-connector` |
| `ASPNETCORE_URLS` یا `--urls` | آدرس و پورت گوش‌دادن سرویس | `http://127.0.0.1:5080` |
| `NIKSMS_CONNECTOR_MASTER_KEY` | کلید ۳۲ بایتی Base64 دلخواه برای رمزنگاری AES-256-GCM (جایگزین فایل `master.key`) | تولید خودکار در `master.key` |
| `TZ` | منطقه زمانی لاگ‌ها (مثلاً `Asia/Tehran`) | تنظیمات سیستم‌عامل |
| `--version` یا `-v` | نمایش نسخه (`NikSms Connector 1.0.0`) و خروج | — |

آدرس بررسی سلامت سرویس (بدون نیاز به لاگین): `GET /healthz`

---

## بیلد و اجرای تست‌ها از سورس

پیش‌نیاز: **.NET 9 SDK** (`9.0+`) و **Node.js** (`20+`).

```powershell
# اجرای کل مجموعه تست‌ها
dotnet test Kendez.NikSms.Connector.sln --configuration Release

# بیلد رابط کاربری React و انتشار باینری تک‌فایل برای win-x64، linux-x64 و linux-arm64
.\scripts\publish.ps1
```

در لینوکس:

```bash
dotnet test Kendez.NikSms.Connector.sln --configuration Release
./scripts/publish.sh
```

خروجی‌ها و فایل `SHA256SUMS.txt` در پوشه `artifacts/` ساخته می‌شوند.

---

## فهرست مستندات

| سند | زبان | مخاطب |
|---|---|---|
| [راهنمای DBA و اتصال به دیتابیس](docs/DBA_GUIDE.fa.md) | فارسی | مدیران دیتابیس و برنامه‌نویسان |
| [DBA & Database Integration Guide](docs/DBA_GUIDE.md) | English | DBAs & Backend Developers |
| [راهنمای استقرار، امنیت و نگهداری](docs/DEPLOYMENT_AND_OPERATIONS.fa.md) | فارسی | تیم زیرساخت و عملیات |
| [Deployment & Operations Guide](docs/DEPLOYMENT_AND_OPERATIONS.md) | English | DevOps & System Administrators |
