using System.Text.Json;
using System.Text.Json.Serialization;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// On-disk index of jobs, so a browser refresh or a service restart does not orphan finished work.
/// Progress is deliberately not persisted: after a restart a running job can only be reported as
/// interrupted, and live progress always comes from the in-memory registry.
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

    /// <summary>Reads the index and turns "was running when we stopped" into an honest interrupted state.</summary>
    public IReadOnlyList<JobIndexEntry> Restore()
    {
        lock (_gate)
        {
            var interrupted = false;
            foreach (var entry in _entries.Values)
            {
                if (entry.Status is nameof(JobStatus.Queued) or nameof(JobStatus.Running))
                {
                    entry.Status = nameof(JobStatus.Interrupted);
                    entry.Message = "服务重启，任务已中断，请重新提交。";
                    entry.Percent = null;
                    interrupted = true;
                }
            }

            if (interrupted)
            {
                Flush();
            }

            return _entries.Values
                .OrderByDescending(entry => entry.CreatedAt)
                .ToArray();
        }
    }

    public void Save(JobSnapshot snapshot)
    {
        lock (_gate)
        {
            _entries[snapshot.Id] = new JobIndexEntry
            {
                Id = snapshot.Id,
                Kind = snapshot.Kind.ToString(),
                Status = snapshot.Status.ToString(),
                Percent = snapshot.Percent,
                Message = snapshot.Message,
                Error = snapshot.Error,
                Outputs = [.. snapshot.Outputs],
                Warnings = [.. snapshot.Warnings],
                CreatedAt = snapshot.CreatedAt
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
}
