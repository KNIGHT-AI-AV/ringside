using System.Threading.Tasks;
using Xunit;

namespace Ringside.Tests;

public sealed class UsageRefreshTests
{
    [Fact]
    public async Task Manual_refresh_awaits_the_active_poll_and_the_next_poll_can_start()
    {
        var refresh = new UsageRefresh();
        var readingReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int readCount = 0;
        Task Read()
        {
            readCount++;
            return readingReady.Task;
        }

        Task scheduled = refresh.Run(Read);
        Task manual = refresh.Run(Read);

        Assert.Same(scheduled, manual);
        Assert.False(manual.IsCompleted);
        Assert.Equal(1, readCount);

        readingReady.SetResult();
        await manual;
        Assert.True(scheduled.IsCompletedSuccessfully);

        readingReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task next = refresh.Run(Read);
        Assert.NotSame(scheduled, next);
        Assert.Equal(2, readCount);
        readingReady.SetResult();
        await next;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Meter_startup_rechecks_shutdown_after_joining_an_active_refresh(bool quitWhileWaiting)
    {
        var refresh = new UsageRefresh();
        var readingReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int readCount = 0;
        Task Read()
        {
            readCount++;
            return readingReady.Task;
        }

        Task active = refresh.Run(Read);
        bool quitting = false;
        Task<bool> startup = refresh.WaitForStartupAsync(Read, () => quitting);

        Assert.False(startup.IsCompleted);
        quitting = quitWhileWaiting;
        readingReady.SetResult();

        Assert.Equal(!quitWhileWaiting, await startup);
        await active;
        Assert.Equal(1, readCount);
    }

    [Fact]
    public async Task Meter_startup_after_shutdown_does_not_invoke_provider_refresh()
    {
        var refresh = new UsageRefresh();

        bool start = await refresh.WaitForStartupAsync(
            () => throw new System.InvalidOperationException("Shutdown must prevent a new read"),
            () => true);

        Assert.False(start);
    }
}
