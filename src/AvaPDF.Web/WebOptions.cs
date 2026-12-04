namespace AvaPDF.Web;

/// <summary>Everything the host needs to know about where files live and how much it may do at once.</summary>
public sealed class WebOptions
{
    /// <summary>Base folder for uploads and job output; a Docker volume is mounted here.</summary>
    public string RootDirectory { get; set; } = "data";

    public int MaxUploadBytes { get; set; } = 200 * 1024 * 1024;

    public int MaxFilesPerUpload { get; set; } = 20;

    /// <summary>How many PDF jobs run at the same time. OCR needs far fewer than plain page operations.</summary>
    public int MaxConcurrentJobs { get; set; } = 2;

    /// <summary>Uploads and finished jobs older than this are deleted by the cleanup service.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(2);

    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(15);
}
