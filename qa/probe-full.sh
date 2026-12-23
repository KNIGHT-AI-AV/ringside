#!/bin/bash
# What can a background app see while another app is full screen?
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || exit 1
D="$RUNNER_TEMP/p"; mkdir -p "$D" "$RUNNER_TEMP/shots"; sw_vers -productVersion
cat > "$D/see.swift" <<'S'
import AppKit
let app = NSApplication.shared; app.setActivationPolicy(.accessory)
func say(_ n: Int) {
  let f = NSWorkspace.shared.frontmostApplication
  print("#\(n) options:", app.currentSystemPresentationOptions.rawValue, "menuBar:", NSMenu.menuBarVisible(), "front:", f?.localizedName ?? "-", f?.processIdentifier ?? 0, "screen:", NSScreen.screens.map { "\($0.frame) visible \($0.visibleFrame) safeTop \($0.safeAreaInsets.top)" })
  for w in (CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]]) ?? [] {
    let b = w[kCGWindowBounds as String] as! [String: Any]; let W = (b["Width"] as! NSNumber).doubleValue
    if W >= NSScreen.main!.frame.width - 1 { print("   ", w[kCGWindowOwnerName as String] ?? "-", w[kCGWindowOwnerPID as String]!, "layer", w[kCGWindowLayer as String]!, "alpha", w[kCGWindowAlpha as String]!, b["X"]!, b["Y"]!, b["Width"]!, b["Height"]!) }
  }
  fflush(stdout)
}
var n = 0
Timer.scheduledTimer(withTimeInterval: 4, repeats: true) { _ in n += 1; say(n) }
app.run()
S
cat > "$D/full.swift" <<'S'
import AppKit
let app = NSApplication.shared; app.setActivationPolicy(.regular)
let w = NSWindow(contentRect: NSRect(x: 100, y: 100, width: 600, height: 400), styleMask: [.titled, .resizable, .closable], backing: .buffered, defer: false)
w.collectionBehavior = [.fullScreenPrimary]; w.backgroundColor = .black; w.makeKeyAndOrderFront(nil); app.activate(ignoringOtherApps: true)
func at(_ s: Double, _ t: String, _ f: @escaping () -> Void) { DispatchQueue.main.asyncAfter(deadline: .now() + s) { print("== " + t); fflush(stdout); f() } }
print("== normal window"); fflush(stdout)
at(10, "zoomed") { w.setFrame(NSScreen.main!.visibleFrame, display: true) }
at(20, "native full screen") { w.toggleFullScreen(nil) }
at(34, "left full screen") { w.toggleFullScreen(nil) }
at(46, "game: borderless, menu bar hidden") { app.presentationOptions = [.hideDock, .hideMenuBar]; w.styleMask = [.borderless]; w.setFrame(NSScreen.main!.frame, display: true); w.makeKeyAndOrderFront(nil) }
at(58, "end") { exit(0) }
app.run()
S
swiftc -o "$D/see" "$D/see.swift"; swiftc -o "$D/full" "$D/full.swift"
"$D/see" & S=$!; sleep 6; "$D/full"; kill $S
