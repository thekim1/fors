namespace Fors.Domain.Pii;

/// <summary>
/// What helps an administrator tell a real value from a false positive, without the value: facts from this list only. They are
/// stored as one number (<see cref="Entities.UsageRecord.PiiHints"/>), so nothing of the text can end up there. A request with
/// several values has the facts of all of them. The numbers are stored: never reuse or change one.
/// </summary>
/// <remarks>Combined as flags, but without the attribute: with it the API's schema says "any text" instead of listing the facts.</remarks>
public enum PiiHints
{
    None = 0,

    /// <summary>A personnummer or samordningsnummer whose check digit is right, as one in ten other numbers has.</summary>
    CheckDigitRight = 1,

    /// <summary>One whose check digit is wrong: mistyped, made up or something else.</summary>
    CheckDigitWrong = 2,

    /// <summary>A word such as <em>personnummer</em> stands before the number, or names its field.</summary>
    Labelled = 4,

    /// <summary>Nothing calls it a personnummer, and it reads as a recent date and a time (20240315-1430).</summary>
    MaybeTimestamp = 8,

    /// <summary>The birth date does not exist; found because of the word before it.</summary>
    NoSuchDate = 16,

    MobileNumber = 32,
    LandlineNumber = 64,

    /// <summary>A phone number written as digits only, as references and article numbers are.</summary>
    PhoneDigitsOnly = 128,

    /// <summary>An address of a function, not a person: info@, registrator@, noreply@.</summary>
    SharedMailbox = 256,

    /// <summary>An address that cannot receive mail from the internet: example.com, .test, .local.</summary>
    TestOrInternalAddress = 512,

    /// <summary>In a tool call's input or in metadata, where ids and references are common.</summary>
    InToolData = 1024,

    /// <summary>The check of a text took too long, so all of it counted.</summary>
    CheckTimedOut = 2048,
}
