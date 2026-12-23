#!/bin/bash
# The public Mac download, as a stranger gets it: quarantined, checked by Gatekeeper, opened.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo "hosted runner only"; exit 1; }
SH="$RUNNER_TEMP/shots"; mkdir -p "$SH"; cd "$RUNNER_TEMP"
curl -fsSLO https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-osx-arm64.zip
echo "$1  Ringside-osx-arm64.zip" | shasum -a 256 -c
xattr -w com.apple.quarantine "0081;00000000;Safari;" Ringside-osx-arm64.zip; mkdir app; ditto -x -k Ringside-osx-arm64.zip app
A=app/Ringside.app; codesign --verify --deep --strict "$A"; spctl -a -vv "$A" 2>&1; xcrun stapler validate "$A" | tail -1
/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$A/Contents/Info.plist"
open "$A"; sleep 20; screencapture -x "$SH/mac-live.png" || true
pgrep -fl Ringside; echo "PASS public Mac download opens"
