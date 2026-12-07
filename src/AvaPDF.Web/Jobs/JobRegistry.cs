using System.Collections.Concurrent;
using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// In-process job table plus its on-disk index. The registry is the live view (progress included);
/// the index is what makes a finished job survive a refresh or a restart, and what lets a job that
/// was still running be re-submitted instead of being lost.
/// </summary>
public sealed class JobRegistry
{
    private const int RecentLimit = 20;
    private const string InterruptedMessage = "服务重启，任务已中断，请重新提交。";

    private readonly ConcurrentDictionary<string, JobRecord> _jobs = new(StringComparer.Ordinal);
    private readonly List<JobTicket> _resumable = [];
    private readonly LocalFileStore _store;
    private readonly JobStore _index;

    public JobRegistry(LocalFileStore store)
    {
        _store = store;
        _index = new JobStore(store.JobsRoot);
        Restore();
    }

    public JobRecord Create(PdfOperationKind kind, IReadOnlyList<StoredUpload> files, JobParameters parameters, string? id = null)
    {
        id ??= Guid.NewGuid().ToString("N");
        var record = new JobRecord(id, kind, files, parameters, _store.CreateJobDirectory(id));
        _jobs[id] = record;
        _index.Save(record);
        return record;
    }

    public JobRecord? Get(string id) => _jobs.TryGetValue(id, out var record) ? record : null;

    /// <summary>Newest first; the UI uses this as its "recent jobs" list.</summary>
    public IReadOnlyList<JobSnapshot> Recent(int take = 8) => _jobs.Values
        .Select(record => record.Snapshot())
        .OrderByDescending(snapshot => snapshot.CreatedAt)
        .Take(Math.Clamp(take, 1, RecentLimit))
        .ToArray();

    /// <summary>Tickets taken off the index at start-up; a hosted service pushes them back into the queue.</summary>
    public IReadOnlyList<JobTicket> TakeResumable()
    {
        lock (_resumable)
        {
            var tickets = _resumable.ToArray();
            _resumable.Clear();
            return tickets;
        }
    }

    public void Start(JobRecord record)
    {
        record.Start();
        _index.Save(record);
    }

    public void Progress(JobRecord record, double? percent, string message) => record.Progress(percent, message);

    public void Succeed(JobRecord record, IReadOnlyList<string> outputs, IReadOnlyList<string> warnings, string message)
    {
        record.Succeed(outputs, warnings, message);
        _index.Save(record);
    }

    public void Fail(JobRecord record, string error)
    {
        record.Fail(error);
        _index.Save(record);
    }

    /// <summary>Keeps the list honest after retention deletes a job's folder.</summary>
    public void PruneMissing()
    {
        _index.PruneMissing();
        foreach (var (id, _) in _jobs)
        {
            if (!Directory.Exists(Path.Combine(_store.JobsRoot, id)))
            {
                _jobs.TryRemove(id, out _);
            }
        }
    }

    /// <summary>
    /// Rebuilds the table from the index. A job that was running is resumed when its uploads are
    /// still on disk (and therefore re-submitted), and reported as interrupted when they are not.
    /// </summary>
    private void Restore()
    {
        foreach (var entry in _index.Restore())
        {
            if (!Enum.TryParse<PdfOperationKind>(entry.Kind, ignoreCase: true, out var kind))
            {
                continue;
            }

            var status = Enum.TryParse<JobStatus>(entry.Status, ignoreCase: true, out var parsed)
                ? parsed
                : JobStatus.Interrupted;
            var wasRunning = status is JobStatus.Queued or JobStatus.Running;
            var directory = Path.Combine(_store.JobsRoot, entry.Id);

            if (wasRunning && TryResume(entry, kind, directory))
            {
                continue;
            }

            var finalStatus = wasRunning ? JobStatus.Interrupted : status;
            var snapshot = new JobSnapshot(
                entry.Id,
                kind,
                finalStatus,
                wasRunning ? null : entry.Percent,
                wasRunning ? InterruptedMessage : entry.Message,
                wasRunning ? null : entry.Error,
                [.. entry.Outputs],
                [.. entry.Warnings],
                entry.CreatedAt,
                entry.StartedAt,
                entry.FinishedAt);
            var record = JobRecord.Restore(entry.Id, kind, directory, snapshot);
            _jobs[entry.Id] = record;

            if (wasRunning)
            {
                // 文件已清理，不再具备续跑条件：落盘时把参数丢掉，免得下次又被当成可续跑。
                _index.Save(record, resumable: false);
            }
        }
    }

    private bool TryResume(JobIndexEntry entry, PdfOperationKind kind, string directory)
    {
        if (entry.Parameters is null || entry.Files is not { Count: > 0 } files)
        {
            return false;
        }

        var uploads = files.Select(file => file.ToUpload()).ToArray();
        if (uploads.Any(upload => !File.Exists(upload.Path)))
        {
            return false;
        }

        var record = new JobRecord(entry.Id, kind, uploads, entry.Parameters, directory, entry.CreatedAt);
        _jobs[entry.Id] = record;
        lock (_resumable)
        {
            _resumable.Add(new JobTicket(entry.Id, kind, uploads, entry.Parameters));
        }

        return true;
    }
}
