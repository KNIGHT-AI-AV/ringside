<p align="center"><img src="assets/ringside.png" width="88" alt=""></p>

<h1 align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/wordmark-dark.svg">
    <img src="assets/brand/wordmark-light.svg" width="320" alt="Ringside">
  </picture>
</h1>

<p align="center">Your Claude Code and Codex limits, always in view. Free and open source on Windows, macOS and Linux.</p>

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

Use only one of the two? Turn the other meter off. Use both? Keep them in one meter, or split them into two. Some Linux desktops control their positions. Drop one onto the other and they join again.

## Smart forecast and alerts

<p align="center"><img src="docs/images/widget-card.png" width="330" alt="Claude has used 81% of its 5-hour limit. The Card forecasts it will reach 100% by 3:12 PM."> &nbsp; <img src="docs/images/toast.png" width="360" alt="An alert warns that Claude may reach its 5-hour limit before the 4:34 PM reset."></p>

When a limit is climbing fast, Ringside works out when it will run out at your current pace and tells you if that's before the reset. It also turns a gauge amber, then red, as it gets close (75% and 90% by default, or your own thresholds) and can notify you at each step and when a limit resets.

## Install

| | Download | Then |
|---|---|---|
| Windows 10 and 11, x64 | [Ringside-win-Setup.exe](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-win-Setup.exe) | Open the installer and follow the prompts. |
| macOS 12 or later, Apple silicon | [Ringside-osx-arm64.zip](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside-osx-arm64.zip) | Unzip it, move Ringside to Applications and open it. Find it in the menu bar. |
| Linux, x64 | [Ringside.AppImage](https://github.com/KNIGHT-AI-AV/ringside/releases/latest/download/Ringside.AppImage) | Make it executable (`chmod +x Ringside.AppImage`) and run it. |

For Windows x64, you can also choose the [Microsoft Store edition](https://apps.microsoft.com/detail/9P74QBDSM13V). Use one installation. Store updates can arrive later than the downloads here. Check **Settings → About** for the version you have.

There is no version for Intel Macs, Windows on Arm or Linux on Arm. The Windows x64 version also runs on Windows 11 on Arm.

The welcome cards show what Ringside found on your computer. Choose a view, colors and alerts, then decide whether to link Claude Code for live limits.

<p align="center"><a href="docs/images/onboarding-3.png" title="Open full-resolution PNG"><img src="docs/media/onboarding-3.webp" width="400" alt="Setup compares Card, Pill and Orb with Card selected."></a> &nbsp; <a href="docs/images/onboarding-5.png" title="Open full-resolution PNG"><img src="docs/media/onboarding-5.webp" width="400" alt="Setup shows an Orb and a Pill above separate Claude and Codex color swatches."></a></p>

You can check your download against `SHA256SUMS.txt` on the [release page](https://github.com/KNIGHT-AI-AV/ringside/releases/latest).

On Linux, the tray icon needs desktop tray support. If the icon is missing, reopen Ringside to show the meter. In 2.9 on Sway, choose **Combine** if the split meters overlap.

## Get help

**Waiting for a reading?** Check the status in setup or **Settings → Assistants**. You only need one app to get started.

- **Claude Desktop** - Open **Usage** if your plan shows it. The app can take hours to update its local reading.
- **Claude Code** - If you turned on Live Claude limits, check again after the next Claude Code reply.
- **Codex** - Check `/status` in Codex CLI. Ringside looks for limits saved after a local Codex reply.

Choose **Reread local usage** to check what's already on this computer. It doesn't send a message or request new usage data.

Still stuck? [Check existing issues](https://github.com/KNIGHT-AI-AV/ringside/issues) or [report a problem](https://github.com/KNIGHT-AI-AV/ringside/issues/new?template=bug_report.yml). **Issues are public.** Describe the symptoms in your own words and leave out private details and attachments. You can also [suggest an idea](https://github.com/KNIGHT-AI-AV/ringside/issues/new?template=idea.yml).

In the app, **Settings → About → Report a problem** opens the same form with your version and system filled in. If you don't use GitHub or want to keep it private, [write to us](https://www.knightaiav.com/support.html#ringside-help).

Choose **Reset position** under **Settings → Behavior** to recover a hidden or misplaced meter.

## What it shows

| Limit | Where the number comes from | How fresh |
|---|---|---|
| Claude 5-hour and weekly | The Claude desktop app's own usage log | When the app refreshes its usage card, sometimes hours apart |
| Claude 5-hour and weekly, live | Claude Code, through Ringside's plugin and status line link (see below) | When a Claude Code reply reports limits |
| Codex 5-hour and weekly, plan and credits | Codex's local session logs | When a local Codex session records limits |

The big gauge shows the limit closest to running out, or the 5-hour or weekly limit if you pin one. Hover any gauge to see every limit, when it resets and where the number came from.

### Optional readings in 2.9

Open **Settings → Providers**. Antigravity CLI and Grok Build update automatically from new local readings after setup. GitHub Copilot needs a snapshot from your own SDK client. Gemini CLI uses manual entries when pooled quota is shown.

[Set up optional readings](docs/providers.md) or turn on **Show readings in the quick panel** to see remaining amounts in the controls. Optional readings stay separate from the main meters, alerts and assistant replies.

## Using it

- Drag the meter where your desktop allows. It snaps to screen edges and remembers its spot.
- Double-click to switch between Card, Pill and Orb.
- Right-click it for the quick panel: views, used or left, split or join, keep on top, click-through where supported and settings.
- To open **Ringside controls** from the keyboard, run `ringside controls` if the terminal command is enabled. You can also launch the app executable with `--controls` from your desktop's Run dialog or a terminal. For example, run `./Ringside.AppImage --controls` from the AppImage's folder on Linux. The controls open on **Settings**. Tab moves through the actions and Escape closes the panel.
- The tray or menu bar icon is a tiny copy of the rings, so you can hide the meter and still keep an eye on your limits.
- Turn on **Reduce motion** under **Settings → Look** to show control and gauge changes immediately.
- It steps aside for full-screen video, games and presentations.
- It never takes focus away from what you are typing in.

<p align="center"><img src="docs/images/quick-panel.png" width="250" alt="The quick panel with view and used or left choices, split apart, keep on top, click-through, settings, refresh, hide and quit"></p>

## Settings

<p align="center"><a href="docs/images/settings-look.png" title="Open full-resolution PNG"><img src="docs/media/settings-look.webp" width="640" alt="The Settings window with a live preview of the meter"></a></p>

Settings has a live preview that redraws as you change things: the view, used or left, rings or bars on the card, which meters to show, split or joined, which limit the big gauge follows, countdown or clock reset times, size, opacity, each app's color, color style, alert thresholds, notifications, keep on top, click-through, start at login and updates.

Choose **System**, **12-hour** or **24-hour** under **Settings → Look → Clock**. On the Card, **Reset times** controls whether the countdown or clock time comes first.

### Updates

Open **Settings → About** to check for a new version. **What's new** on that page lists the changes in every version.

With background checks on, Ringside shows a notice when a new version is ready for your copy. It comes back the next day, or three days after you choose **Later**, and waits while a full-screen app is in front (on Linux, in an X11 session). What the button does depends on how you installed Ringside.

- **Windows installer, Windows portable ZIP and Linux AppImage** - **Update** downloads the new version, shows its progress and restarts Ringside.
- **macOS** - **Download** gets the new version in your browser. Quit Ringside and put the new copy in place of the old one.
- **Microsoft Store** - **Open Store page** takes you to Ringside in Microsoft Store, where you choose **Update**.

Back up your settings before upgrading. To return to a [2.2.2 direct download](https://github.com/KNIGHT-AI-AV/ringside/releases/tag/v2.2.2), disconnect optional sources, remove the Antigravity status line entry if you added one, quit Ringside and restore the previous app and settings. Saving settings in 2.2.2 can drop the quick panel preference. Turn it back on if you return to 2.9.

## Read your usage in a local assistant

Start Ringside and check your first reading in setup or **Settings → Assistants**. Either provider can be ready while the other waits. The status includes the age of the local reading and whether its reset is reported or estimated. **Reread local usage** checks what's already on this computer.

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

Windows shortcuts and the portable folder's top-level launcher are for opening the desktop app. Restart the client if needed, then ask it for your Claude and Codex limits in one call.

Try asking for each provider's current windows, their observation ages, and any missing readings. To remove Ringside from a client, run `codex mcp remove ringside` or `claude mcp remove ringside`. A configured client controls how it handles readings after receiving them.

- `list_providers` lists the local usage adapters and their session support.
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

For a direct installation, turn on **Add the ringside command** in **Settings → Assistants**, then open a new terminal. The Microsoft Store edition uses a Windows app execution alias instead. Agents learn the commands by running `ringside skill` once. `ringside usage --json` gives a compact form for scripts, and `ringside usage claude` or `ringside usage codex` shows one provider. `ringside skill install` adds a skill that points Claude Code and Codex to it, and `ringside skill uninstall` removes that skill.

Exit codes: 0 fresh, 2 stale or reset, 3 Ringside not running, 4 no data, 1 bad command. Like the MCP tools, the command reads only Ringside's cache and never shares session IDs. On macOS and Linux it is a small script in `~/.local/bin`. If your shell does not find it, add `~/.local/bin` to your PATH.

## Live Claude limits (recommended)

The Claude desktop app writes its usage log only now and then, so on its own, Ringside's Claude numbers can be hours old. When Claude Code reports limits after a reply, Ringside can show them. A five-hour or weekly reading may be absent.

<p align="center"><a href="docs/images/live-limits.png" title="Open full-resolution PNG"><img src="docs/media/live-limits.webp" width="640" alt="Diagram of Claude Code reporting the same sample 5-hour reading of 42% to Ringside from a terminal, the Claude app and VS Code."></a></p>

Turn on Live Claude limits in the welcome cards or in Settings, Claude Code. Ringside then adds two small things to Claude Code:

- A Claude Code plugin that hands Ringside available 5-hour and weekly limits after a turn, in the terminal, the Claude app's Code tab and VS Code. It reads no credentials, makes no network calls and writes one small file that Ringside reads. Its source is in the claude-plugin folder of this repo, and `/plugin` in Claude Code lists it.
- A status line link for Claude Code in a terminal. If you already had a status line, it keeps running and showing exactly what it showed before. If you had none, you get a short summary: `5h 26% · resets 2h 29m | 7d 12%`

Before changing an existing Claude Code `settings.json` for the first time, Ringside saves a copy as `settings.json.ringside-backup`. Choose **Settings → Claude Code → Disconnect** to remove the plugin link. If the status line still belongs to Ringside, it restores the previous one when available.

## Privacy

- Ringside reads the Claude desktop app's usage log (plan-usage-history.json), the limits Claude Code hands to Ringside's plugin and status line link if you connect them, and Codex's session logs. The local assistant cache holds usage readings and, with your opt-in, recent Codex session IDs and log write times. If you turn on Claude Code terminal session sharing, Ringside keeps up to four of those session IDs and their observation times for up to 24 hours.
- It never opens your Claude or Codex login files and never contacts Anthropic or OpenAI.
- Optional readings in 2.9 stay on this computer. Amounts disappear after one hour or at reset, whichever comes first. Antigravity and Copilot keep quota rows and times. Grok Build checks recent local log entries and keeps the time you enabled it. A manual Gemini snapshot stores the value, entry time and optional reset. Expiry hides the amount. Disconnect a source or delete the snapshot to clear its local record. Remove any Antigravity command you added and stop any Copilot producer separately.
- Direct installations check GitHub for updates about every 6 hours when enabled. An update download starts when you choose **Update** in an installation that supports in-app updates. GitHub sees your IP address and may see Ringside's version and system type, such as Windows x64. Update checks send no usage numbers, account details, or ID. You can turn background update checks off in Settings.
- The Microsoft Store edition asks Microsoft Store about updates through Windows, about every 6 hours when enabled. It never contacts GitHub by itself.
- **Report a problem** opens a GitHub form in your browser. The link carries your Ringside version, how you installed it and your system, so GitHub receives those three details when the page opens. **Email us** puts the same details in a draft in your mail app.
- Its settings live in %APPDATA%\Ringside on Windows, ~/Library/Application Support/Ringside on macOS and ~/.config/Ringside on Linux.

## Uninstall

While Ringside is still installed, undo the connections you enabled.

- In **Settings → Claude Code**, choose **Disconnect**. If you registered Ringside with an MCP client, copy the matching removal command from **Settings → Assistants** and run it. If you installed the skill, run `ringside skill uninstall` before turning off the terminal command.
- In 2.9, open **Settings → Providers** to disconnect optional sources and delete any manual snapshot. Remove the Ringside command you added to Antigravity CLI and stop any Copilot snapshot sender.

Then follow the steps for your installation.

- **Windows installer** - In Windows **Settings → Apps**, find Ringside and choose **Uninstall**. The installer runs Ringside's cleanup step.
- **Microsoft Store** - Choose **Settings → About → Remove Ringside's changes and quit**, then uninstall Ringside in Windows **Settings → Apps**. If you skip the first step, Claude Code goes back to your earlier status line by itself, but its settings keep an entry that does nothing.
- **Windows portable ZIP** - Turn off **Start with Windows** under **Settings → Behavior** and **Add the ringside command** under **Settings → Assistants** if enabled. Quit Ringside and remove the extracted app folder.
- **macOS or Linux** - Choose **Settings → About → Remove Ringside's changes and quit**. Move the Mac app to the Trash or delete the Linux AppImage.

## FAQ

Does it work without the Claude desktop app? Yes, if you connect Claude Code. Without either, the Claude meter says it found no Claude usage on this computer.

Why is one meter still waiting? Claude and Codex update independently. [Check the reading for that app](#get-help).

I only use Codex (or only Claude). Turn the other meter off in the welcome cards or in Settings. Ringside starts with just the one it finds.

Why does the Claude gauge say "as of yesterday 9:09 PM"? The Claude app writes its usage log only when it refreshes its own usage card, which can be hours apart, and the Claude app's Code tab doesn't run status lines. When the newest reading is more than 35 minutes old, the gauge dims and shows when it was taken. For live Claude numbers, turn on Live Claude limits.

Does it count API usage? No. It shows plan limits (such as Pro, Max and Team), which is what the 5-hour and weekly windows are.

## Build from source

Ringside is open source under the [MIT license](LICENSE). The open-source parts it ships are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). This repository holds the code behind the 2.9 app. The release downloads also include a licensed heading font that can't be shared here, so a build from source shows its headings in Space Grotesk.

To build the repository version, use the .NET 10 SDK. The Windows status line bridge is compiled to native code, which also needs Visual Studio's Desktop development with C++ workload.

```powershell
git clone https://github.com/KNIGHT-AI-AV/ringside
cd ringside
./build.ps1                                   # test, then build Windows, Linux and macOS
```

Ringside is [Avalonia](https://avaloniaui.net) on .NET 10, one codebase for all three systems. [Velopack](https://velopack.io) builds the installers and handles updates. The tour and screenshots preview updated typography on Ringside 2.2.2 controls, with sample data on a studio background. The animation illustrates changes between views.

## Like it?

If Ringside saves you from hitting a limit in the middle of a task, a star on GitHub helps other people find it.

## License

MIT. Ringside is an independent project and is not affiliated with Anthropic or OpenAI. Claude and Codex are trademarks of their owners.
