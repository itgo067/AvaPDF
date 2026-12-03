using System.Runtime.InteropServices;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>
/// Points the Windows loader at the downloaded native folder. PaddleInference and OpenCvSharp both
/// resolve their DLLs by name, so the folder has to be on the search path before the first call.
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

            if (!OperatingSystem.IsWindows())
            {
                throw new Application.Abstractions.PdfOcrUnavailableException(
                    "当前平台的 OCR 组件尚未提供，扫描件页已跳过。");
            }

            if (!Directory.Exists(nativeDirectory))
            {
                throw new Application.Abstractions.PdfOcrUnavailableException(
                    $"OCR 原生库目录不存在：{nativeDirectory}。");
            }

            if (!SetDllDirectory(nativeDirectory))
            {
                throw new Application.Abstractions.PdfOcrUnavailableException(
                    $"无法把 OCR 原生库目录加入搜索路径（错误码 {Marshal.GetLastWin32Error()}）。");
            }

            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            Environment.SetEnvironmentVariable("PATH", nativeDirectory + Path.PathSeparator + path);
            _prepared = nativeDirectory;
        }
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string lpPathName);
}
