namespace TvFileExplorer.Services;

/// <summary>
/// 文件预览服务接口
/// </summary>
public interface IFilePreviewService
{
    /// <summary>判断文件是否支持预览</summary>
    bool CanPreview(string filePath);

    /// <summary>预览图片（返回图片路径列表，支持翻页）</summary>
    Task<List<string>> GetImageListAsync(string directoryPath, string currentFile);

    /// <summary>获取 APK 信息</summary>
    Task<ApkInfo?> GetApkInfoAsync(string apkPath);

    /// <summary>打开文件（使用系统默认应用）</summary>
    Task<bool> OpenFileAsync(string filePath);

    /// <summary>读取文本文件内容</summary>
    Task<string?> ReadTextContentAsync(string filePath, int maxChars = 50000);
}

/// <summary>
/// APK 应用信息
/// </summary>
public class ApkInfo
{
    public string AppName { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string VersionName { get; set; } = string.Empty;
    public long VersionCode { get; set; }
    public long Size { get; set; }
    public string? IconPath { get; set; }
    public List<string> Permissions { get; set; } = new();
}
