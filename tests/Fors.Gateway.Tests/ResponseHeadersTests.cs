using Microsoft.AspNetCore.Http;
using Fors.Gateway.Requests;

namespace Fors.Gateway.Tests;

public sealed class ResponseHeadersTests
{
    /// <summary>A client can call a parameter anything. The names of the ones it lost go back in a header, where not every character can stand.</summary>
    [Fact]
    public void Only_ordinary_parameter_names_are_written_in_the_header() =>
        Ignored("top_k", "chat_template_kwargs", "vendor.option-1", "å", "a b", "a,b", "a\r\nset-cookie: x", "", new string('a', 65)).ShouldBe("chat_template_kwargs, top_k, vendor.option-1");

    [Fact]
    public void The_header_has_a_limited_length() =>
        Ignored([.. Enumerable.Range(10, 90).Select(i => $"p{i}")])!.Split(", ").ShouldBe(Enumerable.Range(10, 20).Select(i => $"p{i}"));

    [Theory]
    [InlineData]
    [InlineData("å")]
    public void Without_a_name_there_is_no_header(params string[] names) => Ignored(names).ShouldBeNull();

    private static string? Ignored(params string[] names)
    {
        var http = new DefaultHttpContext();
        ResponseHeaders.SetIgnored(http, [.. names]);
        return http.Response.Headers.TryGetValue(GatewayHeaders.Ignored, out var value) ? value.ToString() : null;
    }
}
