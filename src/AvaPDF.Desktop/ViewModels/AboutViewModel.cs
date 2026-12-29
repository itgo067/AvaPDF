namespace AvaPDF.Desktop.ViewModels;

public sealed class AboutViewModel
{
    private readonly bool _isPackaged;

    public AboutViewModel()
        : this(AppInfo.IsPackaged)
    {
    }

    public AboutViewModel(bool isPackaged) => _isPackaged = isPackaged;

    public string Version => AppInfo.Version;

    public string CommitHash => AppInfo.ShortCommitHash;

    public bool HasCommitHash => !string.IsNullOrWhiteSpace(CommitHash);

    /// <summary>Store builds do not expose the GitHub repository link.</summary>
    public bool ShowGitHubLink => !_isPackaged;
}
