using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ringside;

// Optional local feeds may report units without a denominator. They must not
// pass through the percent-only Claude/Codex gauge or assistant cache.
internal enum QuotaState { Fresh, Stale, Reset, Disabled, Unavailable, Unlimited }
internal enum ProviderState { Off, Waiting, Available, Unavailable }

internal sealed record ProviderUsage(ProviderState State, IReadOnlyList<QuotaReading> Rows)
{
    public static readonly ProviderUsage Off = new(ProviderState.Off, []);
    public static readonly ProviderUsage Waiting = new(ProviderState.Waiting, []);
    public static readonly ProviderUsage Unavailable = new(ProviderState.Unavailable, []);
}

internal sealed record QuotaReading(string Group, DateTimeOffset ObservedAt, double? FractionLeft,
    long? AmountLeft, DateTimeOffset? ResetAt, bool Disabled = false, bool RelativeReset = false, string? BucketKey = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Unlimited { get; init; }

    public QuotaState State(DateTimeOffset now)
    {
        if (ObservedAt == default || ObservedAt > now) return QuotaState.Unavailable;
        if (now - ObservedAt >= Freshness.MaximumAge) return QuotaState.Stale;
        if (Disabled) return QuotaState.Disabled;
        if (ResetAt <= now) return QuotaState.Reset;
        if (Unlimited) return QuotaState.Unlimited;
        if (FractionLeft is >= 0 and <= 1 || AmountLeft is >= 0) return QuotaState.Fresh;
        return QuotaState.Unavailable;
    }

    public string Summary(DateTimeOffset now) => $"{Group} · {Amount(now)}";

    public string Amount(DateTimeOffset now)
    {
        return State(now) switch
        {
            QuotaState.Unlimited => "Unlimited",
            QuotaState.Disabled => "Disabled by provider",
            QuotaState.Stale => "Stale reading",
            QuotaState.Reset => "Reset passed · waiting for an update",
            QuotaState.Fresh when FractionLeft is double f => Percent(f) + " left",
            QuotaState.Fresh => $"{AmountLeft:N0} left",
            _ => "Unavailable"
        };
    }

    public string Detail(DateTimeOffset now)
    {
        if (ObservedAt > now || ObservedAt == default) return "No usable timestamp";
        string detail = "Observed " + Fmt.Age(ObservedAt, now);
        if (State(now) != QuotaState.Fresh) return detail;
        return ResetAt is { } reset
            ? detail + (RelativeReset ? " · estimated reset " : " · resets ") + reset.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) + " " + Fmt.Clock(reset)
            : detail + " · reset unknown";
    }

    static string Percent(double f) => f switch
    {
        > 0 and < 0.0001 => "<0.01%",
        > 0.9999 and < 1 => ">99.99%",
        _ => (f * 100).ToString("0.##", CultureInfo.CurrentCulture) + "%"
    };
}
