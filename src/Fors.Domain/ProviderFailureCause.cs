namespace Fors.Domain;

/// <summary>
/// Why an attempt at a provider failed. Decides fallback, circuit and pause in the gateway, and is the only thing kept of the
/// failure (with its status): never the provider's error text, which may quote the request. Stored by name.
/// </summary>
public enum ProviderFailureCause
{
    /// <summary>The provider does not accept the stored credential.</summary>
    CredentialRejected = 0,

    /// <summary>The account behind the credential has no credit left or has reached its spending limit.</summary>
    OutOfCredit = 1,

    /// <summary>The credential works but may not use this model or endpoint.</summary>
    AccessDenied = 2,

    /// <summary>The provider does not have the model or endpoint.</summary>
    ModelNotFound = 3,

    RateLimited = 4,
    Timeout = 5,
    ConnectionFailed = 6,

    /// <summary>The provider answered with a server error (5xx) or a conflict.</summary>
    ServerError = 7,

    /// <summary>The provider said it succeeded, but the answer could not be read.</summary>
    InvalidAnswer = 8,

    /// <summary>The gateway did not send the request: no HTTPS address in production, or a credential it cannot decrypt.</summary>
    Misconfigured = 9,

    /// <summary>The provider type does not serve this endpoint.</summary>
    EndpointNotSupported = 10,

    /// <summary>The client's request is the problem, and another provider would refuse it too.</summary>
    RequestRejected = 11,
}
