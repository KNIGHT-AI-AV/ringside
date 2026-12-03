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
}
