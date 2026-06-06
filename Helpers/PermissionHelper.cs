using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;

namespace TvFileExplorer.Helpers;

/// <summary>
/// Android 权限请求辅助类
/// </summary>
public static class PermissionHelper
{
    /// <summary>存储相关权限</summary>
    public static readonly string[] StoragePermissions =
    {
        Manifest.Permission.ReadExternalStorage,
        Manifest.Permission.WriteExternalStorage,
    };

    /// <summary>检查是否拥有所有存储权限</summary>
    public static bool HasStoragePermissions(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            // Android 11+ 需要 MANAGE_EXTERNAL_STORAGE
            return Android.OS.Environment.IsExternalStorageManager;
        }

        foreach (var permission in StoragePermissions)
        {
            if (context.CheckSelfPermission(permission) != Permission.Granted)
                return false;
        }
        return true;
    }

    /// <summary>请求存储权限</summary>
    public static void RequestStoragePermissions(Activity activity, int requestCode)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            // Android 11+ 跳转到系统设置
            var intent = new Intent(Settings.ActionManageAllFilesAccessPermission);
            activity.StartActivity(intent);
        }
        else
        {
            activity.RequestPermissions(StoragePermissions, requestCode);
        }
    }

    /// <summary>检查是否有 APK 安装权限</summary>
    public static bool HasInstallPermission(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            return context.PackageManager?.CanRequestPackageInstalls() ?? false;
        }
        return true; // Android 8.0 以下默认允许
    }

    /// <summary>请求 APK 安装权限</summary>
    public static void RequestInstallPermission(Activity activity, int requestCode)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            var intent = new Intent(Settings.ActionManageUnknownAppSources);
            intent.SetData(Android.Net.Uri.Parse($"package:{activity.PackageName}"));
            activity.StartActivityForResult(intent, requestCode);
        }
    }
}
