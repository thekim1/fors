using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Fors.Domain.Keys;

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

    /// <summary>
    /// The secret of the key with <paramref name="keyHash"/>, also of one made before the secrets had a purpose of their own; null when
    /// none is stored. What cannot be decrypted, or is not this key's secret, is a <see cref="CryptographicException"/>.
    /// </summary>
    public string? Unprotect(string? ciphertext, string keyHash, VirtualKeyHasher hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);
        var secret = Unprotect(ciphertext);
        return secret is null || hasher.Verify(secret, keyHash) ? secret : throw new CryptographicException("The stored secret is not the key's.");
    }

    private string? Unprotect(string? ciphertext)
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
