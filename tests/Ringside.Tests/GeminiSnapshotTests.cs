using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class GeminiSnapshotTests : IDisposable
{
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-06-01T11:00:00Z");
    readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("ringside-gemini-");
    GeminiSnapshot Snapshot => new(_data.FullName);
    public void Dispose() => _data.Delete(recursive: true);

    [Theory]
    [InlineData("35% used", 65)]
    [InlineData("0% used", 100)]
    [InlineData("99% used", 1)]
    [InlineData("Limit reached", 0)]
    [InlineData("35", 35)]
    public void A_cli_value_is_converted_but_a_bare_number_remains_percent_left(string value, int left)
    {
        Assert.True(Snapshot.TrySave(value, "", Now, out _));
        Assert.Equal(left / 100d, Assert.Single(Snapshot.Read().Rows).FractionLeft);
        Assert.DoesNotContain("% used", File.ReadAllText(Snapshot.FilePath));
    }

    [Theory]
    [InlineData("100% used", "")]
    [InlineData("1.5% used", "")]
    [InlineData("00% used", "")]
    [InlineData("Context 35% used", "")]
    [InlineData("35% used (tokens)", "")]
    [InlineData("35% used\nLimit reached", "")]
    [InlineData("", "")]
    [InlineData("1e400", "")]
    [InlineData("-1", "")]
    [InlineData("100.1", "")]
    [InlineData("NaN", "")]
    [InlineData("85%", "")]
    [InlineData("90", "2025-01-01 11:45")]
    [InlineData("90", "tomorrow")]
    [InlineData("90", "2026-06-31 16:00")]
    public void Invalid_input_preserves_previous_snapshot(string percentage, string reset)
    {
        Assert.True(Snapshot.TrySave("65", null, Now, out _));
        string original = File.ReadAllText(Snapshot.FilePath);
        Assert.False(Snapshot.TrySave(percentage, reset, Now.AddMinutes(2), out var error));
        Assert.NotEmpty(error);
        Assert.Equal(original, File.ReadAllText(Snapshot.FilePath));
    }

    [Fact]
    public void Manual_reading_is_replaceable_and_expires_on_reset_or_age()
    {
        Assert.Equal(ProviderState.Off, Snapshot.Read().State);
        var end = Now.AddMinutes(20);
        var local = end.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Assert.True(Snapshot.TrySave("0", local, Now, out _));
        var row = Assert.Single(Snapshot.Read().Rows);
        Assert.Equal(end, row.ResetAt);
        Assert.Equal(0, row.FractionLeft);
        Assert.Equal(QuotaState.Reset, row.State(end));
        Assert.DoesNotContain("%", row.Summary(end));
        Assert.True(Snapshot.TrySave("100", "", Now, out _));
        row = Assert.Single(Snapshot.Read().Rows);
        Assert.Equal(1, row.FractionLeft);
        Assert.Null(row.ResetAt);
        Assert.Equal(QuotaState.Stale, row.State(Now.AddHours(1)));
        Assert.Single(_data.GetFiles());
        File.WriteAllText(Snapshot.FilePath, "{}");
        Assert.Equal(ProviderState.Unavailable, Snapshot.Read().State);
        Assert.True(Snapshot.Delete());
        Assert.Empty(_data.GetFiles());
    }

    [AvaloniaFact]
    public void Compact_keyboard_save_delete_and_validation_keep_feedback_and_focus_visible()
    {
        var page = new ProvidersPage(_data.FullName, () => Now);
        var viewer = new ScrollViewer { Content = page };
        var window = new Window { Width = 460, Height = 240, Content = viewer };
        window.Show();
        try
        {
            void Settle()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout(); // Apply the scroll offset from the posted BringIntoView.
            }
            Settle();
            Assert.True(viewer.Extent.Height > viewer.Viewport.Height);
            var fields = page.GetVisualDescendants().OfType<TextBox>().ToArray();
            var buttons = page.GetVisualDescendants().OfType<Button>().ToArray();
            var save = Assert.Single(buttons, b => Equals(b.Content, "Save or replace"));
            var delete = Assert.Single(buttons, b => Equals(b.Content, "Delete snapshot"));
            void Visible(Control control)
            {
                var top = control.TranslatePoint(default, viewer)!.Value.Y;
                Assert.True(top >= -1 && top + control.Bounds.Height <= viewer.Viewport.Height + 1);
            }
            void Activate(Button action, Control focus, string message)
            {
                Assert.True(action.Focus());
                Settle();
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Settle();
                Assert.Same(focus, window.FocusManager?.GetFocusedElement());
                Visible(focus);
                Visible(save);
                Visible(delete);
                Visible(Assert.Single(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == message));
            }
            fields[0].Text = "Limit reached";
            Activate(save, save, "Saved on this computer.");
            Assert.Equal(0, Assert.Single(Snapshot.Read().Rows).FractionLeft);
            Activate(delete, save, "Snapshot removed.");
            Assert.False(delete.IsEnabled);
            Activate(save, fields[0], "Enter percent left (0–100) or a CLI value like 35% used.");
            fields[0].Text = "35% used";
            fields[1].Text = "yesterday";
            Activate(save, fields[1], "Enter a future local time (YYYY-MM-DD HH:mm) or leave it blank.");
            Assert.Equal(ProviderState.Off, Snapshot.Read().State);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Manual_fields_and_buttons_work_from_the_keyboard()
    {
        var page = new ProvidersPage(_data.FullName, () => Now);
        var window = new Window { Width = 580, Height = 592, Content = new ScrollViewer { Content = page } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var input = page.GetVisualDescendants().OfType<TextBox>()
                .Single(x => AutomationProperties.GetName(x) == "Gemini CLI percentage left");
            input.Text = "65";
            void Activate(string title)
            {
                var button = page.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, title));
                Assert.True(button.Focus());
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            Activate("Save or replace");
            Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "Pooled quota · 65% left");
            Activate("Delete snapshot");
            Assert.Equal(ProviderState.Off, Snapshot.Read().State);
        }
        finally { window.Close(); }
    }
}
