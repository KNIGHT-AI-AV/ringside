using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Ringside.Tests;

public sealed class GrokBuildSourceTests : IDisposable
{
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-06-01T11:00:00Z");
    readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("ringside-grok-");
    readonly GrokBuildSource _source;

    public GrokBuildSourceTests()
    {
        _source = new(_data.FullName, _data.FullName, customHome: false);
        Directory.CreateDirectory(Path.GetDirectoryName(_source.LogPath)!);
    }

    public void Dispose() => _data.Delete(recursive: true);

    [Fact]
    public void Custom_home_never_falls_through_to_the_default_profile()
    {
        var custom = new GrokBuildSource(_data.FullName, _data.FullName, customHome: true);
        Assert.False(custom.SetEnabled(true, Now));
        Assert.True(_source.SetEnabled(true, Now.AddMinutes(-1)));
        File.WriteAllText(_source.LogPath, Update());
        Assert.Equal(ProviderState.Available, _source.Read().State);
        Assert.Equal(ProviderState.Unavailable, custom.Read().State);
        Assert.True(custom.SetEnabled(false, Now));
        Assert.Equal(ProviderState.Off, _source.Read().State);
    }

    [Fact]
    public void An_event_at_the_consent_boundary_is_not_a_new_observation()
    {
        File.WriteAllText(_source.LogPath, Update());
        Assert.True(_source.SetEnabled(true, Now));
        Assert.Equal(ProviderState.Waiting, _source.Read().State);
    }

    static string Update(string percent = "42.5", string period = "WEEKLY") => $$$$"""
        {"ts":"2026-06-01T11:00:00Z","src":"shell","lvl":"info","msg":"billing: fetched credits config","ctx":{"config":{"creditUsagePercent":{{{{percent}}}},"currentPeriod":{"type":"USAGE_PERIOD_TYPE_{{{{period}}}}","end":"2026-06-08T00:00:00Z"},"other":"private"}}}
        """;

    [Theory]
    [InlineData("WEEKLY", "Weekly coding credits")]
    [InlineData("MONTHLY", "Monthly coding credits")]
    [InlineData("OTHER", "Coding credits")]
    public void Explicit_consent_and_a_new_observation_are_required(string period, string label)
    {
        File.WriteAllText(_source.LogPath, Update(period: period) + "\r\n");
        Assert.Equal(ProviderState.Off, _source.Read().State);
        Assert.True(_source.SetEnabled(true, Now.AddMinutes(-1)));
        var row = Assert.Single(_source.Read().Rows);
        Assert.Equal(label, row.Group);
        Assert.Equal(.575, row.FractionLeft!.Value, 5);
        Assert.Equal(DateTimeOffset.Parse("2026-06-08T00:00:00Z"), row.ResetAt);
        Assert.Equal(QuotaState.Stale, row.State(Now.AddHours(1)));
        Assert.Equal(QuotaState.Unavailable, row.State(Now.AddSeconds(-1)));
        Assert.DoesNotContain("private", File.ReadAllText(_source.Marker));
        Assert.Single(_data.GetFiles());
        Assert.True(_source.SetEnabled(false, Now));
        Assert.Empty(_data.GetFiles());
        Assert.True(_source.SetEnabled(true, Now.AddSeconds(1)));
        Assert.Equal(ProviderState.Waiting, _source.Read().State);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("1e400")]
    [InlineData("\"50\"")]
    public void No_fallback_to_older_credits_when_newest_value_is_bad(string value)
    {
        Assert.True(_source.SetEnabled(true, Now.AddMinutes(-1)));
        File.WriteAllText(_source.LogPath, Update() + "\n" + Update(value));
        Assert.Equal(ProviderState.Unavailable, _source.Read().State);
    }

    [Theory]
    [InlineData("billing: failed to parse response")]
    [InlineData("billing: upstream request failed")]
    [InlineData("billing: upstream error")]
    [InlineData("billing: fetched credits config")]
    public void Failure_or_missing_percent_overrides_old_success(string message)
    {
        Assert.True(_source.SetEnabled(true, Now.AddMinutes(-1)));
        var bad = $$$$"""
            {"ts":"2026-06-01T11:01:00Z","src":"shell","lvl":"info","msg":"{{{{message}}}}","ctx":{"config":{"monthlyLimit":50,"used":31}}}
            """;
        File.WriteAllText(_source.LogPath, Update() + "\n" + bad + "\n");
        Assert.Equal(ProviderState.Unavailable, _source.Read().State);
    }

    [Fact]
    public void Tail_is_bounded_and_never_presents_a_partial_record()
    {
        Assert.True(_source.SetEnabled(true, Now.AddMinutes(-1)));
        Assert.Equal(ProviderState.Waiting, _source.Read().State);
        File.WriteAllText(_source.LogPath, new string('x', 320000) + "\n" + Update("0") + "\n" +
            Update("99").Replace("shell", "other") + "\n");
        Assert.Equal(1, _source.Read().Rows.Single().FractionLeft);
        File.AppendAllText(_source.LogPath, "{\"msg\":\"billing:");
        Assert.Equal(ProviderState.Unavailable, _source.Read().State);
        File.WriteAllText(_source.LogPath, Update("100"));
        Assert.Equal(0, _source.Read().Rows.Single().FractionLeft);
        File.Delete(_source.LogPath);
        Assert.Equal(ProviderState.Waiting, _source.Read().State);
    }
}
