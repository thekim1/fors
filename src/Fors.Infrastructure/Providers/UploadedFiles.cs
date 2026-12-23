using System.Buffers;
using Fors.Domain;

namespace Fors.Infrastructure.Providers;

/// <summary>One file of an upload: the form field it came in, its bytes, name and content type.</summary>
public sealed record UploadedFile(string Field, ReadOnlyMemory<byte> Data, string FileName, string? ContentType)
{
    /// <summary>The optional mask of an image edit, which is not one of the pictures to edit.</summary>
    public bool IsMask => Field == "mask";
}

/// <summary>
/// The files a client uploaded (audio, pictures or documents), held in memory only (never on disk) for as long as the request
/// runs, so fallback attempts can send them again. They share one pooled buffer, which <see cref="Dispose"/> returns.
/// </summary>
public sealed class UploadedFiles(AttachmentKinds kind, IReadOnlyList<UploadedFile> files, byte[] pooled) : IDisposable
{
    private byte[]? _pooled = pooled;

    /// <summary>What the files are; one upload has files of one kind.</summary>
    public AttachmentKinds Kind { get; } = kind;

    /// <summary>At least one file, none of them empty.</summary>
    public IReadOnlyList<UploadedFile> Files { get; } = files;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pooled, null) is { } buffer)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
