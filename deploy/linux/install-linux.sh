#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BINARY_PATH="$SCRIPT_DIR/niksms-connector"
INSTALL_BIN="/usr/local/bin/niksms-connector"
DATA_DIR="/var/lib/niksms-connector"
UNIT_PATH="/etc/systemd/system/niksms-connector.service"
BIND_URL="http://127.0.0.1:5080"
UNINSTALL=0
PURGE_DATA=0

while [ $# -gt 0 ]; do
  case "$1" in
    --uninstall)
      UNINSTALL=1
      shift
      ;;
    --purge-data)
      PURGE_DATA=1
      shift
      ;;
    --bind-url)
      BIND_URL="$2"
      shift 2
      ;;
    --binary)
      BINARY_PATH="$2"
      shift 2
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

if [ "$(id -u)" -ne 0 ]; then
  echo "Please run as root (e.g. sudo $0)." >&2
  exit 1
fi

if [ "$UNINSTALL" -eq 1 ]; then
  echo "==> Uninstalling NikSms Connector..."
  systemctl stop niksms-connector 2>/dev/null || true
  systemctl disable niksms-connector 2>/dev/null || true
  rm -f "$UNIT_PATH" "$INSTALL_BIN"
  systemctl daemon-reload
  if [ "$PURGE_DATA" -eq 1 ]; then
    rm -rf "$DATA_DIR"
    echo "==> Removed data directory $DATA_DIR."
  else
    echo "==> Data directory preserved at $DATA_DIR (pass --purge-data to remove)."
  fi
  echo "==> Uninstall complete."
  exit 0
fi

if [ ! -f "$BINARY_PATH" ]; then
  echo "Binary not found at '$BINARY_PATH'. Pass --binary <path>." >&2
  exit 1
fi

if ! id -u niksms >/dev/null 2>&1; then
  echo "==> Creating unprivileged system user 'niksms'..."
  useradd --system --no-create-home --shell /usr/sbin/nologin niksms
fi

echo "==> Installing binary to $INSTALL_BIN..."
install -m 0755 "$BINARY_PATH" "$INSTALL_BIN"

echo "==> Preparing data directory $DATA_DIR..."
mkdir -p "$DATA_DIR" "$DATA_DIR/.net"
chown -R niksms:niksms "$DATA_DIR"
chmod 0750 "$DATA_DIR"

echo "==> Installing systemd unit at $UNIT_PATH..."
cp "$SCRIPT_DIR/niksms-connector.service" "$UNIT_PATH"
if [ "$BIND_URL" != "http://127.0.0.1:5080" ]; then
  sed -i "s|Environment=ASPNETCORE_URLS=.*|Environment=ASPNETCORE_URLS=$BIND_URL|" "$UNIT_PATH"
fi

systemctl daemon-reload
systemctl enable niksms-connector
if ! systemctl restart niksms-connector; then
  echo "ERROR: niksms-connector.service failed to start. Recent logs:" >&2
  systemctl status niksms-connector --no-pager -l >&2 || true
  journalctl -u niksms-connector -n 40 --no-pager >&2 || true
  exit 1
fi

HEALTH_URL="${BIND_URL%/}/healthz"
READY=0
for _ in $(seq 1 20); do
  if curl -fsS "$HEALTH_URL" >/dev/null 2>&1; then
    READY=1
    break
  fi
  sleep 1
done

if [ "$READY" -eq 1 ]; then
  echo "==> NikSms Connector is running and healthy!"
else
  echo "WARNING: Service started, but $HEALTH_URL did not respond within 20s. Check: journalctl -u niksms-connector -n 50" >&2
fi

echo "    Management Panel: $BIND_URL"
echo "    Data Directory:   $DATA_DIR"
