using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using AndroidX.Core.Content;
using TvFileExplorer.Helpers;

namespace TvFileExplorer.Services;

/// <summary>
/// Android APK 安装服务实现
/// </summary>
public class AndroidApkInstaller : IApkInstallerService
{
    private readonly Context _context;

    public AndroidApkInstaller(Context context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public Task<ApkInstallResult> InstallAsync(string apkPath, IProgress<double>? progress = null)
    {
        return Task.Run(() =>
        {
            try
            {
                var file = new Java.IO.File(apkPath);
                if (!file.Exists())
                    return ApkInstallResult.Fail(LocaleHelper.GetString(Resource.String.err_apk_not_found));

                // TV/Android 通用方案：使用 Intent 拉起系统安装器界面
                // PackageInstaller Session API 在 TV 上会静默失败（commit 不报错但不安装）
                // 系统自带文件管理器使用的就是 ACTION_VIEW + FileProvider 方式
                InstallWithIntent(apkPath);
                return ApkInstallResult.Ok();
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("TvFileExplorer", $"安装失败: {ex}");
                return ApkInstallResult.Fail(LocaleHelper.GetString(Resource.String.install_failed, ex.Message));
            }
        });
    }

    public Task<bool> HasInstallPermissionAsync()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            return Task.FromResult(_context.PackageManager?.CanRequestPackageInstalls() ?? false);
        }
        return Task.FromResult(true);
    }

    public void RequestInstallPermission()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var intent = new Intent(Settings.ActionManageUnknownAppSources);
            intent.SetData(Android.Net.Uri.Parse($"package:{_context.PackageName}"));
            intent.AddFlags(ActivityFlags.NewTask);
            _context.StartActivity(intent);
        }
    }

    private void InstallWithIntent(string apkPath)
    {
        var apkFile = new Java.IO.File(apkPath);
        Android.Net.Uri? uri = null;

        try
        {
            // 通过 FileProvider 获取 content URI
            uri = FileProvider.GetUriForFile(
                _context,
                $"{_context.PackageName}.fileprovider",
                apkFile);
        }
        catch (Java.Lang.IllegalArgumentException)
        {
            // FileProvider 路径不匹配（如 USB 驱动器 /storage/XXXX-XXXX）
            // 复制 APK 到应用缓存目录，再从缓存提供
            Android.Util.Log.Info("TvFileExplorer", "FileProvider 路径不匹配，复制到缓存目录");
            var cacheDir = _context.CacheDir;
            var cachedApk = new Java.IO.File(cacheDir, apkFile.Name ?? "temp.apk");

            using (var input = new Java.IO.FileInputStream(apkFile))
            using (var output = new Java.IO.FileOutputStream(cachedApk))
            {
                var buffer = new byte[8192];
                int bytesRead;
                while ((bytesRead = input.Read(buffer)) != -1)
                {
                    output.Write(buffer, 0, bytesRead);
                }
            }

            uri = FileProvider.GetUriForFile(
                _context,
                $"{_context.PackageName}.fileprovider",
                cachedApk);
        }

        if (uri == null)
            throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.err_apk_uri_failed));

        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        intent.AddFlags(ActivityFlags.NewTask);

        _context.StartActivity(intent);
    }
}
