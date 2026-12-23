#!/bin/bash
# The public 2.9.1 AppImage follows its notice through to the public 2.9.2.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo "hosted runner only"; exit 1; }
APP="$1"; TO="$2"; SH="$RUNNER_TEMP/shots"; D="$RUNNER_TEMP/live"; mkdir -p "$SH" "$D/codex/sessions" "$D/claude"
export RINGSIDE_DATA="$D" CODEX_HOME="$D/codex" CLAUDE_CONFIG_DIR="$D/claude" DISPLAY=:77
Xvfb :77 -screen 0 1280x800x24 >/dev/null 2>&1 & sleep 2; openbox >/dev/null 2>&1 & sleep 2
echo '{"Version":2,"OnboardingDone":true,"CheckForUpdates":true,"StartAtLogin":false,"ShareAssistantSessions":false,"ShowClaude":true,"ShowCodex":true,"View":"Pill"}' > "$D/settings.json"
chmod +x "$APP"; "$APP" >"$D/out.log" 2>&1 &
# 2.9.1 checks after 90 seconds and shows its card for 7.
CARD=
for _ in $(seq 400); do
  CARD=$(xdotool search --onlyvisible --name '.*' 2>/dev/null | while read -r w; do eval "$(xdotool getwindowgeometry --shell "$w" 2>/dev/null)"; echo "$WINDOW $X $Y $WIDTH $HEIGHT"; done | awk '$4>300 && $4<420 && $5>110 && $5<220' | tail -1) || true
  [ -n "$CARD" ] && break; sleep 0.5
done
[ -n "$CARD" ] || { echo "no notice"; tail -20 "$D"/*.log; import -window root "$SH/linux291-none.png"; exit 1; }
read -r _ CX CY CW CH <<< "$CARD"; echo "card $CARD"
xdotool mousemove $((CX+90)) $((CY+CH-48)); sleep 0.6; import -window root "$SH/linux291-notice.png"; xdotool click 1
for i in 1 2 3; do sleep 1.5; import -window root "$SH/linux291-progress-$i.png"; done
for _ in $(seq 90); do V=$("$APP" cli --version 2>/dev/null || true); S=$(stat -c %s "$APP"); [ "$S" != "$3" ] && break; sleep 2; done
echo "AppImage size $3 -> $S"; [ "$S" != "$3" ]
sleep 12; pgrep -fa Ringside | head; import -window root "$SH/linux291-after.png"
python3 - "$D/settings.json" "$TO" <<'P'
import json,sys
s=json.load(open(sys.argv[1])); assert s['View']=='Pill'; assert s.get('LastRunVersion')==sys.argv[2],s.get('LastRunVersion'); print('PASS updated to',sys.argv[2],'and restarted, settings kept')
P
