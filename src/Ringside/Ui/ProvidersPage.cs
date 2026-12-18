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
    readonly CopilotQuotaBridge? _copilot;
    readonly Button _copilotToggle;
    readonly TextBlock _copilotStatus = Kit.Text("", "body");
    readonly StackPanel _copilotRows = new() { Spacing = 5 };
    readonly TextBlock _copilotFeedback = Kit.Text("", "hint");
    readonly StackPanel _copilotSetup = new() { Spacing = 6 };
    readonly GeminiSnapshot? _gemini;
    readonly TextBlock _geminiStatus = Kit.Text("", "body");
    readonly StackPanel _geminiRows = new() { Spacing = 5 };
    readonly Button _delete;
    internal CheckBox? Pin { get; }

    public ProvidersPage(string? directory, Func<DateTimeOffset>? clock = null, IHost? host = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _bridge = directory is null ? null : new AntigravityBridge(directory);
        _grok = directory is null ? null : new GrokBuildSource(directory, Paths.Sandboxed ? directory : Paths.Home);
        Spacing = 8;
        Children.Add(Kit.Text("These readings stay on this computer, outside the main meters and assistant replies. Refresh rereads local data only. Amounts expire at reset or after one hour.", "body"));
        if (host is not null)
        {
            Pin = Kit.Switch("Show readings in the quick panel", "Show remaining amounts in the widget controls. Turning this off keeps your connections.",
                host.Settings.ShowProviderSummary, on => host.Change(s => s.ShowProviderSummary = on));
            Children.Add(Pin);
        }
        var refresh = Kit.Ghost("Refresh local readings", Refresh);
        refresh.IsEnabled = directory is not null;
        Children.Add(refresh);
        Children.Add(Kit.Section("Antigravity CLI"));
        Children.Add(Kit.Text("Automatic after you add the status line command to Antigravity CLI. Ringside saves quota details and discards unrelated session data. Disconnect before switching profiles.", "hint"));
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
        Children.Add(Kit.Text("Automatic after Grok Build writes new coding credits to ~/.grok/logs/unified.jsonl. Grok chat and API spending are separate. Disconnect before switching profiles.", "hint"));
        Children.Add(_grokStatus);
        Children.Add(_grokRows);
        _grokToggle = Kit.Ghost("Enable Grok Build", () =>
        {
            if (_grok is null) return;
            bool enable = !File.Exists(_grok.Marker);
            _grokFeedback.Text = !_grok.SetEnabled(enable, _clock()) ? "Could not update the local setting. Check folder permissions."
                : enable ? "" : "Disconnected. Ringside removed its local setting and left the Grok Build log untouched.";
            Refresh();
        });
        _grokToggle.IsEnabled = directory is not null;
        Children.Add(_grokToggle);
        Children.Add(_grokFeedback);
        Children.Add(Kit.Section("GitHub Copilot"));
        Children.Add(Kit.Text("Requires your own Copilot SDK client. Send account quota snapshots from one account only. Ringside never signs in or asks GitHub for a reading. Disconnect before switching accounts.", "hint"));
        _copilot = directory is null ? null : new CopilotQuotaBridge(directory);
        Children.Add(_copilotStatus);
        Children.Add(_copilotRows);
        _copilotToggle = Kit.Ghost("Enable Copilot", () =>
        {
            if (_copilot is null) return;
            bool enable = _copilot.Read().State == ProviderState.Off;
            bool ok = enable ? _copilot.Connect() : _copilot.Disconnect();
            _copilotFeedback.Text = !ok ? "Could not update the local file. Check folder permissions." :
                enable ? "" : "Disconnected and removed local readings. Stop sending snapshots from your SDK client.";
            Refresh();
        });
        _copilotToggle.IsEnabled = directory is not null;
        Children.Add(_copilotToggle);
        Children.Add(_copilotFeedback);
        Children.Add(_copilotSetup);
        Children.Add(Kit.Section("Gemini CLI · manual snapshot"));
        Children.Add(Kit.Text("Only some Auto sessions show pooled quota in /stats model. It may be cached. Enter 35% used or Limit reached as shown, or a number for percent left. Used values are rounded. Ringside cannot refresh this snapshot.", "hint"));
        Children.Add(_geminiStatus);
        Children.Add(_geminiRows);
        _gemini = directory is null ? null : new GeminiSnapshot(directory);
        var left = new TextBox { Width = 135, MaxLength = 40, IsEnabled = directory is not null };
        var reset = new TextBox { Width = 234, MaxLength = 40, IsEnabled = directory is not null };
        AutomationProperties.SetName(left, "Gemini CLI percentage left");
        AutomationProperties.SetHelpText(left, "A number for percentage left, or the pooled CLI value such as 35% used or Limit reached.");
        AutomationProperties.SetName(reset, "Optional local reset, YYYY-MM-DD HH:mm");
        var form = new StackPanel { Spacing = 8 };
        Children.Add(form);
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children =
        {
            new StackPanel { Spacing = 3, Children = { Kit.Text("Pooled quota", "label"), left } },
            new StackPanel { Spacing = 3, Children = { Kit.Text("Local reset (optional)", "label"), reset, Kit.Text("YYYY-MM-DD HH:mm · 24-hour", "hint") } }
        } });
        var feedback = Kit.Text("", "hint");
        var actions = new StackPanel { Spacing = 8 };

        void ShowResult(string text, TextBox? invalid = null)
        {
            feedback.Text = text;
            Refresh();
            invalid?.Focus();
            // Adding the first snapshot inserts rows above an already focused
            // button. Scroll only for a user action, after the new layout settles.
            Dispatcher.UIThread.Post(() =>
            {
                if (TopLevel.GetTopLevel(form) is null) return;
                (invalid is null ? actions : form).BringIntoView();
            }, DispatcherPriority.Background);
        }

        foreach (var message in new[] { _feedback, _status, _grokFeedback, _grokStatus, _copilotFeedback, _copilotStatus, feedback, _geminiStatus })
            AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        var save = Kit.Ghost("Save or replace", () =>
        {
            if (_gemini is null) return;
            if (_gemini.TrySaveForm(left.Text, reset.Text, _clock(), out var message, out var invalid))
                left.Text = reset.Text = "";
            ShowResult(message, invalid switch
            {
                GeminiSnapshot.Field.Quota => left,
                GeminiSnapshot.Field.Reset => reset,
                _ => null
            });
        });
        save.IsEnabled = directory is not null;
        _delete = Kit.Ghost("Delete snapshot", () =>
        {
            if (_gemini is null) return;
            bool ok = _gemini.Delete();
            if (ok)
            {
                left.Text = reset.Text = "";
                if (_delete?.IsFocused == true) save.Focus(); // Delete is about to become disabled.
            }
            ShowResult(ok ? "Snapshot removed." : "Could not delete the snapshot. Check folder permissions.");
        });
        actions.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { save, _delete } });
        actions.Children.Add(feedback);
        form.Children.Add(actions);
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
            ProviderState.Waiting when !File.Exists(_grok!.LogPath) => "Waiting for Grok Build to create its default log. Check that your CLI uses the location above.",
            ProviderState.Waiting => "Waiting for Grok Build to record a new billing update. Earlier entries are ignored.",
            ProviderState.Available => "Grok Build · local billing log",
            _ => "No usable credit reading. Check the log location and permissions. To reset this connection, disconnect and enable again."
        };
        ShowRows(_grokRows, grok, _clock());
        _grokFeedback.IsVisible = !string.IsNullOrEmpty(_grokFeedback.Text);
        var copilot = _copilot?.Read() ?? ProviderUsage.Off;
        _copilotToggle.Content = copilot.State == ProviderState.Off ? "Enable Copilot" : "Disconnect Copilot";
        _copilotStatus.Text = copilot.State switch
        {
            ProviderState.Off => "Off",
            ProviderState.Waiting => "Waiting for a supported quota snapshot from your SDK client",
            ProviderState.Available => "GitHub Copilot · SDK snapshot",
            _ => "Cannot read the Copilot file. Disconnect and enable again to start over."
        };
        _copilotFeedback.IsVisible = !string.IsNullOrEmpty(_copilotFeedback.Text);
        _copilotSetup.IsVisible = copilot.State is ProviderState.Waiting or ProviderState.Available;
        if (_copilotSetup.IsVisible && _copilotSetup.Children.Count == 0)
        {
            _copilotSetup.Children.Add(Kit.Text("Pass the account.getQuota result as JSON on standard input with the --copilot-quota argument. Use a fresh SDK process. Identical snapshots keep their original age. See docs/providers.md for an example.", "hint"));
            if (CallbackExecutable is { Length: > 0 } exe)
            {
                var field = new SelectableTextBlock { Text = exe, FontSize = 13, Foreground = Brand.Fg1Brush, TextWrapping = TextWrapping.Wrap, Focusable = true };
                AutomationProperties.SetName(field, "Copilot callback executable path");
                _copilotSetup.Children.Add(field);
            }
            else _copilotSetup.Children.Add(Kit.Text("Use a permanent installation or enable the Store app alias first.", "hint"));
        }
        ShowRows(_copilotRows, copilot, _clock());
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

    static string? CallbackExecutable => StorePackage.IsPackaged ? StorePackage.InstalledAlias(StorePackage.AppAlias) :
        Os.IsTranslocated ? null : Os.IsWindows ? Path.Combine(AppContext.BaseDirectory, "Ringside.exe") : Os.AppExecutable;

    void Setup()
    {
        var exe = CallbackExecutable;
        if (string.IsNullOrEmpty(exe))
        {
            _setup.Children.Add(Kit.Text("Use a permanent installation or enable the Store app alias first.", "hint"));
            return;
        }
        _setup.Children.Add(Kit.Text("In ~/.gemini/antigravity-cli/settings.json, add the statusLine property only if you have no custom status line. Keep your other settings and restart the CLI.", "hint"));
        var command = (Os.IsWindows ? "\"" + exe + "\"" : "'" + exe.Replace("'", "'\\''") + "'") + " --antigravity-statusline";
        string snippet = JsonSerializer.Serialize(new { statusLine = new { type = "command", command, stack_with_default = true } },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true });
        var field = new SelectableTextBlock { Text = snippet, FontSize = 13, Foreground = Brand.Fg1Brush, TextWrapping = TextWrapping.Wrap, Focusable = true };
        AutomationProperties.SetName(field, "Antigravity CLI settings example");
        _setup.Children.Add(field);
    }
}
