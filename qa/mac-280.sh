#!/bin/bash
# The Mac test build (2.9.2's code, numbered 2.8.0): the notice waits for a full-screen app, then Download opens the exact file.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo "hosted runner only"; exit 1; }
SH="$RUNNER_TEMP/shots"; D="$RUNNER_TEMP/live"; mkdir -p "$SH" "$D/codex/sessions" "$D/claude" "$D/app"
export RINGSIDE_DATA="$D" CODEX_HOME="$D/codex" CLAUDE_CONFIG_DIR="$D/claude"
tar -xzf "$1" -C "$D/app"; codesign --force --deep -s - "$D/app/Ringside.app"
echo '{"Version":2,"OnboardingDone":true,"CheckForUpdates":true,"StartAtLogin":false,"ShareAssistantSessions":false,"ShowClaude":true,"ShowCodex":true,"View":"Pill"}' > "$D/settings.json"
cat > "$D/full.swift" <<'S'
import AppKit
let app = NSApplication.shared; app.setActivationPolicy(.regular)
let w = NSWindow(contentRect: NSRect(x: 100, y: 100, width: 600, height: 400), styleMask: [.titled, .resizable, .closable], backing: .buffered, defer: false)
w.collectionBehavior = [.fullScreenPrimary]; w.backgroundColor = .black; w.makeKeyAndOrderFront(nil); app.activate(ignoringOtherApps: true)
DispatchQueue.main.asyncAfter(deadline: .now() + 1) { w.toggleFullScreen(nil) }
Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { _ in print("full:", w.styleMask.contains(.fullScreen), "options:", app.currentSystemPresentationOptions.rawValue, "active:", app.isActive); fflush(stdout) }
app.run()
S
swiftc -o "$D/full" "$D/full.swift"
"$D/app/Ringside.app/Contents/MacOS/Ringside" >"$D/out.log" 2>&1 & P=$!; sleep 12
"$D/full" >"$D/full.log" 2>&1 & F=$!; sleep 125
tail -2 "$D/full.log"; screencapture -x "$SH/mac-full.png" || true; kill -0 $P
grep -q '"NextUpdateNotice": *"' "$D/settings.json" && { echo "The notice did not wait"; exit 1; }
echo "PASS no notice while a full-screen app is in front"
kill $F; for _ in $(seq 45); do grep -q '"NextUpdateNotice": *"' "$D/settings.json" && break; sleep 1; done
grep -q '"NextUpdateNotice": *"' "$D/settings.json" || { echo "no notice"; tail -20 "$D"/*.log; exit 1; }
sleep 2; screencapture -x "$SH/mac-notice.png" || true; echo "PASS notice after the full-screen app closed"; kill -0 $P; kill $P
