<p align="center"><img src="assets/ringside.png" width="88" alt=""></p>

<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/wordmark-dark.svg">
    <img src="assets/brand/wordmark-light.svg" width="320" alt="Ringside">
  </picture>
</h1>

<p align="center">Your Claude Code and Codex limits, always in view. Windows, macOS and Linux. 100% free and open source.</p>

<p align="center"><a href="https://github.com/KNIGHT-AI-AV/ringside/releases/latest"><img src="https://img.shields.io/github/v/release/KNIGHT-AI-AV/ringside?style=flat-square" alt="Latest release"></a> <a href="https://github.com/KNIGHT-AI-AV/ringside/releases"><img src="https://img.shields.io/github/downloads/KNIGHT-AI-AV/ringside/total?style=flat-square" alt="Downloads"></a> <a href="LICENSE"><img src="https://img.shields.io/github/license/KNIGHT-AI-AV/ringside?style=flat-square" alt="MIT license"></a> <img src="https://img.shields.io/badge/Windows%20%7C%20macOS%20%7C%20Linux-8B7CF6?style=flat-square" alt="Windows, macOS and Linux"> <a href="https://github.com/KNIGHT-AI-AV/ringside"><img src="https://img.shields.io/github/stars/KNIGHT-AI-AV/ringside?style=flat-square" alt="Star Ringside on GitHub"></a></p>

<p align="center"><a href="https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-win-Setup.exe"><b>Windows x64</b></a> &nbsp;·&nbsp; <a href="https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside.AppImage"><b>Linux x64</b></a> &nbsp;·&nbsp; <a href="https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-osx-arm64.zip"><b>macOS · Apple silicon</b></a> &nbsp;·&nbsp; <a href="https://github.com/KNIGHT-AI-AV/ringside/releases/latest">All downloads</a> &nbsp;·&nbsp; <a href="#get-help">Get help</a></p>

<p align="center">
  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/media/demo-poster.webp">
    <img src="docs/images/demo.gif" width="720" alt="Ringside shows Claude and Codex usage, weekly limits and reset times. The Card switches to a Pill, then an Orb that splits into two meters and rejoins.">
  </picture>
</p>
<p align="center"><a href="docs/media/demo.mp4">Watch the 14-second tour</a> · <a href="docs/media/demo-poster.webp">View a still</a> · Sample readings</p>

Ringside keeps your Claude and Codex limits in view while you work. See how much you've used, how much is left and when each limit resets.

Ringside reads usage numbers that your apps already save on your computer, without reading your login or contacting the providers. You can share selected readings with an assistant by registering Ringside as a local MCP server.

## Three views

<p align="center"><a href="docs/images/views.png" title="Open full-resolution PNG"><img src="docs/media/views.webp" width="640" alt="The card with both apps' rings and details, the orb with a ring inside a ring, and the slim pill"></a></p>

- **Card** shows reset times, weekly usage and any reported plan or credit details.
- **Orb** puts Claude on the outer ring and Codex on the inner ring.
- **Pill** fits both readings on one slim line.

Double-click the meter to switch. Right-click it for the quick panel.

## Used or left

<p align="center"><a href="docs/images/used-vs-left.png" title="Open full-resolution PNG"><img src="docs/media/used-vs-left.webp" width="520" alt="The same readings in two Orbs. Claude has used 42% with 58% left. Codex has used 18% with 82% left."></a></p>

Choose **Used** to watch the rings fill as you work. Choose **Left** to see how much room you have for the next task. [Compare both views in motion](docs/media/used-vs-left.mp4).

## Your colors

<p align="center"><img src="docs/images/colors.png" width="640" alt="Three Orbs show violet and blue, rose and gold, and the green traffic light setting."></p>

Pick any color for each app, or switch to traffic light: green while there's room, amber near the limit, red at it.

## Split them apart, snap them together

<p align="center"><a href="docs/images/split.png" title="Open full-resolution PNG"><img src="docs/media/split.webp" width="520" alt="Claude and Codex as two separate orbs"></a></p>

Use only one of the two? Turn the other meter off. Use both? Keep them in one meter or split them into separate windows. If your desktop lets you move the windows, drop one onto the other to join them again.

## Smart forecast and alerts

<p align="center"><img src="docs/images/widget-card.png" width="330" alt="Claude has used 81% of its 5-hour limit. The Card forecasts it will reach 100% by 3:12 PM."> &nbsp; <img src="docs/images/toast.png" width="360" alt="An alert warns that Claude may reach its 5-hour limit before the 4:34 PM reset."></p>

When a limit is climbing fast, Ringside works out when it will run out at your current pace and tells you if that's before the reset. It also turns a gauge amber, then red, as it gets close (75% and 90% by default, or your own thresholds) and can notify you at each step and when a limit resets.

## Install

**The stable downloads are for 2.2.2.** Features marked 2.9 require a build from this source tree. Mac downloads here are for Apple silicon. The build tools can stage Intel bundles separately, but there is no Intel download listed here.

| | Download | Then |
|---|---|---|
| Windows 10 and 11, x64 | [Ringside-win-Setup.exe](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-win-Setup.exe) | Open the installer and follow the prompts. |
| macOS 12 or later, Apple silicon | [Ringside-osx-arm64.zip](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-osx-arm64.zip) | Unzip it, move Ringside to Applications and open it. It is signed and notarized by Apple and lives in the menu bar. |
| Linux, x64 | [Ringside.AppImage](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside.AppImage) | Make it executable (`chmod +x Ringside.AppImage`) and run it. |

**Windows x64** also has a free, signed [Microsoft Store edition](https://apps.microsoft.com/detail/9P74QBDSM13V), currently 2.2.2.0. The Store manages its updates separately. Store version 2.2.2.0 does not include the optional readings described below. Choose one installation.

The welcome cards show what Ringside found on your computer. Choose a view, colors and alerts, then decide whether to link Claude Code for live limits.

<p align="center"><a href="docs/images/onboarding-3.png" title="Open full-resolution PNG"><img src="docs/media/onboarding-3.webp" width="400" alt="Setup compares Card, Pill and Orb with Card selected."></a> &nbsp; <a href="docs/images/onboarding-5.png" title="Open full-resolution PNG"><img src="docs/media/onboarding-5.webp" width="400" alt="Setup shows an Orb and a Pill above separate Claude and Codex color swatches."></a></p>

You can check your download against `SHA256SUMS.txt` on the [release page](https://github.com/KNIGHT-AI-AV/ringside/releases/latest).

On Linux, the tray icon needs desktop tray support, such as the AppIndicator extension on GNOME. If you hide the meter without a visible tray icon, open Ringside again to bring it back. In a 2.9 development AppImage, **Settings → Behavior → Add Ringside to the app menu** creates a launcher for the current user. Keep the AppImage in a stable location and turn the switch off to remove the launcher.

## Get help

**Waiting for a Claude or Codex reading?** Check the status in setup or **Settings → Assistants**. You only need one app to get started.

- **Claude Desktop** — Open **Usage** if your plan shows it. The app can take hours to update its local reading.
- **Claude Code** — If you turned on Live Claude limits, check again after the next Claude Code reply.
- **Codex** — Check `/status` in Codex CLI. Ringside looks for limits saved after a local Codex reply.

Choose **Reread local usage** to check what’s already on this computer. It doesn’t send a message or request new usage data.

Still stuck? [Check existing issues or report a bug](https://github.com/KNIGHT-AI-AV/ringside/issues). The [bug report guide](.github/ISSUE_TEMPLATE/bug_report.md) lists what to include. **Issues are public.** Describe the symptoms in your own words and leave out private details and attachments.

On direct installs of 2.2.2, **Settings → About → View on GitHub** opens the repository. In the Microsoft Store edition (2.2.2.0), About links to the Store library for updates. Use the issue tracker above for help.

In the 2.9 source, **Settings → About → Report an issue** opens the tracker in both editions.

## What it shows

| Limit | Where the number comes from | How fresh |
|---|---|---|
| Claude 5-hour and weekly | The Claude desktop app's own usage log | When the app refreshes its usage card, sometimes hours apart |
| Claude 5-hour and weekly, live | Claude Code, through Ringside's plugin and status line link (see below) | After every Claude Code reply |
| Codex 5-hour and weekly, plan and credits | Codex's local session logs | After every Codex reply |

The big gauge shows the limit closest to running out, or the 5-hour or weekly limit if you pin one. Hover any gauge to see every limit, when it resets and where the number came from.

## Using it

- On desktops that allow window placement, drag the meter to move it. It snaps to screen edges and remembers its spot.
- Double-click to switch between Card, Pill and Orb.
- Right-click it for the quick panel: views, used or left, split or join, keep on top, click-through and settings.
- To open **Ringside controls** from the keyboard, run `ringside controls` if the terminal command is enabled. You can also launch the app executable with `--controls` from your desktop’s Run dialog or a terminal. For example, run `./Ringside.AppImage --controls` from the AppImage’s folder on Linux. The controls open on **Settings**. Tab moves through the actions and Escape closes the panel.
- The tray or menu bar icon is a tiny copy of the rings, so you can hide the meter and still keep an eye on your limits.
- In 2.9, choose **Reset position** in the quick panel, tray menu or **Settings → Behavior** to bring back a hidden or misplaced meter. Your view and colors stay the same. On Linux, the compositor controls where the windows appear.
- Turn on **Reduce motion** under **Settings → Look** to show control and gauge changes immediately.
- It steps aside for full-screen video, games and presentations.
- It never takes focus away from what you are typing in.

<p align="center"><img src="docs/images/quick-panel.png" width="250" alt="The quick panel with view and used or left choices, split apart, keep on top, click-through, settings, refresh, hide and quit"></p>

### If split meters overlap on Sway

Sway can center both meters in the same spot, hiding one behind the other. In this 2.9 source tree, the **Combine** button stays visible below split meters on Sway in Card, Pill and Orb. Choose it on either meter to see both readings together. On other Linux desktops the button can also appear if Ringside detects that the two windows have stayed stacked.

If the button is unavailable, use the keyboard route verified with the 2.9 development AppImage.

1. From the folder containing the AppImage, run `./Ringside.AppImage --controls`.
2. The controls open with **Settings** focused. Press **Shift+Tab** until **Combine into one** is focused (three times in the tested Linux layout), then press **Enter**.

Both readings appear in one meter. Ringside remembers that choice after restart. You can also turn off **Split apart** in **Settings → Look**.

## Settings

**In the 2.9 source**, [Settings → Providers](docs/providers.md) offers four optional sources. You can connect Antigravity CLI quota groups, read Grok Build coding credits, send GitHub Copilot account quota from your own SDK client or enter a Gemini CLI snapshot manually. Turn on **Show readings in the quick panel** to see amounts in the widget controls. Only Claude and Codex feed the two main meters, MCP and the `ringside usage` command.

<p align="center"><a href="docs/images/settings-look.png" title="Open full-resolution PNG"><img src="docs/media/settings-look.webp" width="640" alt="The Settings window with a live preview of the meter"></a></p>

Settings has a live preview that redraws as you change things: the view, used or left, rings or bars on the card, which meters to show, split or joined, which limit the big gauge follows, countdown or clock reset times, size, opacity, each app's color, color style, alert thresholds, notifications, keep on top, click-through, start at login and updates.

In 2.9, **Settings → Look → Clock** follows the system by default. Choose **12-hour** or **24-hour** to override it. **Reset times** lets you choose whether the Card leads with the countdown or the clock time. Upper bounds always show the latest possible time first. Exact resets at least 24 hours away lead with the day and time.

### Updates

Before trying a source build, quit Ringside and back up its settings. To return to 2.2.2, disconnect optional sources in 2.9 first, undo any external status line configuration you added, then quit and reopen your stable copy. Older versions can drop newer preferences on save. When you return to 2.9, restore a compatible settings backup or turn quick panel readings back on in **Settings → Providers**.

The Microsoft Store manages updates for its edition. In the 2.9 source, its post-update notice opens About for version details and help.

For direct installs, open **Settings → About** to check for a new version or get the official downloads. With background checks enabled, Ringside shows one notice per newly discovered release. Choose **Update** to download and restart an installation that supports in-app updates, or to open the matching official package for a portable copy or a manually installed bundle.

## Read your usage in a local assistant

[Check your first reading](#get-help) before connecting a local assistant. The status shows the age of the reading and whether its reset is reported or estimated.

Copy the registration command from **Settings → Assistants** and run it in PowerShell 7 (`pwsh`) on Windows or a shell on macOS and Linux. For example:

```sh
codex mcp add ringside -- "/absolute/path/to/Ringside" --mcp
claude mcp add-json ringside '{"type":"stdio","command":"/absolute/path/to/Ringside","args":["--mcp"]}'
```

Use the full path to the executable for your installation. In Claude's JSON, escape backslashes as `\\` in Windows paths. The command in Settings fills in and escapes the path for you.

| Distribution | MCP command path |
| --- | --- |
| Windows installer | `%LOCALAPPDATA%\Ringside\current\Ringside.exe` with `%LOCALAPPDATA%` replaced by its actual directory |
| Windows portable | `current\Ringside.exe` inside the extracted ZIP, using its full path |
| macOS | `/Applications/Ringside.app/Contents/MacOS/Ringside` |
| Linux | The full path to the executable AppImage |

Windows shortcuts and the portable folder’s top-level launcher are for opening the desktop app. Restart the client if needed, then ask it for your Claude and Codex limits in one call.

Try asking for each provider's current windows, their observation ages, and any missing readings. To remove Ringside from a client, run `codex mcp remove ringside` or `claude mcp remove ringside`. A configured client controls how it handles readings after receiving them.

- `list_providers` lists the two assistant adapters, Claude and Codex, and their session support.
- `get_usage` reads both providers from Ringside's latest desktop poll. It returns explicit states for missing, expired or unreadable data and omits usage numbers when they can no longer be relied on. When Claude has no reading, it also says whether Ringside found no Claude usage on this computer, an unreadable Claude app log, or a Claude Code reading without limits. Leave Ringside running to keep the cache current. Client reads make zero provider requests.
- `list_sessions` can return up to four recent Codex session IDs and log write times. Turn on **Share Codex session metadata** in **Settings → Behavior** and use the setup command with sessions for your client. Both options are required.
- For Claude Code terminal, connect Ringside's status line and independently turn on **Share Claude Code terminal session IDs for this run**. Use **Copy Claude Code terminal launch** in Settings → Assistants to start each terminal session you want Ringside to observe. A session-enabled client can read up to four IDs observed in the past 24 hours and their local observation times. Sharing starts off each time Ringside starts. Turning it off stops subsequent reads and clears the local records if the store is writable. An unexpected exit ends access immediately. Ringside attempts to clear any leftover cache the next time it starts. A client can keep data it already received. Ringside does not discover Claude Desktop chats, the Desktop Code tab, VS Code or cloud sessions.

The tools share no credentials, account email, file paths, titles, prompts, or transcripts.

## Read your limits from any agent

Ringside also has a `ringside` command that any AI agent on your computer can run. It prints one short line per limit from Ringside's local cache, with no network calls and very few tokens:

```
claude 5-hour 27% used, resets 1h25m, read 2m ago
codex 5-hour 41% used, resets 3h41m, read 1m ago
```

Turn on **Add the ringside command** in **Settings > Assistants**, then open a new terminal. Agents learn the commands by running `ringside skill` once. `ringside usage --json` gives a compact form for scripts, and `ringside usage claude` or `ringside usage codex` shows one provider. `ringside skill install` adds a skill that points Claude Code and Codex to it, and `ringside skill uninstall` removes that skill.

Exit codes: 0 fresh, 2 stale or reset, 3 Ringside not running, 4 no data, 1 bad command. Like the MCP tools, the command reads only Ringside's cache and never shares session IDs. On macOS and Linux it is a small script in `~/.local/bin`. If your shell does not find it, add `~/.local/bin` to your PATH.

## Live Claude limits (recommended)

The Claude desktop app writes its usage log only now and then, so on its own, Ringside's Claude numbers can be hours old. Claude Code knows your exact limits after every reply, and Ringside can get them from it.

<p align="center"><a href="docs/images/live-limits.png" title="Open full-resolution PNG"><img src="docs/media/live-limits.webp" width="640" alt="Diagram of Claude Code reporting the same sample 5-hour reading of 42% to Ringside from a terminal, the Claude app and VS Code."></a></p>

Turn on Live Claude limits in the welcome cards or in Settings, Claude Code. Ringside then adds two small things to Claude Code:

- A Claude Code plugin that hands Ringside your 5-hour and weekly limits after each turn, in the terminal, the Claude app's Code tab and VS Code. It reads no credentials, makes no network calls and writes one small file that Ringside reads. Its source is in the claude-plugin folder of this repo, and `/plugin` in Claude Code lists it.
- A status line link for Claude Code in a terminal. If you already had a status line, it keeps running and showing exactly what it showed before. If you had none, you get a short summary: `5h 26% · resets 2h 29m | 7d 12%`

In 2.9 the terminal link reads Claude Code’s `rate_limits` after a response. Either `five_hour` or `seven_day` can be absent. Ringside uses each reported `used_percentage` and, when present, the `resets_at` time. Ringside ignores spend limits and never treats an absent window as zero. When Claude Code reports one window but omits the other, Ringside carries the omitted window forward only if its last reported reset occurred less than five hours ago. The widget can then show that the reset passed. The terminal summary omits the expired percentage.

The first time Ringside changes your Claude Code settings.json, it saves a copy next to it as settings.json.ringside-backup. Turning the option off, or uninstalling Ringside, takes both out again and puts your old status line back.

## Privacy

The [optional readings in the 2.9 source](docs/providers.md) stay on this computer. Amounts disappear at reset or after one hour, whichever comes first. Expiry alone leaves saved records in place.

- **Antigravity CLI** sends status-line data. Ringside discards unrelated account and conversation details and stores a connection marker, quota groups and timestamps. Choose **Disconnect Antigravity** to erase the feed. Separately remove the Ringside command from your CLI settings.
- For **Grok Build**, Ringside reads the last 256 KiB of the default profile’s `~/.grok/logs/unified.jsonl`. Ringside stores only the time you enabled it. Disconnect to remove that marker. Use one profile per connection and disconnect before switching accounts.
- **GitHub Copilot** accepts local quota snapshots from a separate SDK client you run. Ringside stores a connection marker, known group labels, quota values and timestamps. Choose **Disconnect Copilot** to remove the file. Ringside never signs in to GitHub for this reading.
- **Gemini CLI** snapshots are manual. Enter pooled quota only when the CLI displays it. Some Auto sessions show a cached value. Ringside saves the percentage left, entry time and optional reset until you replace or delete the snapshot. It cannot verify the reading’s original age or refresh it.

### Core meters and app services

- Ringside reads the Claude desktop app's usage log (plan-usage-history.json), the limits Claude Code hands to Ringside's plugin and status line link if you connect them, and Codex's session logs. The local assistant cache holds usage readings and, with your opt-in, recent Codex session IDs and log write times. If you turn on Claude Code terminal session sharing, Ringside keeps up to four of those session IDs and their observation times for up to 24 hours.
- It never opens your Claude or Codex login files and never contacts Anthropic or OpenAI.
- Direct installs check GitHub for updates about every 6 hours when enabled. An update download starts when you choose **Update** in an installation that supports in-app updates. GitHub sees your IP address and may see Ringside's version and system type, such as Windows x64. Update checks send no usage numbers, account details, or ID. You can turn background update checks off in Settings.
- Its settings live in %APPDATA%\Ringside on Windows, ~/Library/Application Support/Ringside on macOS and ~/.config/Ringside on Linux.

## Uninstall

- Windows: open Settings, then Apps, find Ringside, Uninstall. That removes the startup entry and restores your Claude Code status line.
- macOS and Linux: in Ringside's Settings, About, choose Remove Ringside's changes and quit. Then drag Ringside from Applications to the Trash, or delete the AppImage.

To also remove your settings, delete the settings folder listed under Privacy.

## FAQ

Does it work without the Claude desktop app? Yes, if you connect Claude Code. Without either, the Claude meter says it found no Claude usage on this computer.

Why is one meter still waiting? Claude and Codex update independently. [Check the reading for that app](#get-help).

I only use Codex (or only Claude). Turn the other meter off in the welcome cards or in Settings. Ringside starts with just the one it finds.

Why does the Claude gauge say "as of yesterday 9:09 PM"? The Claude app writes its usage log only when it refreshes its own usage card, which can be hours apart, and the Claude app's Code tab doesn't run status lines. When the newest reading is more than 35 minutes old, the gauge dims and shows when it was taken. For live Claude numbers, turn on Live Claude limits.

Does it count API usage? No. It shows plan limits (such as Pro, Max and Team), which is what the 5-hour and weekly windows are.

## Build from source

You need the .NET 10 SDK. The Windows status line bridge is compiled to native code, which also needs Visual Studio's Desktop development with C++ workload.

```powershell
git clone https://github.com/KNIGHT-AI-AV/ringside
cd ringside
./build.ps1                                   # test, then build Windows, Linux and macOS
./build.ps1 -Version 2.0.0 -Target win -Pack  # one platform plus its installer (needs: dotnet tool install -g vpk)
```

Ringside is [Avalonia](https://avaloniaui.net) on .NET 10, one codebase for all three systems. [Velopack](https://velopack.io) builds the installers and handles updates. The tour and screenshots preview updated typography on Ringside 2.2.2 controls, with sample data on a studio background. The animation illustrates changes between views.

## Like it?

If Ringside saves you from hitting a limit in the middle of a task, a star on GitHub helps other people find it.

## License

MIT. Ringside is an independent project and is not affiliated with Anthropic or OpenAI. Claude and Codex are trademarks of their owners.
