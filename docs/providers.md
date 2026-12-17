# Optional readings in Ringside 2.9

During setup, choose **Check local usage** and then **Set up optional readings**. This step is optional. You can start with no readings and return later through **Settings → Providers**. Enabling, saving and disconnecting take effect immediately. **Back to setup** returns to the meter choices.

Antigravity CLI and Grok Build update automatically from new local observations after setup. Gemini CLI snapshots require manual entry. The readings stay separate from Claude, Codex, assistant replies and notifications. Amounts expire at reset or after one hour. Refresh rereads local data only. Use one profile per source and disconnect before changing accounts.

Choose **Provider usage** in the widget controls or tray menu to open this page. To see amounts directly in the controls, turn on **Show readings in the quick panel**. Bars show percentages left, regardless of how you set the two main meters. Counts stay in their original units. Scroll to see additional groups. Turn the switch off to hide these details while keeping your local sources.

If you save settings in 2.2.2, it drops the quick panel preference. When returning to 2.9, turn **Show readings in the quick panel** back on or restore a compatible settings backup. The switch defaults to off.

## Antigravity CLI

Enable Antigravity in Ringside and use the setting shown in Providers for the installed app. Add the `statusLine` property to `~/.gemini/antigravity-cli/settings.json` only if no custom status line is already configured. Keep all other properties. Here is an example for a Mac installation.

```json
{
  "statusLine": {
    "type": "command",
    "command": "'/Applications/Ringside.app/Contents/MacOS/Ringside' --antigravity-statusline",
    "stack_with_default": true
  }
}
```

Restart Antigravity CLI and wait for a quota update. The [documented CLI callback](https://antigravity.google/docs/cli/statusline/) keeps its built-in status line with this setting. Ringside reads up to 64 KiB of JSON on standard input and accepts up to 32 quota groups. The CLI may send names, account details, workspace paths and conversation metadata. Ringside discards that context. Its local feed holds an opt-in marker and quota rows with observation and reset times. Unknown group names receive generic labels.

Refresh rereads local information. It cannot fetch a new allowance. A repeated callback or a countdown tick does not renew a reading. Remove the Ringside property from the CLI settings and choose **Disconnect Antigravity** to erase the feed. A callback left in place cannot recreate a disconnected feed by itself.

These are Antigravity CLI quota groups. A group named Gemini does not establish a separate Gemini subscription allowance.

## Grok Build

Only the default profile location is supported. If `GROK_HOME` is set, Ringside leaves the default log alone.

Use **Enable Grok Build** for a single profile. Only billing events written after you enable it count. Once Grok Build records a successful update, Ringside displays the remaining percentage of coding credits and the period end when provided. A 42.5% used reading leaves 57.5%. Grok Build credits do not describe a Grok chat allowance or an API bill.

The [Grok Build billing source](https://github.com/xai-org/grok-build/blob/2bdd1d6a6369de0e8c68132ea4539e9abd9e14a8/crates/codegen/xai-grok-shell/src/extensions/billing.rs) records local updates. Ringside examines at most the last 256 KiB of `~/.grok/logs/unified.jsonl`. It stores only the time you enabled this connection. A failed billing update or missing percentage makes the reading unavailable. For a missing log or an older client, check usage in Grok Build. Disconnect before changing profiles, then enable again and wait for a new update.

## Gemini CLI

Only some Auto sessions display pooled quota. In [Gemini CLI](https://github.com/google-gemini/gemini-cli/blob/main/packages/cli/src/ui/commands/statsCommand.ts), `/stats` refreshes quota and `/stats model` can display the cached result. Record a snapshot only when a pooled value is shown. Skip session tokens, context percentages and individual model counts.

Enter **Percent left**. For example, 35% used means 65 left. For **Limit reached**, enter 0. Optionally enter a future reset in local 24-hour time, such as `2027-06-30 16:30`. Leave it blank if unknown. Choose **Save or replace** to record the percentage, entry time and optional reset on this computer. **Delete snapshot** removes the record.

The age starts when you save. Ringside cannot verify the source time or refresh this manual value. The current amount disappears after one hour or at reset, whichever comes first. This feature does not connect to Gemini Apps or read any Gemini CLI files.
