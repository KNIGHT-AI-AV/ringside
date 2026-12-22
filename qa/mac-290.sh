#!/bin/bash
# Launches the real 2.9.0 Mac app on a disposable hosted Mac with sample readings, then checks an upgrade from 2.2.2.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] && [ "${RUNNER_ENVIRONMENT:-}" = github-hosted ] || { echo "hosted runner only"; exit 1; }
NEW="$1"; OLD="$2"; W="$RUNNER_TEMP/ringside"; SH="$RUNNER_TEMP/shots"; mkdir -p "$W/data/codex/sessions" "$W/data/claude" "$SH"
export RINGSIDE_DATA="$W/data" CODEX_HOME="$W/data/codex" CLAUDE_CONFIG_DIR="$W/data/claude" RINGSIDE_FIXTURES_ONLY=1
python3 - "$W" <<'P'
import json,sys,datetime as d
w=sys.argv[1]; n=d.datetime.now(d.timezone.utc)
open(w+'/data/codex/sessions/rollout-fixture.jsonl','w').write(json.dumps({"timestamp":n.isoformat(),"type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":41,"window_minutes":300,"resets_at":int(n.timestamp())+3600}}}})+"\n")
json.dump({"Version":2,"OnboardingDone":True,"CheckForUpdates":False,"StartAtLogin":False,"ShareAssistantSessions":False,"ShowClaude":True,"ShowCodex":True,"View":"Card"},open(w+'/data/settings.json','w'))
P
check() { # app folder, version, label
  local app="$1/Ringside.app" v="$2" l="$3" got
  got=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist"); [ "$got" = "$v" ] || { echo "version $got, expected $v"; exit 1; }
  rm -f "$RINGSIDE_DATA/assistant-cache-v2.json"
  "$app/Contents/MacOS/Ringside" >"$W/$l.log" 2>&1 & local pid=$!
  for _ in $(seq 60); do [ -s "$RINGSIDE_DATA/assistant-cache-v2.json" ] && break; kill -0 $pid 2>/dev/null || { echo "$l: app closed"; cat "$W/$l.log"; exit 1; }; sleep 1; done
  sleep 6; screencapture -x "$SH/$l.png" || true
  python3 - "$RINGSIDE_DATA/assistant-cache-v2.json" "$l" <<'P'
import json,sys
c=json.load(open(sys.argv[1])); u=c['codex']['windows'][0]['used_percent']; assert u==41,u; print('PASS',sys.argv[2],'shows Codex',u)
P
  kill -0 $pid; ps -o rss=,etime= -p $pid
  osascript -e 'tell application "System Events" to get name of every window of (first process whose name is "Ringside")' 2>&1 | head -2 || true
  kill $pid; for _ in $(seq 20); do kill -0 $pid 2>/dev/null || break; sleep 0.5; done; kill -9 $pid 2>/dev/null || true
}
mkdir -p "$W/old" "$W/new"; ditto -x -k "$OLD" "$W/old"
codesign --verify --strict "$W/old/Ringside.app"; spctl --assess --type execute --verbose=2 "$W/old/Ringside.app" 2>&1 || true
check "$W/old" 2.2.2 old-222
S1=$(shasum -a 256 "$RINGSIDE_DATA/settings.json" | cut -c1-16)
# The zip exactly as a visitor gets it: marked as downloaded, then checked by Gatekeeper.
xattr -w com.apple.quarantine "0081;$(printf %x $(date +%s));Safari;" "$NEW"
ditto -x -k "$NEW" "$W/new"; A="$W/new/Ringside.app"
xattr -w com.apple.quarantine "0081;$(printf %x $(date +%s));Safari;" "$A"
codesign --verify --deep --strict --verbose=2 "$A" 2>&1 | tail -2
codesign -dvv "$A" 2>&1 | grep -E '^(Authority=Developer ID Application|TeamIdentifier=|Identifier=)|runtime'
xcrun stapler validate "$A"
spctl --assess --type execute --verbose=4 "$A" 2>&1 | tee "$W/spctl.txt"; grep -q 'accepted' "$W/spctl.txt"; grep -q 'Notarized Developer ID' "$W/spctl.txt"
echo "PASS signed, notarized and accepted by Gatekeeper"
check "$W/new" 2.9.0 new-290
echo "settings before/after: $S1 $(shasum -a 256 "$RINGSIDE_DATA/settings.json" | cut -c1-16)"
python3 -c "import json,os;s=json.load(open(os.environ['RINGSIDE_DATA']+'/settings.json'));assert s['View']=='Card' and s['OnboardingDone'] and s['ShowClaude'];print('PASS settings kept after upgrade')"
for v in Pill Orb; do python3 -c "import json,os,sys;p=os.environ['RINGSIDE_DATA']+'/settings.json';s=json.load(open(p));s['View']=sys.argv[1];json.dump(s,open(p,'w'))" $v; check "$W/new" 2.9.0 "new-290-$v"; done
# First launch as a new person: no saved settings.
rm -rf "$RINGSIDE_DATA"; mkdir -p "$RINGSIDE_DATA"
"$W/new/Ringside.app/Contents/MacOS/Ringside" >"$W/first.log" 2>&1 & P=$!; sleep 15; screencapture -x "$SH/first-launch.png" || true; kill -0 $P && echo "PASS first launch stays open"; kill $P; sleep 2
find "$W/new/Ringside.app" -type f -perm +111 -name '*ingside*' | sed "s#$W/new/##"
