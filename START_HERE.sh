#!/usr/bin/env bash
# =============================================================================
#  kazak - Cross-Platform Launcher (Linux & macOS, Bash 3.2+ compatible)
#  Default mode: Lite (terminal brain-backend on port 5000)
#  Optional GUI: --app (Avalonia Kazak.Desktop)
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

MODE=""
NON_INTERACTIVE=0
FALLBACK_LITE=0

if [ "${CI:-}" = "true" ]; then
    NON_INTERACTIVE=1
fi

print_help() {
    cat <<'EOF'
Usage: ./START_HERE.sh [OPTIONS]

Launch kazak on Linux or macOS. Lite mode (terminal brain-backend) is the default.

Options:
  --lite              Start Lite mode (terminal brain-backend only, default)
  --app               Start Avalonia Desktop App (Kazak.Desktop, requires GUI)
  --fallback-lite     With --app, fall back to Lite mode if no GUI is detected
  --non-interactive   Skip interactive mode menu (defaults to Lite unless --app)
  -h, --help          Show this help message and exit

Environment:
  ASPNETCORE_URLS       Backend listen URL (default: http://localhost:5000)
  Stockfish__EnginePath Explicit path to Stockfish binary
  CI=true               Forces non-interactive Lite mode when no mode flag is set
EOF
}

for arg in "$@"; do
    case "$arg" in
        --lite)
            MODE="lite"
            ;;
        --app)
            MODE="app"
            ;;
        --fallback-lite)
            FALLBACK_LITE=1
            ;;
        --non-interactive|-y|--yes)
            NON_INTERACTIVE=1
            ;;
        -h|--help)
            print_help
            exit 0
            ;;
        *)
            printf '[ERR] Unknown option: %s\n' "$arg" >&2
            printf 'Run ./START_HERE.sh --help for usage.\n' >&2
            exit 2
            ;;
    esac
done

PRESET_URLS="${ASPNETCORE_URLS:-}"
# Safely load .env if present
if [ -f "$SCRIPT_DIR/.env" ]; then
    set -a
    # shellcheck disable=SC1091
    . "$SCRIPT_DIR/.env"
    set +a
fi
if [ -n "$PRESET_URLS" ]; then
    export ASPNETCORE_URLS="$PRESET_URLS"
fi
if [ -z "${ASPNETCORE_URLS:-}" ]; then
    export ASPNETCORE_URLS="http://localhost:5000"
fi

# Ensure local bootstrapped .dotnet is available if present
if [ -x "$SCRIPT_DIR/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$SCRIPT_DIR/.dotnet"
    case ":${PATH}:" in
        *":$SCRIPT_DIR/.dotnet:"*) ;;
        *) export PATH="$SCRIPT_DIR/.dotnet:$PATH" ;;
    esac
elif ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$HOME/.dotnet:$PATH"
fi

# Auto-detect Stockfish if Stockfish__EnginePath is unset
if [ -z "${Stockfish__EnginePath:-}" ]; then
    if [ -x "$SCRIPT_DIR/backend/Engine/stockfish" ]; then
        export Stockfish__EnginePath="$SCRIPT_DIR/backend/Engine/stockfish"
    elif [ -x "$SCRIPT_DIR/brain-backend/Engine/stockfish" ]; then
        export Stockfish__EnginePath="Engine/stockfish"
    elif command -v stockfish >/dev/null 2>&1; then
        export Stockfish__EnginePath="$(command -v stockfish)"
    fi
fi

has_gui_env() {
    os_name="$(uname -s 2>/dev/null || echo unknown)"
    if [ "$os_name" = "Darwin" ]; then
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

find_packaged_backend() {
    if [ -x "$SCRIPT_DIR/backend/BrainBackend" ]; then
        printf '%s\n' "$SCRIPT_DIR/backend/BrainBackend"
        return 0
    fi
    if [ -x "$SCRIPT_DIR/BrainBackend" ]; then
        printf '%s\n' "$SCRIPT_DIR/BrainBackend"
        return 0
    fi
    return 1
}

find_packaged_desktop() {
    if [ -x "$SCRIPT_DIR/Kazak.Desktop" ]; then
        printf '%s\n' "$SCRIPT_DIR/Kazak.Desktop"
        return 0
    fi
    return 1
}

require_dotnet() {
    if ! command -v dotnet >/dev/null 2>&1; then
        printf '[ERR] .NET 9 SDK not found. Run ./setup_linux.sh first.\n' >&2
        exit 1
    fi
}

select_mode_if_unset() {
    if [ -n "$MODE" ]; then
        return 0
    fi

    if [ "$NON_INTERACTIVE" -eq 1 ] || [ ! -t 0 ] || ! has_gui_env; then
        MODE="lite"
        return 0
    fi

    # Only offer Desktop App menu if packaged binary or desktop project exists
    if ! find_packaged_desktop >/dev/null 2>&1 && [ ! -f "$SCRIPT_DIR/desktop-app/Kazak.Desktop/Kazak.Desktop.csproj" ]; then
        MODE="lite"
        return 0
    fi

    DEFAULT_CHOICE="1"
    if [ -f "$SCRIPT_DIR/.kazak-launcher" ]; then
        SAVED_CHOICE="$(tr -d ' \t\r\n' < "$SCRIPT_DIR/.kazak-launcher" | tr '[:upper:]' '[:lower:]')"
        case "$SAVED_CHOICE" in
            2|app)
                DEFAULT_CHOICE="2"
                ;;
            1|lite)
                DEFAULT_CHOICE="1"
                ;;
        esac
    fi

    printf '===================================================\n'
    printf ' kazak - Launcher (Linux & macOS)\n'
    printf '===================================================\n'
    printf '\n'
    printf '  Select launch mode:\n'
    printf '    [1] Lite (default) - Terminal brain-backend only (lightweight)\n'
    printf '    [2] App            - Avalonia Desktop App (manages backend)\n'
    printf '\n'
    printf 'Choose [1/2] (default %s, auto-select in 8s): ' "$DEFAULT_CHOICE"

    CHOICE_INPUT=""
    if read -r -t 8 CHOICE_INPUT; then
        :
    else
        printf '\n'
        CHOICE_INPUT="$DEFAULT_CHOICE"
    fi

    CHOICE_NORM="$(printf '%s' "$CHOICE_INPUT" | tr -d ' \t\r\n' | tr '[:upper:]' '[:lower:]')"
    case "$CHOICE_NORM" in
        2|app)
            CHOSEN="2"
            MODE="app"
            ;;
        1|lite)
            CHOSEN="1"
            MODE="lite"
            ;;
        "")
            CHOSEN="$DEFAULT_CHOICE"
            if [ "$CHOSEN" = "2" ]; then
                MODE="app"
            else
                MODE="lite"
            fi
            ;;
        *)
            CHOSEN="$DEFAULT_CHOICE"
            if [ "$CHOSEN" = "2" ]; then
                MODE="app"
            else
                MODE="lite"
            fi
            ;;
    esac

    printf '%s\n' "$CHOSEN" > "$SCRIPT_DIR/.kazak-launcher"
}

launch_lite() {
    printf '===================================================\n'
    printf ' kazak - Core Launcher (Lite Mode on %s)\n' "$ASPNETCORE_URLS"
    printf '===================================================\n'

    printf '[1/3] Stopping any previous kazak instance...\n'
    bash "$SCRIPT_DIR/STOP_HERE.sh" --quiet

    PACKAGED_BACKEND="$(find_packaged_backend || true)"
    if [ -n "$PACKAGED_BACKEND" ]; then
        printf '[2/3] Detected packaged BrainBackend binary: %s\n' "$PACKAGED_BACKEND"
        printf '[3/3] Starting packaged brain-backend on %s...\n' "$ASPNETCORE_URLS"
        "$PACKAGED_BACKEND" --urls "$ASPNETCORE_URLS" &
        BACKEND_PID=$!
    else
        require_dotnet
        if [ ! -f "$SCRIPT_DIR/brain-backend/bin/Release/net9.0/BrainBackend.dll" ]; then
            printf '[2/3] Building brain-backend (Release)...\n'
            dotnet build "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -c Release
        else
            printf '[2/3] Using existing Release build of brain-backend.\n'
        fi

        printf '[3/3] Starting Core brain-backend on %s...\n' "$ASPNETCORE_URLS"
        dotnet run --no-build --no-launch-profile -c Release --project "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -- --urls "$ASPNETCORE_URLS" &
        BACKEND_PID=$!
    fi

    printf '%s\n' "$BACKEND_PID" > "$SCRIPT_DIR/.backend.pid"

    cleanup() {
        printf '\nStopping Core brain-backend (PID: %s)...\n' "$BACKEND_PID"
        pkill -P "$BACKEND_PID" >/dev/null 2>&1 || true
        kill "$BACKEND_PID" >/dev/null 2>&1 || true
        pkill -f "$SCRIPT_DIR/brain-backend/Engine/stockfish" >/dev/null 2>&1 || true
        pkill -f "$SCRIPT_DIR/backend/Engine/stockfish" >/dev/null 2>&1 || true
        rm -f "$SCRIPT_DIR/.backend.pid"
        printf 'Shutdown complete.\n'
        exit 0
    }
    trap cleanup INT TERM

    sleep 3
    printf '\n===================================================\n'
    printf ' kazak CORE BACKEND STARTED (PID: %s)\n' "$BACKEND_PID"
    printf ' Backend URL: %s\n' "$ASPNETCORE_URLS"
    printf ' Status API:  %s/api/analyze/status\n' "$ASPNETCORE_URLS"
    printf ' Press Ctrl+C to stop cleanly.\n'
    printf '===================================================\n'

    wait "$BACKEND_PID"
}

launch_app() {
    if ! has_gui_env; then
        if [ "$FALLBACK_LITE" -eq 1 ]; then
            printf '[WARN] No GUI display detected (DISPLAY/WAYLAND_DISPLAY unset). Falling back to Lite mode.\n' >&2
            launch_lite
            return 0
        fi
        printf '[ERR] Cannot start Desktop App: no GUI display detected (DISPLAY/WAYLAND_DISPLAY unset).\n' >&2
        printf '[ERR] Use ./START_HERE.sh --lite or ./START_HERE.sh --app --fallback-lite in headless environments.\n' >&2
        exit 1
    fi

    printf '===================================================\n'
    printf ' kazak - Desktop App Launcher (Avalonia GUI)\n'
    printf '===================================================\n'

    printf '[1/3] Stopping any previous kazak instance...\n'
    bash "$SCRIPT_DIR/STOP_HERE.sh" --quiet

    DESKTOP_LOG="${TMPDIR:-/tmp}/kazak-desktop.log"
    PACKAGED_DESKTOP="$(find_packaged_desktop || true)"

    if [ -n "$PACKAGED_DESKTOP" ]; then
        printf '[2/3] Detected packaged Kazak.Desktop binary: %s\n' "$PACKAGED_DESKTOP"
        printf '[3/3] Starting packaged Kazak.Desktop...\n'
        nohup "$PACKAGED_DESKTOP" --repo-root "$SCRIPT_DIR" >"$DESKTOP_LOG" 2>&1 &
        DESKTOP_PID=$!
    else
        require_dotnet
        DESKTOP_CSPROJ="$SCRIPT_DIR/desktop-app/Kazak.Desktop/Kazak.Desktop.csproj"
        DESKTOP_BIN="$SCRIPT_DIR/desktop-app/Kazak.Desktop/bin/Release/net9.0/Kazak.Desktop"
        DESKTOP_DLL="$SCRIPT_DIR/desktop-app/Kazak.Desktop/bin/Release/net9.0/Kazak.Desktop.dll"

        if [ ! -f "$DESKTOP_CSPROJ" ]; then
            printf '[ERR] Desktop app project not found: %s\n' "$DESKTOP_CSPROJ" >&2
            exit 1
        fi

        if [ ! -f "$SCRIPT_DIR/brain-backend/bin/Release/net9.0/BrainBackend.dll" ] && ! find_packaged_backend >/dev/null 2>&1; then
            printf '[2/3] Building brain-backend (Release)...\n'
            dotnet build "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -c Release
        fi

        if [ ! -f "$DESKTOP_DLL" ]; then
            printf '[2/3] Building Kazak.Desktop (Release)...\n'
            dotnet build "$DESKTOP_CSPROJ" -c Release
        else
            printf '[2/3] Using existing Release build of Kazak.Desktop.\n'
        fi

        printf '[3/3] Starting Kazak.Desktop (manages backend automatically)...\n'
        if [ -x "$DESKTOP_BIN" ]; then
            nohup "$DESKTOP_BIN" --repo-root "$SCRIPT_DIR" >"$DESKTOP_LOG" 2>&1 &
            DESKTOP_PID=$!
        else
            nohup dotnet "$DESKTOP_DLL" --repo-root "$SCRIPT_DIR" >"$DESKTOP_LOG" 2>&1 &
            DESKTOP_PID=$!
        fi
    fi

    printf '%s\n' "$DESKTOP_PID" > "$SCRIPT_DIR/.kazak.pids"

    sleep 1
    if ! kill -0 "$DESKTOP_PID" >/dev/null 2>&1; then
        printf '[ERR] Kazak.Desktop exited immediately after launch.\n' >&2
        if [ -f "$DESKTOP_LOG" ]; then
            cat "$DESKTOP_LOG" >&2
        fi
        rm -f "$SCRIPT_DIR/.kazak.pids"
        exit 1
    fi

    printf '\n===================================================\n'
    printf ' kazak DESKTOP APP LAUNCHED (PID: %s)\n' "$DESKTOP_PID"
    printf ' The desktop app manages brain-backend automatically.\n'
    printf ' Backend URL: %s\n' "$ASPNETCORE_URLS"
    printf ' Stop all:    ./STOP_HERE.sh\n'
    printf '===================================================\n'
}

select_mode_if_unset

if [ "$MODE" = "app" ]; then
    launch_app
else
    launch_lite
fi
