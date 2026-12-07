namespace AvaPDF.Application.Abstractions;

/// <summary>
/// Remembers the text already recognised for a page, so a job that was interrupted resumes at the
/// next page instead of starting over. Hosts that keep intermediate state (the web host does, inside
/// the job folder) pass an implementation; a one-shot host simply leaves it null.
/// </summary>
public interface IPdfOcrCheckpointStore
{
    /// <summary>Text saved earlier for this page, or null when it has not been processed.</summary>
    string? TryGetPage(int pageNumber);

    /// <summary>Persists the recognised text so a later run can skip the page.</summary>
    void SavePage(int pageNumber, string text);
}
