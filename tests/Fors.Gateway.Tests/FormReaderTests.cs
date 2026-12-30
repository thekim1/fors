using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Fors.Domain;
using Fors.Domain.ContentGuard;
using Fors.Gateway.Forms;
using Fors.Gateway.Requests;
using Fors.Infrastructure.Providers;

namespace Fors.Gateway.Tests;

/// <summary>The rules of each kind of upload (<see cref="UploadRules"/>) and the reader they share.</summary>
public sealed class FormReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Audio_form_has_its_fields_and_the_one_file()
    {
        var form = await ReadAsync(UploadRules.Audio, await RequestAsync(("model", "whisper", null), ("stream", "true", null), ("file", "abc", "a.mp3")), 1024);

        form.Error.ShouldBeNull();
        form.Fields!["model"]!.GetValue<string>().ShouldBe("whisper");
        form.Fields!["stream"]!.GetValue<bool>().ShouldBeTrue();
        using var audio = form.Files.ShouldNotBeNull();
        audio.Kind.ShouldBe(AttachmentKinds.Audio);
        audio.Files.Select(f => (f.Field, f.FileName, Text(f))).ShouldBe([("file", "a.mp3", "abc")]);
    }

    [Fact]
    public async Task Audio_refuses_a_second_file_a_missing_file_and_a_file_in_another_field()
    {
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("file", "a", "a.mp3"), ("file", "b", "b.mp3")), 1024)).Error.ShouldBe(GatewayError.OneAudioFile);
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("model", "whisper", null)), 1024)).Error.ShouldBe(GatewayError.AudioFileMissing);
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("file", "", "empty.mp3")), 1024)).Error.ShouldBe(GatewayError.AudioFileMissing);
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("audio", "a", "a.mp3")), 1024)).Error.ShouldBe(GatewayError.OneAudioFile);
    }

    [Fact]
    public async Task Too_large_files_and_fields_are_refused()
    {
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("file", new string('x', 2000), "a.mp3")), 1024)).Error!.StatusCode.ShouldBe(413);
        (await ReadAsync(UploadRules.Images, await RequestAsync(("image", new string('x', 600), "a.png"), ("image", new string('x', 600), "b.png")), 1100))
            .Error!.Code.ShouldBe(GatewayErrorCodes.RequestTooLarge);
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("prompt", new string('x', 70_000), null), ("file", "a", "a.mp3")), 1_000_000))
            .Error.ShouldBe(GatewayError.FieldTooLarge("prompt"));
    }

    [Fact]
    public async Task A_form_with_endless_headers_or_text_before_its_first_part_is_an_invalid_form_not_a_too_large_file()
    {
        (await ReadAsync(UploadRules.Audio, await RequestAsync(("file", "a", new string('n', 20_000) + ".mp3")), 1_000_000)).Error.ShouldBe(GatewayError.InvalidForm);

        var request = await RequestAsync(("file", "a", "a.mp3"));
        request.Body = new MemoryStream([.. Encoding.ASCII.GetBytes(new string('x', 20_000) + "\r\n"), .. ((MemoryStream)request.Body).ToArray()]);
        request.ContentLength = null;
        (await ReadAsync(UploadRules.Audio, request, 1_000_000)).Error.ShouldBe(GatewayError.InvalidForm);
    }

    [Fact]
    public async Task Image_form_keeps_pictures_and_the_mask_and_ignores_empty_parts()
    {
        var form = await ReadAsync(UploadRules.Images, await RequestAsync(("image[]", "a", "a.png"), ("image[]", "", "empty.png"), ("image[]", "b", "b.png"), ("mask", "m", "m.png"), ("prompt", "p", null)), 1024);

        form.Error.ShouldBeNull();
        using var images = form.Files.ShouldNotBeNull();
        images.Files.Select(f => (f.Field, f.FileName, Text(f))).ShouldBe([("image[]", "a.png", "a"), ("image[]", "b.png", "b"), ("mask", "m.png", "m")]);
        new RequestBody(form.Fields!, 0, images).FindAttachments(AttachmentPolicy.Allowed).ShouldBe(new AttachmentScan(AttachmentKinds.Image, 2, 0));
    }

    [Fact]
    public async Task Image_refuses_a_second_mask_a_mask_alone_too_many_pictures_and_other_fields()
    {
        (await ReadAsync(UploadRules.Images, await RequestAsync(("image", "a", "a.png"), ("mask", "m", "m.png"), ("mask", "n", "n.png")), 1024))
            .Error.ShouldBe(GatewayError.ImageFields(UploadRules.MaxImages));
        (await ReadAsync(UploadRules.Images, await RequestAsync(("mask", "m", "m.png")), 1024)).Error.ShouldBe(GatewayError.ImageMissing);
        (await ReadAsync(UploadRules.Images, await RequestAsync([.. Enumerable.Range(0, UploadRules.MaxImages + 2).Select(i => ("image[]", "x", (string?)$"{i}.png"))]), 100_000))
            .Error.ShouldBe(GatewayError.ImageFields(UploadRules.MaxImages));
        (await ReadAsync(UploadRules.Images, await RequestAsync(("file", "a", "a.png")), 1024)).Error.ShouldBe(GatewayError.ImageFields(UploadRules.MaxImages));
    }

    [Fact]
    public async Task Documents_keep_their_names_and_refuse_too_many_none_and_other_fields()
    {
        var form = await ReadAsync(UploadRules.Documents, await RequestAsync(("model", "docling", null), ("files", "one", "a.pdf"), ("files", "", "empty.pdf"), ("files", "two", "folder/")), 1024);
        using var documents = form.Files.ShouldNotBeNull();
        documents.Kind.ShouldBe(AttachmentKinds.Document);
        documents.Files.Select(f => (f.Field, f.FileName, Text(f))).ShouldBe([("files", "a.pdf", "one"), ("files", "document", "two")]);

        (await ReadAsync(UploadRules.Documents, await RequestAsync([.. Enumerable.Range(0, UploadRules.MaxDocuments + 1).Select(i => ("files", "x", (string?)$"{i}.pdf"))]), 100_000))
            .Error.ShouldBe(GatewayError.DocumentFields(UploadRules.MaxDocuments));
        (await ReadAsync(UploadRules.Documents, await RequestAsync(("model", "docling", null)), 1024)).Error.ShouldBe(GatewayError.DocumentMissing);
        (await ReadAsync(UploadRules.Documents, await RequestAsync(("file", "x", "a.pdf")), 1024)).Error.ShouldBe(GatewayError.DocumentFields(UploadRules.MaxDocuments));
    }

    [Theory]
    [InlineData("../../a.pdf", "a.pdf")]
    [InlineData(@"..\..\a.pdf", "a.pdf")]
    [InlineData(@"C:\Users\someone/a.pdf", "a.pdf")]
    [InlineData(@"C:\Users\someone\a.pdf", "a.pdf")]
    public async Task Folders_are_not_passed_on_whatever_system_the_name_is_from(string sent, string expected)
    {
        var form = await ReadAsync(UploadRules.Documents, await RequestAsync(("files", "x", sent)), 1024);
        using var documents = form.Files.ShouldNotBeNull();
        documents.Files.Single().FileName.ShouldBe(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // chunked: the buffer grows as the files come in
    public async Task Many_files_share_one_buffer_about_as_large_as_the_form(bool contentLength)
    {
        const int size = 200_000;
        var request = await RequestAsync([.. Enumerable.Range(0, UploadRules.MaxImages).Select(i => ("image[]", new string((char)('a' + i), size), (string?)$"{i}.png"))]);
        request.ContentLength = contentLength ? request.ContentLength : null;

        using var images = (await ReadAsync(UploadRules.Images, request, 50 * 1024 * 1024)).Files.ShouldNotBeNull();

        images.Files.Select(Text).ShouldBe(Enumerable.Range(0, UploadRules.MaxImages).Select(i => new string((char)('a' + i), size)));
        var buffers = images.Files.Select(f => MemoryMarshal.TryGetArray(f.Data, out var segment) ? segment.Array! : []).Distinct().ToList();
        buffers.ShouldHaveSingleItem().Length.ShouldBeLessThan(3 * UploadRules.MaxImages * size);
    }

    [Fact]
    public async Task A_body_that_is_not_multipart_is_refused_with_415()
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream("{}"u8.ToArray());

        (await ReadAsync(UploadRules.Audio, http.Request, 1024)).Error!.StatusCode.ShouldBe(415);
        (await ReadAsync(UploadRules.Images, http.Request, 1024)).Error!.StatusCode.ShouldBe(415);
    }

    private static Task<(JsonObject? Fields, UploadedFiles? Files, GatewayError? Error)> ReadAsync(UploadRules rules, HttpRequest request, long maxBytes) =>
        MultipartFormReader.ReadAsync(request, rules, maxBytes, new BodyMemory(new StaticOptions(new GatewayOptions())).For(Guid.NewGuid()), Ct);

    private static string Text(UploadedFile file) => Encoding.UTF8.GetString(file.Data.Span);

    private static async Task<HttpRequest> RequestAsync(params (string Name, string Value, string? FileName)[] parts)
    {
        using var content = new MultipartFormDataContent("test-boundary");
        foreach (var (name, value, fileName) in parts)
        {
            if (fileName is null)
            {
                content.Add(new StringContent(value), name);
            }
            else
            {
                var file = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
                file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                content.Add(file, name, fileName);
            }
        }

        var body = new MemoryStream(await content.ReadAsByteArrayAsync(Ct));
        var http = new DefaultHttpContext();
        http.Request.ContentType = content.Headers.ContentType!.ToString();
        http.Request.ContentLength = body.Length;
        http.Request.Body = body;
        return http.Request;
    }
}
