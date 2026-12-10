#!/usr/bin/env bash
set -euo pipefail

# Steam launch wrapper for MikuSB on Linux / Proton.
# Usage in Steam Launch Options:
#   "/path/to/MikuSB/steam-launch.sh" %command%

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SERVER_BIN="${SCRIPT_DIR}/MikuSB"
HTTP_PORT="${MIKUSB_HTTP_PORT:-21500}"
GAME_PORT="${MIKUSB_GAME_PORT:-21000}"

# Ensure Proton loads our version.dll proxy next to Game.exe.
if [ -n "${WINEDLLOVERRIDES:-}" ]; then
    case ";${WINEDLLOVERRIDES};" in
        *";version="* ) ;;
        * ) export WINEDLLOVERRIDES="${WINEDLLOVERRIDES};version=n,b" ;;
    esac
else
    export WINEDLLOVERRIDES="version=n,b"
fi

# Prevent host proxy env vars from bypassing MikuSB-Patch.dll's in-process redirects.
unset HTTP_PROXY HTTPS_PROXY ALL_PROXY http_proxy https_proxy all_proxy

is_port_open() {
    local port="$1"
    if (echo >/dev/tcp/127.0.0.1/"$port") >/dev/null 2>&1; then
        return 0
    fi
    return 1
}

SERVER_PID=""
cleanup() {
    local status=$?
    if [ -n "$SERVER_PID" ] && kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "[MikuSB] Stopping MikuSB (pid $SERVER_PID)..." >&2
        kill -TERM "$SERVER_PID" 2>/dev/null || true
        for _ in $(seq 1 20); do
            if ! kill -0 "$SERVER_PID" 2>/dev/null; then
                break
            fi
            sleep 0.25
        done
    fi
    exit "$status"
}

if is_port_open "$HTTP_PORT" && is_port_open "$GAME_PORT"; then
    echo "[MikuSB] Server already running on 127.0.0.1:${HTTP_PORT}/${GAME_PORT}." >&2
else
    if [ ! -x "$SERVER_BIN" ]; then
        echo "[MikuSB] Error: $SERVER_BIN not found or not executable." >&2
        exit 1
    fi

    mkdir -p "${SCRIPT_DIR}/Config/Logs"
    LOG_FILE="${SCRIPT_DIR}/Config/Logs/steam-launcher.log"
    echo "[MikuSB] Starting MikuSB in background (log: $LOG_FILE)..." >&2

    (
        cd "$SCRIPT_DIR"
        exec env MIKUSB_CRASH_UI=0 "$SERVER_BIN" </dev/null >"$LOG_FILE" 2>&1
    ) &
    SERVER_PID=$!
    trap cleanup EXIT INT TERM

    READY=0
    for _ in $(seq 1 120); do
        if ! kill -0 "$SERVER_PID" 2>/dev/null; then
            echo "[MikuSB] Server exited unexpectedly. Check $LOG_FILE" >&2
            exit 1
        fi
        if is_port_open "$HTTP_PORT" && is_port_open "$GAME_PORT"; then
            READY=1
            break
        fi
        sleep 0.25
    done

    if [ "$READY" -ne 1 ]; then
        echo "[MikuSB] Timed out waiting for MikuSB ports ${HTTP_PORT}/${GAME_PORT}." >&2
        exit 1
    fi
    echo "[MikuSB] Server ready." >&2
fi

if [ "$#" -eq 0 ]; then
    echo "[MikuSB] No game command provided. Pass %command% in Steam Launch Options." >&2
    exit 1
fi

"$@"
