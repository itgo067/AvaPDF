using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace AvaPDF.Desktop;

public static class AppInfo
{
    public const string GitHubUrl = "https://github.com/itgo067/AvaPDF";
    private const string StoreVersionFileName = "store-version.txt";
    private const int ErrorInsufficientBuffer = 122;
    private static readonly string InformationalVersion =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";
    private static readonly Lazy<string?> PackagedVersion = new(ReadPackagedVersion);

    /// <summary>
    /// MSIX / Store builds display the package version, so About matches the version shown in
    /// Windows and Partner Center. Unpackaged builds keep MinVer's version.
    /// </summary>
    public static string Version => PackagedVersion.Value ?? InformationalVersion.Split('+')[0];

    /// <summary>True when running from the MSIX / Store package layout.</summary>
    public static bool IsPackaged => PackagedVersion.Value is not null;

    public static string CommitHash
    {
        get
        {
            var separator = InformationalVersion.IndexOf('+');
            return separator >= 0 && separator < InformationalVersion.Length - 1
                ? InformationalVersion[(separator + 1)..]
                : string.Empty;
        }
    }

    public static string ShortCommitHash => CommitHash.Length > 7 ? CommitHash[..7] : CommitHash;

    /// <summary>
    /// Parses the four-part version from a package full name such as
    /// <c>601999B8E85C4.AvaPDF_1.0.0.0_x64__055b6xsmyftf0</c>.
    /// </summary>
    public static string? ParsePackageVersionFromFullName(string? packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageFullName))
        {
            return null;
        }

        var firstSeparator = packageFullName.IndexOf('_');
        if (firstSeparator < 0)
        {
            return null;
        }
        var secondSeparator = packageFullName.IndexOf('_', firstSeparator + 1);
        if (secondSeparator <= firstSeparator + 1)
        {
            return null;
        }

        var versionText = packageFullName.Substring(firstSeparator + 1, secondSeparator - firstSeparator - 1);
        return NormalizeVersion(versionText);
    }

    /// <summary>Returns the normalized four-part package version, or null when the text is invalid.</summary>
    public static string? NormalizeVersion(string? versionText)
    {
        if (string.IsNullOrWhiteSpace(versionText))
        {
            return null;
        }

        var parts = versionText.Trim().Split('.');
        if (parts.Length != 4 || parts.Any(part => !int.TryParse(part, out var number) || number < 0 || number > 65535))
        {
            return null;
        }

        var version = System.Version.Parse(versionText.Trim());
        return version.Major + "." + version.Minor + "." + version.Build + "." + version.Revision;
    }

    private static string? ReadPackagedVersion()
    {
        // The MSIX package carries this marker so loose-registered/directly-launched copies also
        // take the Store version path (GetCurrentPackageFullName is unavailable in that case).
        var storeVersion = ReadStoreVersionMarker();
        if (storeVersion is not null)
        {
            return storeVersion;
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var length = 0u;
            var result = GetCurrentPackageFullName(ref length, null);
            if (result != ErrorInsufficientBuffer || length == 0)
            {
                return null;
            }

            var builder = new StringBuilder((int)length);
            result = GetCurrentPackageFullName(ref length, builder);
            return result == 0 ? ParsePackageVersionFromFullName(builder.ToString()) : null;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? ReadStoreVersionMarker()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, StoreVersionFileName);
            return File.Exists(path) ? NormalizeVersion(File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);
}
