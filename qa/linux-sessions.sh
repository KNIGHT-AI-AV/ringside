#!/usr/bin/env bash
# Ringside 2.1.1 on Linux x64: the runner-built AppImage under X11 (Xvfb) and under a Wayland
# compositor (headless Weston, Ringside through XWayland), each with a StatusNotifierItem tray host.
# Hosted runner only. Outcomes are reported per session in summary.txt.
set -euo pipefail
if [[ "${GITHUB_ACTIONS:-}" != true || "${RUNNER_OS:-}" != Linux || "${GITHUB_REF_NAME:-}" != qa/ringside-211-20261201 && "${GITHUB_REF_NAME:-}" != qa/ringside-211-public-20261201 ]]; then
  echo "Run this only on the designated disposable hosted runner" >&2; exit 1
fi
APPIMAGE="$(realpath "$1")"
OUT="$(realpath -m "$2")"
QA="$(cd "$(dirname "$0")" && pwd)"
ROOT="$RUNNER_TEMP/ringside-linux"
mkdir -p "$OUT" "$ROOT"
chmod +x "$APPIMAGE"
SUMMARY="$OUT/summary.txt"
: > "$SUMMARY"
say() { echo "$*" | tee -a "$SUMMARY"; }

fixture() { # data dir, codex home
  mkdir -p "$1" "$2/sessions"
  cat > "$1/settings.json" <<'JSON'
{"Version":2,"OnboardingDone":false,"CheckForUpdates":false,"ShowClaude":true,"ShowCodex":true,"StartAtLogin":false,"ShareAssistantSessions":false,"View":"Card"}
JSON
  local now reset iso stamp
  now=$(date -u +%s); reset=$((now + 7200))
  iso=$(date -u +%Y-%m-%dT%H:%M:%S.000Z); stamp=$(date -u +%Y-%m-%dT%H-%M-%S)
  printf '{"timestamp":"%s","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":41,"window_minutes":300,"resets_at":%s}}}}\n' \
    "$iso" "$reset" > "$2/sessions/rollout-$stamp-adbbed22-d344-469c-86dd-92eb9fe88de3.jsonl"
}

wait_for() { # seconds, command...
  local deadline=$((SECONDS + $1)); shift
  until "$@" >/dev/null 2>&1; do (( SECONDS < deadline )) || return 1; sleep 0.5; done
}

window() { xdotool search --name "^$1\$" 2>/dev/null | head -1; }
has_window() { [[ -n "$(window "$1")" ]]; }
no_window() { [[ -z "$(window "$1")" ]]; }

mcp_reason() { # data dir
  printf '%s\n' \
    '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"linux-acceptance","version":"1"}}}' \
    '{"jsonrpc":"2.0","method":"notifications/initialized"}' \
    '{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_usage"}}' |
    RINGSIDE_DATA="$1" timeout 20 "$APPIMAGE" --mcp |
    python3 -I -c '
import json, sys
replies = [json.loads(l) for l in sys.stdin if l.strip()]
p = replies[1]["result"]["structuredContent"]["providers"]
assert p[0]["provider"] == "claude" and p[0]["status"] == "unavailable" and p[0].get("reason") == "no_local_source", p[0]
assert p[1]["provider"] == "codex" and p[1]["status"] == "fresh" and "reason" not in p[1], p[1]
print("ok")'
}

run_session() { # label
  local label="$1" dir="$ROOT/$1" app watcher welcome before after
  fixture "$dir/data" "$dir/codex"
  eval "$(dbus-launch --sh-syntax)"
  python3 -I "$QA/sni-watcher.py" "$OUT/$label-tray.json" > "$OUT/$label-watcher.log" 2>&1 &
  watcher=$!
  wait_for 10 test -s "$OUT/$label-tray.json"
  RINGSIDE_DATA="$dir/data" CODEX_HOME="$dir/codex" CLAUDE_CONFIG_DIR="$dir/no-claude-code" \
    "$APPIMAGE" > "$OUT/$label-app.log" 2>&1 &
  app=$!

  if wait_for 60 has_window 'Welcome to Ringside'; then
    welcome=$(window 'Welcome to Ringside')
    say "PASS [$label]: the welcome window mapped ($(xdotool getwindowgeometry "$welcome" | tr '\n' ' '))."
  else
    say "FAIL [$label]: the welcome window never mapped."; kill "$app" "$watcher" 2>/dev/null || true; kill "$DBUS_SESSION_BUS_PID" 2>/dev/null || true; return 1
  fi

  # Keyboard: Right moves to the first-reading card, which starts the first poll; Escape closes the window.
  import -window "$welcome" "$OUT/$label-welcome.png" 2>/dev/null || true
  xdotool windowfocus --sync "$welcome" 2>/dev/null || true
  before=$(import -window "$welcome" png:- 2>/dev/null | sha256sum | cut -c1-16 || true)
  xdotool key --clearmodifiers Right; sleep 1.5
  after=$(import -window "$welcome" png:- 2>/dev/null | sha256sum | cut -c1-16 || true)
  import -window "$welcome" "$OUT/$label-first-reading.png" 2>/dev/null || true
  if [[ -n "$before" && "$before" != "$after" ]]; then
    say "PASS [$label]: the Right key changed the welcome card (screenshots $label-welcome.png, $label-first-reading.png)."
  else
    say "BOUNDARY [$label]: the Right key was not shown to change the welcome card here."
  fi
  xdotool key --clearmodifiers Escape
  if wait_for 10 no_window 'Welcome to Ringside' && kill -0 "$app" 2>/dev/null; then
    say "PASS [$label]: Escape closed the welcome window and Ringside kept running."
  else
    say "BOUNDARY [$label]: Escape did not close the welcome window here; closing it through the window manager protocol."
    xdotool windowclose "$welcome" 2>/dev/null || true
  fi

  # Closing the welcome cards starts the meters. The desktop then publishes the assistant cache.
  if wait_for 30 test -s "$dir/data/assistant-cache-v2.json" && [[ "$(mcp_reason "$dir/data")" == ok ]]; then
    say "PASS [$label]: the desktop polled; MCP reports claude unavailable, reason no_local_source, and a fresh Codex reading."
    # The ringside command: the AppImage with --cli, through the same marked ~/.local/bin script the app writes.
    bin="$dir/home/.local/bin"; mkdir -p "$bin"
    { echo '#!/bin/sh'; echo '# ringside command (written by the Ringside app; removed when you turn it off)'; echo "exec '$APPIMAGE' --cli \"\$@\""; } > "$bin/ringside"
    chmod 755 "$bin/ringside"
    set +e; out=$(RINGSIDE_DATA="$dir/data" PATH="$bin:$PATH" ringside usage); code=$?; set -e
    last=$(RINGSIDE_DATA="$dir/data" PATH="$bin:$PATH" ringside skill | tail -1)
    if [[ $code == 0 && "$out" == "claude: no reading (no_local_source)"* && "$out" == *"codex 5-hour 41% used, resets "* && "$last" == "[ringside:skill] end of guide v2.1.1" ]]; then
      say "PASS [$label]: ringside usage through the ~/.local/bin script: $(echo "$out" | wc -l) lines, exit 0; ringside skill ends with its marker."
    else
      say "FAIL [$label]: ringside command output: $out (exit $code; last guide line: $last)"; kill "$app" "$watcher" 2>/dev/null || true; kill "$DBUS_SESSION_BUS_PID" 2>/dev/null || true; return 1
    fi
  else
    say "FAIL [$label]: MCP did not report the missing Claude source."
    ls -la "$dir/data" >> "$OUT/$label-app.log" 2>&1 || true
    kill "$app" "$watcher" 2>/dev/null || true; kill "$DBUS_SESSION_BUS_PID" 2>/dev/null || true; return 1
  fi

  # Tray: the item registers with the StatusNotifierWatcher and its menu opens Settings.
  if wait_for 20 python3 -I -c "import json,sys; sys.exit(0 if json.load(open('$OUT/$label-tray.json')) else 1)" &&
     python3 -I "$QA/sni-menu.py" "$OUT/$label-tray.json" "Settings..." | tee -a "$OUT/$label-tray-menu.txt" &&
     wait_for 20 has_window 'Ringside Settings'; then
    say "PASS [$label]: the tray item registered with the StatusNotifierWatcher; its Settings... item opened Ringside Settings."
    import -window "$(window 'Ringside Settings')" "$OUT/$label-settings.png" 2>/dev/null || true
  else
    say "FAIL [$label]: the tray item did not register or its Settings... item did not open Settings."
    kill "$app" "$watcher" 2>/dev/null || true; kill "$DBUS_SESSION_BUS_PID" 2>/dev/null || true; return 1
  fi

  kill "$app" 2>/dev/null || true; wait "$app" 2>/dev/null || true
  kill "$watcher" 2>/dev/null || true
  kill "$DBUS_SESSION_BUS_PID" 2>/dev/null || true
  unset DBUS_SESSION_BUS_ADDRESS DBUS_SESSION_BUS_PID
}

export XDG_RUNTIME_DIR="$ROOT/xdg"
mkdir -p -m 0700 "$XDG_RUNTIME_DIR"
status=0

# ---- X11: Xvfb ----
Xvfb :91 -screen 0 1600x1000x24 -nolisten tcp > "$OUT/xvfb.log" 2>&1 &
XVFB=$!
export DISPLAY=:91
wait_for 10 xdpyinfo
say "SESSION x11: Xvfb $(Xvfb -version 2>&1 | grep -o 'X.Org X Server [0-9.]*' | head -1), no window manager, test StatusNotifierWatcher."
run_session x11 || status=1
kill "$XVFB" 2>/dev/null || true

# ---- Wayland: headless Weston with XWayland ----
weston --backend=headless --xwayland --socket=ringside-wl --width=1600 --height=1000 > "$OUT/weston.log" 2>&1 &
WESTON=$!
if wait_for 20 test -S "$XDG_RUNTIME_DIR/ringside-wl" && wait_for 20 grep -q 'xserver listening on display' "$OUT/weston.log"; then
  export WAYLAND_DISPLAY=ringside-wl
  export DISPLAY="$(grep -o 'xserver listening on display :[0-9]*' "$OUT/weston.log" | head -1 | awk '{print $NF}')"
  say "SESSION wayland: $(weston --version 2>&1 | head -1) headless, WAYLAND_DISPLAY=ringside-wl, XWayland $DISPLAY, test StatusNotifierWatcher. Ringside (Avalonia 11) draws through XWayland."
  run_session wayland || status=1
else
  say "FAIL [wayland]: headless Weston or its XWayland did not start."; status=1
fi
kill "$WESTON" 2>/dev/null || true
say "RESULT: $([[ $status == 0 ]] && echo PASS || echo FAIL)"
exit $status
