# Changelog

## 2.9.2 (2026-12-23)

- The Microsoft Store edition now tells you when the Store has a new version, with a button that opens Ringside's page there.
- Update notices come back until you update: the next day, or three days after you choose **Later**. They wait while a full-screen app is in front (on Linux, in an X11 session). A dot beside **About** in Settings marks a waiting update.
- While an update downloads you can see how far it is. If it fails, you can try again or open the downloads.
- See what changed in every version under **Settings → About → What's new**.
- **Report a problem** opens a form with your version and system filled in. You can also suggest an idea, or write to us by email if you don't use GitHub.
- **About** can copy your version and system for a report. It links to the privacy details and lists the open-source parts in Ringside with their licenses.
- If there is no Ringside for your computer, such as an Intel Mac, the update check now says so.
- In the Microsoft Store edition, live limits from Claude Code in the Claude app and VS Code now reach Ringside. After you uninstall that edition, Claude Code goes back to the status line you had.

## 2.9.1 (2026-12-22)

- When you move through Ringside with the keyboard, the selected button, tab or switch now has a rounded outline that matches the app.
- The knob on the size slider is easy to see in light mode.

## 2.9.0 (2026-12-22)

- Choose System, 12-hour or 24-hour under Settings → Look. The Card wraps long reset details and each compact meter names its time window. Thanks to [@natdhep](https://github.com/KNIGHT-AI-AV/ringside/issues/13) for suggesting the 24-hour clock.
- Ringside now reads Claude Code's five-hour and weekly limits independently. Each desktop observation keeps its own age, and an invalid Codex window no longer hides a valid one.
- Recover a hidden meter with **Reset position**. Split meters stay reachable when a display disappears, and the quick panel fits the available screen. Setup and Settings keep their navigation reachable on shorter screens.
- Linux AppImage users can add or remove a personal app menu entry. If the desktop tray is unavailable, reopen Ringside to show the meter.

- Open **Settings → Providers** to connect one Antigravity CLI profile through its status line. See each quota group separately, including remaining counts where no percentage is reported.
- Opt in to see Grok Build coding credits from new updates in the default profile's local log. Grok chat and API spending are separate.
- Enable **GitHub Copilot** to accept account quota snapshots from your own SDK client. Unlimited allowances, expired readings and remaining percentages appear separately.
- When Gemini CLI shows pooled quota, save a manual snapshot with a number for percent left, the CLI's rounded used percentage below 100%, or **Limit reached**. The reset is optional. Replace or delete it at any time.
- Choose **Provider usage** from the tray or widget controls. Turn on quick panel readings to see remaining amounts there. Optional readings stay local and leave the Claude and Codex meters unchanged. Amounts expire at reset or after one hour.
- Native icons keep transparent edges at small sizes, and the light header uses the same symbol as the dark header. The installation guide now distinguishes Windows x64 downloads from the separately updated Microsoft Store edition.

- Ringside now removes an obsolete Claude 5-hour row when a newer desktop reading for the same organization omits that limit at least five hours after its last appearance. Thanks to [@mcruwan](https://github.com/mcruwan/ringside/commit/3ef598baebceaf927b06d986742d511d6b44e9a9) for the five-hour cutoff and regression test.
- When that limit returns, Ringside starts a new history so an old reset estimate cannot hide the new reading.
- A weekly-only update from the Claude app no longer makes an old 5-hour reading look fresh. After 35 minutes, the meter uses the weekly reading if it is still fresh.

## 2.2.2 (2026-12-05)

- Redesigned the control icons and centered the Settings gear. Buttons give brief feedback, and Settings > Look offers Reduce motion.
- The widget controls open below Card, Pill, and Orb so the readings stay visible. Orb labels both providers, and the colored gauges clear when usage is stale or unavailable.
- Open widget controls from the keyboard with the tray menu or the Ringside controls command. Ringside distinguishes unreadable Codex logs from waiting for a reading.

## 2.2.1 (2026-12-05)

- Reread local usage joins an active poll. Closing Ringside while it waits keeps polling and update checks stopped.
- Pill and Orb distinguish Waiting from Unavailable and name each provider and its status or amount for screen readers.
- Claude tooltips show a source only when it supplied a reading.

## 2.2.0 (2026-12-03)

- Get to your first quota reading in two actions and customize the widget afterward.
- Welcome and Settings have clearer text and keyboard focus. Ringside follows your system light or dark appearance.
- Hover over Pill or Orb to see quota details, including when usage is out of date or unavailable, and the available controls.

## 2.1.3 (2026-12-03)

- Switching between Card, Pill and Orb now keeps the widget centered where it was, so the new view no longer jumps to a side, above or below. If the new view would go past a screen edge, it moves back just enough to stay on screen.

## 2.1.2 (2026-12-02)

- Fixed missing or stale Codex readings when a resumed thread keeps writing to a log with an old file timestamp.
- Local MCP tools now describe their results and return a readable error when a tool receives arguments it does not accept.

## 2.1.1 (2026-12-02)

- Reset times now show both forms. The countdown comes first with the clock time beside it, such as resets in 2h 14m (4:34 PM). Choose Clock time in Settings to put the clock first, such as resets at 4:34 PM (in 2h 14m). Hover tips and alerts show both as well.

## 2.1.0 (2026-11-30)

- New ringside command for AI agents: ringside usage prints one short line per limit from Ringside's local cache, with no network calls. ringside skill teaches an agent the commands, and ringside skill install adds a skill for Claude Code and Codex. Turn it on in Settings > Assistants.

## 2.0.9 (2026-11-30)

- When Ringside has no Claude reading, setup and Settings → Assistants now say what Ringside found on this computer: no Claude usage at all, a Claude app usage log without readable limits, or a Claude Code reading without limits. The suggested next step matches, and a connected assistant gets the same reason in its usage reply.
- Screen readers now announce the widget's Settings, view, split, keep-on-top and hide buttons by name, along with the Close buttons on the welcome cards, Settings and notifications.

## 2.0.8 (2026-11-30)

- Let an opted-in assistant read up to four recently observed Claude Code terminal session IDs and observation times through the existing local MCP tool. Claude consent is independent of Codex and ends when Ringside closes.

## 2.0.7 (2026-11-30)

- Check each provider's first usable reading during setup. Settings → Assistants shows the local source, observation age, and a way to reread.
- Copy the installed MCP setup and removal commands for Codex and Claude Code from Settings → Assistants.
- The desktop meter and assistant reads apply the same freshness rules. An unchanged Claude Code status-line redraw keeps the original observation time.

## 2.0.6 (2026-11-29)

- Local MCP clients can read Claude and Codex usage together from Ringside’s cache. Codex session IDs and log write times are available with explicit opt-in.
- Choose **Update** or **Later** when a new release is available for your installation. **Settings → About** keeps the Update action available after you dismiss the notice.
- On macOS, changing Settings keeps the menu-bar app running. Thanks to [mcruwan](https://github.com/KNIGHT-AI-AV/ringside/pull/1) for the tray fix.
- Forecasts and threshold alerts now skip stale readings and limits that may already have reset.
- The bundled .NET runtime is updated to 10.0.15.

## 2.0.5 (2026-11-01)

- Windows: Live Claude limits work again with the Claude app from the Microsoft Store. If Ringside was ever started from a Claude Code session in that app's Code tab, Claude Code then saved your limits where Ringside did not look, and Ringside's Claude Code plugin could stop loading. The meter fell back to the Claude app's usage log, which updates only now and then and guesses the reset time.
- Ringside now finds your limits wherever Claude Code saves them, and removes the old plugin copy that kept the plugin from loading. Nothing to set up: the fix takes effect when Ringside starts.

## 2.0.4 (2026-10-26)

- The welcome card now says your usage stays on your computer. It used to say nothing leaves it, but update checks do reach GitHub.
- Check for updates now says what GitHub sees: your IP address, and maybe Ringside's version and your system type.

## 2.0.3 (2026-10-26)

- Updates get through even when GitHub is busy. If GitHub's API turns the update check away, which it can do when many people share one internet connection, Ringside now checks the latest release's own download link instead.
- After Ringside updates itself, it says so once: a notification names the new version, and clicking it opens what's new.
- Settings, About has a What's new button, and Check for updates now says when it couldn't reach GitHub instead of saying you're up to date.

## 2.0.2 (2026-10-22)

- Codex: Ringside now keeps up with a Codex thread you come back to over several days. Codex keeps adding a resumed thread to the log for the day the thread started, and Ringside only looked at logs from recent days, so the Codex meter could stop moving and keep showing an older reading. Ringside now reads whichever log Codex wrote most recently.

## 2.0.1 (2026-10-16)

- The Claude app's usage log is written only now and then, often right as a limit fills up. Once the 5-hour window could have reset since its last entry, Ringside now shows a dash and says the window may have reset, instead of an old 100%. Turn on Live Claude limits for live numbers.
- New pictures in the welcome cards and in Settings, Claude Code show Live Claude limits where Claude Code runs: the terminal, the Claude app's Code tab and VS Code.
- The welcome card that lists what Ringside found now calls Claude Code's part Live limits.
- The demo GIF ends with Live Claude limits.

## 2.0.0 (2026-10-16)

Ringside now runs on Windows, macOS and Linux, and has a new look and much more to set.

- macOS (Apple silicon) and Linux builds, from one codebase.
- Live Claude limits: a small Claude Code plugin keeps Claude's numbers current after every turn, in the terminal, the Claude app's Code tab and VS Code. It reads no credentials.
- Old readings now say when they were taken, such as yesterday 9:09 PM, and never pass for current numbers.
- New welcome cards that walk through setup with pictures: what Ringside found, your view, used or left, colors, alerts and the Claude Code link.
- Three views: the full card, the slim pill, and the orb, a ring inside a ring like the logo.
- Show limits as used (filling up) or as left (draining like a tank). Every number, tooltip, alert and the Claude Code status line follow the choice.
- Pick any color for each app, or use traffic light colors.
- Split Claude and Codex into two meters you can place anywhere; drop one onto the other to join them again.
- Show only one app's meter if you use only one. Ringside starts with just the one it finds.
- Smart forecast: when a limit climbs fast, Ringside shows when it will run out at your current pace, and can warn you before it does.
- Your own amber and red thresholds, rings or bars on the card, countdown or clock reset times, and a choice of which limit the main gauge follows.
- A right-click quick panel for views, used or left, split or join, keep on top and click-through.
- A new Settings window with a live preview.
- Notifications drawn by Ringside, the same on every system.

## 1.0.0 (2026-10-15)

First release.

- Always-on-top meter for Claude and Codex usage limits, with a compact mode.
- Claude limits from the Claude desktop app's usage log, with an estimated reset time.
- Optional Claude Code status line link for exact Claude reset times and the weekly limit.
- Codex 5-hour and weekly limits, plan and credits from Codex's session logs.
- Notifications at 75% and 90% and when a limit resets.
- Tray icon that shows both limits as rings.
- Hides over full-screen apps, click-through mode, size and opacity settings.
- One-click installer with automatic updates from GitHub releases.
