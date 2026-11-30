using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

/// <param name="Level">1-based outline level; level 1 entries are the roots.</param>
public sealed record PdfBookmarkEntry(string Title, int Level, int PageNumber);

public sealed record PdfBookmarkOutline(IReadOnlyList<PdfBookmarkEntry> Entries)
{
    public bool HasEntries => Entries.Count > 0;
}

/// <summary>Reads the existing outline so a host can show and edit it.</summary>
public interface IPdfBookmarkInspector
{
    Task<PdfBookmarkOutline> InspectAsync(IPdfSource source, CancellationToken cancellationToken);
}

public enum PdfBookmarkEditMode
{
    /// <summary>Replace the whole outline with the supplied entries.</summary>
    Replace,

    /// <summary>Regenerate the outline from the document's headings.</summary>
    RebuildFromHeadings,

    /// <summary>Drop the outline entirely.</summary>
    RemoveAll
}

/// <param name="Bookmarks">Ordered entries; each runs until the next entry of the same or a higher level.</param>
public sealed record EditBookmarksPdfRequest(
    IPdfSource Source,
    PdfBookmarkEditMode Mode,
    IReadOnlyList<PdfBookmarkEntry> Bookmarks,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.EditBookmarks, Source, Output);
