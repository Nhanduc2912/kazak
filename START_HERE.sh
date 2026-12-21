#!/usr/bin/env bash
# =============================================================================
#  kazak - Core Launcher (Linux & macOS, Bash 3.2+ compatible)
# =============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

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

printf '===================================================\n'
printf ' kazak - Core Launcher (brain-backend on port 5000)\n'
printf '===================================================\n'

printf '[1/3] Stopping any previous kazak instance...\n'
bash "$SCRIPT_DIR/STOP_HERE.sh" --quiet

# Auto-detect Stockfish if Stockfish__EnginePath is unset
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
    printf '[2/3] Building brain-backend (Release)...\n'
    dotnet build "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -c Release
else
    printf '[2/3] Using existing Release build of brain-backend.\n'
fi

printf '[3/3] Starting Core brain-backend on %s...\n' "$ASPNETCORE_URLS"
dotnet run --no-build --no-launch-profile -c Release --project "$SCRIPT_DIR/brain-backend/brain-backend.csproj" -- --urls "$ASPNETCORE_URLS" &
BACKEND_PID=$!
printf '%s\n' "$BACKEND_PID" > "$SCRIPT_DIR/.backend.pid"

cleanup() {
    printf '\nStopping Core brain-backend (PID: %s)...\n' "$BACKEND_PID"
    pkill -P "$BACKEND_PID" >/dev/null 2>&1 || true
    kill "$BACKEND_PID" >/dev/null 2>&1 || true
    pkill -f "$SCRIPT_DIR/brain-backend/Engine/stockfish" >/dev/null 2>&1 || true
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
