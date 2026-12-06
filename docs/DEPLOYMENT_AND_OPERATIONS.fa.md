# راهنمای استقرار، امنیت و نگهداری (NikSms Connector)

🌐 [English Version (DEPLOYMENT_AND_OPERATIONS.md)](DEPLOYMENT_AND_OPERATIONS.md) · [← بازگشت به صفحه اصلی](../README.fa.md) · [راهنمای DBA](DBA_GUIDE.fa.md)

---

## ۱. مدل‌های استقرار

**NikSms Connector** به‌صورت یک فایل اجرایی مستقل (`win-x64`، `linux-x64` و `linux-arm64`) همراه با پنل وب React داخلی عرضه می‌شود. برای امنیت بیشتر، پورت `5080` به‌صورت پیش‌فرض فقط روی `127.0.0.1` گوش می‌دهد؛ **هرگز پورت `5080` را بدون TLS و Reverse Proxy مستقیماً روی اینترنت باز نکنید.**

---

## ۲. نصب به‌عنوان سرویس ویندوز (Windows Service)

### نصب یا ارتقا

در PowerShell با دسترسی Administrator وارد پوشه `win-x64` شوید و اجرا کنید:

```powershell
.\install-windows.ps1
```

پارامترهای قابل تنظیم:

| پارامتر | مقدار پیش‌فرض | توضیح |
|---|---|---|
| `-BinaryPath` | `.\niksms-connector.exe` | مسیر فایل اجرایی |
| `-InstallDir` | `C:\Program Files\NikSmsConnector` | پوشه نصب سرویس |
| `-DataDir` | `C:\ProgramData\NikSmsConnector` | محل ذخیره `config.json`، کلید `master.key` و `logs/` |
| `-BindUrl` | `http://127.0.0.1:5080` | نشانی و پورت گوش‌دادن سرویس |
| `-ServiceName` | `NikSmsConnector` | نام سرویس در ویندوز |

با اجرای مجدد اسکریپت روی نسخه قبلی، سرویس به‌صورت خودکار متوقف، باینری جایگزین و تنظیمات `DataDir` بدون تغییر حفظ می‌شوند (بازیابی خودکار سرویس روی ۵، ۱۵ و ۶۰ ثانیه نیز تنظیم می‌شود).

### حذف سرویس

```powershell
# حفظ تنظیمات رمزنگاری‌شده و لاگ‌ها
.\uninstall-windows.ps1

# حذف کامل سرویس و پاک کردن پوشه DataDir
.\uninstall-windows.ps1 -PurgeData
```

---

## ۳. نصب به‌عنوان سرویس لینوکس (`systemd`)

### نصب یا ارتقا

داخل پوشه استخراج‌شده `linux-x64` یا `linux-arm64`:

```bash
chmod +x ./niksms-connector ./install-linux.sh
sudo ./install-linux.sh
```

سوئیچ‌های اختیاری:
- `--binary <path>`: مسیر دلخواه فایل اجرایی
- `--bind-url <url>`: تغییر آدرس پیش‌فرض `http://127.0.0.1:5080`

این اسکریپت کاربر غیرروت `niksms` را ساخته، باینری را در `/usr/local/bin/niksms-connector` قرار داده، مسیر `/var/lib/niksms-connector` را با مجوز `700` ایجاد کرده و فایل سرویس [niksms-connector.service](../deploy/linux/niksms-connector.service) را با محدودیت‌های امنیتی (`NoNewPrivileges=true`، `ProtectSystem=strict`، `ProtectHome=true`، `PrivateTmp=true`) فعال می‌کند.

دستورات مدیریتی رایج:

```bash
sudo systemctl status niksms-connector
sudo journalctl -u niksms-connector -f
sudo systemctl restart niksms-connector
```

### حذف سرویس

```bash
sudo ./install-linux.sh --uninstall
# افزودن --purge-data برای حذف کامل /var/lib/niksms-connector
```

---

## ۴. استقرار با Docker Compose (بدون Root)

از ریشه مخزن (با فایل‌های [Dockerfile](../Dockerfile) و [docker-compose.yml](../docker-compose.yml)):

```bash
docker compose up -d --build
```

ویژگی‌های امنیتی کانتینر:
- اجرا با کاربر غیرروت `10001:10001`.
- فایل‌سیستم ریشه فقط‌خواندنی (`read_only: true`)، `/tmp` روی `tmpfs` و ذخیره اطلاعات در ولوم `/data` (`NIKSMS_CONNECTOR_DATA_DIR=/data`).
- اتصال پیش‌فرض فقط به `127.0.0.1:5080`.
- متغیرهای اختیاری در `docker-compose.yml`:
  - `NIKSMS_CONNECTOR_MASTER_KEY`: تعیین کلید ۳۲ بایتی Base64 از Secret Manager به‌جای ذخیره فایل `master.key`.
  - `TZ`: تنظیم منطقه زمانی (مثلاً `Asia/Tehran`).

---

## ۵. Reverse Proxy، TLS و نکات امنیتی

در صورتی که مدیران سیستم از راه دور نیاز به باز کردن پنل وب دارند، سرویس را روی `127.0.0.1:5080` نگه دارید و ترافیک HTTPS را از طریق **Nginx**، **IIS** یا **Caddy** عبور دهید.

نمونه تنظیمات **Nginx** (حذف بافر برای مسیر رویداد زنده SSE یعنی `/api/admin/events` ضروری است):

```nginx
server {
    listen 443 ssl http2;
    server_name connector.example.local;

    # ssl_certificate / ssl_certificate_key ...

    location /api/admin/events {
        proxy_pass http://127.0.0.1:5080;
        proxy_http_version 1.1;
        proxy_set_header Connection "";
        proxy_set_header Host $host;
        proxy_buffering off;
        proxy_cache off;
        proxy_read_timeout 1h;
    }

    location / {
        proxy_pass http://127.0.0.1:5080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
```

نکات امنیتی:
- کوکی نشست ادمین با پرچم‌های `HttpOnly` و `SameSite=Strict` صادر می‌شود.
- پس از **۵** بار ورود رمز عبور اشتباه، ورود موقتاً مسدود شده و کد `429` برگردانده می‌شود.
- تمام اسرار (`ApiKey` و `ConnectionString`) در `config.json` با **AES-256-GCM** رمزنگاری شده و در لاگ‌ها و خروجی عیب‌یابی سانسور می‌شوند.

---

## ۶. پشتیبان‌گیری و بازیابی (Backup & DR)

برای بکاپ‌گیری، دو فایل موجود در پوشه داده (`C:\ProgramData\NikSmsConnector` یا `/var/lib/niksms-connector` یا ولوم `niksms_connector_data`) کافی است:

- `config.json`: تنظیمات کانکتور، هش رمز ادمین و مقادیر رمزنگاری‌شده.
- `master.key`: کلید ۲۵۶ بیتی رمزگشایی (در صورتی که از `NIKSMS_CONNECTOR_MASTER_KEY` استفاده نکرده‌اید).

> **نکته حیاتی:** بدون در دست داشتن `master.key` (یا مقدار متناظر `NIKSMS_CONNECTOR_MASTER_KEY`)، فایل `config.json` روی سرور جدید قابل رمزگشایی نخواهد بود.

---

## ۷. مانیتورینگ، Circuit Breaker و عیب‌یابی

### بررسی سلامت سرویس (`/healthz`)

```bash
curl -s http://127.0.0.1:5080/healthz
```

پاسخ `200 OK` شامل `status: "ok"`، `version` و `utc` است.

### رفتار قطع‌کننده مدار (Circuit Breaker)

| علت خطا | واکنش ورکرها | نحوه بازیابی |
|---|---|---|
| **کمبود اعتبار (`CreditBlocked`)** | لاین‌های `Bulk` و `Otp` به حالت `AutoPaused` می‌روند و بسته در حال ارسال بدون جریمه به صف برمی‌گردد | `LeaseRecoveryProcessor` به‌صورت دوره‌ای موجودی (`panel/credit`) را چک کرده و پس از شارژ، ارسال را خودکار از سر می‌گیرد |
| **انقضای پنل (`PanelExpired`)** | مشابه بالا (`AutoPaused`) | پس از تمدید پنل، با چک دوره‌ای `panel/expire-date` خودکار فعال می‌شود |
| **خطای IP / احراز هویت / فیلتر** | لاین‌های `Bulk` و `Otp` متوقف می‌شوند (`AutoPaused`) | پس از رفع مشکل در پنل نیک‌اس‌ام‌اس، دکمه **Reset Circuit Breaker** را در داشبورد بزنید |

### ارسال گزارش عیب‌یابی به پشتیبانی

در صفحه **لاگ زنده (Live Logs)** می‌توانید دکمه **دانلود گزارش عیب‌یابی پشتیبانی (JSON)** (`GET /api/admin/diagnostics/export`) را بزنید. در این فایل تمام کلیدهای API و رمزهای دیتابیس به‌صورت خودکار سانسور شده‌اند.
