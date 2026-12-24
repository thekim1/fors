using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Fors.AdminApi.Security;
using Fors.Infrastructure.Security;

namespace Fors.AdminApi.Notifications;

/// <summary>Protects the mail server's stored password with the shared key ring, under a purpose of its own.</summary>
public sealed class EmailPasswordProtector(IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector(StoredFormatNames.EmailPasswordPurpose);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    /// <summary>A value the key ring cannot read (a replaced certificate) is a state to show, not an exception.</summary>
    public StoredSecretValue Unprotect(string? ciphertext)
    {
        if (string.IsNullOrEmpty(ciphertext))
        {
            return StoredSecretValue.NotSet;
        }

        try
        {
            return StoredSecretValue.Readable(_protector.Unprotect(ciphertext));
        }
        catch (CryptographicException)
        {
            return StoredSecretValue.Unreadable;
        }
    }
}
