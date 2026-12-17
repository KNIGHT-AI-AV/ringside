using System;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Ringside.Platform;

namespace Ringside.Ui;

internal sealed class SourceSetup : StackPanel
{
    const string RereadLabel = "Reread local usage";
    readonly TextBlock _claude = Kit.Text("", "body");
    readonly TextBlock _codex = Kit.Text("", "body");
    readonly TextBlock _ready = Kit.Text("", "hint");
    readonly bool _demo;
    readonly Settings _settings;

    internal SourceSetup(IHost host)
    {
        _demo = host.Demo;
        _settings = host.Settings;
        Spacing = 6;
        var refresh = new Button { Classes = { "ghost" }, Content = RereadLabel };
        refresh.Click += async (_, _) =>
        {
            refresh.IsEnabled = false;
            _ready.Text = "Checking local usage…";
            try { await host.RefreshAsync(); ShowReading(host.Last); }
            finally { refresh.IsEnabled = true; }
        };
        Children.Add(_ready);
        Children.Add(_claude);
        Children.Add(_codex);
        Children.Add(refresh);
        AutomationProperties.SetLiveSetting(_ready, AutomationLiveSetting.Polite);
        ShowReading(host.Last);
    }

    internal void ShowReading(Reading? reading)
    {
        if (reading is null)
        {
            _ready.Text = "Checking local usage…";
            _claude.Text = _codex.Text = "";
            return;
        }
        var now = reading.Now;
        var gap = reading.Claude.Gap;
        bool claude = Show(_claude, "Claude", reading.Claude, now,
            ClaudeSource.NextAction(gap, gap == SourceGap.NoLocalSource && !_demo && ClaudeCodeHook.IsConnected));
        bool codex = Show(_codex, "Codex", reading.Codex, now,
            reading.Codex.Gap == SourceGap.ProviderReadFailed
                ? $"Choose {RereadLabel} to try again."
                : "Check /status in Codex CLI and run a turn in a local Codex session.");
        _ready.Text = claude && codex ? "Both providers ready"
            : claude || codex ? "First reading ready · one provider"
            : "Waiting for a useful reading";
    }

    bool Show(TextBlock row, string provider, Snapshot sample, DateTimeOffset now, string nextAction)
    {
        if (!_settings.Shows(provider))
        {
            row.Text = $"{provider} · Hidden on the meter";
            return false;
        }
        var window = sample.PickUsable(_settings.Focus, now);
        if (window is not null)
        {
            var seen = sample.Observe(window);
            string source = seen.Source switch
            {
                ReadingSource.ClaudeDesktop => "Claude Desktop",
                ReadingSource.ClaudeCode => "Claude Code",
                ReadingSource.CodexLog => "Codex local log",
                _ => "Local reading"
            };
            string reset = window.Kind switch
            {
                ResetKind.Exact => "reported reset",
                ResetKind.Estimate => "estimated reset",
                ResetKind.UpperBound => "bounded reset",
                _ => "reset unavailable"
            };
            row.Text = $"{provider} · {window.Label}, {Display.Amount(window.Percent, _settings.Fill)} · {source}, {Fmt.Age(seen.At!.Value, now)} · {reset}";
            return true;
        }
        string state = sample.Pick(_settings.Focus) is { } old
            ? $"{old.Label} · {Freshness.StateText(sample.State(old, now))}" : sample.Note ?? "No reading yet";
        row.Text = $"{provider} · {state}. {nextAction}";
        return false;
    }

    internal static string? Command(bool claude, bool sessions, string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || executable.IndexOfAny(['\r', '\n']) >= 0) return null;
        if (claude)
        {
            var json = JsonSerializer.Serialize(new
            {
                type = "stdio",
                command = executable,
                args = sessions ? new[] { "--mcp", "--sessions" } : new[] { "--mcp" }
            });
            return $"claude mcp add-json ringside {ShellQuote(json)}";
        }
        return $"codex mcp add ringside -- {ShellQuote(executable)} --mcp" + (sessions ? " --sessions" : "");
    }

    static string ShellQuote(string value) => "'" + value.Replace("'", Os.IsWindows ? "''" : "'\"'\"'") + "'";
}
