#!/usr/bin/env bash
# =============================================================================
#  kazak - Safe Cross-Platform Shutdown Script (Bash 3.2+ compatible)
# =============================================================================
set -u

QUIET=0
for arg in "$@"; do
    case "$arg" in
        --quiet|-q)
            QUIET=1
            ;;
    esac
done
if [ "${CI:-}" = "true" ]; then
    QUIET=1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

log_msg() {
    if [ "$QUIET" -eq 0 ]; then
        printf '%s\n' "$1"
    fi
}

stop_pid_file() {
    pid_file="$1"
    if [ ! -f "$pid_file" ]; then
        return 0
    fi
    stopped_any=0
    while IFS= read -r raw_pid || [ -n "$raw_pid" ]; do
        pid="$(printf '%s' "$raw_pid" | tr -d ' \t\r')"
        case "$pid" in
            ''|*[!0-9]*)
                continue
                ;;
        esac
        if kill -0 "$pid" >/dev/null 2>&1; then
            log_msg "  Stopping tracked PID: $pid"
            pkill -P "$pid" >/dev/null 2>&1 || true
            kill "$pid" >/dev/null 2>&1 || true
            stopped_any=1
        fi
    done < "$pid_file"

    if [ "$stopped_any" -eq 1 ]; then
        sleep 1
        while IFS= read -r raw_pid || [ -n "$raw_pid" ]; do
            pid="$(printf '%s' "$raw_pid" | tr -d ' \t\r')"
            case "$pid" in
                ''|*[!0-9]*)
                    continue
                    ;;
            esac
            if kill -0 "$pid" >/dev/null 2>&1; then
                log_msg "  Force-stopping lingering tracked PID: $pid"
                pkill -9 -P "$pid" >/dev/null 2>&1 || true
                kill -9 "$pid" >/dev/null 2>&1 || true
            fi
        done < "$pid_file"
    fi

    rm -f "$pid_file"
}

log_msg "==================================================="
log_msg " kazak - Safe Shutdown"
log_msg "==================================================="

stop_pid_file ".kazak.pids"
stop_pid_file ".backend.pid"

# Scoped fallback cleanup targeting ONLY processes launched from this directory
pkill -f "$SCRIPT_DIR/brain-backend" >/dev/null 2>&1 || true
pkill -f "$SCRIPT_DIR/brain-backend/Engine/stockfish" >/dev/null 2>&1 || true
pkill -f "$SCRIPT_DIR/backend/BrainBackend" >/dev/null 2>&1 || true
pkill -f "$SCRIPT_DIR/backend/Engine/stockfish" >/dev/null 2>&1 || true
pkill -f "$SCRIPT_DIR/desktop-app/Kazak.Desktop" >/dev/null 2>&1 || true
pkill -f "$SCRIPT_DIR/Kazak.Desktop" >/dev/null 2>&1 || true

log_msg "All kazak services stopped safely."
