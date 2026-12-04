using System.Collections.Concurrent;
using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>In-process job table. A single-instance deployment needs nothing more; swap for Redis when scaling out.</summary>
public sealed class JobRegistry(LocalFileStore store)
{
    private readonly ConcurrentDictionary<string, JobRecord> _jobs = new(StringComparer.Ordinal);

    public JobRecord Create(PdfOperationKind kind, IReadOnlyList<StoredUpload> files, JobParameters parameters)
    {
        var id = Guid.NewGuid().ToString("N");
        var record = new JobRecord(id, kind, files, parameters, store.CreateJobDirectory(id));
        _jobs[id] = record;
        return record;
    }

    public JobRecord? Get(string id) => _jobs.TryGetValue(id, out var record) ? record : null;
}
