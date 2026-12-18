using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class CopilotQuotaTests : IDisposable
{
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("ringside-copilot-");
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T10:00:00Z");
    static readonly byte[] Sample = """
        {"quotaSnapshots":{
          "premium_interactions":{"entitlementRequests":300,"remainingPercentage":57.5,"usedRequests":128,"resetDate":"2026-12-01T10:30:00Z"},
          "chat":{"entitlementRequests":-1,"remainingPercentage":100,"details":"private"},
          "private-name":{"remainingPercentage":80}
        },"account":"private"}
        """u8.ToArray();
    CopilotQuotaBridge Bridge => new(_dir.FullName);
    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public void Consent_generation_prevents_old_input_from_reviving_a_disconnected_account()
    {
        Assert.Equal(3, Bridge.Accept(Sample, Now));
        Assert.Empty(_dir.GetFiles());
        Assert.True(Bridge.Connect());
        Assert.Equal(ProviderState.Waiting, Bridge.Read().State);
        using var file = JsonDocument.Parse(File.ReadAllBytes(Bridge.FilePath));
        var consent = file.RootElement.GetProperty("Consent").GetGuid();
        Assert.True(Bridge.Disconnect());
        Assert.Empty(_dir.GetFiles());
        Assert.True(Bridge.Connect());
        Assert.Equal(3, Bridge.Accept(Sample, Now, consent));
        Assert.Equal(ProviderState.Waiting, Bridge.Read().State);
        Assert.Equal(0, Bridge.Accept(Sample, Now));
        Assert.True(Bridge.Disconnect());
        Assert.Empty(_dir.GetFiles());
    }

    [Fact]
    public void Repeated_account_snapshot_retains_its_age_without_storing_account_or_raw_values()
    {
        Assert.True(Bridge.Connect());
        Assert.Equal(0, Bridge.Accept(Sample, Now));
        Assert.Equal(0, Bridge.Accept(Sample, Now.AddMinutes(35)));
        var saved = File.ReadAllText(Bridge.FilePath);
        Assert.DoesNotContain("private", saved);
        Assert.DoesNotContain("usedRequests", saved);
        Assert.DoesNotContain("entitlementRequests", saved);
        Assert.Equal(2, Bridge.Read().Rows.Count);
        var premium = Bridge.Read().Rows[0];
        var chat = Bridge.Read().Rows[1];
        Assert.Equal("Premium interactions", premium.Group);
        Assert.Equal(0.575, premium.FractionLeft);
        Assert.Equal(QuotaState.Reset, premium.State(Now.AddMinutes(30)));
        Assert.Null(chat.FractionLeft);
        Assert.Equal("Unlimited", chat.Amount(Now));
        Assert.Equal(QuotaState.Stale, chat.State(Now.AddHours(1)));
        Assert.Equal(QuotaState.Unavailable, chat.State(Now.AddSeconds(-1)));
        Assert.Equal(0, Bridge.Accept("""{"quotaSnapshots":{}}"""u8.ToArray(), Now.AddHours(1)));
        Assert.Equal(ProviderState.Waiting, Bridge.Read().State);
    }

    [Fact]
    public void Explicit_unlimited_with_zero_entitlement_is_not_an_empty_numeric_balance()
    {
        Assert.True(Bridge.Connect());
        Assert.Equal(0, Bridge.Accept("""
            {"quotaSnapshots":{"completions":{"isUnlimitedEntitlement":true,"entitlementRequests":0,"remainingPercentage":0}}}
            """u8.ToArray(), Now));
        var row = Assert.Single(Bridge.Read().Rows);
        Assert.Equal(QuotaState.Unlimited, row.State(Now));
        Assert.Null(row.FractionLeft);
    }

    [Theory]
    [InlineData("""{"remainingPercentage":20}""")]
    [InlineData("""{"entitlementRequests":-1,"isUnlimitedEntitlement":false}""")]
    [InlineData("""{"entitlementRequests":300,"isUnlimitedEntitlement":true,"remainingPercentage":99}""")]
    [InlineData("""{"entitlementRequests":0,"remainingPercentage":10}""")]
    [InlineData("""{"entitlementRequests":-2,"remainingPercentage":50}""")]
    [InlineData("""{"entitlementRequests":300,"remainingPercentage":-1}""")]
    [InlineData("""{"entitlementRequests":300,"remainingPercentage":101}""")]
    [InlineData("""{"entitlementRequests":300,"remainingPercentage":1e400}""")]
    [InlineData("""{"entitlementRequests":300,"remainingPercentage":"25"}""")]
    [InlineData("""{"entitlementRequests":300,"remainingPercentage":30,"resetDate":"tomorrow"}""")]
    public void Bad_row_cannot_reuse_prior_amount_or_hide_a_good_sibling(string json)
    {
        Assert.True(Bridge.Connect());
        Assert.Equal(0, Bridge.Accept(Sample, Now));
        var data = Encoding.UTF8.GetBytes($$$$"""
            {"quotaSnapshots":{"chat":{{{{json}}}},"completions":{"entitlementRequests":100,"remainingPercentage":0}}}
            """);
        Assert.Equal(2, Bridge.Accept(data, Now.AddMinutes(1)));
        var rows = Bridge.Read().Rows;
        Assert.Equal(2, rows.Count);
        Assert.Equal("Unavailable", rows[0].Amount(Now.AddMinutes(1)));
        Assert.Equal("0% left", rows[1].Amount(Now.AddMinutes(1)));
    }

    [Fact]
    public void Invalid_envelopes_and_broken_cache_do_not_expose_raw_input()
    {
        Assert.True(Bridge.Connect());
        foreach (var bytes in new[] { new byte[65537], "{}"u8.ToArray(), "[]"u8.ToArray(),
            """{"quotaSnapshots":{},"quotaSnapshots":{}}"""u8.ToArray() })
            Assert.Equal(2, Bridge.Accept(bytes, Now));
        Assert.Equal(ProviderState.Waiting, Bridge.Read().State);
        File.WriteAllText(Bridge.FilePath, "{}");
        Assert.Equal(ProviderState.Unavailable, Bridge.Read().State);
        Assert.False(Bridge.Connect());
        Assert.True(Bridge.Disconnect());
        Assert.True(Bridge.Connect());
        Assert.Equal(ProviderState.Waiting, Bridge.Read().State);
    }

    [AvaloniaFact]
    public void Account_opt_in_refresh_quick_panel_and_disconnect_share_one_projection()
    {
        var page = new ProvidersPage(_dir.FullName, () => Now);
        void Click(string label) => page.GetLogicalDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(_dir.GetFiles());
        Click("Enable Copilot");
        Assert.Equal(0, Bridge.Accept(Sample, Now));
        Click("Refresh local readings");
        Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Chat · Unlimited");
        var glance = new ProviderGlance(_dir.FullName, _dir.FullName, () => Now);
        var texts = glance.GetLogicalDescendants().OfType<TextBlock>().Select(x => x.Text);
        Assert.Contains("GitHub Copilot · Chat", texts);
        Assert.Contains("Unlimited", texts);
        Assert.Single(glance.GetLogicalDescendants().OfType<Border>(), b => b.Height == 4 && b.Child is Grid);
        Click("Disconnect Copilot");
        Assert.Empty(_dir.GetFiles());
        Assert.Equal(ProviderState.Off, Bridge.Read().State);
    }
}
