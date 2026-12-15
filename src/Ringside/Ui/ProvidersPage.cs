using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ringside.Platform;

namespace Ringside.Ui;

/// <summary>Optional providers stay separate from the two always-visible dashboard meters.</summary>
internal sealed class ProvidersPage : StackPanel
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly Func<DateTimeOffset> _clock;
    readonly AntigravityBridge? _bridge;
    readonly TextBlock _feedback = Kit.Text("", "hint");
    readonly TextBlock _status = Kit.Text("", "body");
    readonly StackPanel _readings = new() { Spacing = 5 };
    readonly Button _toggle;
    readonly StackPanel _setup = new() { Spacing = 6 };
    readonly Button _instructions;
    bool _showInstructions;
    readonly GrokBuildSource? _grok;
    readonly Button _grokToggle;
    readonly TextBlock _grokStatus = Kit.Text("", "body");
    readonly StackPanel _grokRows = new() { Spacing = 5 };
    readonly TextBlock _grokFeedback = Kit.Text("", "hint");
    readonly GeminiSnapshot? _gemini;
    readonly TextBlock _geminiStatus = Kit.Text("", "body");
    readonly StackPanel _geminiRows = new() { Spacing = 5 };
    readonly Button _delete;

    public ProvidersPage(string? directory, Func<DateTimeOffset>? clock = null, IHost? host = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _bridge = directory is null ? null : new AntigravityBridge(directory);
        _grok = directory is null ? null : new GrokBuildSource(directory, Paths.Sandboxed ? directory : Paths.Home);
        Spacing = 8;
        Children.Add(Kit.Text("Optional readings stay separate from Claude, Codex and assistant replies.", "body"));
        if (host is not null)
            Children.Add(Kit.Switch("Show readings in the quick panel", "Show remaining amounts when you open the widget controls.",
                host.Settings.ShowProviderSummary, on => host.Change(s => s.ShowProviderSummary = on)));
        var refresh = Kit.Ghost("Refresh local readings", Refresh);
        refresh.IsEnabled = directory is not null;
        Children.Add(refresh);
        Children.Add(Kit.Section("Antigravity CLI"));
        Children.Add(Kit.Text("Keep quota updates from one CLI profile on this computer. Disconnect before switching accounts. The CLI sends its status line to Ringside, which retains only quota details.", "hint"));
        Children.Add(_status);
        Children.Add(_readings);
        _toggle = Kit.Ghost("Enable Antigravity", Toggle);
        _toggle.IsEnabled = directory is not null;
        _instructions = Kit.Ghost("Show setup", () =>
        {
            _showInstructions = !_showInstructions;
            Refresh();
        });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _toggle, _instructions } });
        Children.Add(_feedback);
        Children.Add(_setup);
        Children.Add(Kit.Section("Grok Build"));
        Children.Add(Kit.Text("One profile only. Ringside reads coding credits from ~/.grok/logs/unified.jsonl. Grok chat and API spending are separate. Disconnect before switching accounts.", "hint"));
        Children.Add(_grokStatus);
        Children.Add(_grokRows);
        _grokToggle = Kit.Ghost("Enable Grok Build", () =>
        {
            if (_grok is null) return;
            bool enable = !File.Exists(_grok.Marker);
            _grokFeedback.Text = _grok.SetEnabled(enable, _clock()) ? "" : "Could not update the local setting. Check folder permissions.";
            Refresh();
        });
        _grokToggle.IsEnabled = directory is not null;
        Children.Add(_grokToggle);
        Children.Add(_grokFeedback);
        Children.Add(Kit.Section("Gemini CLI · manual snapshot"));
        Children.Add(Kit.Text("Only some Auto sessions show pooled quota. Check /stats for a refresh, then /stats model. Record a value only if shown. For 35% used enter 65. For Limit reached enter 0.", "hint"));
        Children.Add(_geminiStatus);
        Children.Add(_geminiRows);
        _gemini = directory is null ? null : new GeminiSnapshot(directory);
        var left = new TextBox { Width = 135, MaxLength = 40, IsEnabled = directory is not null };
        var reset = new TextBox { Width = 234, MaxLength = 40, IsEnabled = directory is not null };
        AutomationProperties.SetName(left, "Gemini CLI percentage left");
        AutomationProperties.SetName(reset, "Optional local reset, YYYY-MM-DD HH:mm");
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children =
        {
            new StackPanel { Spacing = 3, Children = { Kit.Text("Percent left", "label"), left } },
            new StackPanel { Spacing = 3, Children = { Kit.Text("Local reset (optional)", "label"), reset, Kit.Text("YYYY-MM-DD HH:mm · 24-hour", "hint") } }
        } });
        var feedback = Kit.Text("", "hint");
        var save = Kit.Ghost("Save or replace", () =>
        {
            if (_gemini is null) return;
            if (_gemini.TrySave(left.Text, reset.Text, _clock(), out var message))
                left.Text = reset.Text = "";
            feedback.Text = message;
            Refresh();
        });
        save.IsEnabled = directory is not null;
        _delete = Kit.Ghost("Delete snapshot", () =>
        {
            if (_gemini is null) return;
            bool ok = _gemini.Delete();
            if (ok) left.Text = reset.Text = "";
            feedback.Text = ok ? "Snapshot removed." : "Could not delete the snapshot. Check folder permissions.";
            Refresh();
        });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { save, _delete } });
        Children.Add(feedback);
        Refresh();
        _timer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) => { if (directory is not null) _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    void Refresh()
    {
        var usage = _bridge?.Read() ?? ProviderUsage.Off;
        _toggle.Content = usage.State == ProviderState.Off ? "Enable Antigravity" : "Disconnect Antigravity";
        _status.Text = usage.State switch
        {
            ProviderState.Off => "Off",
            ProviderState.Waiting => "Waiting for a quota update from Antigravity CLI",
            ProviderState.Available => "Antigravity CLI · local status line",
            _ => "Cannot read the saved quota. Disconnect and enable again to start over."
        };
        _feedback.IsVisible = !string.IsNullOrEmpty(_feedback.Text);
        _instructions.IsVisible = usage.State == ProviderState.Available;
        _instructions.Content = _showInstructions ? "Hide setup" : "Show setup";
        _setup.IsVisible = usage.State == ProviderState.Waiting || (_instructions.IsVisible && _showInstructions);
        if (_setup.IsVisible && _setup.Children.Count == 0) Setup();
        ShowRows(_readings, usage, _clock());
        var grok = _grok?.Read() ?? ProviderUsage.Off;
        _grokToggle.Content = grok.State == ProviderState.Off ? "Enable Grok Build" : "Disconnect Grok Build";
        _grokToggle.IsEnabled = _grok is not null && (!_grok.CustomHome || grok.State != ProviderState.Off);
        _grokStatus.Text = _grok?.CustomHome == true
            ? "Custom GROK_HOME is unsupported. Ringside will not read the default profile."
            : grok.State switch
        {
            ProviderState.Off => "Off",
            ProviderState.Waiting => "Waiting for Grok Build to record a new billing update",
            ProviderState.Available => "Grok Build · local billing log",
            _ => "No usable credit reading. Check usage in Grok Build, then refresh here."
        };
        ShowRows(_grokRows, grok, _clock());
        _grokFeedback.IsVisible = !string.IsNullOrEmpty(_grokFeedback.Text);
        var gemini = _gemini?.Read() ?? ProviderUsage.Off;
        _geminiStatus.Text = gemini.State switch
        {
            ProviderState.Off => "No snapshot saved",
            ProviderState.Available => gemini.Rows[0].State(_clock()) == QuotaState.Fresh
                ? "Manual · saved within the last hour" : "Manual · check your CLI for a new reading",
            _ => "Cannot read this snapshot. Replace or delete it."
        };
        _delete.IsEnabled = gemini.State != ProviderState.Off;
        ShowRows(_geminiRows, gemini, _clock());
    }

    internal static void ShowRows(StackPanel target, ProviderUsage usage, DateTimeOffset now)
    {
        target.Children.Clear();
        foreach (var row in usage.Rows)
        {
            var title = Kit.Text(row.Summary(now), "label");
            title.TextWrapping = TextWrapping.Wrap;
            var detail = Kit.Text(row.Detail(now), "hint");
            target.Children.Add(new NamedGroup(new StackPanel { Children = { title, detail } }, row.Group));
        }
    }

    void Toggle()
    {
        if (_bridge is null) return;
        bool enable = _bridge.Read().State == ProviderState.Off;
        bool ok = enable ? _bridge.Connect() : _bridge.Disconnect();
        if (ok) _showInstructions = false;
        _feedback.Text = !ok ? "Could not change the local feed. Check folder permissions and try again." :
            enable ? "" : "Cleared local readings. Remove the Ringside command from Antigravity CLI settings too.";
        Refresh();
    }

    void Setup()
    {
        var exe = StorePackage.IsPackaged ? StorePackage.InstalledAlias(StorePackage.AppAlias) :
            Os.IsTranslocated ? null : Os.IsWindows ? Path.Combine(AppContext.BaseDirectory, "Ringside.exe") : Os.AppExecutable;
        if (string.IsNullOrEmpty(exe))
        {
            _setup.Children.Add(Kit.Text("Use a permanent installation or enable the Store app alias first.", "hint"));
            return;
        }
        _setup.Children.Add(Kit.Text("In ~/.gemini/antigravity-cli/settings.json, add this setting only if you have no custom status line. Keep other settings. Restart the CLI.", "hint"));
        var command = (Os.IsWindows ? "\"" + exe + "\"" : "'" + exe.Replace("'", "'\\''") + "'") + " --antigravity-statusline";
        string snippet = JsonSerializer.Serialize(new { statusLine = new { type = "command", command, stack_with_default = true } },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true });
        var field = new SelectableTextBlock { Text = snippet, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(field, "Antigravity CLI settings example");
        _setup.Children.Add(field);
    }
}
