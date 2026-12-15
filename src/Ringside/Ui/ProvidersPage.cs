using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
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
    readonly GrokBuildSource? _grok;
    readonly Button _grokToggle;
    readonly TextBlock _grokStatus = Kit.Text("", "body");
    readonly StackPanel _grokRows = new() { Spacing = 5 };
    readonly TextBlock _grokFeedback = Kit.Text("", "hint");

    public ProvidersPage(string? directory, Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _bridge = directory is null ? null : new AntigravityBridge(directory);
        _grok = directory is null ? null : new GrokBuildSource(directory, Paths.Sandboxed ? directory : Paths.Home);
        Spacing = 8;
        Children.Add(Kit.Text("Optional readings stay on this page. They never change your Claude and Codex meters or appear in assistant replies.", "body"));
        var refresh = Kit.Ghost("Refresh local readings", Refresh);
        refresh.IsEnabled = directory is not null;
        Children.Add(refresh);
        Children.Add(Kit.Section("Antigravity CLI"));
        Children.Add(Kit.Text("Keep quota updates from one CLI profile on this computer. Disconnect before switching accounts. The CLI sends its status line to Ringside, which retains only quota details.", "hint"));
        Children.Add(_status);
        Children.Add(_readings);
        _toggle = Kit.Ghost("Enable Antigravity", Toggle);
        _toggle.IsEnabled = directory is not null;
        Children.Add(_toggle);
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
        _setup.IsVisible = usage.State is ProviderState.Waiting or ProviderState.Available;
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
