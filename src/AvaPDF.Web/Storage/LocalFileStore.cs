using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Web.Storage;

/// <param name="Id">Opaque id the job API refers to.</param>
/// <param name="Name">Original file name, already reduced to a safe base name.</param>
/// <param name="Path">Where the bytes live on the host.</param>
public sealed record StoredUpload(string Id, string Name, string Path, long Length);

/// <summary>
/// Writes uploads straight to disk: a browser upload must never be buffered in memory, and the PDF
/// handlers snapshot the input stream anyway.
/// </summary>
public sealed class LocalFileStore(WebOptions options)
{
    // 绝对路径：下载端点用的是 Results.File(path)，相对路径会被当成网站内容根下的路径，
    // 而且 "data" 在不同启动方式下解析出的目录并不一样。
    private readonly string _root = Path.GetFullPath(options.RootDirectory);

    public string UploadsRoot => Path.Combine(_root, "uploads");

    public string JobsRoot => Path.Combine(_root, "jobs");

    /// <summary>Copies one upload into its own folder and returns what the job API needs.</summary>
    public async Task<StoredUpload> SaveAsync(
        string fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var id = Guid.NewGuid().ToString("N");
        var name = SafeName(fileName);
        var directory = Path.Combine(UploadsRoot, id);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        await using (var target = File.Create(path))
        {
            await content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        }

        return new StoredUpload(id, name, path, new FileInfo(path).Length);
    }

    public StoredUpload? Find(string id)
    {
        var directory = Path.Combine(UploadsRoot, id);
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var file = Directory.EnumerateFiles(directory).FirstOrDefault();
        return file is null
            ? null
            : new StoredUpload(id, Path.GetFileName(file), file, new FileInfo(file).Length);
    }

    public IPdfSource ToSource(StoredUpload upload) =>
        new DelegatePdfSource(
            upload.Name,
            _ => ValueTask.FromResult<Stream>(File.OpenRead(upload.Path)));

    public string CreateJobDirectory(string jobId)
    {
        var directory = Path.Combine(JobsRoot, jobId);
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Deletes uploads and job folders older than the retention window.</summary>
    public void Cleanup(DateTime utcNow)
    {
        foreach (var root in new[] { UploadsRoot, JobsRoot })
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (utcNow - Directory.GetLastWriteTimeUtc(directory) > options.Retention)
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
                catch (IOException)
                {
                    // 清理是尽力而为：文件正在被读取时留到下一轮。
                }
            }
        }
    }

    /// <summary>Never trust a browser-supplied path; keep the stem and extension only.</summary>
    private static string SafeName(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Concat(stem.Where(c => !invalid.Contains(c)));
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "upload";
        }

        var cleanExtension = string.Concat(extension.Where(c => !invalid.Contains(c)));
        return cleaned + cleanExtension;
    }
}
