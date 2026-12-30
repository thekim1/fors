using Fors.Infrastructure.Stores;

namespace Fors.AdminApi.Common;

/// <summary>
/// Announces saved changes that could not be announced when they were made (Redis was away): it tries every
/// <see cref="RetryInterval"/> until the gateways have been told. A gateway whose own connection works would otherwise trust a
/// revoked key until its cache expires.
/// </summary>
public sealed partial class ChangeAnnouncer(IInvalidationBus bus, TimeProvider time, ILogger<ChangeAnnouncer> logger) : BackgroundService
{
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    private readonly HashSet<InvalidationKind> _pending = [];
    private readonly Lock _lock = new();

    /// <summary>Announces <paramref name="kind"/> as soon as that is possible. Once is enough, however many changes wait for it.</summary>
    public void Later(InvalidationKind kind)
    {
        lock (_lock)
        {
            _pending.Add(kind);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RetryInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            InvalidationKind[] kinds;
            lock (_lock)
            {
                // Taken out first: a change saved while its kind is on the way needs an announcement of its own.
                kinds = [.. _pending];
                _pending.Clear();
            }

            foreach (var kind in kinds)
            {
                try
                {
                    await bus.PublishAsync(kind, stoppingToken);
                    LogAnnounced(logger, kind);
                }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                {
                    Later(kind);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The gateways have now been told about the saved change ({Kind})")]
    private static partial void LogAnnounced(ILogger logger, InvalidationKind kind);
}
