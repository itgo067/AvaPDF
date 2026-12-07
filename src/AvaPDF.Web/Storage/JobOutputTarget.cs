using AvaPDF.Application.Abstractions;

namespace AvaPDF.Web.Storage;

/// <summary>
/// Writes handler output into the job's own folder. The host owns naming, so a handler that would
/// escape the folder only ever creates a sibling file with a sanitised base name.
/// </summary>
public sealed class JobOutputTarget(string directory) : IPdfOutputTarget, IPdfOcrCheckpointStore
{
    public List<string> CreatedPaths { get; } = [];

    /// <summary>OCR 断点放在子目录：下载与打包只取任务根目录下的结果文件，子目录天然被排除在外。</summary>
    private string CheckpointDirectory => Path.Combine(directory, "ocr-pages");

    public string? TryGetPage(int pageNumber)
    {
        var path = Path.Combine(CheckpointDirectory, $"{pageNumber:0000}.txt");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public void SavePage(int pageNumber, string text)
    {
        Directory.CreateDirectory(CheckpointDirectory);
        File.WriteAllText(Path.Combine(CheckpointDirectory, $"{pageNumber:0000}.txt"), text);
    }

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
