using System.ComponentModel.DataAnnotations;
using Fors.AdminApi.Common;

namespace Fors.AdminApi.Handbook;

/// <summary>The handbook's files and the version they belong to. No files: this installation has no handbook.</summary>
public sealed record HandbookIndex(string Version, IReadOnlyList<HandbookFile> Files);

/// <summary>A page or an image of the handbook.</summary>
/// <param name="Path">Its path in the handbook, as GET /api/handbook/files/{path} takes it.</param>
/// <param name="Source">Its path in Fors's repository, which the links between pages are relative to.</param>
/// <param name="Title">A page's title; null for an image.</param>
/// <param name="Also">Other words a page is found by, Swedish ones included.</param>
/// <param name="Sha256">The SHA-256 of the content in lower-case hexadecimal, so a copy can be kept up to date.</param>
public sealed record HandbookFile(string Path, string Source, string? Title, IReadOnlyList<string> Also, string Sha256);

/// <param name="Q">The words to look for.</param>
public sealed record HandbookSearchRequest([property: Required, StringLength(HandbookSearch.MaxQueryLength, MinimumLength = 1)] string Q) : AdminRequest;

/// <summary>A section of the handbook that matches a search.</summary>
/// <param name="Path">The page's path in the handbook.</param>
/// <param name="Title">The page's title.</param>
/// <param name="Section">The section's heading; the title for the page's beginning.</param>
/// <param name="Anchor">The section's heading as it is named in the page's address; null for the page's beginning.</param>
/// <param name="Excerpt">The text around the first match, without marks.</param>
public sealed record HandbookSearchHit(string Path, string Title, string Section, string? Anchor, string Excerpt);
