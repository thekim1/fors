using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Fors.Domain.Entities;
using Fors.Gateway.Budgets;
using Fors.Gateway.Usage;
using Fors.Infrastructure.Persistence;
using Fors.Infrastructure.Stores;
using Fors.TestKit;

namespace Fors.Gateway.Tests;

/// <summary>The usage writer when something fails: a request is stored once, and what is lost is said.</summary>
public sealed class UsageWriterTests(GatewayFixture fixture)
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_commit_whose_answer_was_lost_is_not_stored_again_when_the_journal_is_full()
    {
        var lost = new LostCommit();
        await using var gateway = fixture.Derive(services =>
        {
            services.RemoveAll<IUsageJournal>();
            services.AddSingleton<IUsageJournal, FullJournal>();
            services.ConfigureDbContext<GatewayDbContext>(o => o.AddInterceptors(lost));
        });
        var key = await fixture.CreateKeyAsync();
        var writer = gateway.Services.GetRequiredService<UsageWriter>();
        var record = Record(key);
        lost.Arm();
        await writer.EnqueueAsync(new UsageWork(record, []), Ct);
        await writer.FlushAsync(Ct).WaitAsync(TimeSpan.FromSeconds(20), Ct);

        lost.Fired.ShouldBeTrue();
        await using var scope = fixture.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().UsageRecords.CountAsync(u => u.RequestId == record.RequestId, Ct)).ShouldBe(1);
    }

    [Theory]
    [InlineData(false)] // the first batch is being retried, the rest are in the queue
    [InlineData(true)] // everything is in a journal that ends with the process
    public async Task A_shutdown_that_runs_out_of_time_ends_and_says_how_many_records_it_lost(bool journal)
    {
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
        using var writer = new UsageWriter(new NoDatabase(), fixture.Services.GetRequiredService<AlertNotifier>(), TimeProvider.System,
            factory.CreateLogger<UsageWriter>(), fixture.Services.GetRequiredService<GatewayMetrics>(), journal ? new InMemoryUsageJournal(TimeProvider.System) : null,
            Options.Create(new GatewayOptions { UsageJournal = new UsageJournalOptions { Mode = UsageJournalMode.Spill } }));
        await writer.StartAsync(Ct);
        var key = await fixture.CreateKeyAsync();
        for (var i = 0; i < 5; i++)
        {
            await writer.EnqueueAsync(new UsageWork(Record(key), []), Ct);
            while (i == 0 && writer.Status.ConsecutiveFailures == 0)
            {
                await Task.Delay(10, Ct);
            }
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await writer.StopAsync(deadline.Token).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        logs.Entries.ShouldContain(e => e.Message == "Shutdown timed out with 5 usage records unwritten");
    }

    [Fact]
    public void Last_use_is_written_once_a_minute_for_the_key_and_the_key_it_came_through()
    {
        var tracker = new LastUsedTracker();
        var (key, via) = (Guid.NewGuid(), Guid.NewGuid());
        var due = tracker.Due([Used(key, 0), Used(key, 20, via), Used(key, 10)]);
        due.OrderBy(d => d.KeyId == via).ShouldBe([(key, Noon.AddSeconds(20)), (via, Noon.AddSeconds(20))]);
        tracker.Due([Used(key, 21)]).Count.ShouldBe(1, "not committed yet");

        tracker.Written(due, Noon.AddSeconds(20));
        tracker.Due([Used(key, 79, via)]).ShouldBeEmpty();
        tracker.Due([Used(key, 80)]).ShouldBe([(key, Noon.AddSeconds(80))]);
    }

    [Fact]
    public void A_journaled_batch_written_late_does_not_move_last_use_back()
    {
        var tracker = new LastUsedTracker();
        var key = Guid.NewGuid();
        var old = tracker.Due([Used(key, 0)]);
        tracker.Written(tracker.Due([Used(key, 90)]), Noon.AddSeconds(90));
        tracker.Written(old, Noon.AddSeconds(91));
        tracker.Due([Used(key, 100)]).ShouldBeEmpty();
    }

    [Fact]
    public void Keys_not_used_for_a_while_are_forgotten()
    {
        var tracker = new LastUsedTracker();
        tracker.Written(tracker.Due([Used(Guid.NewGuid(), 0)]), Noon);
        tracker.Written(tracker.Due([Used(Guid.NewGuid(), 120)]), Noon.AddSeconds(120));
        tracker.Count.ShouldBe(1);
    }

    [Fact]
    public void Both_loops_can_use_the_tracker_at_once()
    {
        var tracker = new LastUsedTracker();
        Parallel.For(0, 20_000, i => tracker.Written(tracker.Due([Used(Guid.NewGuid(), 0)]), Noon));
        tracker.Count.ShouldBe(20_000);
    }

    private static UsageRecord Used(Guid key, int second, Guid? via = null) => new()
    {
        RequestId = "r", RequestedModel = "test", VirtualKeyId = key, ViaKeyId = via, Timestamp = Noon.AddSeconds(second),
    };

    private UsageRecord Record(TestKey key) => new()
    {
        RequestId = Guid.NewGuid().ToString("N"), VirtualKeyId = key.Id, TeamId = key.TeamId, DepartmentId = fixture.DepartmentId,
        Timestamp = DateTimeOffset.UtcNow, RequestedModel = "test", StatusCode = 200,
    };

    /// <summary>The database commits, and the connection breaks before it can say so.</summary>
    private sealed class LostCommit : DbTransactionInterceptor
    {
        private int _armed;

        public bool Fired { get; private set; }

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Fired = true;
                throw new InvalidOperationException("The answer was lost.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class NoDatabase : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("Simulated database outage");
    }

    private sealed class FullJournal : IUsageJournal
    {
        public bool IsDurable => true;
        public Task<bool> AddAsync(string batch, ReadOnlyMemory<byte> payload, int records, long maxRecords, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<byte[]?> GetAsync(string batch, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);
        public Task RemoveAsync(string batch, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TouchAsync(IReadOnlyCollection<string> batches, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<string>> ClaimAbandonedAsync(TimeSpan idle, int max, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<long> CountRecordsAsync(CancellationToken cancellationToken) => Task.FromResult(0L);
    }
}
