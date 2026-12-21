#!/usr/bin/env bash
# =============================================================================
#  kazak - Mock Vision Stack Launcher (Linux & macOS, Bash 3.2+ compatible)
#  Launches Core brain-backend + mock_vision.py
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$SCRIPT_DIR"

PRESET_URLS="${ASPNETCORE_URLS:-}"
# Load .env if present
if [ -f "$SCRIPT_DIR/.env" ]; then
    set -a
    # shellcheck disable=SC1091
    . "$SCRIPT_DIR/.env"
    set +a
fi
if [ -n "$PRESET_URLS" ]; then
    export ASPNETCORE_URLS="$PRESET_URLS"
fi

# Ensure local bootstrapped .dotnet is available if needed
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

if ! command -v dotnet >/dev/null 2>&1; then
    printf '[ERR] .NET 9 SDK not found. Run ./setup_linux.sh first.\n' >&2
    exit 1
fi
if ! command -v python3 >/dev/null 2>&1; then
    printf '[ERR] python3 not found. Install Python 3.11+ to use vision-module.\n' >&2
    exit 1
fi

printf '===================================================\n'
printf ' kazak - Mock Vision Stack Launcher\n'
printf '===================================================\n'

printf '[1/4] Stopping any previous kazak processes...\n'
bash "$SCRIPT_DIR/STOP_HERE.sh" --quiet

if [ -z "${Stockfish__EnginePath:-}" ]; then
    if [ -x "$SCRIPT_DIR/brain-backend/Engine/stockfish" ]; then
        export Stockfish__EnginePath="Engine/stockfish"
    elif command -v stockfish >/dev/null 2>&1; then
        export Stockfish__EnginePath="$(command -v stockfish)"
    fi
fi
if [ -z "${ASPNETCORE_URLS:-}" ]; then
    export ASPNETCORE_URLS="http://localhost:5000"
fi

if [ ! -f "$SCRIPT_DIR/brain-backend/bin/Release/net9.0/BrainBackend.dll" ]; then
    printf '[2/4] Building brain-backend (Release)...\n'
    dotnet build "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -c Release
else
    printf '[2/4] Using existing Release build of brain-backend.\n'
fi

if [ -d "$SCRIPT_DIR/vision-module/venv" ] && [ ! -f "$SCRIPT_DIR/vision-module/venv/bin/activate" ]; then
    printf '[3/4] Recreating vision-module venv for POSIX...\n'
    rm -rf "$SCRIPT_DIR/vision-module/venv"
fi
if [ ! -d "$SCRIPT_DIR/vision-module/venv" ]; then
    printf '[3/4] Creating vision-module Python venv on demand...\n'
    python3 -m venv "$SCRIPT_DIR/vision-module/venv"
    "$SCRIPT_DIR/vision-module/venv/bin/pip" install -r "$SCRIPT_DIR/vision-module/requirements.txt"
else
    printf '[3/4] vision-module Python venv ready.\n'
fi

PID_FILE="$SCRIPT_DIR/.kazak.pids"
rm -f "$PID_FILE"

printf '[4/4] Starting brain-backend and mock_vision...\n'

dotnet run --no-build --no-launch-profile -c Release --project "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -- --urls "$ASPNETCORE_URLS" &
BACKEND_PID=$!
printf '%s\n' "$BACKEND_PID" > "$SCRIPT_DIR/.backend.pid"
printf '%s\n' "$BACKEND_PID" >> "$PID_FILE"

sleep 3

(cd "$SCRIPT_DIR/vision-module" && ./venv/bin/python mock_vision.py) &
VISION_PID=$!
printf '%s\n' "$VISION_PID" >> "$PID_FILE"

cleanup() {
    printf '\nStopping kazak mock vision stack...\n'
    for pid in "$VISION_PID" "$BACKEND_PID"; do
        pkill -P "$pid" >/dev/null 2>&1 || true
        kill "$pid" >/dev/null 2>&1 || true
    done
    pkill -f "$SCRIPT_DIR/brain-backend/Engine/stockfish" >/dev/null 2>&1 || true
    rm -f "$PID_FILE" "$SCRIPT_DIR/.backend.pid"
    printf 'All mock services stopped.\n'
    exit 0
}
trap cleanup INT TERM

printf '===================================================\n'
printf ' kazak MOCK VISION STACK STARTED\n'
printf '   Backend PID:     %s (%s)\n' "$BACKEND_PID" "$ASPNETCORE_URLS"
printf '   Mock Vision PID: %s\n' "$VISION_PID"
printf ' Press Ctrl+C to stop all services cleanly.\n'
printf '===================================================\n'

wait
