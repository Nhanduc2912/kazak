#!/usr/bin/env bash
# =============================================================================
#  kazak - Zero-Prerequisite Linux & macOS Setup Script
#  Compatible with Bash 3.2+ (macOS default Bash & Linux Bash)
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

NON_INTERACTIVE=0
WITH_DESKTOP=0
NO_DESKTOP=0

if [ "${CI:-}" = "true" ]; then
    NON_INTERACTIVE=1
fi

print_help() {
    cat <<'EOF'
Usage: ./setup_linux.sh [OPTIONS]

Zero-prerequisite setup for kazak on Linux and macOS:
  - Bootstraps .NET 9 SDK locally into .dotnet/ if missing
  - Downloads and verifies Stockfish 17 (with non-AVX2 fallback)
  - Builds brain-backend (Release)
  - Optionally pre-builds Kazak.Desktop (Avalonia GUI)

Options:
  --with-desktop      Explicitly restore & build Kazak.Desktop (Release)
  --no-desktop        Skip optional Kazak.Desktop pre-build even if GUI is detected
  --non-interactive   Run without interactive prompts (-y / --yes)
  -h, --help          Show this help message and exit
EOF
}

for arg in "$@"; do
    case "$arg" in
        --non-interactive|-y|--yes)
            NON_INTERACTIVE=1
            ;;
        --with-desktop)
            WITH_DESKTOP=1
            NO_DESKTOP=0
            ;;
        --no-desktop)
            NO_DESKTOP=1
            WITH_DESKTOP=0
            ;;
        -h|--help)
            print_help
            exit 0
            ;;
        *)
            printf '[ERR] Unknown option: %s\n' "$arg" >&2
            printf 'Run ./setup_linux.sh --help for usage.\n' >&2
            exit 2
            ;;
    esac
done

TMP_CLEANUP_DIR=""
cleanup_tmp() {
    if [ -n "$TMP_CLEANUP_DIR" ] && [ -d "$TMP_CLEANUP_DIR" ]; then
        rm -rf "$TMP_CLEANUP_DIR"
    fi
}
trap cleanup_tmp EXIT

log_step()  { printf '\n==========================================\n  %s\n==========================================\n' "$1"; }
log_info()  { printf '[INFO] %s\n' "$1"; }
log_ok()    { printf '[OK]   %s\n' "$1"; }
log_warn()  { printf '[WARN] %s\n' "$1"; }
log_error() { printf '[ERR]  %s\n' "$1" >&2; }

# Safely load .env if already present
if [ -f "$SCRIPT_DIR/.env" ]; then
    set -a
    # shellcheck disable=SC1091
    . "$SCRIPT_DIR/.env"
    set +a
fi

# -----------------------------------------------------------------------------
# Step 0: OS & Architecture Detection (No Distro Hardcoding)
# -----------------------------------------------------------------------------
log_step "0/5 - OS & Architecture Detection"

OS_NAME="$(uname -s)"
ARCH="$(uname -m)"
log_info "Detected OS: $OS_NAME, Arch: $ARCH"

case "$OS_NAME" in
    Linux|Darwin)
        ;;
    *)
        log_error "Unsupported OS: $OS_NAME (expected Linux or Darwin)"
        exit 1
        ;;
esac

has_gui_env() {
    if [ "$OS_NAME" = "Darwin" ]; then
        if [ -n "${SSH_CONNECTION:-}" ] && [ -z "${DISPLAY:-}" ]; then
            return 1
        fi
        return 0
    fi
    if [ -n "${DISPLAY:-}" ] || [ -n "${WAYLAND_DISPLAY:-}" ]; then
        return 0
    fi
    return 1
}

# -----------------------------------------------------------------------------
# Step 1: Minimal Tool Check (curl/wget, tar)
# -----------------------------------------------------------------------------
log_step "1/5 - Minimal Tool Check"

run_as_root() {
    if [ "$(id -u)" -eq 0 ]; then
        "$@"
    elif command -v sudo >/dev/null 2>&1; then
        sudo "$@"
    else
        log_error "Root privileges or sudo required to run: $*"
        return 1
    fi
}

install_system_pkg() {
    pkg="$1"
    if [ "$OS_NAME" = "Darwin" ]; then
        if command -v brew >/dev/null 2>&1; then
            brew install "$pkg"
            return $?
        fi
        return 1
    fi

    if command -v apt-get >/dev/null 2>&1; then
        run_as_root apt-get update -qq
        run_as_root apt-get install -y "$pkg"
    elif command -v dnf >/dev/null 2>&1; then
        run_as_root dnf install -y "$pkg"
    elif command -v pacman >/dev/null 2>&1; then
        run_as_root pacman -Sy --noconfirm "$pkg"
    elif command -v zypper >/dev/null 2>&1; then
        run_as_root zypper --non-interactive install "$pkg"
    elif command -v apk >/dev/null 2>&1; then
        run_as_root apk add --no-cache "$pkg"
    else
        return 1
    fi
}

if ! command -v curl >/dev/null 2>&1 && ! command -v wget >/dev/null 2>&1; then
    log_warn "Neither curl nor wget found; attempting to install curl..."
    install_system_pkg curl || {
        log_error "Could not install curl. Please install curl or wget manually."
        exit 1
    }
fi

if ! command -v tar >/dev/null 2>&1; then
    log_warn "tar not found; attempting to install tar..."
    install_system_pkg tar || {
        log_error "Could not install tar. Please install tar manually."
        exit 1
    }
fi

download_file() {
    url="$1"
    dest="$2"
    if command -v curl >/dev/null 2>&1; then
        curl -fsSL --retry 2 --connect-timeout 20 -o "$dest" "$url"
    else
        wget -q -O "$dest" "$url"
    fi
}

log_ok "Required CLI tools verified."

# -----------------------------------------------------------------------------
# Step 2: .NET 9 SDK Detection & Zero-Prereq Bootstrap
# -----------------------------------------------------------------------------
log_step "2/5 - .NET 9 SDK Detection & Bootstrap"

has_dotnet9() {
    bin="$1"
    [ -x "$bin" ] || return 1
    sdks="$("$bin" --list-sdks 2>/dev/null || true)"
    printf '%s\n' "$sdks" | grep -qE '^9\.'
}

find_dotnet9() {
    if command -v dotnet >/dev/null 2>&1; then
        cmd_dotnet="$(command -v dotnet)"
        if has_dotnet9 "$cmd_dotnet"; then
            printf '%s\n' "$cmd_dotnet"
            return 0
        fi
    fi

    for candidate in \
        "$SCRIPT_DIR/.dotnet/dotnet" \
        "$HOME/.dotnet/dotnet" \
        "/usr/local/share/dotnet/dotnet" \
        "/usr/share/dotnet/dotnet"; do
        if has_dotnet9 "$candidate"; then
            printf '%s\n' "$candidate"
            return 0
        fi
    done

    return 1
}

DOTNET_BIN="$(find_dotnet9 || true)"
USED_LOCAL_DOTNET=0

if [ -n "$DOTNET_BIN" ]; then
    log_ok "Found .NET 9 SDK: $DOTNET_BIN"
else
    log_info ".NET 9 SDK not found. Installing via official dotnet-install.sh..."
    TMP_CLEANUP_DIR="$(mktemp -d)"
    INSTALLER_SH="$TMP_CLEANUP_DIR/dotnet-install.sh"
    download_file "https://dot.net/v1/dotnet-install.sh" "$INSTALLER_SH"
    chmod +x "$INSTALLER_SH"

    mkdir -p "$SCRIPT_DIR/.dotnet"
    bash "$INSTALLER_SH" --channel 9.0 --install-dir "$SCRIPT_DIR/.dotnet" --no-path

    rm -rf "$TMP_CLEANUP_DIR"
    TMP_CLEANUP_DIR=""

    export DOTNET_ROOT="$SCRIPT_DIR/.dotnet"
    export PATH="$SCRIPT_DIR/.dotnet:$PATH"
    USED_LOCAL_DOTNET=1

    DOTNET_BIN="$(find_dotnet9 || true)"
    if [ -z "$DOTNET_BIN" ]; then
        log_error ".NET 9 SDK installation failed. See https://dotnet.microsoft.com/download/dotnet/9.0"
        exit 1
    fi
    log_ok "Bootstrapped .NET 9 SDK at: $DOTNET_BIN"
fi

DOTNET_DIR="$(dirname "$DOTNET_BIN")"
case ":$PATH:" in
    *":$DOTNET_DIR:"*) ;;
    *) export PATH="$DOTNET_DIR:$PATH" ;;
esac
if [ "$DOTNET_DIR" = "$SCRIPT_DIR/.dotnet" ]; then
    export DOTNET_ROOT="$SCRIPT_DIR/.dotnet"
    USED_LOCAL_DOTNET=1
fi

# -----------------------------------------------------------------------------
# Step 3: Stockfish 17 Auto-Download & UCI Smoke Test
# -----------------------------------------------------------------------------
log_step "3/5 - Stockfish 17 Engine Provisioning"

test_stockfish_uci() {
    sf_bin="$1"
    [ -x "$sf_bin" ] || return 1
    sf_out="$(printf 'uci\nisready\nquit\n' | "$sf_bin" 2>/dev/null || true)"
    printf '%s\n' "$sf_out" | grep -q "uciok"
}

download_and_extract_stockfish() {
    sf_url="$1"
    dest_bin="$2"
    TMP_CLEANUP_DIR="$(mktemp -d)"
    archive_path="$TMP_CLEANUP_DIR/stockfish.tar"

    log_info "Downloading Stockfish: $sf_url"
    download_file "$sf_url" "$archive_path"
    tar -xf "$archive_path" -C "$TMP_CLEANUP_DIR"

    found_bin="$(find "$TMP_CLEANUP_DIR" -type f -name "stockfish*" | head -n 1 || true)"
    if [ -z "$found_bin" ]; then
        rm -rf "$TMP_CLEANUP_DIR"
        TMP_CLEANUP_DIR=""
        return 1
    fi

    mkdir -p "$(dirname "$dest_bin")"
    cp "$found_bin" "$dest_bin"
    chmod +x "$dest_bin"

    rm -rf "$TMP_CLEANUP_DIR"
    TMP_CLEANUP_DIR=""
    return 0
}

LOCAL_SF="$SCRIPT_DIR/brain-backend/Engine/stockfish"
RESOLVED_SF=""

if test_stockfish_uci "$LOCAL_SF"; then
    RESOLVED_SF="Engine/stockfish"
    log_ok "Existing local Stockfish passed UCI smoke test: $LOCAL_SF"
elif command -v stockfish >/dev/null 2>&1; then
    SYS_SF="$(command -v stockfish)"
    if test_stockfish_uci "$SYS_SF"; then
        RESOLVED_SF="$SYS_SF"
        log_ok "Existing system Stockfish passed UCI smoke test: $SYS_SF"
    fi
fi

if [ -z "$RESOLVED_SF" ]; then
    SF_BASE_TAG="https://github.com/official-stockfish/Stockfish/releases/download/sf_17"

    if [ "$OS_NAME" = "Darwin" ] && [ "$ARCH" = "arm64" ]; then
        if download_and_extract_stockfish "$SF_BASE_TAG/stockfish-macos-m1-apple-silicon.tar" "$LOCAL_SF" && test_stockfish_uci "$LOCAL_SF"; then
            RESOLVED_SF="Engine/stockfish"
        fi
    elif [ "$OS_NAME" = "Darwin" ] && [ "$ARCH" = "x86_64" ]; then
        AVX2_FLAG="$(sysctl -n hw.optional.avx2_0 2>/dev/null || echo 0)"
        if [ "$AVX2_FLAG" = "1" ]; then
            if download_and_extract_stockfish "$SF_BASE_TAG/stockfish-macos-x86-64-avx2.tar" "$LOCAL_SF" && test_stockfish_uci "$LOCAL_SF"; then
                RESOLVED_SF="Engine/stockfish"
            else
                log_warn "AVX2 macOS Stockfish failed smoke test; falling back to non-AVX2 build..."
                rm -f "$LOCAL_SF"
            fi
        fi
        if [ -z "$RESOLVED_SF" ]; then
            if download_and_extract_stockfish "$SF_BASE_TAG/stockfish-macos-x86-64.tar" "$LOCAL_SF" && test_stockfish_uci "$LOCAL_SF"; then
                RESOLVED_SF="Engine/stockfish"
            fi
        fi
    elif [ "$OS_NAME" = "Linux" ] && [ "$ARCH" = "x86_64" ]; then
        HAS_AVX2=0
        if [ -r /proc/cpuinfo ] && grep -qiw "avx2" /proc/cpuinfo 2>/dev/null; then
            HAS_AVX2=1
        fi
        if [ "$HAS_AVX2" -eq 1 ]; then
            if download_and_extract_stockfish "$SF_BASE_TAG/stockfish-ubuntu-x86-64-avx2.tar" "$LOCAL_SF" && test_stockfish_uci "$LOCAL_SF"; then
                RESOLVED_SF="Engine/stockfish"
            else
                log_warn "AVX2 Linux Stockfish failed smoke test; falling back to non-AVX2 build..."
                rm -f "$LOCAL_SF"
            fi
        fi
        if [ -z "$RESOLVED_SF" ]; then
            if download_and_extract_stockfish "$SF_BASE_TAG/stockfish-ubuntu-x86-64.tar" "$LOCAL_SF" && test_stockfish_uci "$LOCAL_SF"; then
                RESOLVED_SF="Engine/stockfish"
            fi
        fi
    elif [ "$OS_NAME" = "Linux" ] && { [ "$ARCH" = "aarch64" ] || [ "$ARCH" = "arm64" ]; }; then
        log_info "Official sf_17 releases do not ship Linux aarch64 tarballs; trying system package manager..."
        install_system_pkg stockfish || true
        if command -v stockfish >/dev/null 2>&1; then
            SYS_SF="$(command -v stockfish)"
            if test_stockfish_uci "$SYS_SF"; then
                RESOLVED_SF="$SYS_SF"
            fi
        fi
        if [ -z "$RESOLVED_SF" ]; then
            log_error "Could not automatically install Stockfish on Linux $ARCH."
            log_error "Install the 'stockfish' package via your distro or build Stockfish from source,"
            log_error "then place the binary at brain-backend/Engine/stockfish or on PATH."
            exit 1
        fi
    else
        log_error "Unsupported OS/architecture combination for automatic Stockfish download: $OS_NAME / $ARCH"
        exit 1
    fi

    if [ -z "$RESOLVED_SF" ]; then
        log_error "Stockfish download or UCI verification failed."
        exit 1
    fi
    log_ok "Stockfish 17 verified (uciok): $RESOLVED_SF"
fi

# -----------------------------------------------------------------------------
# Step 4: Restore & Build brain-backend (and optional Kazak.Desktop)
# -----------------------------------------------------------------------------
log_step "4/5 - Restore & Build brain-backend (Release)"

"$DOTNET_BIN" restore "$SCRIPT_DIR/brain-backend/brain-backend.csproj"
"$DOTNET_BIN" build "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -c Release --no-restore
log_ok "brain-backend Release build succeeded."

DESKTOP_CSPROJ="$SCRIPT_DIR/desktop-app/Kazak.Desktop/Kazak.Desktop.csproj"
DESKTOP_BUILT=0
if [ -f "$DESKTOP_CSPROJ" ]; then
    if [ "$WITH_DESKTOP" -eq 1 ]; then
        log_info "Building Kazak.Desktop (Release) as requested via --with-desktop..."
        "$DOTNET_BIN" restore "$DESKTOP_CSPROJ"
        "$DOTNET_BIN" build "$DESKTOP_CSPROJ" -c Release --no-restore
        DESKTOP_BUILT=1
        log_ok "Kazak.Desktop Release build succeeded."
    elif [ "$NO_DESKTOP" -eq 0 ] && [ "${CI:-}" != "true" ] && has_gui_env; then
        log_info "GUI environment detected; pre-building optional Kazak.Desktop (Release)..."
        if "$DOTNET_BIN" restore "$DESKTOP_CSPROJ" && "$DOTNET_BIN" build "$DESKTOP_CSPROJ" -c Release --no-restore; then
            DESKTOP_BUILT=1
            log_ok "Kazak.Desktop Release build succeeded."
        else
            log_warn "Optional Kazak.Desktop pre-build failed; Lite mode (./START_HERE.sh --lite) is still ready."
        fi
    else
        log_info "Skipping optional Kazak.Desktop pre-build (headless/Lite mode). Pass --with-desktop to build it."
    fi
fi

# -----------------------------------------------------------------------------
# Step 5: Generate .env if absent
# -----------------------------------------------------------------------------
log_step "5/5 - Environment Configuration & Summary"

if [ -f "$SCRIPT_DIR/.env" ]; then
    log_ok "Existing .env preserved."
else
    if [ -f "$SCRIPT_DIR/.env.example" ]; then
        SF_VAL="$RESOLVED_SF" DR_VAL="${DOTNET_ROOT:-}" USE_LOCAL_VAL="$USED_LOCAL_DOTNET" awk '
            BEGIN { sf_done = 0; dr_done = 0 }
            /^Stockfish__EnginePath=/ {
                print "Stockfish__EnginePath=" ENVIRON["SF_VAL"]
                sf_done = 1
                next
            }
            /^DOTNET_ROOT=[[:space:]]*$/ {
                if (ENVIRON["USE_LOCAL_VAL"] == "1" && ENVIRON["DR_VAL"] != "") {
                    print "DOTNET_ROOT=\"" ENVIRON["DR_VAL"] "\""
                    dr_done = 1
                    next
                }
            }
            /^DOTNET_ROOT=/ {
                dr_done = 1
                print
                next
            }
            { print }
            END {
                if (!sf_done) print "Stockfish__EnginePath=" ENVIRON["SF_VAL"]
                if (ENVIRON["USE_LOCAL_VAL"] == "1" && ENVIRON["DR_VAL"] != "" && !dr_done) {
                    print "DOTNET_ROOT=\"" ENVIRON["DR_VAL"] "\""
                }
            }
        ' "$SCRIPT_DIR/.env.example" > "$SCRIPT_DIR/.env"
    else
        {
            printf '# kazak environment configuration\n'
            printf 'Stockfish__EnginePath=%s\n' "$RESOLVED_SF"
            if [ "$USED_LOCAL_DOTNET" -eq 1 ] && [ -n "${DOTNET_ROOT:-}" ]; then
                printf 'DOTNET_ROOT="%s"\n' "$DOTNET_ROOT"
            fi
        } > "$SCRIPT_DIR/.env"
    fi
    log_ok "Generated .env at: $SCRIPT_DIR/.env"
fi

printf '\nSetup complete! (non-interactive=%s, desktop-built=%s)\n' "$NON_INTERACTIVE" "$DESKTOP_BUILT"
printf '  1. Start Lite backend:   ./START_HERE.sh\n'
printf '  2. Start Desktop App:    ./START_HERE.sh --app\n'
printf '  3. Stop all services:    ./STOP_HERE.sh\n'
printf '  4. Chrome Extension:     chrome://extensions/ -> Load unpacked -> chrome-extension/\n\n'
