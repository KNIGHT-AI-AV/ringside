using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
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

    [AvaloniaFact]
    public void Meter_timers_stay_stopped_when_quit_precedes_the_controller_continuation()
    {
        var directory = Directory.CreateTempSubdirectory("ringside-meter-startup-");
        var previousData = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var originalContext = SynchronizationContext.Current;
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", directory.FullName);
        var controller = new Controller(new ClassicDesktopStyleApplicationLifetime());
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo Field(string name) => typeof(Controller).GetField(name, instance)!;
        T Read<T>(string name) => (T)Field(name).GetValue(controller)!;
        var context = new QueuedContinuations();
        var providerRead = new TaskCompletionSource();

        try
        {
            Read<UsageRefresh>("_refresh").Run(() => providerRead.Task);
            SynchronizationContext.SetSynchronizationContext(context);
            typeof(Controller).GetMethod("StartMeters", instance)!.Invoke(controller, null);
            SynchronizationContext.SetSynchronizationContext(null);

            providerRead.SetResult();
            context.RunNext(); // The helper returns success before the controller can resume.
            // Model the state Quit sets on the UI thread without shutting down the test host.
            Field("_quitting").SetValue(controller, true);
            context.RunNext();

            Assert.False(Read<DispatcherTimer>("_poll").IsEnabled);
            Assert.False(Read<DispatcherTimer>("_updateTimer").IsEnabled);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
            Read<DispatcherTimer>("_poll").Stop();
            Read<DispatcherTimer>("_updateTimer").Stop();
            foreach (var widget in Read<List<WidgetWindow>>("_widgets")) widget.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", previousData);
            directory.Delete(recursive: true);
        }
    }

    sealed class QueuedContinuations : SynchronizationContext
    {
        readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();

        public override void Post(SendOrPostCallback callback, object? state) => _pending.Enqueue((callback, state));

        public void RunNext()
        {
            Assert.True(_pending.TryDequeue(out var next), "Expected a queued startup continuation.");
            next.Callback(next.State);
        }
    }
}
