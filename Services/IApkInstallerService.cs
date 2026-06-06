namespace TvFileExplorer.Services;

/// <summary>
/// APK 安装服务接口
/// </summary>
public interface IApkInstallerService
{
    /// <summary>安装 APK</summary>
    Task<ApkInstallResult> InstallAsync(string apkPath, IProgress<double>? progress = null);

    /// <summary>检查是否具有安装权限</summary>
    Task<bool> HasInstallPermissionAsync();

    /// <summary>请求安装权限</summary>
    void RequestInstallPermission();
}

/// <summary>
/// APK 安装结果
/// </summary>
public class ApkInstallResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public string? PackageName { get; set; }

    public static ApkInstallResult Ok(string? packageName = null) =>
        new() { Success = true, PackageName = packageName };
    public static ApkInstallResult Fail(string message) =>
        new() { Success = false, Message = message };
}
