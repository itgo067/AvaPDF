using AvaPDF.Domain;
using AvaPDF.Web;
using AvaPDF.Web.Jobs;
using AvaPDF.Web.Storage;
using Xunit;

namespace AvaPDF.Tests;

/// <summary>
/// Refreshing the page used to be harmless but pointless: the job kept running on the server while
/// the browser lost every way to reach it. These tests pin the recovery data: finished results
/// survive a restart, and work that was running is re-queued when its inputs are still on disk -
/// otherwise it is reported as interrupted instead of silently vanishing.
/// </summary>
public sealed class WebJobStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"avapdf-jobs-{Guid.NewGuid():N}");
    private readonly LocalFileStore _store;

    public WebJobStoreTests()
    {
        Directory.CreateDirectory(_root);
        _store = new LocalFileStore(new WebOptions { RootDirectory = _root });
    }

    [Fact]
    public async Task Finished_job_survives_a_restart()
    {
        var jobId = await CreateAndFinishAsync();

        var restarted = new JobRegistry(_store);
        var record = restarted.Get(jobId);

        Assert.NotNull(record);
        var snapshot = record!.Snapshot();
        Assert.Equal(JobStatus.Succeeded, snapshot.Status);
        Assert.Equal("完成", snapshot.Message);
        Assert.Contains("result.txt", snapshot.Outputs);
        Assert.Contains(restarted.Recent(5), recent => recent.Id == snapshot.Id);
        Assert.Empty(restarted.TakeResumable());
    }

    [Fact]
    public async Task Running_job_is_requeued_when_its_uploads_still_exist()
    {
        var (jobId, _) = await CreateAndStartAsync();

        var restarted = new JobRegistry(_store);

        var ticket = Assert.Single(restarted.TakeResumable());
        Assert.Equal(jobId, ticket.Id);
        Assert.Equal(PdfOperationKind.ExtractText, ticket.Kind);
        Assert.Equal("1-3", ticket.Parameters.PageRanges);
        Assert.Equal(JobStatus.Queued, restarted.Get(jobId)!.Snapshot().Status);
        Assert.Empty(restarted.TakeResumable());
    }

    [Fact]
    public async Task Running_job_is_interrupted_when_its_uploads_are_gone()
    {
        var (jobId, _) = await CreateAndStartAsync();
        File.Delete(_storedUpload!.Path);

        var restarted = new JobRegistry(_store);

        Assert.Empty(restarted.TakeResumable());
        var snapshot = restarted.Get(jobId)!.Snapshot();
        Assert.Equal(JobStatus.Interrupted, snapshot.Status);
        Assert.Contains("中断", snapshot.Message);
    }

    [Fact]
    public async Task Pruning_drops_jobs_whose_folder_is_gone()
    {
        var jobId = await CreateAndFinishAsync();
        Directory.Delete(Path.Combine(_store.JobsRoot, jobId), recursive: true);

        new JobRegistry(_store).PruneMissing();

        var restarted = new JobRegistry(_store);
        Assert.Null(restarted.Get(jobId));
        Assert.Empty(restarted.Recent(5));
    }

    private StoredUpload? _storedUpload;

    private async Task<string> CreateAndFinishAsync()
    {
        var registry = new JobRegistry(_store);
        var record = registry.Create(PdfOperationKind.Merge, [await StoreAsync("in.pdf")], new JobParameters());
        registry.Start(record);
        await File.WriteAllTextAsync(Path.Combine(record.Directory, "result.txt"), "ok");
        registry.Succeed(record, [Path.Combine(record.Directory, "result.txt")], [], "完成");
        return record.Id;
    }

    private async Task<(string JobId, JobParameters Parameters)> CreateAndStartAsync()
    {
        var registry = new JobRegistry(_store);
        var upload = await StoreAsync("in.pdf");
        _storedUpload = upload;
        var parameters = new JobParameters { PageRanges = "1-3" };
        var record = registry.Create(PdfOperationKind.ExtractText, [upload], parameters);
        registry.Start(record);
        registry.Progress(record, 40, "正在识别");
        return (record.Id, parameters);
    }

    private async Task<StoredUpload> StoreAsync(string name)
    {
        await using var content = new MemoryStream([1, 2, 3]);
        return await _store.SaveAsync(name, content, CancellationToken.None);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
