using System.Runtime.InteropServices;
using AvaPDF.Application.Abstractions;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>
/// Points the loader at the downloaded native folder. Windows resolves dependencies through the
/// DLL search path; Linux resolves them per <c>dlopen</c>, so there we preload each library by its
/// full path (and still export <c>LD_LIBRARY_PATH</c> for child processes and for libraries that
/// insist on loading by name).
/// </summary>
internal static class PaddleNativeEnvironment
{
    private static readonly object Gate = new();
    private static string? _prepared;

    public static void Prepare(string nativeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeDirectory);
        lock (Gate)
        {
            if (string.Equals(_prepared, nativeDirectory, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!Directory.Exists(nativeDirectory))
            {
                throw new PdfOcrUnavailableException($"OCR 原生库目录不存在：{nativeDirectory}。");
            }

            if (OperatingSystem.IsWindows())
            {
                if (!SetDllDirectory(nativeDirectory))
                {
                    throw new PdfOcrUnavailableException(
                        $"无法把 OCR 原生库目录加入搜索路径（错误码 {Marshal.GetLastWin32Error()}）。");
                }

                Prepend("PATH", nativeDirectory);
            }
            else if (OperatingSystem.IsLinux())
            {
                PreloadLinux(nativeDirectory);
                Prepend("LD_LIBRARY_PATH", nativeDirectory);
            }
            else
            {
                throw new PdfOcrUnavailableException(
                    $"当前平台的 OCR 组件尚未提供（{PdfOcrComponent.Runtime}），扫描件页已跳过。");
            }

            _prepared = nativeDirectory;
        }
    }

    /// <summary>Dependencies first, main library last: glibc matches later loads by soname.</summary>
    private static void PreloadLinux(string directory)
    {
        string[] libraries =
        [
            "libgomp.so.1",
            "libiomp5.so",
            "libmklml_intel.so",
            "libdnnl.so.3",
            "libonnxruntime.so.1.11.1",
            "libpaddle2onnx.so.1.0.0rc2",
            "libpaddle_inference_c.so",
            "libOpenCvSharpExtern.so"
        ];

        foreach (var library in libraries)
        {
            var path = Path.Combine(directory, library);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                NativeLibrary.Load(path);
            }
            catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException)
            {
                // 系统缺依赖时留给真正调用去报错，这里不掩盖真正的原因。
            }
        }
    }

    private static void Prepend(string variable, string directory)
    {
        var current = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(
            variable,
            string.IsNullOrEmpty(current) ? directory : directory + Path.PathSeparator + current);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string lpPathName);
}
