#!/usr/bin/env bash
# =============================================================================
#  kazak - Chrome Extension Release Packager (Bash 3.2+ compatible, LF only)
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
EXT_DIR="$REPO_ROOT/chrome-extension"
OUTPUT_DIR="$REPO_ROOT/artifacts"
VERSION=""

usage() {
    printf 'Usage: %s [--version vX.Y.Z] [--output-dir DIR]\n' "$0"
}

while [ $# -gt 0 ]; do
    case "$1" in
        --version)
            if [ $# -lt 2 ]; then
                printf '[ERR] --version requires a value\n' >&2
                exit 1
            fi
            VERSION="$2"
            shift 2
            ;;
        --version=*)
            VERSION="${1#--version=}"
            shift
            ;;
        --output-dir)
            if [ $# -lt 2 ]; then
                printf '[ERR] --output-dir requires a value\n' >&2
                exit 1
            fi
            OUTPUT_DIR="$2"
            shift 2
            ;;
        --output-dir=*)
            OUTPUT_DIR="${1#--output-dir=}"
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            printf '[ERR] Unknown argument: %s\n' "$1" >&2
            usage >&2
            exit 1
            ;;
    esac
done

if [ ! -f "$EXT_DIR/manifest.json" ]; then
    printf '[ERR] chrome-extension/manifest.json not found at %s\n' "$EXT_DIR" >&2
    exit 1
fi

if ! command -v node >/dev/null 2>&1; then
    printf '[ERR] Node.js is required to validate Chrome extension files.\n' >&2
    exit 1
fi

printf '[1/4] Checking Chrome extension JS syntax (node --check)...\n'
for js_file in "$EXT_DIR"/*.js; do
    [ -f "$js_file" ] || continue
    printf '  Checking %s\n' "$(basename "$js_file")"
    node --check "$js_file"
done

printf '[2/4] Validating manifest.json and referenced icons...\n'
MANIFEST_VERSION="$(node -e '
const fs = require("fs");
const path = require("path");
const extDir = process.argv[1];
const manifest = JSON.parse(fs.readFileSync(path.join(extDir, "manifest.json"), "utf8"));
if (manifest.manifest_version !== 3) {
  throw new Error("Expected manifest_version === 3");
}
if (!manifest.version || typeof manifest.version !== "string") {
  throw new Error("Missing manifest.version");
}
const iconSet = new Set();
for (const v of Object.values(manifest.icons || {})) iconSet.add(v);
for (const v of Object.values((manifest.action && manifest.action.default_icon) || {})) iconSet.add(v);
if (iconSet.size === 0) {
  throw new Error("No icons configured in manifest.json");
}
for (const rel of iconSet) {
  const full = path.join(extDir, rel);
  if (!fs.existsSync(full)) {
    throw new Error("Referenced icon missing: " + rel);
  }
}
process.stdout.write(manifest.version);
' "$EXT_DIR")"

if [ -z "$VERSION" ]; then
    TAG_VERSION="v${MANIFEST_VERSION}"
else
    case "$VERSION" in
        v*) TAG_VERSION="$VERSION" ;;
        *)  TAG_VERSION="v${VERSION}" ;;
    esac
fi

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

STAGE_ROOT="$(mktemp -d)"
cleanup() {
    rm -rf "$STAGE_ROOT"
}
trap cleanup EXIT

STAGE_EXT="$STAGE_ROOT/chrome-extension"
mkdir -p "$STAGE_EXT/icons"

printf '[3/4] Staging clean Chrome extension files...\n'
cp "$EXT_DIR/manifest.json" "$STAGE_EXT/"
cp "$EXT_DIR/popup.html" "$STAGE_EXT/"
if [ -f "$EXT_DIR/README.md" ]; then
    cp "$EXT_DIR/README.md" "$STAGE_EXT/"
fi
for js_file in "$EXT_DIR"/*.js; do
    [ -f "$js_file" ] || continue
    cp "$js_file" "$STAGE_EXT/"
done
for icon_file in "$EXT_DIR"/icons/*.png; do
    [ -f "$icon_file" ] || continue
    cp "$icon_file" "$STAGE_EXT/icons/"
done

ZIP_NAME="kazak-${TAG_VERSION}-chrome-extension.zip"
ZIP_PATH="$OUTPUT_DIR/$ZIP_NAME"
rm -f "$ZIP_PATH"

printf '[4/4] Creating %s...\n' "$ZIP_NAME"
if command -v zip >/dev/null 2>&1; then
    (cd "$STAGE_EXT" && zip -rq "$ZIP_PATH" .)
else
    PY_BIN=""
    if command -v python3 >/dev/null 2>&1 && python3 -c "import zipfile" >/dev/null 2>&1; then
        PY_BIN="python3"
    elif command -v python >/dev/null 2>&1 && python -c "import zipfile" >/dev/null 2>&1; then
        PY_BIN="python"
    fi

    if [ -n "$PY_BIN" ]; then
        "$PY_BIN" -c '
import os, sys, zipfile
src, dest = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in os.walk(src):
        for fn in sorted(files):
            full = os.path.join(root, fn)
            rel = os.path.relpath(full, src).replace(os.sep, "/")
            zf.write(full, rel)
' "$STAGE_EXT" "$ZIP_PATH"
    else
        printf '[ERR] Neither zip nor a working python interpreter is available to build the extension archive.\n' >&2
        exit 1
    fi
fi

if command -v sha256sum >/dev/null 2>&1; then
    (cd "$OUTPUT_DIR" && sha256sum "$ZIP_NAME" > "${ZIP_NAME}.sha256")
elif command -v shasum >/dev/null 2>&1; then
    (cd "$OUTPUT_DIR" && shasum -a 256 "$ZIP_NAME" > "${ZIP_NAME}.sha256")
fi

printf '[OK] Packaged Chrome extension: %s\n' "$ZIP_PATH"
