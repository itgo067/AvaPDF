using MudBlazor.Services;
using AvaPDF.Domain;
using AvaPDF.Converters.OfficeIMO;
using AvaPDF.Images.Skia;
using AvaPDF.Ocr.PaddleSharp;
using AvaPDF.Pdf.OfficeIMO;
using AvaPDF.Web;
using AvaPDF.Web.Components;
using AvaPDF.Web.Jobs;
using AvaPDF.Signing.OfficeIMO;
using AvaPDF.Web.Storage;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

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
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<CleanupService>();

// Kestrel 默认 30 MB，上传 PDF 必须显式放宽；表单同一条限制也要跟着改。
builder.Services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = web.MaxUploadBytes);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = web.MaxUploadBytes);

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.MapGet("/healthz", () => Results.Text("ok"));

// 上传：流式落盘，不经过 Blazor 电路，也不把文件读进内存。
app.MapPost("/api/uploads", async (HttpRequest request, LocalFileStore store, WebOptions options, CancellationToken cancellationToken) =>
{
    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "需要 multipart/form-data 上传。" });
    }

    var form = await request.ReadFormAsync(cancellationToken);
    if (form.Files.Count == 0)
    {
        return Results.BadRequest(new { error = "没有收到文件。" });
    }

    if (form.Files.Count > options.MaxFilesPerUpload)
    {
        return Results.BadRequest(new { error = $"一次最多 {options.MaxFilesPerUpload} 个文件。" });
    }

    var files = new List<UploadedFileDto>(form.Files.Count);
    foreach (var file in form.Files)
    {
        if (file.Length > options.MaxUploadBytes)
        {
            return Results.BadRequest(new { error = $"{file.FileName} 超过 {options.MaxUploadBytes / (1024 * 1024)} MB 限制。" });
        }

        await using var content = file.OpenReadStream();
        var stored = await store.SaveAsync(file.FileName, content, cancellationToken);
        files.Add(new UploadedFileDto(stored.Id, stored.Name, stored.Length));
    }

    return Results.Ok(new UploadResultDto(files));
});

// 入队：UI 和脚本客户端走同一条路径，方便用 curl 冒烟测试。
app.MapPost("/api/jobs", async (CreateJobDto body, LocalFileStore store, JobRegistry registry, JobQueue queue, CancellationToken cancellationToken) =>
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
    var record = registry.Create(kind, uploads, parameters);
    await queue.EnqueueAsync(new JobTicket(record.Id, kind, uploads, parameters), cancellationToken);
    return Results.Ok(record.Snapshot());
});

app.MapGet("/api/jobs/{id}", (string id, JobRegistry registry) =>
{
    var record = registry.Get(id);
    return record is null ? Results.NotFound() : Results.Ok(record.Snapshot());
});

// 结果按索引下载：避免拼用户路径，也避免把文件字节穿过 SignalR。
app.MapGet("/api/jobs/{id}/files/{index:int}", (string id, int index, JobRegistry registry) =>
{
    var record = registry.Get(id);
    if (record is null)
    {
        return Results.NotFound();
    }

    var snapshot = record.Snapshot();
    if (index < 0 || index >= snapshot.Outputs.Count)
    {
        return Results.NotFound();
    }

    var name = snapshot.Outputs[index];
    var path = Path.Combine(record.Directory, name);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }

    return Results.File(path, "application/octet-stream", name);
});

app.Run();

internal sealed record UploadedFileDto(string Id, string Name, long Length);

internal sealed record UploadResultDto(IReadOnlyList<UploadedFileDto> Files);

internal sealed record CreateJobDto(string Kind, IReadOnlyList<string> UploadIds, JobParameters? Parameters);
