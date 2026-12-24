using System.Text.RegularExpressions;

namespace Fors.Domain;

/// <summary>Which text is an email address that can be sent to or from: the address alone, without a name.</summary>
public static partial class EmailAddresses
{
    public const int MaxLength = 254;

    public static bool IsValid(string? address)
    {
        if (address is null || address.Length > MaxLength || address.IndexOf('@', StringComparison.Ordinal) is not (> 0 and var at))
        {
            return false;
        }

        var domain = address[(at + 1)..];
        return LocalPart().IsMatch(address[..at]) && domain.Contains('.', StringComparison.Ordinal) && !domain.EndsWith('.') &&
            Uri.CheckHostName(domain) == UriHostNameType.Dns;
    }

    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*\z")]
    private static partial Regex LocalPart();
}
