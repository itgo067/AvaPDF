using AvaPDF.Application.Abstractions;

namespace AvaPDF.Web.Storage;

/// <summary>
/// Writes handler output into the job's own folder. The host owns naming, so a handler that would
/// escape the folder only ever creates a sibling file with a sanitised base name.
/// </summary>
public sealed class JobOutputTarget(string directory) : IPdfOutputTarget
{
    public List<string> CreatedPaths { get; } = [];

    public ValueTask<Stream> OpenWriteAsync(string fileName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var safe = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safe))
        {
            safe = "output.bin";
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, safe);
        CreatedPaths.Add(path);
        return ValueTask.FromResult<Stream>(File.Create(path));
    }
}
