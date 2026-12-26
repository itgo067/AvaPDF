using AvaPDF.Desktop.Services;
using Xunit;

namespace AvaPDF.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void Instance_id_depends_on_the_install_directory_only()
    {
        var directory = Directory.CreateTempSubdirectory();
        var other = Directory.CreateTempSubdirectory();
        try
        {
            var first = SingleInstanceService.InstanceIdFor(directory.FullName);
            var again = SingleInstanceService.InstanceIdFor(
                directory.FullName + Path.DirectorySeparatorChar);
            var sibling = SingleInstanceService.InstanceIdFor(other.FullName);

            Assert.Equal(first, again);
            Assert.NotEqual(first, sibling);
            Assert.Equal(16, first.Length);
        }
        finally
        {
            directory.Delete(true);
            other.Delete(true);
        }
    }

    [Fact]
    public void Second_launch_hands_its_command_line_to_the_running_instance()
    {
        // 主实例必须在本线程拿锁：Windows 的互斥量归线程所有，释放也得回到同一线程。
        using var primary = SingleInstanceService.StartUp([]);
        Assert.NotNull(primary);

        var received = new ManualResetEventSlim(false);
        IReadOnlyList<string>? arguments = null;
        primary!.HandleArguments(forwarded =>
        {
            arguments = forwarded;
            received.Set();
        });

        var expected = new[] { "--tool", "optimize", "C:/输入 文件.pdf" };
        SingleInstanceService? second = null;
        var thread = new Thread(() => second = SingleInstanceService.StartUp(expected));
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "第二次启动没有在超时前结束");

        Assert.Null(second);
        Assert.True(received.Wait(TimeSpan.FromSeconds(5)), "主实例没有收到交接的命令行");
        Assert.Equal(expected, arguments);
    }
}
