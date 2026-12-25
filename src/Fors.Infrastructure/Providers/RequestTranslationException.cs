namespace Fors.Infrastructure.Providers;

/// <summary>
/// A client's request that cannot be translated for the provider. The message and <see cref="Param"/> go to the client: they
/// name the field, and quote at most a type from it.
/// </summary>
public sealed class RequestTranslationException : Exception
{
    public const string UnsupportedParameterCode = "unsupported_parameter";
    public const string UnsupportedContentCode = "unsupported_content";
    public const string InvalidRequestCode = "invalid_request";

    private RequestTranslationException(string code, string param, string message)
        : base(message)
    {
        Code = code;
        Param = param;
    }

    public string Code { get; }

    /// <summary>The field, for example <c>messages[2].content[0].type</c>.</summary>
    public string Param { get; }

    /// <summary>The request is wrong whatever the provider; otherwise another provider may be able to take it.</summary>
    public bool IsInvalid => Code == InvalidRequestCode;

    /// <summary>A parameter this provider has no counterpart for, and that asks for another kind of answer than it can give.</summary>
    public static RequestTranslationException Parameter(string param, string message) => new(UnsupportedParameterCode, param, message);

    /// <summary>A message, or a part of one, that this provider cannot be sent.</summary>
    public static RequestTranslationException Content(string param, string message) => new(UnsupportedContentCode, param, message);

    /// <summary>A field of the wrong type, or without the value it needs: "<paramref name="param"/> <paramref name="problem"/>".</summary>
    public static RequestTranslationException Invalid(string param, string problem) => new(InvalidRequestCode, param, $"'{param}' {problem}");
}
