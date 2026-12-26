using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace AvaPDF.Desktop.Services;

/// <summary>
/// Keeps AvaPDF to one process per installation and signed-in user.
/// <para>
/// AvaPDF 常驻托盘，窗口关闭后进程仍在，此前每启动一次就多一个窗口和一枚托盘图标。
/// 现在第一个进程持有命名互斥量，并在命名管道上等待；后续启动把命令行交给它，
/// 由它把窗口提到前台并加载文件/工具参数，自己立刻退出。
/// </para>
/// <para>
/// 互斥量与管道名由安装目录派生，因此绿色版与安装版、开发构建与已安装版本互不干扰。
/// </para>
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string NameRoot = "AvaPDF.Desktop";
    private const byte HandoverAck = 1;
    private const int StartupAttempts = 20;
    private const int HandoverRetryDelayMs = 150;
    private const int HandoverConnectTimeoutMs = 300;
    private const int MaxArgumentCount = 4096;
    private const int MaxArgumentLength = 1 << 20;

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<string[]> _pending = [];
    private Action<IReadOnlyList<string>>? _handler;
    private NamedPipeServerStream? _server;
    private Task? _listener;
    private bool _disposed;

    private SingleInstanceService(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>
    /// Returns the instance lock for this process, or <c>null</c> when the command line was handed
    /// to an instance that is already running and this process should exit.
    /// </summary>
    public static SingleInstanceService? StartUp(IReadOnlyList<string> arguments)
    {
        var id = InstanceIdFor(AppContext.BaseDirectory);
        var mutexName = $"{NameRoot}.{id}";
        var pipeName = $"{NameRoot}.pipe.{id}";
        for (var attempt = 0; attempt < StartupAttempts; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(HandoverRetryDelayMs);
            }

            var mutex = new Mutex(initiallyOwned: false, mutexName);
            if (!TryTakeOwnership(mutex))
            {
                // 互斥量已被占用：把命令行交给正在运行的实例。它可能还在启动或正在退出，
                // 所以握手失败时不会立刻放弃，而是等下一轮重新抢锁。
                mutex.Dispose();
                if (TryHandOver(arguments, pipeName))
                {
                    return null;
                }

                continue;
            }

            var service = new SingleInstanceService(mutex, pipeName);
            service.StartListening();
            return service;
        }

        Trace.TraceWarning("AvaPDF 已有实例在运行，但命令行没能交接过去；本次启动已放弃。");
        return null;
    }

    /// <summary>
    /// Receives the command lines of later launches. Arguments that arrive before the handler is
    /// registered (窗口还在初始化) are queued instead of dropped.
    /// </summary>
    public void HandleArguments(Action<IReadOnlyList<string>> handler)
    {
        lock (_gate)
        {
            _handler = handler;
            foreach (var pending in _pending)
            {
                handler(pending);
            }

            _pending.Clear();
        }
    }

    /// <summary>
    /// Stable identifier for an installation directory. Deriving the mutex and pipe names from it
    /// lets two different copies of the app (绿色版与安装版) run side by side.
    /// </summary>
    public static string InstanceIdFor(string directory)
    {
        var normalized = Path.GetFullPath(directory);
        var trimmed = normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length > 0)
        {
            normalized = trimmed;
        }

        if (OperatingSystem.IsWindows())
        {
            normalized = normalized.ToUpperInvariant();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        lock (_gate)
        {
            _server?.Dispose();
            _server = null;
        }

        try
        {
            _listener?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // 监听循环自己会吞掉单次握手失败；这里只是尽量等它停下。
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 从非持有线程释放会抛出；进程退出时系统会释放锁，无需补救。
        }

        _mutex.Dispose();
    }

    private static bool TryTakeOwnership(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // 上一次进程被强杀或崩溃，锁已经没人持有，可以直接接管。
            return true;
        }
    }

    private static bool TryHandOver(IReadOnlyList<string> arguments, string pipeName)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(HandoverConnectTimeoutMs);
            WriteArguments(client, arguments);
            client.Flush();
            return client.ReadByte() == HandoverAck;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static void WriteArguments(Stream stream, IReadOnlyList<string> arguments)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(arguments.Count);
        foreach (var argument in arguments)
        {
            var bytes = Encoding.UTF8.GetBytes(argument);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        writer.Flush();
    }

    private static string[]? ReadArguments(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxArgumentCount)
        {
            return null;
        }

        var arguments = new string[count];
        for (var index = 0; index < count; index++)
        {
            var length = reader.ReadInt32();
            if (length is < 0 or > MaxArgumentLength)
            {
                return null;
            }

            var buffer = reader.ReadBytes(length);
            if (buffer.Length != length)
            {
                return null;
            }

            arguments[index] = Encoding.UTF8.GetString(buffer);
        }

        return arguments;
    }

    private void StartListening() => _listener = Task.Run(() => ListenAsync(_stop.Token));

    private async Task ListenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServer();
                lock (_gate)
                {
                    _server = server;
                }

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                var arguments = ReadArguments(server);
                server.WriteByte(HandoverAck);
                server.Flush();
                if (arguments is not null)
                {
                    Dispatch(arguments);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                // 管道被占用或对方读一半就断开（例如它自己正在退出）：停一下再等下一次启动，
                // 不能空转，也不要因为一次失败就丢掉整个监听。
                if (token.WaitHandle.WaitOne(HandoverRetryDelayMs))
                {
                    break;
                }
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_server, server))
                    {
                        _server = null;
                    }
                }

                server?.Dispose();
            }
        }
    }

    private NamedPipeServerStream CreateServer()
    {
        var options = PipeOptions.Asynchronous;
        if (OperatingSystem.IsWindows())
        {
            options |= PipeOptions.CurrentUserOnly;
        }

        return new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            options);
    }

    private void Dispatch(string[] arguments)
    {
        lock (_gate)
        {
            if (_handler is null)
            {
                _pending.Add(arguments);
                return;
            }

            _handler(arguments);
        }
    }
}
