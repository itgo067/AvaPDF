using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

public enum JobStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,

    /// <summary>The service stopped while this job was running; it has to be submitted again.</summary>
    Interrupted
}

/// <summary>What the queue carries: everything needed to rebuild the handler request later.</summary>
public sealed record JobTicket(
    string Id,
    PdfOperationKind Kind,
    IReadOnlyList<StoredUpload> Files,
    JobParameters Parameters);

/// <summary>Immutable view handed to the UI; the worker mutates the record under its own lock.</summary>
public sealed record JobSnapshot(
    string Id,
    PdfOperationKind Kind,
    JobStatus Status,
    double? Percent,
    string Message,
    string? Error,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null);

/// <summary>Progress and result of one job. Safe to read from the UI thread while a worker writes.</summary>
public sealed class JobRecord
{
    private readonly object _gate = new();
    private readonly List<string> _outputs = [];
    private readonly List<string> _warnings = [];
    private JobStatus _status = JobStatus.Queued;
    private double? _percent;
    private string _message = "排队中…";
    private string? _error;
    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _finishedAt;

    public JobRecord(
        string id,
        PdfOperationKind kind,
        IReadOnlyList<StoredUpload> files,
        JobParameters parameters,
        string directory,
        DateTimeOffset? createdAt = null)
    {
        Id = id;
        Kind = kind;
        Files = files;
        Parameters = parameters;
        Directory = directory;
        CreatedAt = createdAt ?? DateTimeOffset.UtcNow;
    }

    /// <summary>Rebuilds a job from the persisted index: files and parameters are gone, results are not.</summary>
    public static JobRecord Restore(string id, PdfOperationKind kind, string directory, JobSnapshot snapshot)
    {
        var record = new JobRecord(id, kind, [], new JobParameters(), directory, snapshot.CreatedAt);
        record.RestoreState(snapshot);
        return record;
    }

    public string Id { get; }

    public PdfOperationKind Kind { get; }

    public IReadOnlyList<StoredUpload> Files { get; }

    public JobParameters Parameters { get; }

    public string Directory { get; }

    public DateTimeOffset CreatedAt { get; }

    private void RestoreState(JobSnapshot snapshot)
    {
        lock (_gate)
        {
            _status = snapshot.Status;
            _percent = snapshot.Percent;
            _message = snapshot.Message;
            _error = snapshot.Error;
            _outputs.Clear();
            _outputs.AddRange(snapshot.Outputs);
            _warnings.Clear();
            _warnings.AddRange(snapshot.Warnings);
            _startedAt = snapshot.StartedAt;
            _finishedAt = snapshot.FinishedAt;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            _status = JobStatus.Running;
            _message = "正在处理…";
            _startedAt ??= DateTimeOffset.UtcNow;
        }
    }

    public void Progress(double? percent, string message)
    {
        lock (_gate)
        {
            // Progress<T> 的回调是异步投递的：任务结束后仍可能晚到，不能让它把最终结果文案盖掉。
            if (_status is not (JobStatus.Queued or JobStatus.Running))
            {
                return;
            }

            _percent = percent ?? _percent;
            _message = message;
        }
    }

    public void Succeed(IReadOnlyList<string> outputs, IReadOnlyList<string> warnings, string message)
    {
        lock (_gate)
        {
            _status = JobStatus.Succeeded;
            _percent = 100;
            _message = message;
            _startedAt ??= DateTimeOffset.UtcNow;
            _finishedAt ??= DateTimeOffset.UtcNow;
            _outputs.Clear();
            _outputs.AddRange(outputs.Select(Path.GetFileName).OfType<string>());
            _warnings.Clear();
            _warnings.AddRange(warnings);
        }
    }

    public void Fail(string error)
    {
        lock (_gate)
        {
            _status = JobStatus.Failed;
            _message = "处理失败";
            _error = error;
            _startedAt ??= DateTimeOffset.UtcNow;
            _finishedAt ??= DateTimeOffset.UtcNow;
        }
    }

    public JobSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new JobSnapshot(
                Id,
                Kind,
                _status,
                _percent,
                _message,
                _error,
                [.. _outputs],
                [.. _warnings],
                CreatedAt,
                _startedAt,
                _finishedAt);
        }
    }
}
