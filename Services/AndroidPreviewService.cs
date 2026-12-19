using Android.Content;
using Android.Content.PM;
using TvFileExplorer.Helpers;

namespace TvFileExplorer.Services;

/// <summary>
/// Android 文件预览服务实现
/// </summary>
public class AndroidPreviewService : IFilePreviewService
{
    private readonly Context _context;

    public AndroidPreviewService(Context context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public bool CanPreview(string filePath)
    {
        if (string.IsNullOrEmpty(filePath)) return false;

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return extension switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" => true,
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" => true,
            ".mp3" or ".wav" or ".flac" or ".aac" => true,
            ".txt" or ".pdf" => true,
            // .apk 直接走系统打开，不在应用内预览/安装
            _ => false,
        };
    }

    public Task<List<string>> GetImageListAsync(string directoryPath, string currentFile)
    {
        return Task.Run(() =>
        {
            var imageExtensions = new HashSet<string>
            {
                ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp"
            };

            var dir = new Java.IO.File(directoryPath);
            if (!dir.Exists() || !dir.IsDirectory)
                return new List<string>();

            var files = dir.ListFiles();
            if (files == null) return new List<string>();

            return files
                .Where(f => f.IsFile &&
                            imageExtensions.Contains(
                                (f.Name != null ? Path.GetExtension(f.Name) : string.Empty).ToLowerInvariant()))
                .Select(f => f.AbsolutePath ?? string.Empty)
                .OrderBy(p => p)
                .ToList();
        });
    }

    public async Task<ApkInfo?> GetApkInfoAsync(string apkPath)
    {
        return await Task.Run(() =>
        {
            try
            {
                var packageManager = _context.PackageManager;
                var packageInfo = packageManager?.GetPackageArchiveInfo(apkPath, PackageInfoFlags.Permissions);

                if (packageInfo == null) return null;

                var appInfo = packageInfo.ApplicationInfo;
                if (appInfo == null) return null;

                // 加载 APK 的应用信息
                appInfo.SourceDir = apkPath;
                appInfo.PublicSourceDir = apkPath;

                var permissions = new List<string>();
                if (packageInfo.RequestedPermissions != null)
                {
                    permissions.AddRange(packageInfo.RequestedPermissions);
                }

                return new ApkInfo
                {
                    AppName = packageManager?.GetApplicationLabel(appInfo) ?? "Unknown",
                    PackageName = packageInfo.PackageName ?? "Unknown",
                    VersionName = packageInfo.VersionName ?? "Unknown",
                    VersionCode = packageInfo.LongVersionCode,
                    Size = new Java.IO.File(apkPath).Length(),
                    Permissions = permissions,
                };
            }
            catch
            {
                return null;
            }
        });
    }

    public Task<bool> OpenFileAsync(string filePath)
    {
        try
        {
            var file = new Java.IO.File(filePath);
            if (!file.Exists()) return Task.FromResult(false);

            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(
                _context,
                $"{_context.PackageName}.fileprovider",
                file);

            var mimeType = GetMimeType(filePath);
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, mimeType);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            intent.AddFlags(ActivityFlags.NewTask);

            _context.StartActivity(intent);
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task<string?> ReadTextContentAsync(string filePath, int maxChars = 50000)
    {
        return Task.Run(() =>
        {
            try
            {
                var file = new Java.IO.File(filePath);
                if (!file.Exists() || file.Length() > 10 * 1024 * 1024) // 不超过 10MB
                    return null;

                using var reader = new System.IO.StreamReader(filePath, System.Text.Encoding.UTF8);
                var content = reader.ReadToEnd();

                if (content.Length > maxChars)
                    content = content[..maxChars] + LocaleHelper.GetString(Resource.String.preview_text_truncated);

                return content;
            }
            catch
            {
                return null;
            }
        });
    }

    private static string GetMimeType(string filePath)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            ".mp4" => "video/mp4",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".flac" => "audio/flac",
            ".pdf" => "application/pdf",
            ".apk" => "application/vnd.android.package-archive",
            ".txt" => "text/plain",
            _ => "*/*",
        };
    }
}
