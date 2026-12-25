using System.Text.Json.Nodes;
using Fors.Domain.ContentGuard;

namespace Fors.Domain.Tests;

public class AttachmentScannerTests
{
    private static AttachmentKinds Scan(string json) => AttachmentScanner.Scan(JsonNode.Parse(json)!.AsObject());

    [Theory]
    // OpenAI Chat Completions
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"https://x/y.png"}}]}]}""", AttachmentKinds.Image)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"file","file":{"file_id":"file-1"}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"input_audio","input_audio":{"data":"YWJj","format":"wav"}}]}]}""", AttachmentKinds.Audio)]
    // Video (vLLM and other OpenAI-compatible servers)
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"video_url","video_url":{"url":"data:video/mp4;base64,AAAA"}}]}]}""", AttachmentKinds.Video)]
    [InlineData("""{"input":[{"role":"user","content":[{"type":"input_video","video_url":"https://x/a.mp4"}]}]}""", AttachmentKinds.Video)]
    // OpenAI Responses
    [InlineData("""{"input":[{"role":"user","content":[{"type":"input_text","text":"a"},{"type":"input_file","file_url":"https://x/a.pdf"},{"type":"input_image","image_url":"data:image/png;base64,YQ=="}]}]}""", AttachmentKinds.Document | AttachmentKinds.Image)]
    // Anthropic Messages, including content nested in tool results and the system prompt
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"tool_result","content":[{"type":"image","source":{"type":"base64","data":"YQ=="}}]}]}]}""", AttachmentKinds.Image)]
    [InlineData("""{"system":[{"type":"text","text":"s"}],"messages":[{"role":"user","content":[{"type":"document","source":{"type":"text","data":"hej"}}]}]}""", AttachmentKinds.Document)]
    // Google's models take any file as image_url: data counts as what it says it is, whatever way it is written
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:application/pdf;base64,JVBERi0="}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"DATA:Application/PDF;base64,JVBERi0="}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"  data:application/pdf;base64,JVBERi0="}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"\u0064ata:text\/plain;base64,SGVq"}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:;base64,JVBERi0="}}]}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":"data:audio/mp3;base64,AAAA"}]}]}""", AttachmentKinds.Audio)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:video/mp4;base64,AAAA"}}]}]}""", AttachmentKinds.Video)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"data:image\/png;base64,iVBO\/w=="}}]}]}""", AttachmentKinds.Image)]
    [InlineData("""{"messages":[{"role":"user","content":[{"type":"image_url","image_url":{"url":"gs://bucket/karta.png"}}]}]}""", AttachmentKinds.Image)]
    [InlineData("""{"input":[{"role":"user","content":[{"type":"input_image","image_url":"data:text/csv;base64,YTti"}]}]}""", AttachmentKinds.Document)]
    // Google's files in a tool's result, which have no type
    [InlineData("""{"messages":[{"role":"tool","content":"{}","extra_content":{"google":{"parts":[{"inlineData":{"mimeType":"application/pdf","data":"JVBERi0="}}]}}}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"tool","content":"{}","extra_content":{"google":{"parts":[{"inline_data":{"mime_type":"image/png","data":"iVBO"}},{"fileData":{"mimeType":"video/mp4","fileUri":"gs://b/a.mp4"}}]}}}]}""", AttachmentKinds.Image | AttachmentKinds.Video)]
    [InlineData("""{"messages":[{"role":"tool","content":"{}","extra_content":{"google":{"parts":[{"file_data":{"file_uri":"gs://b/a"}}]}}}]}""", AttachmentKinds.Document)]
    [InlineData("""{"messages":[{"role":"assistant","tool_calls":[{"id":"c","type":"function","function":{"name":"f","arguments":"{}"},"extra_content":{"google":{"thought_signature":"QUJD"}}}]}]}""", AttachmentKinds.None)]
    // Text only
    [InlineData("""{"messages":[{"role":"user","content":"Hej"},{"role":"user","content":[{"type":"text","text":"image"}]}]}""", AttachmentKinds.None)]
    [InlineData("""{"input":["a","b"]}""", AttachmentKinds.None)]
    // Tool schemas and parameters are not message content
    [InlineData("""{"messages":[{"role":"user","content":"Hej"}],"tools":[{"type":"function","function":{"parameters":{"type":"object","properties":{"f":{"type":"file"}}}}}]}""", AttachmentKinds.None)]
    public void Scan_finds_file_parts_in_all_request_formats(string json, AttachmentKinds expected) =>
        Scan(json).ShouldBe(expected);

    [Theory]
    [InlineData(AttachmentPolicy.Allowed, AttachmentKinds.Image | AttachmentKinds.Document | AttachmentKinds.Audio, AttachmentKinds.None)]
    [InlineData(AttachmentPolicy.ImagesOnly, AttachmentKinds.Image, AttachmentKinds.None)]
    [InlineData(AttachmentPolicy.ImagesOnly, AttachmentKinds.Image | AttachmentKinds.Document, AttachmentKinds.Document)]
    [InlineData(AttachmentPolicy.ImagesOnly, AttachmentKinds.Audio, AttachmentKinds.Audio)]
    [InlineData(AttachmentPolicy.ImagesOnly, AttachmentKinds.Image | AttachmentKinds.Video, AttachmentKinds.Video)]
    [InlineData(AttachmentPolicy.None, AttachmentKinds.Video, AttachmentKinds.Video)]
    [InlineData(AttachmentPolicy.None, AttachmentKinds.Image, AttachmentKinds.Image)]
    [InlineData(AttachmentPolicy.None, AttachmentKinds.None, AttachmentKinds.None)]
    public void Disallowed_applies_policy(AttachmentPolicy policy, AttachmentKinds found, AttachmentKinds expected) =>
        AttachmentScanner.Disallowed(policy, found).ShouldBe(expected);

    [Fact]
    public void Inspect_counts_images_and_their_payload_size()
    {
        var scan = AttachmentScanner.Inspect(JsonNode.Parse("""
            {"messages":[{"role":"user","content":[
              {"type":"text","text":"Jämför"},
              {"type":"image_url","image_url":{"url":"data:image/png;base64,AAAA","detail":"high"}},
              {"type":"image","source":{"type":"base64","media_type":"image/png","data":"BBBBBBBB"}},
              {"type":"image_url","image_url":{"url":"data:application/pdf;base64,JVBERi0="}},
              {"type":"file","file":{"file_data":"data:application/pdf;base64,JVBERi0="}}]}]}
            """)!.AsObject());

        scan.Kinds.ShouldBe(AttachmentKinds.Image | AttachmentKinds.Document);
        scan.Images.ShouldBe(2);
        // Every string in the image parts: type values, the data URL, detail, media type and base64 data.
        scan.ImageChars.ShouldBe("image_url".Length + "data:image/png;base64,AAAA".Length + "high".Length
            + "image".Length + "base64".Length + "image/png".Length + "BBBBBBBB".Length);
    }
}
