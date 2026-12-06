#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
WEB_DIR="$REPO_ROOT/src/NikSms.Connector.Web"
HOST_PROJ="$REPO_ROOT/src/NikSms.Connector.Host/NikSms.Connector.Host.csproj"
ARTIFACTS_ROOT="$REPO_ROOT/artifacts"

SKIP_FRONTEND=0
SKIP_NUGET=0
VERSION=""
RIDS=()

while [ $# -gt 0 ]; do
  case "$1" in
    --skip-frontend)
      SKIP_FRONTEND=1
      shift
      ;;
    --skip-nuget)
      SKIP_NUGET=1
      shift
      ;;
    --version)
      VERSION="$2"
      shift 2
      ;;
    *)
      RIDS+=("$1")
      shift
      ;;
  esac
done

if [ -z "$VERSION" ]; then
  VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$HOST_PROJ" | head -n 1 | tr -d '[:space:]')"
  VERSION="${VERSION:-1.0.0}"
fi
VERSION="${VERSION#v}"

if [ ${#RIDS[@]} -eq 0 ]; then
  RIDS=("win-x64" "linux-x64" "linux-arm64")
fi

if [ "$SKIP_FRONTEND" -eq 0 ]; then
  echo "==> Building embedded React SPA..."
  pushd "$WEB_DIR" >/dev/null
  if [ ! -d "node_modules" ]; then
    npm ci
  fi
  npm run build
  popd >/dev/null
fi

WEB_RELEASE_ROOT="$ARTIFACTS_ROOT/web-release"
RELEASE_VERSION_DIR="$WEB_RELEASE_ROOT/releases/v$VERSION"
NUGET_OUT_DIR="$ARTIFACTS_ROOT/nuget"

mkdir -p "$ARTIFACTS_ROOT" "$RELEASE_VERSION_DIR"
SUMS_FILE="$ARTIFACTS_ROOT/SHA256SUMS.txt"
ARCHIVE_SUMS_FILE="$RELEASE_VERSION_DIR/SHA256SUMS.txt"
: > "$SUMS_FILE"
: > "$ARCHIVE_SUMS_FILE"

hash_file() {
  local file="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$file" | awk '{print $1}'
  else
    shasum -a 256 "$file" | awk '{print $1}'
  fi
}

for rid in "${RIDS[@]}"; do
  OUT_DIR="$ARTIFACTS_ROOT/$rid"
  rm -rf "$OUT_DIR"
  mkdir -p "$OUT_DIR"

  echo "==> Publishing single-file self-contained binary for $rid (v$VERSION)..."
  dotnet publish "$HOST_PROJ" \
    -c Release \
    -r "$rid" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:DebugType=none \
    -p:Version="$VERSION" \
    -o "$OUT_DIR"

  if [[ "$rid" == win-* ]]; then
    cp -r "$REPO_ROOT/deploy/windows/." "$OUT_DIR/"
    BIN_NAME="niksms-connector.exe"
    ARCHIVE_NAME="niksms-connector-$rid.zip"
    ARCHIVE_PATH="$RELEASE_VERSION_DIR/$ARCHIVE_NAME"
    rm -f "$ARCHIVE_PATH"
    if command -v zip >/dev/null 2>&1; then
      (cd "$OUT_DIR" && zip -qr "$ARCHIVE_PATH" .)
    else
      python3 -c "import shutil, sys; shutil.make_archive(sys.argv[1][:-4], 'zip', sys.argv[2])" "$ARCHIVE_PATH" "$OUT_DIR"
    fi
  else
    cp -r "$REPO_ROOT/deploy/linux/." "$OUT_DIR/"
    chmod +x "$OUT_DIR/niksms-connector" "$OUT_DIR/install-linux.sh" 2>/dev/null || true
    BIN_NAME="niksms-connector"
    ARCHIVE_NAME="niksms-connector-$rid.tar.gz"
    ARCHIVE_PATH="$RELEASE_VERSION_DIR/$ARCHIVE_NAME"
    rm -f "$ARCHIVE_PATH"
    tar -czf "$ARCHIVE_PATH" -C "$OUT_DIR" .
  fi

  if [ -f "$OUT_DIR/$BIN_NAME" ]; then
    HASH="$(hash_file "$OUT_DIR/$BIN_NAME")"
    echo "$HASH  $rid/$BIN_NAME" >> "$SUMS_FILE"
  fi

  if [ -f "$ARCHIVE_PATH" ]; then
    ARCHIVE_HASH="$(hash_file "$ARCHIVE_PATH")"
    echo "$ARCHIVE_HASH  $ARCHIVE_NAME" >> "$ARCHIVE_SUMS_FILE"
  fi
done

cp "$REPO_ROOT/deploy/web/install.sh" "$WEB_RELEASE_ROOT/install.sh"
cp "$REPO_ROOT/deploy/web/install.ps1" "$WEB_RELEASE_ROOT/install.ps1"
chmod +x "$WEB_RELEASE_ROOT/install.sh"

RELEASED_AT_UTC="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
cat > "$WEB_RELEASE_ROOT/latest.json" <<EOF
{
  "version": "$VERSION",
  "releasedAtUtc": "$RELEASED_AT_UTC",
  "basePath": "releases/v$VERSION"
}
EOF

if [ "$SKIP_NUGET" -eq 0 ]; then
  echo "==> Packing NuGet Global Tool (Kendez.NikSms.Connector v$VERSION)..."
  mkdir -p "$NUGET_OUT_DIR"
  dotnet pack "$HOST_PROJ" -c Release -p:Version="$VERSION" -o "$NUGET_OUT_DIR"
fi

echo "==> Publish complete!"
echo "    Checksums:   $SUMS_FILE"
echo "    Web Release: $WEB_RELEASE_ROOT"
if [ "$SKIP_NUGET" -eq 0 ]; then
  echo "    NuGet Pack:  $NUGET_OUT_DIR"
fi
