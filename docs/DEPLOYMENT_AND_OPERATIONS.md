# NikSms Connector — Deployment & Operations Guide

🌐 [نسخه فارسی (DEPLOYMENT_AND_OPERATIONS.fa.md)](DEPLOYMENT_AND_OPERATIONS.fa.md) · [← Back to README](../README.md) · [DBA Guide](DBA_GUIDE.md)

---

## 1. Deployment Topologies

NikSms Connector ships as a self-contained single-file executable (`win-x64`, `linux-x64`, `linux-arm64`) with an embedded React admin UI. **Do not expose port `5080` directly to the public internet**; keep it bound to `127.0.0.1:5080` and terminate TLS through a reverse proxy if remote access is needed.

---

## 2. Windows Service Deployment

### Install / Upgrade

Open an elevated PowerShell session inside the extracted `win-x64` package folder:

```powershell
.\install-windows.ps1
```

Available parameters:

| Parameter | Default | Description |
|---|---|---|
| `-BinaryPath` | `.\niksms-connector.exe` | Source binary path |
| `-InstallDir` | `C:\Program Files\NikSmsConnector` | Service executable location |
| `-DataDir` | `C:\ProgramData\NikSmsConnector` | `config.json`, `master.key`, and `logs/` directory |
| `-BindUrl` | `http://127.0.0.1:5080` | Kestrel listen URL |
| `-ServiceName` | `NikSmsConnector` | Windows Service name |

Re-running `install-windows.ps1` stops the existing service cleanly, replaces the binary, preserves data under `-DataDir`, and restarts the service (with automatic failure recovery configured at 5s / 15s / 60s).

### Uninstall

```powershell
# Keep encrypted configuration & logs
.\uninstall-windows.ps1

# Remove service AND delete DataDir
.\uninstall-windows.ps1 -PurgeData
```

---

## 3. Linux `systemd` Deployment

### Install / Upgrade

From the extracted `linux-x64` or `linux-arm64` folder:

```bash
chmod +x ./niksms-connector ./install-linux.sh
sudo ./install-linux.sh
```

Options:
- `--binary <path>`: custom path to `niksms-connector`
- `--bind-url <url>`: override default `http://127.0.0.1:5080`

The installer:
1. Creates a dedicated system user/group `niksms` (no shell login).
2. Copies the binary to `/usr/local/bin/niksms-connector`.
3. Creates `/var/lib/niksms-connector` (`chmod 700`, owned by `niksms:niksms`).
4. Installs and enables [niksms-connector.service](../deploy/linux/niksms-connector.service) with `Type=notify`, `NoNewPrivileges=true`, `ProtectSystem=strict`, `ProtectHome=true`, `PrivateTmp=true`, and `CapabilityBoundingSet=`.

Useful commands:

```bash
sudo systemctl status niksms-connector
sudo journalctl -u niksms-connector -f
sudo systemctl restart niksms-connector
```

### Uninstall

```bash
sudo ./install-linux.sh --uninstall
# Add --purge-data to also delete /var/lib/niksms-connector
```

---

## 4. Docker / Docker Compose Deployment

From the repository root (see [Dockerfile](../Dockerfile) and [docker-compose.yml](../docker-compose.yml)):

```bash
docker compose up -d --build
```

Security hardening built into the container:
- Runs as rootless UID/GID `10001:10001`.
- Root filesystem is mounted read-only (`read_only: true`), with `/tmp` on `tmpfs` and persistent state in `/data` (`NIKSMS_CONNECTOR_DATA_DIR=/data`).
- Bound only to host loopback (`127.0.0.1:5080:5080`).
- Optional environment variables in `docker-compose.yml`:
  - `NIKSMS_CONNECTOR_MASTER_KEY` — externalize the 32-byte Base64 AES-GCM key instead of storing `master.key` on the volume.
  - `TZ` — e.g. `Asia/Tehran` for local timestamps in logs.

---

## 5. Reverse Proxy & Security Best Practices

If admins access the dashboard remotely over HTTPS, keep NikSms Connector bound to `127.0.0.1:5080` and place Nginx, Caddy, or IIS in front with TLS.

Example **Nginx** site configuration (note `proxy_buffering off` for the `/api/admin/events` SSE stream):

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

Security notes:
- Admin cookies are `HttpOnly` + `SameSite=Strict`.
- Brute-force login protection locks out authentication temporarily after **5** failed login attempts (returning HTTP `429`).
- All API keys, DB credentials, and admin hashes stay encrypted or salted (`PBKDF2-SHA256`) and are never returned by `/api/admin/settings` or `/api/admin/diagnostics/export`.

---

## 6. Backup & Disaster Recovery

Back up the contents of the data directory (`C:\ProgramData\NikSmsConnector`, `/var/lib/niksms-connector`, or Docker volume `niksms_connector_data`):

- `config.json`: Connector configuration, worker settings, admin hash, and AES-GCM encrypted secrets.
- `master.key`: Auto-generated 256-bit key needed to decrypt `config.json` (unless you supply `NIKSMS_CONNECTOR_MASTER_KEY` via your secret manager).

> **Important:** Without either `master.key` or the matching `NIKSMS_CONNECTOR_MASTER_KEY`, encrypted `ApiKey` and `ConnectionString` fields in `config.json` cannot be decrypted on a new host.

---

## 7. Monitoring, Circuit Breaker & Troubleshooting

### Health Check

```bash
curl -s http://127.0.0.1:5080/healthz
```

Returns HTTP `200` JSON with `status: "ok"`, `version`, and `utc`.

### Circuit Breaker Behavior

| Block Reason | Worker Behavior | Recovery |
|---|---|---|
| **Insufficient Credit (`CreditBlocked`)** | Pauses `Bulk` & `Otp` lanes (`AutoPaused`); requeues in-flight batch without retry penalty | `LeaseRecoveryProcessor` periodically checks `panel/credit` and auto-resumes when balance `> 0`, or admin can reset manually |
| **Panel Expired (`PanelExpired`)** | Same auto-pause behavior | Auto-recovers when `panel/expire-date` moves to future, or manual reset |
| **IP / Auth / Filter / Config Block** | Pauses `Bulk` & `Otp` lanes (`AutoPaused`) | Resolve the issue in NikSms panel/allowlist, then click **Reset Circuit Breaker** in the Dashboard |

### Diagnostics & Support Bundle

If an unexpected issue occurs:
1. Inspect the **Live Logs** page in the UI (or rolling files under `<DataDir>/logs/`).
2. Click **Download Support Diagnostics (JSON)** (`GET /api/admin/diagnostics/export`). All API keys, DB passwords, and connection strings are automatically redacted before export, so it is safe to share with NikSms support.
