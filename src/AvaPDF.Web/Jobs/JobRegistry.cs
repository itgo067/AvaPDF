using System.Collections.Concurrent;
using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// In-process job table plus its on-disk index. The registry is the live view (progress included);
/// the index is what makes a finished job survive a refresh or a restart. Status transitions are
/// persisted, progress is not - a restart can only turn a running job into "interrupted".
/// </summary>
public sealed class JobRegistry
{
    private const int RecentLimit = 20;

    private readonly ConcurrentDictionary<string, JobRecord> _jobs = new(StringComparer.Ordinal);
    private readonly LocalFileStore _store;
    private readonly JobStore _index;

    public JobRegistry(LocalFileStore store)
    {
        _store = store;
        _index = new JobStore(store.JobsRoot);
        foreach (var entry in _index.Restore())
        {
            if (!Enum.TryParse<PdfOperationKind>(entry.Kind, ignoreCase: true, out var kind))
            {
                continue;
            }

            var snapshot = new JobSnapshot(
                entry.Id,
                kind,
                Enum.TryParse<JobStatus>(entry.Status, ignoreCase: true, out var status) ? status : JobStatus.Interrupted,
                entry.Percent,
                entry.Message,
                entry.Error,
                [.. entry.Outputs],
                [.. entry.Warnings],
                entry.CreatedAt);
            _jobs[entry.Id] = JobRecord.Restore(entry.Id, kind, Path.Combine(_store.JobsRoot, entry.Id), snapshot);
        }
    }

    public JobRecord Create(PdfOperationKind kind, IReadOnlyList<StoredUpload> files, JobParameters parameters)
    {
        var id = Guid.NewGuid().ToString("N");
        var record = new JobRecord(id, kind, files, parameters, _store.CreateJobDirectory(id));
        _jobs[id] = record;
        _index.Save(record.Snapshot());
        return record;
    }

    public JobRecord? Get(string id) => _jobs.TryGetValue(id, out var record) ? record : null;

    /// <summary>Newest first; the UI uses this as its "recent jobs" list.</summary>
    public IReadOnlyList<JobSnapshot> Recent(int take = 8) => _jobs.Values
        .Select(record => record.Snapshot())
        .OrderByDescending(snapshot => snapshot.CreatedAt)
        .Take(Math.Clamp(take, 1, RecentLimit))
        .ToArray();

    public void Start(JobRecord record)
    {
        record.Start();
        _index.Save(record.Snapshot());
    }

    public void Progress(JobRecord record, double? percent, string message) => record.Progress(percent, message);

    public void Succeed(JobRecord record, IReadOnlyList<string> outputs, IReadOnlyList<string> warnings, string message)
    {
        record.Succeed(outputs, warnings, message);
        _index.Save(record.Snapshot());
    }

    public void Fail(JobRecord record, string error)
    {
        record.Fail(error);
        _index.Save(record.Snapshot());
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
}
