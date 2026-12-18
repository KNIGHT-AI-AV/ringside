# Optional readings in Ringside 2.9

During setup, choose **Check local usage** and then **Set up optional readings**. This step is optional. You can start with no readings and return later through **Settings → Providers**. Enabling, saving and disconnecting take effect immediately. **Back to setup** returns to the meter choices.

Antigravity CLI and Grok Build update automatically from new local observations after setup. GitHub Copilot snapshots come from a separate SDK client. Gemini CLI snapshots require manual entry. The readings stay separate from Claude, Codex, assistant replies and notifications. Amounts expire at reset or after one hour. In the 2.9 source tree, the quick panel shows how long ago a stale reading was observed. Refresh rereads local data only. Use one profile per source and disconnect before changing accounts.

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

## GitHub Copilot

Choose **Enable Copilot** to accept snapshots from one account. Enabling creates a local file and does not sign you in. Ringside does not bundle or start the SDK. You need an existing [GitHub Copilot SDK client](https://docs.github.com/en/copilot/how-tos/copilot-sdk/features/usage-and-billing) to produce the account reading. If you have no client, leave this off.

### Send one snapshot

Run this Node.js example in your own SDK project, with an already configured account. Pass the executable path shown in **Providers** as the first argument, for example `node send-quota.mjs "/path/to/Ringside"`. The separate client contacts GitHub. Ringside reads only standard input. No prompt or chat session is needed.

```js
import { execFileSync } from "node:child_process";
import { CopilotClient } from "@github/copilot-sdk";

const executable = process.argv[2];
if (!executable) throw new Error("Pass the Ringside executable path.");
const client = new CopilotClient();
await client.start();
try {
  const { quotaSnapshots } = await client.rpc.account.getQuota({});
  if (!quotaSnapshots || typeof quotaSnapshots !== "object" || Array.isArray(quotaSnapshots)) {
    throw new Error("No account quota map was returned.");
  }
  const groups = {};
  for (const key of ["premium_interactions", "chat", "completions"]) {
    const row = quotaSnapshots[key];
    if (!row) continue;
    const { entitlementRequests, isUnlimitedEntitlement, remainingPercentage, resetDate } = row;
    groups[key] = { entitlementRequests, isUnlimitedEntitlement, remainingPercentage, resetDate };
  }
  execFileSync(executable, ["--copilot-quota"], {
    input: JSON.stringify({ quotaSnapshots: groups }),
    windowsHide: true,
    timeout: 10000,
  });
} finally {
  await client.stop();
}
```

Use a fresh client process each time. [Some SDK versions return cached quotas or an incorrect reset date](https://github.com/github/copilot-sdk/issues/2619). **Refresh local readings** only rereads the file. Identical rows keep their original observation time even if submitted again. If an unchanged allowance has expired, verify it independently, disconnect and re-enable, then run a fresh client. A past reset hides the amount. If it looks wrong, check the source directly.

Each snapshot replaces the supported groups. An empty map clears them. A finite entitlement uses the reported percentage remaining. Unlimited entitlements show **Unlimited** without a bar. A zero entitlement is unlimited only with an explicit true unlimited flag. Reset times must include a time zone. These are account allowances, separate from session tokens, API spend and overage permission.

The callback accepts one JSON object up to 64 KiB followed by end of input within two seconds. It is silent. Exit 0 means accepted, 2 means invalid arguments or input, and 3 means disabled or a local file error. A malformed envelope leaves existing observations to expire. A malformed group in a valid map becomes unavailable without discarding valid siblings.

Ringside stores a connection marker, fixed group labels, percentages or unlimited flags, observation times and optional resets in `copilot-quota.json`. It does not store raw input, account identifiers or unknown group names. Stop the producer and choose **Disconnect Copilot** to erase the file before switching accounts. If the file becomes unreadable, disconnect, enable again and send a fresh observation.

## Gemini CLI

Only some Auto sessions display pooled quota. In [Gemini CLI](https://github.com/google-gemini/gemini-cli/blob/main/packages/cli/src/ui/commands/statsCommand.ts), `/stats` refreshes quota and `/stats model` can display the cached result. Record a snapshot only when a pooled value is shown. Skip session tokens, context percentages and individual model counts.

In **Pooled quota**, enter a number for percent left, or enter the exact CLI value such as **35% used** or **Limit reached**. The CLI rounds used percentages. Ringside converts 35% used to 65% left and Limit reached to zero. It rejects **100% used** because rounding can conceal a small remaining amount. Optionally enter a future reset in local 24-hour time, such as `2027-06-30 16:30`. Leave it blank if unknown. Choose **Save or replace** to record the percentage, entry time and optional reset on this computer. **Delete snapshot** removes the record.

The age starts when you save. Ringside cannot verify the source time or refresh this manual value. The current amount disappears after one hour or at reset, whichever comes first. This feature does not connect to Gemini Apps or read any Gemini CLI files.
