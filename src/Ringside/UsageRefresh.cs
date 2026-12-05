using System;
using System.Threading.Tasks;

namespace Ringside;

internal sealed class UsageRefresh
{
    Task _pending = Task.CompletedTask;

    // The UI dispatcher owns the refresh. Overlapping callers observe the same read and redraw.
    internal Task Run(Func<Task> refresh)
    {
        if (_pending.IsCompleted)
            _pending = refresh();
        return _pending;
    }

    internal async Task<bool> WaitForStartupAsync(Func<Task> refresh, Func<bool> isQuitting)
    {
        if (isQuitting()) return false;

        await Run(refresh);
        return !isQuitting();
    }
}
