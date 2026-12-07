using AvaPDF.Converters.OfficeIMO;
using AvaPDF.Domain;
using AvaPDF.Images.Skia;
using AvaPDF.Ocr.PaddleSharp;
using AvaPDF.Pdf.OfficeIMO;
using AvaPDF.Signing.OfficeIMO;
using AvaPDF.Web;
using AvaPDF.Web.Components;
using AvaPDF.Web.Jobs;
using AvaPDF.Web.Storage;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var web = new WebOptions();
builder.Configuration.GetSection("AvaPDF").Bind(web);
if (builder.Configuration["AvaPDF:RootDirectory"] is { Length: > 0 } root)
{
    web.RootDirectory = root;
}

// 统一用绝对路径：下载端点与 OCR 组件目录都依赖它。
web.RootDirectory = Path.GetFullPath(web.RootDirectory);
builder.Services.AddSingleton(web);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();

// 应用层与 PDF/图片适配层沿用桌面版，Web 只负责搬运字节与调度任务。
builder.Services.AddOfficeImoPdf();
builder.Services.AddOfficeImoDocumentConverters();
builder.Services.AddSkiaPdfImages();
builder.Services.AddX509PdfSigning();

// OCR 运行时直接以目录形式提供（容器里拷进去或挂卷），没有下载、没有 zip 解包：
// 目录结构就是 <root>/v1/{native,models,manifest.json}，host 只要告诉我们去哪找。
var ocrRoot = builder.Configuration["AvaPDF:OcrRootDirectory"];
ocrRoot = string.IsNullOrWhiteSpace(ocrRoot)
    ? Path.Combine(web.RootDirectory, "ocr")
    : Path.GetFullPath(ocrRoot);
builder.Services.AddPaddleSharpPdfOcr(options =>
{
    options.RootDirectory = ocrRoot;
    options.DownloadUrl = string.Empty;
});

builder.Services.AddSingleton<LocalFileStore>();
builder.Services.AddSingleton<JobRegistry>();
builder.Services.AddSingleton<JobQueue>();
builder.Services.AddSingleton<JobRequestFactory>();

// 启动顺序有意义：OCR 预热与“上次未完成任务的重新排队”都要先于 worker 读队列。
builder.Services.AddHostedService<OcrWarmupService>();
builder.Services.AddHostedService<JobResumeService>();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<CleanupService>();

// 请求体上限按“一次上传最多几个文件 × 单文件上限”给，单文件限制在读取时逐个判断。
builder.Services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = web.MaxRequestBytes);

var app = builder.Build();

// MapStaticAssets 会给带指纹的静态资源加长缓存并返回预压缩副本；UseStaticFiles 不做这些。
app.MapStaticAssets();
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.MapGet("/healthz", () => Results.Text("ok"));

// 上传：multipart 边读边写，不经过表单缓冲，也不把文件读进内存。
app.MapPost("/api/uploads", async (HttpRequest request, LocalFileStore store, WebOptions options, CancellationToken cancellationToken) =>
{
    if (!request.HasFormContentType
        || !MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
        || string.IsNullOrWhiteSpace(mediaType.Boundary.Value))
    {
        return Results.BadRequest(new { error = "需要 multipart/form-data 上传。" });
    }

    var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value!;
    var reader = new MultipartReader(boundary, request.Body);
    var files = new List<UploadedFileDto>();
    long total = 0;
    while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
    {
        if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
            || !disposition.IsFileDisposition())
        {
            continue;
        }

        if (files.Count >= options.MaxFilesPerUpload)
        {
            return Results.BadRequest(new { error = $"一次最多 {options.MaxFilesPerUpload} 个文件。" });
        }

        var name = disposition.FileName.Value ?? "upload";
        try
        {
            var stored = await store.SaveAsync(
                name,
                new LimitedReadStream(section.Body, options.MaxUploadBytes),
                cancellationToken);
            total += stored.Length;
            if (total > options.MaxRequestBytes)
            {
                return Results.BadRequest(new { error = "本次上传总大小超过限制。" });
            }

            files.Add(new UploadedFileDto(stored.Id, stored.Name, stored.Length));
        }
        catch (UploadTooLargeException exception)
        {
            return Results.BadRequest(new { error = $"{name}：{exception.Message}" });
        }
    }

    return files.Count == 0
        ? Results.BadRequest(new { error = "没有收到文件。" })
        : Results.Ok(new UploadResultDto(files));
});

// 入队：UI 和脚本客户端走同一条路径，方便用 curl 冒烟测试。队列满时立刻回答 503，而不是挂起请求。
app.MapPost("/api/jobs", (CreateJobDto body, LocalFileStore store, JobRegistry registry, JobQueue queue) =>
{
    if (!Enum.TryParse<PdfOperationKind>(body.Kind, ignoreCase: true, out var kind))
    {
        return Results.BadRequest(new { error = $"不支持的操作：{body.Kind}。" });
    }

    var uploads = new List<StoredUpload>(body.UploadIds.Count);
    foreach (var id in body.UploadIds)
    {
        var upload = store.Find(id);
        if (upload is null)
        {
            return Results.BadRequest(new { error = $"找不到上传：{id}。" });
        }

        uploads.Add(upload);
    }

    if (uploads.Count == 0)
    {
        return Results.BadRequest(new { error = "至少要一个文件。" });
    }

    var parameters = body.Parameters ?? new JobParameters();
    var jobId = Guid.NewGuid().ToString("N");
    // 先落记录再入队：worker 可能立刻取走 ticket，那时必须已经能查到它。
    var record = registry.Create(kind, uploads, parameters, jobId);
    if (!queue.TryEnqueue(new JobTicket(jobId, kind, uploads, parameters)))
    {
        registry.Fail(record, "队列已满，请稍后再试。");
        return Results.Json(
            new { error = "队列已满，请稍后再试。", jobId },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Ok(record.Snapshot());
});

app.MapGet("/api/jobs/{id}", (string id, JobRegistry registry) =>
{
    var record = registry.Get(id);
    return record is null ? Results.NotFound() : Results.Ok(record.Snapshot());
});

// 结果按文件名下载：不依赖注册表，也不依赖文件顺序；只要 job 目录里还有这个文件就能取。
app.MapGet("/api/jobs/{id}/files/{name}", (string id, string name, LocalFileStore store) =>
{
    if (!Guid.TryParseExact(id, "N", out _) || name != Path.GetFileName(name))
    {
        return Results.NotFound();
    }

    var path = Path.Combine(store.JobsRoot, id, name);
    return File.Exists(path)
        ? Results.File(path, "application/octet-stream", name)
        : Results.NotFound();
});

// 一次任务有多个结果时打包下载：流式写 zip，不把结果读进内存。
app.MapGet("/api/jobs/{id}/download.zip", (string id, LocalFileStore store, HttpContext context) =>
{
    if (!Guid.TryParseExact(id, "N", out _))
    {
        return Results.NotFound();
    }

    var directory = Path.Combine(store.JobsRoot, id);
    if (!Directory.Exists(directory))
    {
        return Results.NotFound();
    }

    var files = Directory.EnumerateFiles(directory)
        .OrderBy(path => path, StringComparer.Ordinal)
        .ToArray();
    if (files.Length == 0)
    {
        return Results.NotFound();
    }

    // ZipArchive 在写入条目描述符时用的是同步写；Kestrel 默认禁用，只针对这个端点放开。
    context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpBodyControlFeature>()!.AllowSynchronousIO = true;

    return Results.Stream(
        async output =>
        {
            using var archive = new System.IO.Compression.ZipArchive(
                output,
                System.IO.Compression.ZipArchiveMode.Create,
                leaveOpen: true);
            foreach (var file in files)
            {
                var entry = archive.CreateEntry(Path.GetFileName(file), System.IO.Compression.CompressionLevel.Fastest);
                await using var source = File.OpenRead(file);
                await using var target = entry.Open();
                await source.CopyToAsync(target);
            }
        },
        "application/zip",
        $"{id}-results.zip");
});

app.Run();

internal sealed record UploadedFileDto(string Id, string Name, long Length);

internal sealed record UploadResultDto(IReadOnlyList<UploadedFileDto> Files);

internal sealed record CreateJobDto(string Kind, IReadOnlyList<string> UploadIds, JobParameters? Parameters);
