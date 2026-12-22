using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Ringside.Ui;

/// <summary>Opt-in, local-only quick panel. Keep groups and their original units separate.</summary>
internal sealed class ProviderGlance : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly StackPanel _rows = new() { Spacing = 8, Margin = new Thickness(8, 2, 12, 6) };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };

    internal ProviderGlance(string directory, string home, Func<DateTimeOffset>? clock = null)
    {
        var antigravity = new AntigravityBridge(directory);
        var grok = new GrokBuildSource(directory, home);
        var copilot = new CopilotQuotaBridge(directory);
        var gemini = new GeminiSnapshot(directory);
        MaxHeight = 155;
        Content = _rows;

        void Refresh()
        {
            _rows.Children.Clear();
            var now = clock?.Invoke() ?? DateTimeOffset.UtcNow;
            AddSource("Antigravity", antigravity.Read(), now);
            AddSource("Grok Build", grok.Read(), now);
            AddSource("GitHub Copilot", copilot.Read(), now);
            AddSource("Gemini CLI · manual", gemini.Read(), now);
            if (_rows.Children.Count == 0) _rows.Children.Add(Kit.Text("No optional readings enabled", "hint"));
        }

        Refresh();
        _timer.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    void AddSource(string name, ProviderUsage usage, DateTimeOffset now)
    {
        if (usage.State == ProviderState.Off) return;
        if (usage.Rows.Count == 0)
        {
            var state = usage.State == ProviderState.Waiting ? "Waiting" : "Unavailable";
            _rows.Children.Add(Kit.Text($"{name} · {state}", "hint"));
            return;
        }
        foreach (var row in usage.Rows)
        {
            string label = row.Group switch
            {
                "Weekly coding credits" => name + " · weekly credits",
                "Monthly coding credits" => name + " · monthly credits",
                "Pooled quota" => name,
                _ => name + " · " + row.Group
            };
            var caption = Kit.Text(label, "hint");
            caption.TextWrapping = TextWrapping.Wrap;
            var amount = Kit.Text(row.Amount(now), "label");
            amount.TextWrapping = TextWrapping.Wrap;
            Control value = amount;
            if (row.State(now) == QuotaState.Fresh && row.FractionLeft is double fraction)
            {
                amount.MinWidth = 80;
                var track = new Grid { ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition(fraction, GridUnitType.Star),
                    new ColumnDefinition(1 - fraction, GridUnitType.Star)
                }};
                track.Children.Add(new Border { Background = Kit.Res("LinkInk"), CornerRadius = new CornerRadius(2) });
                var bar = new Border
                {
                    Margin = new Thickness(9, 0, 0, 0), Height = 4, VerticalAlignment = VerticalAlignment.Center,
                    Background = Kit.Res("Hairline"), CornerRadius = new CornerRadius(2), Child = track
                };
                Grid.SetColumn(bar, 1);
                value = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { amount, bar } };
            }
            var body = new StackPanel { Children = { caption, value } };
            if (row.State(now) == QuotaState.Stale)
            {
                var age = Kit.Text(row.Detail(now), "hint");
                age.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(age);
            }
            ToolTip.SetTip(body, row.Detail(now));
            _rows.Children.Add(new NamedGroup(body, label));
        }
    }
}
