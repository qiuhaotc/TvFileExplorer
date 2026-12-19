namespace TvFileExplorer.Services;

/// <summary>
/// 应用在线检查升级与 APK 下载服务接口
/// </summary>
public interface IAppUpdateService
{
    /// <summary>获取当前已安装应用的语义化版本（不带 v 前缀，如 0.2.1）</summary>
    string GetCurrentVersion();

    /// <summary>获取当前已安装应用的版本标签（带 v 前缀，如 v0.2.1）</summary>
    string GetCurrentVersionTag();

    /// <summary>检查远端最新版本信息</summary>
    Task<AppUpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>下载最新版本的 APK 到 Download 目录</summary>
    Task<AppUpdateDownloadResult> DownloadLatestApkAsync(
        AppUpdateInfo updateInfo,
        IProgress<AppUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 远端版本信息
/// </summary>
public sealed class AppUpdateInfo
{
    public string CurrentVersion { get; init; } = "0.0.0";
    public string LatestVersion { get; init; } = "0.0.0";
    public string LatestTag { get; init; } = "v0.0.0";
    public string ReleaseName { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string AssetName { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public long AssetSize { get; init; }
    public string? ExpectedSha256 { get; init; }
    public string HtmlUrl { get; init; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; init; }
    public bool HasUpdate { get; init; }
}

/// <summary>
/// 检查更新结果
/// </summary>
public sealed class AppUpdateCheckResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public AppUpdateInfo? UpdateInfo { get; init; }

    public static AppUpdateCheckResult Ok(AppUpdateInfo info) =>
        new() { Success = true, UpdateInfo = info };

    public static AppUpdateCheckResult Fail(string message) =>
        new() { Success = false, ErrorMessage = message };
}

/// <summary>
/// 更新包下载进度
/// </summary>
public sealed class AppUpdateDownloadProgress
{
    public long BytesDownloaded { get; init; }
    public long TotalBytes { get; init; }
    public double Percentage => TotalBytes > 0
        ? Math.Clamp(BytesDownloaded * 100.0 / TotalBytes, 0, 100)
        : -1;
}

/// <summary>
/// 更新包下载结果
/// </summary>
public sealed class AppUpdateDownloadResult
{
    public bool Success { get; init; }
    public string? LocalFilePath { get; init; }
    public string? DisplayLocation { get; init; }
    public bool ReusedExistingFile { get; init; }
    public string? ErrorMessage { get; init; }

    public static AppUpdateDownloadResult Ok(string localFilePath, string displayLocation, bool reused = false) =>
        new()
        {
            Success = true,
            LocalFilePath = localFilePath,
            DisplayLocation = displayLocation,
            ReusedExistingFile = reused
        };

    public static AppUpdateDownloadResult Fail(string message) =>
        new() { Success = false, ErrorMessage = message };
}
