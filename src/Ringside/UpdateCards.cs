using System;
using Ringside.Platform;
using Ringside.Ui;

namespace Ringside;

/// <summary>
/// The card about a new version. It says one is ready, shows the download as it happens and what to
/// do if it fails, wherever the update was started from.
/// </summary>
internal sealed class UpdateCards
{
    static readonly TimeSpan Stay = TimeSpan.FromSeconds(20);

    readonly Updates _updates;
    readonly Settings _settings;
    readonly Action _save;
    readonly Action<string> _open;
    readonly Func<bool> _busyScreen;
    readonly Func<DateTimeOffset> _clock;
    Toast? _card;
    bool _updating;
    bool _asking; // the card is still the notice, with its Update and Later buttons

    public UpdateCards(Updates updates, Settings settings, Action save, Action<string> open,
        Func<bool>? busyScreen = null, Func<DateTimeOffset>? clock = null)
    {
        (_updates, _settings, _save, _open) = (updates, settings, save, open);
        _busyScreen = busyScreen ?? Os.FullScreenAppInFront;
        _clock = clock ?? (() => DateTimeOffset.Now);
        updates.Changed += Follow;
    }

    internal Toast? Card => _card;

    /// <summary>What the menu item or button that starts the update says.</summary>
    internal static string? Label(Updates? updates) => updates is not { Available: true } ? null
        : updates.OfferRoute switch
        {
            Updates.Route.Store => "Update in Microsoft Store",
            Updates.Route.Download => $"Download {updates.AvailableVersion}",
            _ => $"Update to {updates.AvailableVersion}",
        };

    /// <summary>Called on every poll: shows the notice when it is due and nothing full screen is in front.</summary>
    public void ShowWhenDue()
    {
        var now = _clock();
        string key = _updates.NoticeKey;
        if (_card is not null || !_updates.Available || _updates.IsBusy || !_settings.CheckForUpdates ||
            !UpdateNotice.Due(_settings, key, now) || _busyScreen()) return;

        var later = new Toast.Choice("Later", () => _card?.Dismiss());
        var (title, body, start) = _updates.OfferRoute switch
        {
            Updates.Route.Store => ("A new Ringside is ready", "Choose Update on its Microsoft Store page. Your settings stay as they are.",
                new Toast.Choice("Open Store page", _updates.StartUpdate, Primary: true, KeepOpen: true)),
            Updates.Route.Download => ($"Ringside {_updates.AvailableVersion} is available", "Download it, then replace this copy. Your settings stay as they are.",
                new Toast.Choice("Download", _updates.StartUpdate, Primary: true, KeepOpen: true)),
            _ => ($"Ringside {_updates.AvailableVersion} is available", "Ringside downloads it, then restarts. Your settings stay as they are.",
                new Toast.Choice("Update", _updates.StartUpdate, Primary: true, KeepOpen: true)),
        };
        _asking = true;
        Pop(new Toast(title, body, Brand.Accent, Stay, start, later), () =>
        {
            UpdateNotice.Postponed(_settings, key, _clock());
            _save();
        });
        if (_card is null) return; // nothing could be shown, so ask again on the next poll
        UpdateNotice.Shown(_settings, key, now);
        _save();
    }

    void Follow()
    {
        var route = _updates.OfferRoute;
        if (_updates.IsApplying)
        {
            bool started = !_updating;
            _updating = true;
            _asking = false;
            if (route != Updates.Route.Install) return;
            // Closing the card during the download hides it. The download goes on, as Settings shows.
            if (_card is null && !started) return;
            string title = _updates.AvailableVersion is { } v ? $"Updating to Ringside {v}" : "Updating Ringside";
            string body = _updates.Progress switch
            {
                null => "Starting the download.",
                100 => "Downloaded. Restarting Ringside.",
                { } p => $"{p}% downloaded",
            };
            if (_card is null) Pop(new Toast(title, body, Brand.Accent, null));
            _card?.Say(title, body, _updates.Progress ?? 0, null);
        }
        else if (_updating)
        {
            _updating = false;
            if (_updates.LastError is { } error)
            {
                var again = new Toast.Choice("Try again", _updates.StartUpdate, Primary: true, KeepOpen: true);
                Toast.Choice[] choices = route == Updates.Route.Store ? [again]
                    : [again, new("Downloads", () => _open(_updates.AvailableNotesUrl))];
                Tell("Ringside was not updated", error, null, choices);
            }
            else if (route == Updates.Route.Download)
                Tell("Your browser has the download", "When it finishes, quit Ringside and put the new copy in its place.", Stay);
            else _card?.Close();
        }
        // A later check can withdraw the version the card offers.
        else if (!_updates.IsBusy && !_updates.Available) _card?.Close();
    }

    void Tell(string title, string body, TimeSpan? stay, params Toast.Choice[] choices)
    {
        if (_card is null) Pop(new Toast(title, body, Brand.Accent, stay, choices));
        else _card.Say(title, body, null, stay, choices);
    }

    void Pop(Toast card, Action? dismissed = null)
    {
        _card = card;
        card.Closed += (_, _) =>
        {
            if (_card == card) _card = null;
            if (card.Dismissed && _asking) dismissed?.Invoke();
        };
        try { card.Pop(); }
        catch (Exception e) { Log.Write("update card failed: " + e.Message); }
        if (!card.IsVisible && _card == card) _card = null;
    }
}
