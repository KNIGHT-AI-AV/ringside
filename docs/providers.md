# Optional readings in Ringside 2.9

Check **Settings → About** for your installed version. If you use 2.2.2, you can keep using the Claude and Codex meters. These instructions apply to 2.9 builds with **Settings → Providers**.

Each source starts off. Choose one profile per source. To see amounts in the meter controls, turn on **Show readings in the quick panel**. Optional readings stay separate from the main meters, alerts and assistant replies.

**Refresh local readings** checks this computer. It cannot fetch new quota. Amounts disappear at reset or after one hour, whichever comes first. Expiry hides the amount but leaves the saved record. Disconnect before changing accounts.

## Antigravity CLI · automatic after setup

1. Choose **Enable Antigravity**. Use the setting shown in Providers for this installation.
2. If you already have a custom status line, leave it in place and skip this connection. Otherwise, add just the `statusLine` property to `~/.gemini/antigravity-cli/settings.json`. Keep your other settings.
3. Restart Antigravity CLI. When its status line reports quota, Ringside shows each group separately. Some groups report a count instead of a percentage.

The CLI may send session details alongside quota. Ringside discards the extra context and keeps quota rows and times. Repeated samples don’t renew the reading. To stop, choose **Disconnect Antigravity** and remove the Ringside command you added.

## Grok Build · automatic after setup

Choose **Enable Grok Build** and wait for a new local credit update. Only the default profile is supported. If `GROK_HOME` is set, Ringside skips the default log. A failed update or missing percentage makes the amount unavailable.

Ringside checks recent log entries and saves the time you enabled it. This reading covers coding credits only. Grok chat and API spending are separate. Choose **Disconnect Grok Build** to stop.

## GitHub Copilot · send a snapshot

Choose **Enable Copilot** only if you already use a configured [Copilot SDK client](https://docs.github.com/en/copilot/how-tos/copilot-sdk/features/usage-and-billing). Your client contacts GitHub. Ringside reads quota from standard input and stores the supported amounts, unlimited status and times locally.

In your Node.js SDK project, save this example as `send-quota.mjs`. Run `node send-quota.mjs "RINGSIDE_EXECUTABLE"`, replacing the quoted placeholder with the executable path shown in Providers. Use a fresh process each time.

```js
import { execFileSync } from "node:child_process";
import { CopilotClient } from "@github/copilot-sdk";

const [, , app] = process.argv;
if (!app) throw new Error("Supply the Ringside executable shown in Providers.");
const client = new CopilotClient();
await client.start();
try {
  const result = await client.rpc.account.getQuota({});
  const quotaSnapshots = {};
  for (const key of ["chat", "completions", "premium_interactions"]) {
    const item = result.quotaSnapshots?.[key];
    if (!item) continue;
    const { entitlementRequests, remainingPercentage, resetDate, isUnlimitedEntitlement } = item;
    quotaSnapshots[key] = { entitlementRequests, remainingPercentage, resetDate, isUnlimitedEntitlement };
  }
  if (!Object.keys(quotaSnapshots).length) throw new Error("No supported quota groups.");
  execFileSync(app, ["--copilot-quota"], {
    input: JSON.stringify({ quotaSnapshots }), timeout: 10000, windowsHide: true
  });
} finally {
  await client.stop();
}
```

Identical snapshots keep their original age. If the SDK returns cached values or a past reset, check your quota in Copilot. Stop sending snapshots and choose **Disconnect Copilot** to clear the local record.

## Gemini CLI · manual entry

Only some Auto sessions show pooled quota in `/stats model`. The value can be cached. When pooled quota is shown, enter one of these in **Pooled quota**.

| What you enter | What Ringside shows |
|---|---|
| `65` | 65% left |
| `35% used` | 65% left |
| `Limit reached` | 0% left |

The CLI rounds percentages. Ringside rejects `100% used` because a small amount may remain. Skip token totals and context percentages. Add a future local reset in `YYYY-MM-DD HH:mm` format if known, then choose **Save or replace**. Age starts when you save. **Delete snapshot** clears the entry. Ringside doesn’t read Gemini CLI files or connect to Gemini Apps.

[Get help](../README.md#get-help) if a reading is still missing. GitHub issues are public. Leave out account details, paths, logs, prompts and screenshots.
