using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Fors.AdminApi.Settings;

namespace Fors.AdminApi.Handbook;

/// <summary>
/// The handbook (handbook/README.md) as this installation has it: the files the project copied beside the application, read
/// into memory once. Only these are ever served, so no path from a request reaches the file system.
/// </summary>
public sealed partial class HandbookBundle
{
    public const string DirectoryName = "handbook";
    private const string OperationsFolder = "operations/";

    private static readonly FrozenDictionary<string, string> ContentTypes = new Dictionary<string, string>
    {
        [".md"] = "text/markdown; charset=utf-8",
        [".png"] = "image/png",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly FrozenDictionary<string, HandbookContent> _contents;

    public HandbookBundle(ILogger<HandbookBundle> logger)
        : this(Path.Combine(AppContext.BaseDirectory, DirectoryName), logger)
    {
    }

    internal HandbookBundle(string root, ILogger<HandbookBundle> logger)
    {
        List<HandbookContent> contents = [];
        try
        {
            contents = Read(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogUnreadable(logger, e, root);
        }

        if (contents.Count == 0)
        {
            LogEmpty(logger, root);
        }

        _contents = contents.ToFrozenDictionary(c => c.File.Path, StringComparer.Ordinal);
        Index = new HandbookIndex(ReleaseCheck.CurrentVersion, [.. contents.Select(c => c.File)]);
        Pages = [.. contents.Where(c => c.Page is not null)];
    }

    public HandbookIndex Index { get; }

    internal IReadOnlyList<HandbookContent> Pages { get; }

    public HandbookContent? Find(string path) => _contents.GetValueOrDefault(path);

    private static List<HandbookContent> Read(string root)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        var contents = new List<HandbookContent>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (ContentTypes.TryGetValue(Path.GetExtension(file), out var contentType))
            {
                contents.Add(ReadFile(Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllBytes(file), contentType));
            }
        }

        return contents;
    }

    private static HandbookContent ReadFile(string path, byte[] content, string contentType)
    {
        var page = path.EndsWith(".md", StringComparison.Ordinal) ? HandbookPage.Parse(Encoding.UTF8.GetString(content)) : null;
        // A checkout with Windows line ends gives the same hash as any other.
        var bytes = page is null ? content : Encoding.UTF8.GetBytes(page.Markdown);
        var source = path.StartsWith(OperationsFolder, StringComparison.Ordinal) ? "docs/" + path[OperationsFolder.Length..] : DirectoryName + "/" + path;
        return new HandbookContent(new HandbookFile(path, source, page?.Title, page?.Also ?? [], Convert.ToHexStringLower(SHA256.HashData(bytes))), bytes, contentType, page);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "There is no handbook at {Root}, so Help in the admin console is empty")]
    private static partial void LogEmpty(ILogger logger, string root);

    [LoggerMessage(Level = LogLevel.Error, Message = "The handbook at {Root} cannot be read")]
    private static partial void LogUnreadable(ILogger logger, Exception exception, string root);
}

public sealed record HandbookContent(HandbookFile File, ReadOnlyMemory<byte> Bytes, string ContentType, HandbookPage? Page);
