using Fors.AdminApi.Common;
using Fors.AdminApi.Common.Jobs;
using Fors.AdminApi.Settings;
using Fors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fors.AdminApi.Tests;

/// <summary>What every scheduled job of the admin API shares, without a database.</summary>
public sealed class ScheduledJobTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_database_that_is_down_does_not_stop_the_admin_API()
    {
        await using var services = new ServiceCollection()
            .AddDbContext<GatewayDbContext>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2")).BuildServiceProvider();
        using var retention = new RetentionService(services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new RetentionOptions()),
            TimeProvider.System, NullLogger<RetentionService>.Instance);

        // An exception that leaves a background service stops the whole host.
        await Should.NotThrowAsync(() => retention.RunOnceAsync(Ct));
        retention.IsRunning.ShouldBeFalse();
    }

    [Fact]
    public async Task A_job_runs_again_after_a_failure_or_a_time_limit_and_stops_with_the_host()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var outcomes = new Queue<Func<int>>([() => throw new InvalidOperationException("secret host name"), () => throw new OperationCanceledException(), () => 7]);
        using var job = new TestJob(services, _ => Task.FromResult(outcomes.Dequeue()()));
        await job.StartAsync(Ct);

        foreach (var (error, result) in new[] { ("InvalidOperationException", 0), ("OperationCanceledException", 0), ((string?)null, 7) })
        {
            job.TryTrigger().ShouldBeTrue();
            (await job.Finished.WaitAsync(Patience, Ct)).ShouldBeTrue();
            (job.LastError, job.LastResult).ShouldBe((error, result));
            SpinWait.SpinUntil(() => !job.IsRunning, Patience).ShouldBeTrue();
        }

        job.ExecuteTask!.IsCompleted.ShouldBeFalse();
        await job.StopAsync(Ct);
        job.ExecuteTask.IsFaulted.ShouldBeFalse();
    }

    [Fact]
    public async Task One_run_at_a_time()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var release = new TaskCompletionSource<int>();
        var runs = 0;
        using var job = new TestJob(services, _ =>
        {
            runs++;
            return release.Task;
        });

        var first = job.RunOnceAsync(Ct);
        job.IsRunning.ShouldBeTrue();
        job.TryTrigger().ShouldBeFalse();
        await job.RunOnceAsync(Ct); // returns at once
        release.SetResult(1);
        await first;

        runs.ShouldBe(1);
        job.TryTrigger().ShouldBeTrue();
        job.TryTrigger().ShouldBeFalse(); // already requested
    }

    [Fact]
    public async Task A_daily_job_runs_soon_after_the_start_and_then_every_24_hours()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var job = new TestJob(services, _ => Task.FromResult(1), firstRunDelay: TimeSpan.FromMilliseconds(50));
        job.NextRunAt.ShouldBeNull();
        await job.StartAsync(Ct);

        (await job.Finished.WaitAsync(Patience, Ct)).ShouldBeTrue();
        SpinWait.SpinUntil(() => job.NextRunAt > job.LastRunAt + TimeSpan.FromHours(23), Patience).ShouldBeTrue();
        (job.NextRunAt!.Value - job.LastRunAt!.Value).ShouldBe(TimeSpan.FromHours(24), TimeSpan.FromMinutes(1));
        await job.StopAsync(Ct);
    }

    [Fact]
    public async Task A_daily_job_that_is_switched_off_never_runs()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        using var job = new TestJob(services, _ => throw new InvalidOperationException(), firstRunDelay: TimeSpan.Zero, enabled: false);
        await job.StartAsync(Ct);

        job.TryTrigger().ShouldBeFalse();
        (await job.Finished.WaitAsync(TimeSpan.FromMilliseconds(200), Ct)).ShouldBeFalse();
        (job.NextRunAt, job.LastRunAt).ShouldBe((null, null));
        await job.StopAsync(Ct);
    }

    private sealed class TestJob(IServiceProvider services, Func<CancellationToken, Task<int>> run, TimeSpan? firstRunDelay = null, bool enabled = true)
        : DailyJob<int>(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger.Instance, firstRunDelay ?? TimeSpan.FromHours(1))
    {
        /// <summary>Released once per run, after its outcome is known.</summary>
        public SemaphoreSlim Finished { get; } = new(0);

        public override bool Enabled => enabled;

        protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
        {
            Finish(await run(ct));
            Finished.Release();
        }

        protected override void OnFailed(Exception exception)
        {
            base.OnFailed(exception);
            Finished.Release();
        }

        public override void Dispose()
        {
            Finished.Dispose();
            base.Dispose();
        }
    }
}

/// <summary>The lock that lets one of several admin API instances do a daily job.</summary>
public sealed class DailyJobLockTests(AdminFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_job_that_another_instance_is_doing_does_nothing_here()
    {
        const long key = 0x7465_7374_6a6f_6273;
        await using var here = fixture.Services.CreateAsyncScope();
        await using var there = fixture.Services.CreateAsyncScope();
        Task<int?> Run(IServiceProvider services, Func<Task<int>> work) => LockedJob.RunAsync(services.GetRequiredService<AdminContext>(), key, work, Ct);

        var result = await Run(there.ServiceProvider, async () =>
        {
            (await Run(here.ServiceProvider, () => throw new InvalidOperationException("ran twice"))).ShouldBeNull();
            return 1;
        });

        result.ShouldBe(1);
        (await Run(here.ServiceProvider, () => Task.FromResult(2))).ShouldBe(2); // the lock ends with the transaction
    }

    /// <summary>Only to reach the shared method.</summary>
    private abstract class LockedJob() : DailyJob<int>(null!, null!, null!, default)
    {
        public static Task<int?> RunAsync(AdminContext ctx, long key, Func<Task<int>> work, CancellationToken ct) => InOneInstanceAsync(ctx, key, work, ct);
    }
}
