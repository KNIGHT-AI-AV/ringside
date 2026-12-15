# Optional readings in Ringside 2.9

This development feature lives in **Settings → Providers**. The readings stay local and separate from Claude, Codex, assistant replies and notifications. They expire at their reset or after one hour. Use one profile per source and disconnect before changing accounts.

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
