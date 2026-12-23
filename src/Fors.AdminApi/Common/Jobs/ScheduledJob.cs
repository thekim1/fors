using System.Data.Common;

namespace Fors.AdminApi.Common.Jobs;

/// <summary>
/// A job that runs in the background at its scheduled times and when an administrator starts it, one run at a time in this instance.
/// A failed run is logged and the job waits for the next one: an exception that left it would stop the admin API.
/// </summary>
public abstract partial class ScheduledJob(IServiceScopeFactory scopes, TimeProvider time, ILogger logger) : BackgroundService
{
    private readonly SemaphoreSlim _trigger = new(0, 1);
    private int _running;

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    protected DateTimeOffset Now => time.GetUtcNow();

    /// <summary>When to run next, asked once before each wait; null waits for an administrator to start a run.</summary>
    protected abstract DateTimeOffset? Schedule(DateTimeOffset now);

    /// <summary>The run itself, in a scope of its own.</summary>
    protected abstract Task RunAsync(IServiceProvider services, CancellationToken ct);

    /// <summary>A run ended with an exception, which is logged already.</summary>
    protected virtual void OnFailed(Exception exception)
    {
    }

    /// <summary>Starts a run now unless one is running or already requested.</summary>
    public virtual bool TryTrigger()
    {
        if (IsRunning)
        {
            return false;
        }

        try
        {
            _trigger.Release();
            return true;
        }
        catch (SemaphoreFullException)
        {
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var now = Now;
            var wait = Schedule(now) is { } next ? next - now : Timeout.InfiniteTimeSpan;
            try
            {
                await _trigger.WaitAsync(wait, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunOnceAsync(stoppingToken);
        }
    }

    /// <summary>One run, unless one is going already; never throws except on shutdown.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await RunAsync(scope.ServiceProvider, cancellationToken);
        }
        catch (Exception ex) when (!IsShutdown(ex, cancellationToken))
        {
            LogRunFailed(logger, ex, GetType().Name);
            OnFailed(ex);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>The admin API is stopping; any other cancellation (a time limit) is a failure like the rest.</summary>
    protected static bool IsShutdown(Exception exception, CancellationToken ct) => exception is OperationCanceledException && ct.IsCancellationRequested;

    /// <summary>What the admin UI shows of a failure: the type and SQL state only, never a message that could hold connection details.</summary>
    protected static string Describe(Exception exception) =>
        exception is DbException { SqlState: { } state } ? $"{exception.GetType().Name} (SQL state {state})" : exception.GetType().Name;

    public override void Dispose()
    {
        _trigger.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Job} failed; it runs again at its next time")]
    private static partial void LogRunFailed(ILogger logger, Exception ex, string job);
}
