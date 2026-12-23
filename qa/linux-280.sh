#!/bin/bash
# The Linux test build (2.9.2's code, numbered 2.8.0): the notice waits for a full-screen X11 window, then updates the AppImage.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo "hosted runner only"; exit 1; }
APP="$1"; TO="$2"; SH="$RUNNER_TEMP/shots"; D="$RUNNER_TEMP/live"; mkdir -p "$SH" "$D/codex/sessions" "$D/claude"
export RINGSIDE_DATA="$D" CODEX_HOME="$D/codex" CLAUDE_CONFIG_DIR="$D/claude" DISPLAY=:77
Xvfb :77 -screen 0 1280x800x24 >/dev/null 2>&1 & sleep 2; openbox >/dev/null 2>&1 & sleep 2
echo '{"Version":2,"OnboardingDone":true,"CheckForUpdates":true,"StartAtLogin":false,"ShareAssistantSessions":false,"ShowClaude":true,"ShowCodex":true,"View":"Pill"}' > "$D/settings.json"
chmod +x "$APP"; "$APP" >"$D/out.log" 2>&1 & sleep 12
xterm -fullscreen -bg black >/dev/null 2>&1 & X=$!; sleep 3
xdotool getactivewindow | xargs xprop -id | grep -E '^_NET_WM_STATE|^WM_CLASS'
sleep 125; import -window root "$SH/linux-full.png"
grep -q '"NextUpdateNotice": *"' "$D/settings.json" && { echo "The notice did not wait"; exit 1; }
echo "PASS no notice while a full-screen window is in front"
kill $X; for _ in $(seq 40); do grep -q '"NextUpdateNotice": *"' "$D/settings.json" && break; sleep 1; done
grep -q '"NextUpdateNotice": *"' "$D/settings.json" || { echo "no notice"; tail -20 "$D"/*.log; exit 1; }
sleep 2; import -window root "$SH/linux-notice.png"; echo "PASS notice after the full-screen window closed"
W=$(xdotool search --onlyvisible --name '.*' 2>/dev/null | while read -r w; do eval "$(xdotool getwindowgeometry --shell "$w")"; echo "$WINDOW $X $Y $WIDTH $HEIGHT $(xdotool getwindowname "$w")"; done); echo "$W"
# The card is about 370 wide at the lower right; Update is its first button.
read -r _ CX CY CW CH _ < <(echo "$W" | awk '$4>300 && $4<420 && $5>110 && $5<220' | tail -1)
xdotool mousemove $((CX+90)) $((CY+CH-48)); sleep 1; import -window root "$SH/linux-hover.png"; xdotool click 1
for i in 1 2 3; do sleep 1.5; import -window root "$SH/linux-progress-$i.png"; done
for _ in $(seq 90); do V=$("$APP" cli --version 2>/dev/null || true); S=$(stat -c %s "$APP"); [ "$S" != "$3" ] && break; sleep 2; done
echo "AppImage size $3 -> $S"; [ "$S" != "$3" ]
sleep 12; pgrep -fa Ringside | head; import -window root "$SH/linux-after.png"
python3 - "$D/settings.json" "$TO" <<'P'
import json,sys
s=json.load(open(sys.argv[1])); assert s['View']=='Pill'; assert s.get('LastRunVersion')==sys.argv[2],s.get('LastRunVersion'); print('PASS updated to',sys.argv[2],'and restarted, settings kept')
P
