namespace AvaPDF.Web;

/// <summary>Everything the host needs to know about where files live and how much it may do at once.</summary>
public sealed class WebOptions
{
    /// <summary>Base folder for uploads and job output; a Docker volume is mounted here.</summary>
    public string RootDirectory { get; set; } = "data";

    public int MaxUploadBytes { get; set; } = 200 * 1024 * 1024;

    public int MaxFilesPerUpload { get; set; } = 20;

    /// <summary>Total bytes a single upload request may carry (all files together).</summary>
    public long MaxRequestBytes { get; set; } = 512L * 1024 * 1024;

    /// <summary>How many PDF jobs run at the same time. OCR needs far fewer than plain page operations.</summary>
    public int MaxConcurrentJobs { get; set; } = 2;

    /// <summary>How many jobs may wait for a worker; beyond this the API answers busy.</summary>
    public int MaxQueuedJobs { get; set; } = 64;

    /// <summary>
    /// Load the OCR models at start-up instead of on the first scan. Measured on this repo: the
    /// warm-up costs ~9 s of CPU (and holds the models in memory), while it saves only ~1 s on the
    /// first scanned page, so it is off by default - turn it on when many small scans are expected.
    /// </summary>
    public bool WarmOcrOnStartup { get; set; }

    /// <summary>Uploads and finished jobs older than this are deleted by the cleanup service.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(2);

    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(15);
}
