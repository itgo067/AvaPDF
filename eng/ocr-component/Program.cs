using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AvaPDF.Ocr.PaddleSharp;

// 产出可选 OCR 组件压缩包：原生库 + PP-OCRv5 模型 + 带 SHA-256 的清单。
// 用法：OcrComponentPack <输出目录> [win-x64|linux-x64]
// 应用只下载这个包，不把它编进安装包（解压后约 340 MB / Linux 约 620 MB）。

var skipArchive = args.Contains("--skip-archive");
var positional = args.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToArray();
var outputDirectory = Path.GetFullPath(positional.Length > 0 ? positional[0] : "artifacts/ocr");
var runtime = positional.Length > 1 ? positional[1] : PdfOcrComponent.Runtime;
if (!PdfOcrComponent.IsPublishedRuntime(runtime))
{
    Console.Error.WriteLine($"不支持的运行时：{runtime}。可选 win-x64 或 linux-x64。");
    return 1;
}

var staging = Path.Combine(outputDirectory, "component");
if (Directory.Exists(staging))
{
    Directory.Delete(staging, recursive: true);
}

Directory.CreateDirectory(staging);

// PaddleInferenceLibLoader 会预加载这些依赖；onnxruntime 与 paddle2onnx 在 paddle_inference_c
// 的导入表里，缺了它们主库就加载不了。文件名按运行时不同。
string[] natives = runtime switch
{
    "win-x64" =>
    [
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
    ],
    _ =>
    [
        "libpaddle_inference_c.so",
        "libmklml_intel.so",
        "libiomp5.so",
        "libdnnl.so.3",
        "libphi.so",
        "libphi_core.so",
        "libcommon.so",
        "libonnxruntime.so.1.11.1",
        "libonnxruntime.so",
        "libpaddle2onnx.so.1.0.0rc2",
        "libpaddle2onnx.so",
        "libOpenCvSharpExtern.so"
    ]
};

var nativeTarget = Path.Combine(staging, "native");
Directory.CreateDirectory(nativeTarget);
foreach (var native in natives)
{
    var source = Path.Combine(AppContext.BaseDirectory, native);
    if (!File.Exists(source))
    {
        Console.Error.WriteLine($"缺少原生库 {native}；请用带 -r {runtime} 的发布输出运行本工具。");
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
    ["runtime"] = runtime,
    ["files"] = files
};
File.WriteAllText(
    Path.Combine(staging, PdfOcrComponent.ManifestFileName),
    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

Console.WriteLine($"运行时：{runtime}");
Console.WriteLine($"组件目录：{staging}");
Console.WriteLine($"文件数量：{files.Count}");

if (skipArchive)
{
    // 容器构建只想要目录，不需要再打一份 180 MB 的 zip。
    return 0;
}

Directory.CreateDirectory(outputDirectory);
var archivePath = Path.Combine(outputDirectory, PdfOcrComponent.ArchiveFileNameFor(runtime));
if (File.Exists(archivePath))
{
    File.Delete(archivePath);
}

ZipFile.CreateFromDirectory(staging, archivePath, CompressionLevel.SmallestSize, includeBaseDirectory: false);

var archive = new FileInfo(archivePath);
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
