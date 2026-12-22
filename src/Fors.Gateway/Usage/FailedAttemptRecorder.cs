using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Persistence;

namespace Fors.Gateway.Usage;

/// <summary>
/// Counts failed attempts at providers per (model, cause, status) and writes one <see cref="FailedAttempt"/> row per bucket
/// every <see cref="Interval"/>. Only a failed attempt gets here, and it costs that request a dictionary lookup: nothing is
/// written while a client waits, and an outage adds a handful of rows per interval, however many requests it hits.
/// </summary>
public sealed partial class FailedAttemptRecorder(
    IServiceScopeFactory scopes, GatewayMetrics metrics, TimeProvider time, ILogger<FailedAttemptRecorder> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Buckets per interval; twice as many rows are kept while the database is away. Models are configured but the status comes from the
    /// provider, so beyond this the rest of the interval is counted per provider and cause.
    /// </summary>
    public const int MaxBuckets = 2_000;

    private readonly record struct Bucket(Guid ProviderId, Guid? DeploymentId, ProviderFailureCause Cause, int StatusCode);

    private readonly Lock _gate = new();
    // Not disposed on purpose, as in AuthFailureRecorder: the container may dispose this singleton before the final flush.
#pragma warning disable CA2213
    private readonly SemaphoreSlim _flushing = new(1, 1);
#pragma warning restore CA2213
    private Dictionary<Bucket, FailedAttempt> _buckets = [];

    /// <summary>Rows whose database write failed; retried on the next flush.</summary>
    private List<FailedAttempt> _unwritten = [];

    /// <param name="deployment">The model that was tried, with its provider.</param>
    /// <param name="cause">Why it failed.</param>
    /// <param name="statusCode">The provider's status, or the one the gateway gives the failure (504 for a timeout).</param>
    /// <param name="followed">Another attempt follows, so the request's usage record will not show this one.</param>
    public void Record(ModelDeployment deployment, ProviderFailureCause cause, int statusCode, bool followed)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var provider = deployment.ProviderAccount!;
        metrics.FailedAttempt(provider.Name, cause);
        var now = time.GetUtcNow();
        var bucket = new Bucket(provider.Id, deployment.Id, cause, statusCode);
        lock (_gate)
        {
            if (!_buckets.TryGetValue(bucket, out var row))
            {
                if (_buckets.Count >= MaxBuckets)
                {
                    bucket = new Bucket(provider.Id, null, cause, 0);
                }

                if (!_buckets.TryGetValue(bucket, out row))
                {
                    row = new FailedAttempt
                    {
                        FirstSeen = now, ProviderAccountId = provider.Id, ProviderName = provider.Name, ModelDeploymentId = bucket.DeploymentId,
                        UpstreamModel = bucket.DeploymentId is null ? null : deployment.UpstreamModel, Cause = cause, StatusCode = bucket.StatusCode,
                    };
                    _buckets.Add(bucket, row);
                }
            }

            row.Count++;
            row.FollowedCount += followed ? 1 : 0;
            row.LastSeen = now;
        }
    }

    /// <summary>Writes everything counted so far (called on a timer, at shutdown and by tests).</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        await _flushing.WaitAsync(cancellationToken);
        try
        {
            List<FailedAttempt> rows;
            lock (_gate)
            {
                if (_buckets.Count == 0 && _unwritten.Count == 0)
                {
                    return;
                }

                rows = [.. _unwritten, .. _buckets.Values];
                _buckets = [];
            }

            // Kept until they are written, also when the write is cancelled (shutdown).
            _unwritten = rows;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
                db.FailedAttempts.AddRange(rows);
                await db.SaveChangesAsync(cancellationToken);
                _unwritten = [];
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _unwritten = [.. rows.OrderByDescending(r => r.LastSeen).Take(2 * MaxBuckets).Select(r => { r.Id = 0; return r; })];
                LogWriteFailed(logger, ex.GetType().Name, rows.Count);
            }
        }
        finally
        {
            _flushing.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await FlushAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down; StopAsync does the final flush.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try
        {
            await FlushAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Shutdown timed out; the attempts were counted but not written.
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to write {Count} rows of failed provider attempts ({ExceptionType}); retrying on the next flush")]
    private static partial void LogWriteFailed(ILogger logger, string exceptionType, int count);
}
