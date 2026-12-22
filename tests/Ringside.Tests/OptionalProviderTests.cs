using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class OptionalProviderTests : IDisposable
{
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-07-01T00:00:00Z");
    readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("ringside-provider-");
    AntigravityBridge Source => new(_data.FullName);
    public void Dispose() => _data.Delete(recursive: true);

    // Synthetic form of the Antigravity CLI status line example, with unrelated fields to discard.
    static byte[] Data(string fields) => Encoding.UTF8.GetBytes("""
        {"product":"antigravity","email":"private@example.invalid","session_id":"private",
         "transcript_path":"private","conversation_title":"private","quota":{
        """ + fields + "}}");

    [Fact]
    public void Antigravity_requires_consent_and_disconnect_prevents_new_writes()
    {
        var source = Source;
        var bytes = Data("""" "gemini-weekly":{"remaining_fraction":0.9378,"reset_time":"2026-07-06T07:50:32Z","reset_in_seconds":560580} """");
        Assert.False(source.Accept(bytes, Now));
        Assert.Empty(_data.GetFiles());
        Assert.True(source.Connect());
        Assert.Equal(ProviderState.Waiting, source.Read().State);
        Assert.True(source.Accept(bytes, Now));
        var item = Assert.Single(source.Read().Rows);
        Assert.Equal("Gemini weekly", item.Group);
        Assert.Equal(.9378, item.FractionLeft);
        Assert.Equal(DateTimeOffset.Parse("2026-07-06T07:50:32Z"), item.ResetAt);
        Assert.DoesNotContain("private", File.ReadAllText(source.FilePath));
        Assert.Single(_data.GetFiles());
        Assert.True(source.Disconnect());
        Assert.False(source.Accept(bytes, Now.AddMinutes(1)));
        Assert.Empty(_data.GetFiles());
        Assert.Equal(ProviderState.Off, source.Read().State);
    }

    [Fact]
    public void Invalid_absolute_reset_does_not_hide_a_valid_relative_deadline()
    {
        var source = Source;
        Assert.True(source.Connect());
        Assert.True(source.Accept(Data("""
            "gemini-weekly":{"remaining_fraction":0.5,"reset_time":"unknown","reset_in_seconds":120}
            """), Now));
        var row = Assert.Single(source.Read().Rows);
        Assert.True(row.RelativeReset);
        Assert.Equal(Now.AddMinutes(2), row.ResetAt);
        Assert.Equal(QuotaState.Reset, row.State(Now.AddMinutes(2)));
    }

    [Fact]
    public void Distinct_buckets_keep_own_units_reset_and_first_observation()
    {
        var source = Source;
        Assert.True(source.Connect());
        var data = Data("""
            "gemini-weekly":{"remaining_fraction":0.125,"reset_in_seconds":600},
            "private group":{"remaining_amount":0},
            "other":{"remaining_fraction":1,"disabled":true}
            """);
        Assert.True(source.Accept(data, Now));
        var original = File.ReadAllBytes(source.FilePath);
        Assert.False(source.Accept(data, Now.AddSeconds(30)));
        Assert.Equal(original, File.ReadAllBytes(source.FilePath));
        Assert.DoesNotContain("private", Encoding.UTF8.GetString(original));
        var rows = source.Read().Rows;
        var percent = Assert.Single(rows, r => r.FractionLeft.HasValue);
        Assert.Equal(Now.AddMinutes(10), percent.ResetAt);
        Assert.Equal(QuotaState.Reset, percent.State(Now.AddMinutes(10)));
        var count = Assert.Single(rows, r => r.AmountLeft == 0);
        Assert.DoesNotContain("%", count.Summary(Now));
        Assert.Equal(QuotaState.Stale, count.State(Now.AddHours(1)));
        Assert.Equal(QuotaState.Disabled, Assert.Single(rows, r => r.Disabled).State(Now));
        Assert.True(source.Accept(Data("""
            "gemini-weekly":{"remaining_fraction":0.125,"reset_in_seconds":540},
            "private group":{"remaining_amount":9}
            """), Now.AddMinutes(1)));
        var current = source.Read().Rows;
        Assert.Equal(Now, Assert.Single(current, r => r.FractionLeft.HasValue).ObservedAt);
        Assert.Equal(Now.AddMinutes(1), Assert.Single(current, r => r.AmountLeft == 9).ObservedAt);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("-1")]
    [InlineData("1.01")]
    [InlineData("1e400")]
    [InlineData("\"bad\"")]
    public void Malformed_fraction_cannot_invent_usage_or_hide_good_siblings(string value)
    {
        var source = Source;
        Assert.True(source.Connect());
        Assert.True(source.Accept(Data("\"gemini-weekly\":{\"remaining_fraction\":" + value +
            "},\"other\":{\"remaining_amount\":123}"), Now));
        Assert.Equal(QuotaState.Unavailable, source.Read().Rows.First().State(Now));
        Assert.Contains(source.Read().Rows, r => r.AmountLeft == 123);
    }

    [Fact]
    public void Malformed_missing_duplicate_or_oversized_input_cannot_refresh_an_existing_value()
    {
        var source = Source;
        Assert.True(source.Connect());
        var initial = Data("""" "gemini-weekly":{"remaining_fraction":0} """");
        Assert.True(source.Accept(initial, Now));
        foreach (var invalid in new[] { "[]", "{}", "{", """{"product":"other","quota":{"a":{"remaining_amount":5}}}""",
            """{"product":"antigravity","quota":null}""",
            """{"product":"antigravity","quota":{"a":{"remaining_amount":5,"remaining_amount":55}}}""" })
            Assert.False(source.Accept(Encoding.UTF8.GetBytes(invalid), Now.AddMinutes(5)));
        Assert.Null(AntigravityBridge.Input(new MemoryStream(new byte[65537])));
        Assert.False(source.Accept(new byte[65537], Now));
        Assert.Equal(Now, Assert.Single(source.Read().Rows).ObservedAt);
        File.WriteAllText(source.FilePath, "[]");
        Assert.Equal(ProviderState.Unavailable, source.Read().State);
        Assert.True(source.Disconnect());
    }

    [AvaloniaFact]
    public void Provider_page_reads_its_own_controlled_snapshot_with_named_actions()
    {
        var source = Source;
        Assert.True(source.Connect());
        Assert.True(source.Accept(Data("""" "gemini-weekly":{"remaining_fraction":0.5} """"), Now));
        var page = new ProvidersPage(_data.FullName, () => Now);
        var window = new Window { Width = 610, Height = 592, Content = page };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var descendants = page.GetVisualDescendants().ToList();
            Assert.Contains(descendants.OfType<TextBlock>(), x => x.Text == "Gemini weekly · 50% left");
            Assert.Contains(descendants.OfType<Button>(), x => Equals(x.Content, "Disconnect Antigravity"));
            Assert.Contains(descendants.OfType<NamedGroup>(), x => AutomationProperties.GetName(x) == "Gemini weekly");
        }
        finally { window.Close(); }
    }

    [Fact]
    public void Unknown_group_identity_survives_renumbering_and_an_empty_map_clears_the_feed()
    {
        var source = Source;
        Assert.True(source.Connect());
        Assert.True(source.Accept(Data("""" "private-a":{"remaining_amount":2} """"), Now));
        Assert.True(source.Accept(Data("""" "private-a":{"remaining_amount":2},"private-b":{"remaining_amount":2} """"), Now.AddMinutes(5)));
        Assert.True(source.Accept(Data("""" "private-b":{"remaining_amount":2} """"), Now.AddMinutes(8)));
        var row = Assert.Single(source.Read().Rows);
        Assert.Equal(Now.AddMinutes(5), row.ObservedAt);
        Assert.DoesNotContain("private", File.ReadAllText(source.FilePath));
        Assert.True(source.Accept(Data(""), Now.AddMinutes(10)));
        Assert.Equal(ProviderState.Waiting, source.Read().State);
    }
}
