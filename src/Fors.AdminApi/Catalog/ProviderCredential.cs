using Fors.Domain;
using Fors.Domain.Entities;
using Fors.Infrastructure.Providers.Amazon;
using Fors.Infrastructure.Providers.Google;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Catalog;

/// <summary>
/// A provider's credential on its way from the admin to the database. Most are a key that is sent in a header; an AWS access
/// key and a Google service account have a form of their own, which is checked when they are entered, so a mistake shows
/// there and not at the first request. No message quotes the credential.
/// </summary>
internal static class ProviderCredential
{
    public const string NewAddressMessage =
        "Enter the credential again when you change the provider's address. The stored credential is never sent to a new address.";

    public const string NewAuthenticationMessage = "Enter the credential again: the stored one is of another kind.";

    /// <summary>What is stored for the credential an admin entered; empty text removes it (null). 400 for one that cannot be right.</summary>
    public static string? Encrypt(ProviderAuthMode authMode, string entered, CredentialProtector protector)
    {
        if (entered.Length == 0)
        {
            return null;
        }

        var credential = authMode switch
        {
            ProviderAuthMode.AwsAccessKey => AwsAccessKey.TryParse(entered, out _)
                ? entered.Trim()
                : throw Fault("Enter the access key as ACCESS_KEY_ID:SECRET_ACCESS_KEY, with :SESSION_TOKEN after it for temporary credentials."),
            // Only the fields that are used: Google's file also has addresses that nothing here should follow.
            ProviderAuthMode.GoogleServiceAccount => GoogleServiceAccountKey.TryParse(entered, out var key)
                ? key.ToCredential()
                : throw Fault("Paste the whole content of the service account's JSON key file. It contains \"type\": \"service_account\" and a private key."),
            _ => entered,
        };
        return protector.Protect(credential) is { Length: <= ProviderAccount.MaxEncryptedCredentialLength } stored
            ? stored
            : throw Fault("The credential is too long to be stored.");
    }

    /// <summary>
    /// Why the stored credential cannot be kept when <paramref name="provider"/> gets the address and authentication of
    /// <paramref name="next"/>; null when it can. It is never sent to a new address, and an access key or a service account is
    /// nothing to put in a header, nor the other way around.
    /// </summary>
    public static string? KeepProblem(ProviderAccount provider, ProviderRequest next) =>
        !ProviderCatalogService.SameOrigin(provider.BaseUrl, next.BaseUrl) ? NewAddressMessage
        : provider.AuthMode != next.AuthMode && (HasOwnForm(provider.AuthMode) || HasOwnForm(next.AuthMode)) ? NewAuthenticationMessage
        : null;

    public static ApiFaultException Fault(string message) => ApiFaultException.Validation(new Dictionary<string, string[]> { ["credential"] = [message] });

    private static bool HasOwnForm(ProviderAuthMode mode) => mode is ProviderAuthMode.AwsAccessKey or ProviderAuthMode.GoogleServiceAccount;
}
