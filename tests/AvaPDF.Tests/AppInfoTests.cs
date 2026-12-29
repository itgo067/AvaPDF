using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using Xunit;

namespace AvaPDF.Tests;

public sealed class AppInfoTests
{
    [Fact]
    public void About_uses_the_minver_assembly_informational_version_when_unpackaged()
    {
        var about = new AboutViewModel();

        Assert.False(AppInfo.IsPackaged);
        Assert.False(string.IsNullOrWhiteSpace(AppInfo.Version));
        Assert.Matches(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$", AppInfo.Version);
        Assert.Equal(AppInfo.Version, about.Version);
        Assert.True(about.ShowGitHubLink);
        Assert.False(new AboutViewModel(isPackaged: true).ShowGitHubLink);
        Assert.Equal("https://github.com/itgo067/AvaPDF", AppInfo.GitHubUrl);
    }

    [Theory]
    [InlineData("601999B8E85C4.AvaPDF_1.0.0.0_x64__055b6xsmyftf0", "1.0.0.0")]
    [InlineData("Example.App_12.34.56.0_neutral__publisher", "12.34.56.0")]
    public void Parses_the_package_version_from_a_package_full_name(string packageFullName, string expected)
    {
        Assert.Equal(expected, AppInfo.ParsePackageVersionFromFullName(packageFullName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NoSeparators")]
    [InlineData("Example.App_notaversion_x64__publisher")]
    [InlineData("Example.App_1.2.3_x64__publisher")]
    public void Rejects_invalid_package_full_names(string? packageFullName)
    {
        Assert.Null(AppInfo.ParsePackageVersionFromFullName(packageFullName));
    }

    [Theory]
    [InlineData("1.0.0.0", "1.0.0.0")]
    [InlineData(" 1.2.3.4\r\n", "1.2.3.4")]
    [InlineData("1.2.3", null)]
    [InlineData("1.2.3.x", null)]
    public void Normalizes_store_version_marker(string? value, string? expected)
    {
        Assert.Equal(expected, AppInfo.NormalizeVersion(value));
    }
}
