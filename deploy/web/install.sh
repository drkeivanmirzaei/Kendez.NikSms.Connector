#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${NIKSMS_BASE_URL:-https://webservice.niksms.com/connector}"
VERSION="latest"
BIND_URL="http://127.0.0.1:5080"
UNINSTALL=0
PURGE_DATA=0

while [ $# -gt 0 ]; do
  case "$1" in
    --version)
      VERSION="$2"
      shift 2
      ;;
    --bind-url)
      BIND_URL="$2"
      shift 2
      ;;
    --base-url)
      BASE_URL="$2"
      shift 2
      ;;
    --uninstall)
      UNINSTALL=1
      shift
      ;;
    --purge-data)
      PURGE_DATA=1
      shift
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

BASE_URL="${BASE_URL%/}"

if [ "$(id -u)" -ne 0 ]; then
  echo "Please run as root (e.g. curl -fsSL $BASE_URL/install.sh | sudo bash)." >&2
  exit 1
fi

if [ "$UNINSTALL" -eq 1 ]; then
  echo "==> Uninstalling NikSms Connector..."
  systemctl stop niksms-connector 2>/dev/null || true
  systemctl disable niksms-connector 2>/dev/null || true
  rm -f /etc/systemd/system/niksms-connector.service /usr/local/bin/niksms-connector
  systemctl daemon-reload
  if [ "$PURGE_DATA" -eq 1 ]; then
    rm -rf /var/lib/niksms-connector
    echo "==> Removed data directory /var/lib/niksms-connector."
  else
    echo "==> Data directory preserved at /var/lib/niksms-connector (pass --purge-data to remove)."
  fi
  echo "==> Uninstall complete."
  exit 0
fi

ARCH="$(uname -m)"
case "$ARCH" in
  x86_64|amd64)
    RID="linux-x64"
    ;;
  aarch64|arm64)
    RID="linux-arm64"
    ;;
  *)
    echo "Unsupported CPU architecture: $ARCH. Supported: x86_64/amd64, aarch64/arm64." >&2
    exit 1
    ;;
esac

if ! command -v curl >/dev/null 2>&1; then
  echo "curl is required to install NikSms Connector." >&2
  exit 1
fi

if ! command -v tar >/dev/null 2>&1; then
  echo "tar is required to extract NikSms Connector." >&2
  exit 1
fi

if [ "$VERSION" = "latest" ]; then
  echo "==> Checking latest version from $BASE_URL/latest.json..."
  LATEST_JSON="$(curl -fsSL "$BASE_URL/latest.json")"
  VERSION="$(printf '%s' "$LATEST_JSON" | tr -d '\r\n' | sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')"
  if [ -z "$VERSION" ]; then
    echo "Failed to parse version from $BASE_URL/latest.json" >&2
    exit 1
  fi
fi

VERSION="${VERSION#v}"
ARCHIVE_NAME="niksms-connector-${RID}.tar.gz"
RELEASE_URL="$BASE_URL/releases/v${VERSION}"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

echo "==> Downloading NikSms Connector v${VERSION} (${RID})..."
curl -fsSL "$RELEASE_URL/$ARCHIVE_NAME" -o "$TMP_DIR/$ARCHIVE_NAME"
curl -fsSL "$RELEASE_URL/SHA256SUMS.txt" -o "$TMP_DIR/SHA256SUMS.txt"

if command -v sha256sum >/dev/null 2>&1; then
  EXPECTED_HASH="$(grep -E "[[:space:]]${ARCHIVE_NAME}\$" "$TMP_DIR/SHA256SUMS.txt" | awk '{print $1}' | head -n 1 || true)"
  if [ -z "$EXPECTED_HASH" ]; then
    echo "Checksum entry for $ARCHIVE_NAME not found in SHA256SUMS.txt" >&2
    exit 1
  fi
  ACTUAL_HASH="$(sha256sum "$TMP_DIR/$ARCHIVE_NAME" | awk '{print $1}')"
  if [ "$EXPECTED_HASH" != "$ACTUAL_HASH" ]; then
    echo "SHA256 verification failed for $ARCHIVE_NAME!" >&2
    echo "  Expected: $EXPECTED_HASH" >&2
    echo "  Actual:   $ACTUAL_HASH" >&2
    exit 1
  fi
  echo "==> SHA256 checksum verified."
else
  echo "WARNING: sha256sum not found; skipping checksum verification." >&2
fi

mkdir -p "$TMP_DIR/extract"
tar -xzf "$TMP_DIR/$ARCHIVE_NAME" -C "$TMP_DIR/extract"
chmod +x "$TMP_DIR/extract/install-linux.sh" "$TMP_DIR/extract/niksms-connector"

echo "==> Installing systemd service..."
"$TMP_DIR/extract/install-linux.sh" --bind-url "$BIND_URL"
