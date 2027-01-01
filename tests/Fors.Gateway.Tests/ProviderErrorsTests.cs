using System.Text.Json.Nodes;
using Fors.Domain;
using Fors.Gateway.Requests;

namespace Fors.Gateway.Tests;

public sealed class ProviderErrorsTests
{
    [Fact]
    public void Only_message_type_code_and_param_are_passed_on()
    {
        const string provider = """
            {"error":{"message":"Invalid value for 'temperature'.","type":"invalid_request_error","code":"invalid_value","param":"temperature",
              "innererror":{"deployment":"internal-deployment-7","region":"swedencentral"}},"organization":"org-internal-42"}
            """;

        var body = ProviderErrors.ClientBody(GatewayEndpoint.ChatCompletions, provider, "req-1");

        JsonNode.DeepEquals(JsonNode.Parse(body), JsonNode.Parse("""
            {"error":{"message":"Invalid value for 'temperature'.","type":"invalid_request_error","code":"invalid_value","param":"temperature","request_id":"req-1"}}
            """)).ShouldBeTrue(body);
    }

    [Theory]
    [InlineData(GatewayEndpoint.AnthropicMessages)]
    [InlineData(GatewayEndpoint.AnthropicCountTokens)]
    public void Anthropic_clients_get_the_anthropic_shape_with_the_error_code(GatewayEndpoint endpoint)
    {
        const string provider = """
            {"type":"error","error":{"type":"invalid_request_error","message":"max_tokens: too large",
              "details":{"error_code":"image_dimensions\u001b_too_large","deployment":"internal-deployment-7"},
              "innererror":{"resource":"internal-resource"}},"request_id":"req_upstream","organization":"org-internal-42"}
            """;

        var body = ProviderErrors.ClientBody(endpoint, provider, "req-1");

        JsonNode.DeepEquals(JsonNode.Parse(body), JsonNode.Parse("""
            {"type":"error","error":{"type":"invalid_request_error","message":"max_tokens: too large","details":{"error_code":"image_dimensions _too_large"}},"request_id":"req-1"}
            """)).ShouldBeTrue(body);
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("""{"error_code":{"nested":"x"}}""")]
    [InlineData("""{"other":"x"}""")]
    public void Details_without_an_error_code_are_left_out(string details)
    {
        var body = ProviderErrors.ClientBody(GatewayEndpoint.AnthropicMessages, $$$"""{"error":{"type":"invalid_request_error","message":"No","details":{{{details}}}}}""", "req-1");

        JsonNode.Parse(body)!["error"]!.AsObject().ContainsKey("details").ShouldBeFalse(body);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html><body>Bad Request from proxy-internal-3</body></html>")]
    [InlineData("""{"detail":{"nested":true}}""")]
    public void Unreadable_bodies_get_the_default_message(string? provider)
    {
        var body = ProviderErrors.ClientBody(GatewayEndpoint.ChatCompletions, provider, "req-1");

        var error = JsonNode.Parse(body)!["error"]!;
        error["message"]!.GetValue<string>().ShouldBe(ProviderErrors.DefaultMessage);
        error["code"]!.GetValue<string>().ShouldBe(GatewayErrorCodes.ProviderRejected);
        body.ShouldNotContain("proxy-internal-3");
    }

    [Fact]
    public void Flat_bodies_numeric_codes_control_characters_and_long_messages_are_handled()
    {
        var provider = new JsonObject { ["message"] = "line one\nline two\u001b[2J" + new string('x', 5000), ["code"] = 400 }.ToJsonString();

        var error = JsonNode.Parse(ProviderErrors.ClientBody(GatewayEndpoint.ChatCompletions, provider, "req-1"))!["error"]!;

        var message = error["message"]!.GetValue<string>();
        message.ShouldStartWith("line one line two [2J");
        message.Length.ShouldBe(1000);
        error["code"]!.GetValue<string>().ShouldBe("400");
    }
}
