using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AvaPDF.Ocr.PaddleSharp;

// 产出可选 OCR 组件压缩包：原生库 + PP-OCRv5 模型 + 带 SHA-256 的清单。
// 应用只下载这个包，不把它编进安装包（约 320 MB）。

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("OCR 组件目前只提供 win-x64 版本。");
    return 1;
}

var outputDirectory = Path.GetFullPath(args.Length > 0 ? args[0] : "artifacts/ocr");
var staging = Path.Combine(outputDirectory, "component");
if (Directory.Exists(staging))
{
    Directory.Delete(staging, recursive: true);
}

Directory.CreateDirectory(staging);

// PaddleInferenceLibLoader 会预加载这些依赖；onnxruntime 与 paddle2onnx 在 paddle_inference_c
// 的导入表里，缺了它们主库就加载不了。
var natives = new[]
{
    "paddle_inference_c.dll",
    "mklml.dll",
    "mkldnn.dll",
    "phi.dll",
    "common.dll",
    "libiomp5md.dll",
    "onnxruntime.dll",
    "onnxruntime_providers_shared.dll",
    "paddle2onnx.dll",
    "OpenCvSharpExtern.dll"
};

var nativeTarget = Path.Combine(staging, "native");
Directory.CreateDirectory(nativeTarget);
foreach (var native in natives)
{
    var source = Path.Combine(AppContext.BaseDirectory, native);
    if (!File.Exists(source))
    {
        Console.Error.WriteLine($"缺少原生库 {native}；请用带 -r win-x64 的发布输出运行本工具。");
        return 1;
    }

    File.Copy(source, Path.Combine(nativeTarget, native));
}

// 与 PaddleSharp 的 LocalFullModels.ChineseV5 完全相同的模型组合：V5 检测 + V5 中文识别 + V2 方向分类。
DumpModel("Sdcb.PaddleOCR.Models.LocalV5", "mobile_zh_det.inference.json", "models/det/inference.json");
DumpModel("Sdcb.PaddleOCR.Models.LocalV5", "mobile_zh_det.inference.pdiparams", "models/det/inference.pdiparams");
DumpModel("Sdcb.PaddleOCR.Models.LocalV5", "mobile_zh_rec.inference.json", "models/rec/inference.json");
DumpModel("Sdcb.PaddleOCR.Models.LocalV5", "mobile_zh_rec.inference.pdiparams", "models/rec/inference.pdiparams");
DumpModel("Sdcb.PaddleOCR.Models.LocalV5", "mobile_zh_rec.inference.yml", "models/rec/inference.yml");
DumpModel("Sdcb.PaddleOCR.Models.Local", "ch_ppocr_mobile_v2._0_cls.inference.pdmodel", "models/cls/inference.pdmodel");
DumpModel("Sdcb.PaddleOCR.Models.Local", "ch_ppocr_mobile_v2._0_cls.inference.pdiparams", "models/cls/inference.pdiparams");

var files = Directory
    .EnumerateFiles(staging, "*", SearchOption.AllDirectories)
    .OrderBy(path => path, StringComparer.Ordinal)
    .ToDictionary(
        path => Path.GetRelativePath(staging, path).Replace('\\', '/'),
        ComputeHash,
        StringComparer.Ordinal);

var manifest = new Dictionary<string, object>
{
    ["component"] = "ocr",
    ["version"] = PdfOcrComponent.Version,
    ["runtime"] = PdfOcrComponent.Runtime,
    ["files"] = files
};
File.WriteAllText(
    Path.Combine(staging, PdfOcrComponent.ManifestFileName),
    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

Directory.CreateDirectory(outputDirectory);
var archivePath = Path.Combine(outputDirectory, PdfOcrComponent.ArchiveFileName);
if (File.Exists(archivePath))
{
    File.Delete(archivePath);
}

ZipFile.CreateFromDirectory(staging, archivePath, CompressionLevel.SmallestSize, includeBaseDirectory: false);

var archive = new FileInfo(archivePath);
Console.WriteLine($"组件目录：{staging}");
Console.WriteLine($"文件数量：{files.Count}");
Console.WriteLine($"压缩包：{archive.FullName}");
Console.WriteLine($"体积：{archive.Length / (1024.0 * 1024.0):F1} MB");
Console.WriteLine($"SHA-256：{HashToString(archivePath)}");
return 0;

void DumpModel(string assemblyName, string resourceSuffix, string target)
{
    var assembly = Assembly.Load(new AssemblyName(assemblyName));
    var resource = assembly
        .GetManifestResourceNames()
        .SingleOrDefault(name => name.EndsWith(resourceSuffix, StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"在 {assemblyName} 里找不到模型资源 {resourceSuffix}。");
    var destination = Path.Combine(staging, target);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    using var source = assembly.GetManifestResourceStream(resource)!;
    using var output = File.Create(destination);
    source.CopyTo(output);
}

static string ComputeHash(string path) => HashToString(path);

static string HashToString(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexStringLower(SHA256.HashData(stream));
}
