using System.Text.Json;
using System.Text.Json.Serialization;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// On-disk index of jobs. It stores everything needed to keep a finished job reachable after a
/// refresh or a restart, and everything needed to <em>resume</em> one that was still running: the
/// tool kind, its parameters and which uploads fed it. Live progress is not persisted - that always
/// comes from the in-memory registry.
/// </summary>
public sealed class JobStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _jobsRoot;
    private readonly string _indexPath;
    private readonly object _gate = new();
    private readonly Dictionary<string, JobIndexEntry> _entries = new(StringComparer.Ordinal);

    public JobStore(string jobsRoot)
    {
        _jobsRoot = jobsRoot;
        _indexPath = Path.Combine(jobsRoot, "index.json");
        Load();
    }

    /// <summary>Everything the index knows, newest first. Interpreting "was running" is the registry's job.</summary>
    public IReadOnlyList<JobIndexEntry> Restore()
    {
        lock (_gate)
        {
            return _entries.Values
                .OrderByDescending(entry => entry.CreatedAt)
                .ToArray();
        }
    }

    /// <param name="resumable">
    /// False drops the parameters and file references: the job can no longer be re-submitted, so it
    /// must not look resumable after a restart.
    /// </param>
    public void Save(JobRecord record, bool resumable = true)
    {
        var snapshot = record.Snapshot();
        lock (_gate)
        {
            _entries[record.Id] = new JobIndexEntry
            {
                Id = record.Id,
                Kind = record.Kind.ToString(),
                Status = snapshot.Status.ToString(),
                Percent = snapshot.Percent,
                Message = snapshot.Message,
                Error = snapshot.Error,
                Outputs = [.. snapshot.Outputs],
                Warnings = [.. snapshot.Warnings],
                CreatedAt = snapshot.CreatedAt,
                StartedAt = snapshot.StartedAt,
                FinishedAt = snapshot.FinishedAt,
                Parameters = resumable ? record.Parameters : null,
                Files = resumable
                    ? record.Files.Select(file => new StoredFileEntry
                    {
                        Id = file.Id,
                        Name = file.Name,
                        Path = file.Path,
                        Length = file.Length
                    }).ToList()
                    : null
            };
            Flush();
        }
    }

    /// <summary>Drops entries whose folder has been cleaned up, so the list never points at air.</summary>
    public void PruneMissing()
    {
        lock (_gate)
        {
            var removed = _entries.Keys
                .Where(id => !Directory.Exists(Path.Combine(_jobsRoot, id)))
                .ToArray();
            foreach (var id in removed)
            {
                _entries.Remove(id);
            }

            if (removed.Length > 0)
            {
                Flush();
            }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_indexPath))
            {
                return;
            }

            var entries = JsonSerializer.Deserialize<List<JobIndexEntry>>(File.ReadAllText(_indexPath), JsonOptions);
            foreach (var entry in entries ?? [])
            {
                if (!string.IsNullOrWhiteSpace(entry.Id))
                {
                    _entries[entry.Id] = entry;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // 索引坏了不影响主流程：任务列表退回空，文件仍可按 id 下载。
            _entries.Clear();
        }
    }

    private void Flush()
    {
        try
        {
            Directory.CreateDirectory(_jobsRoot);
            File.WriteAllText(_indexPath, JsonSerializer.Serialize(_entries.Values.ToArray(), JsonOptions));
        }
        catch (IOException)
        {
            // 写索引失败不应当让任务失败；下次状态变化会再试。
        }
    }
}

/// <summary>Serialised shape of one job in the index.</summary>
public sealed class JobIndexEntry
{
    public string Id { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public double? Percent { get; set; }

    public string Message { get; set; } = string.Empty;

    public string? Error { get; set; }

    public List<string> Outputs { get; set; } = [];

    public List<string> Warnings { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Present while the job can still be re-submitted after a restart.</summary>
    public JobParameters? Parameters { get; set; }

    public List<StoredFileEntry>? Files { get; set; }
}

/// <summary>One uploaded input, persisted so a resumed job can reopen the same bytes.</summary>
public sealed class StoredFileEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public long Length { get; set; }

    public StoredUpload ToUpload() => new(Id, Name, Path, Length);
}
