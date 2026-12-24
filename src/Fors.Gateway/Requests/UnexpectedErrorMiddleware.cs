using Microsoft.Extensions.Options;
using Fors.Domain;
using Fors.Infrastructure.Stores;

namespace Fors.Gateway.Requests;

/// <summary>
/// The last resort of the client API: an exception nothing else answered (authentication, the model list, the context) becomes the
/// documented 500 <c>internal_error</c> with the request id, or 503 <c>service_unavailable</c> when Postgres or Redis is away, instead of an
/// empty answer. Requests with an authenticated key are accounted before it gets here (<see cref="RequestRefusals.AccountUnexpectedAsync"/>).
/// </summary>
public sealed partial class UnexpectedErrorMiddleware(RequestDelegate next, IOptionsMonitor<GatewayOptions> options, ILogger<UnexpectedErrorMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            await next(http);
        }
        catch (Exception ex) when (!http.Response.HasStarted)
        {
            if (RequestRefusals.ClientLeft(http, ex))
            {
                http.Response.StatusCode = StatusCodes.Status499ClientClosedRequest; // nobody to answer; for the access log
                return;
            }

            http.Response.ContentLength = null;
            var endpoint = http.GetEndpoint()?.Metadata.GetMetadata<GatewayEndpointInfo>()?.Endpoint ?? GatewayEndpoint.ChatCompletions;
            var error = GatewayError.InternalError;
            if (StoreOutage.IsOutage(ex))
            {
                LogOutage(logger, ex.GetType().Name, RequestIdMiddleware.Get(http));
                http.Response.Headers.RetryAfter = GatewayError.OutageRetryAfterSeconds;
                error = GatewayError.ServiceUnavailable;
            }
            else
            {
                LogFailed(logger, ex, RequestIdMiddleware.Get(http));
            }

            await GatewayErrors.WriteAsync(http, endpoint, error, options.CurrentValue.ErrorDocsUrl);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request {RequestId} refused before its key was known: Postgres or Redis cannot be reached ({ExceptionType})")]
    private static partial void LogOutage(ILogger logger, string exceptionType, string requestId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Request {RequestId} failed unexpectedly outside the accounted pipeline")]
    private static partial void LogFailed(ILogger logger, Exception ex, string requestId);
}
