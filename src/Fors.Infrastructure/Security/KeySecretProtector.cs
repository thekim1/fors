using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Fors.Infrastructure.Security;

/// <summary>
/// Encrypts the secrets of client keys at rest, so that they can be shown again. Under a purpose of their own: a stored secret copied
/// to a provider cannot be decrypted as its credential, and so is never sent to the provider's address.
/// </summary>
public sealed class KeySecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector(StoredFormatNames.KeySecretPurpose);
    private readonly IDataProtector _before = provider.CreateProtector(StoredFormatNames.ProviderCredentialPurpose);

    public string Protect(string secret) => _protector.Protect(secret);

    /// <summary>The secret, also of a key made before the secrets had a purpose of their own; null when none is stored.</summary>
    public string? Unprotect(string? ciphertext)
    {
        if (string.IsNullOrEmpty(ciphertext))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(ciphertext);
        }
        catch (CryptographicException)
        {
            return _before.Unprotect(ciphertext);
        }
    }
}
