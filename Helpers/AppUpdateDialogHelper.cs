using System.Text.RegularExpressions;
using Android.App;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Services;

namespace TvFileExplorer.Helpers;

/// <summary>
/// TV 端应用检查升级、下载到 Download 并安装的通用弹窗交互助手
/// </summary>
public static partial class AppUpdateDialogHelper
{
    [GeneratedRegex(@"<!--[\s\S]*?-->", RegexOptions.Compiled)]
    private static partial Regex HtmlCommentRegex();

    /// <summary>
    /// 启动完整的检查更新流程（检查中弹窗 -> 结果弹窗 -> 下载到 Download -> 安装）
    /// </summary>
    public static async Task CheckAndPromptUpdateAsync(Activity activity)
    {
        if (IsActivityUnavailable(activity)) return;

        var updateService = MainApplication.Services.GetRequiredService<IAppUpdateService>();
        using var cts = new CancellationTokenSource();

        // 1. 显示检查中弹窗（支持遥控器取消/返回）
        var checkingDialog = BuildCheckingDialog(activity, cts);
        checkingDialog.Show();

        AppUpdateCheckResult checkResult;
        try
        {
            checkResult = await updateService.CheckForUpdateAsync(cts.Token);
        }
        finally
        {
            SafeDismiss(activity, checkingDialog);
        }

        if (IsActivityUnavailable(activity)) return;

        if (cts.IsCancellationRequested)
        {
            Toast.MakeText(activity, "已取消检查更新", ToastLength.Short)?.Show();
            return;
        }

        if (!checkResult.Success || checkResult.UpdateInfo == null)
        {
            ShowCheckFailedDialog(activity, checkResult.ErrorMessage ?? "未知错误");
            return;
        }

        var info = checkResult.UpdateInfo;
        if (!info.HasUpdate)
        {
            ShowUpToDateDialog(activity, info);
            return;
        }

        ShowUpdateAvailableDialog(activity, info);
    }

    private static AlertDialog BuildCheckingDialog(Activity activity, CancellationTokenSource cts)
    {
        var layout = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal
        };
        layout.SetGravity(GravityFlags.CenterVertical);
        int pad = DpToPx(activity, 24);
        layout.SetPadding(pad, pad, pad, pad);

        var spinner = new ProgressBar(activity);
        layout.AddView(spinner);

        var text = new TextView(activity)
        {
            Text = "正在连接 GitHub 检查最新版本...",
            TextSize = 18
        };
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = DpToPx(activity, 16)
        };
        layout.AddView(text, lp);

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle("🔄 检查更新");
        builder.SetView(layout);
        builder.SetCancelable(true);
        builder.SetNegativeButton(activity.GetString(Resource.String.cancel), (s, e) => cts.Cancel());

        var dialog = builder.Create()!;
        dialog.CancelEvent += (s, e) => cts.Cancel();
        return dialog;
    }

    private static void ShowCheckFailedDialog(Activity activity, string errorMessage)
    {
        if (IsActivityUnavailable(activity)) return;

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle("⚠️ 检查更新失败");
        builder.SetMessage(errorMessage);
        builder.SetPositiveButton("重试", async (s, e) => await CheckAndPromptUpdateAsync(activity));
        builder.SetNegativeButton("关闭", (s, e) => { });
        builder.Create()?.Show();
    }

    private static void ShowUpToDateDialog(Activity activity, AppUpdateInfo info)
    {
        if (IsActivityUnavailable(activity)) return;

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle("✅ 已是最新版本");
        builder.SetMessage(
            $"当前版本: v{info.CurrentVersion}\n" +
            $"最新版本: {info.LatestTag}\n\n" +
            "当前已是最新版本，无需升级。");
        builder.SetPositiveButton(activity.GetString(Resource.String.ok), (s, e) => { });
        builder.Create()?.Show();
    }

    private static void ShowUpdateAvailableDialog(Activity activity, AppUpdateInfo info)
    {
        if (IsActivityUnavailable(activity)) return;

        var sizeText = info.AssetSize > 0 ? FormatFileSize(info.AssetSize) : "未知";
        var notes = FormatReleaseNotes(info.ReleaseNotes);

        var message =
            $"当前版本: v{info.CurrentVersion}  →  最新版本: {info.LatestTag}\n" +
            $"安装包大小: {sizeText}\n" +
            $"保存位置: Download/TvFileExplorer-{info.LatestTag}.apk";

        if (!string.IsNullOrWhiteSpace(notes))
        {
            message += $"\n\n更新内容:\n{notes}";
        }

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle($"🆕 发现新版本 {info.LatestTag}");
        builder.SetMessage(message);

        if (!string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            builder.SetPositiveButton("⬇ 下载并安装", async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload: true);
            });
            builder.SetNeutralButton("仅下载到 Download", async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload: false);
            });
            builder.SetNegativeButton("暂不更新", (s, e) => { });
        }
        else
        {
            builder.SetMessage(message + "\n\n⚠️ 该版本尚未附带可下载的 APK 文件，请稍后再试。");
            builder.SetPositiveButton(activity.GetString(Resource.String.ok), (s, e) => { });
        }

        builder.Create()?.Show();
    }

    private static async Task DownloadAndOptionallyInstallAsync(
        Activity activity,
        AppUpdateInfo info,
        bool installAfterDownload)
    {
        if (IsActivityUnavailable(activity)) return;

        var updateService = MainApplication.Services.GetRequiredService<IAppUpdateService>();
        using var cts = new CancellationTokenSource();

        // 构建带进度条的下载弹窗
        var layout = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical
        };
        int pad = DpToPx(activity, 24);
        layout.SetPadding(pad, DpToPx(activity, 16), pad, DpToPx(activity, 12));

        var txtTarget = new TextView(activity)
        {
            Text = $"正在下载到 Download/TvFileExplorer-{info.LatestTag}.apk ...",
            TextSize = 16
        };
        layout.AddView(txtTarget);

        var progressBar = new ProgressBar(activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = 100,
            Progress = 0,
            Indeterminate = info.AssetSize <= 0
        };
        var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = DpToPx(activity, 14)
        };
        layout.AddView(progressBar, barLp);

        var txtProgress = new TextView(activity)
        {
            Text = info.AssetSize > 0 ? $"0 B / {FormatFileSize(info.AssetSize)} (0%)" : "正在连接下载服务器...",
            TextSize = 15
        };
        var progressTextLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = DpToPx(activity, 8)
        };
        layout.AddView(txtProgress, progressTextLp);

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle($"⬇ 正在下载 {info.LatestTag}");
        builder.SetView(layout);
        builder.SetCancelable(false);
        builder.SetNegativeButton("取消下载", (s, e) => cts.Cancel());

        var downloadDialog = builder.Create()!;
        downloadDialog.Show();

        var progress = new Progress<AppUpdateDownloadProgress>(p =>
        {
            if (IsActivityUnavailable(activity)) return;
            activity.RunOnUiThread(() =>
            {
                if (IsActivityUnavailable(activity)) return;

                if (p.TotalBytes > 0)
                {
                    progressBar.Indeterminate = false;
                    int percent = (int)Math.Round(p.Percentage);
                    progressBar.Progress = Math.Clamp(percent, 0, 100);
                    txtProgress.Text = $"{FormatFileSize(p.BytesDownloaded)} / {FormatFileSize(p.TotalBytes)} ({percent}%)";
                }
                else
                {
                    progressBar.Indeterminate = true;
                    txtProgress.Text = $"已下载 {FormatFileSize(p.BytesDownloaded)}";
                }
            });
        });

        AppUpdateDownloadResult downloadResult;
        try
        {
            downloadResult = await updateService.DownloadLatestApkAsync(info, progress, cts.Token);
        }
        finally
        {
            SafeDismiss(activity, downloadDialog);
        }

        if (IsActivityUnavailable(activity)) return;

        if (!downloadResult.Success || string.IsNullOrWhiteSpace(downloadResult.LocalFilePath))
        {
            if (cts.IsCancellationRequested)
            {
                Toast.MakeText(activity, "已取消下载", ToastLength.Short)?.Show();
                return;
            }

            var errBuilder = new AlertDialog.Builder(activity);
            errBuilder.SetTitle("⚠️ 下载失败");
            errBuilder.SetMessage(downloadResult.ErrorMessage ?? "下载安装包失败");
            errBuilder.SetPositiveButton("重试", async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload);
            });
            errBuilder.SetNegativeButton("关闭", (s, e) => { });
            errBuilder.Create()?.Show();
            return;
        }

        var locationLabel = downloadResult.DisplayLocation ?? downloadResult.LocalFilePath;
        if (!installAfterDownload)
        {
            var doneBuilder = new AlertDialog.Builder(activity);
            doneBuilder.SetTitle("✅ 下载完成");
            doneBuilder.SetMessage(
                $"{(downloadResult.ReusedExistingFile ? "本地已存在完整安装包" : "已成功下载最新版本")}：\n{locationLabel}");
            doneBuilder.SetPositiveButton("立即安装", async (s, e) =>
            {
                await InstallDownloadedApkAsync(activity, downloadResult.LocalFilePath, locationLabel);
            });
            doneBuilder.SetNegativeButton("稍后安装", (s, e) => { });
            doneBuilder.Create()?.Show();
            return;
        }

        Toast.MakeText(
            activity,
            downloadResult.ReusedExistingFile
                ? $"使用已下载安装包: {locationLabel}"
                : $"已下载到 {locationLabel}",
            ToastLength.Short)?.Show();

        await InstallDownloadedApkAsync(activity, downloadResult.LocalFilePath, locationLabel);
    }

    private static async Task InstallDownloadedApkAsync(Activity activity, string apkPath, string locationLabel)
    {
        if (IsActivityUnavailable(activity)) return;

        var installer = MainApplication.Services.GetRequiredService<IApkInstallerService>();
        var hasPermission = await installer.HasInstallPermissionAsync();
        if (!hasPermission)
        {
            if (IsActivityUnavailable(activity)) return;

            var permBuilder = new AlertDialog.Builder(activity);
            permBuilder.SetTitle("需要安装权限");
            permBuilder.SetMessage(
                $"更新包已保存到:\n{locationLabel}\n\n" +
                "请在系统设置中允许本应用安装未知来源应用，授权后返回点击「立即安装」或在 Download 目录打开该 APK 即可完成升级。");
            permBuilder.SetPositiveButton("去设置", (s, e) =>
            {
                installer.RequestInstallPermission();
            });
            permBuilder.SetNeutralButton("立即安装", async (s, e) =>
            {
                await InstallDownloadedApkAsync(activity, apkPath, locationLabel);
            });
            permBuilder.SetNegativeButton(activity.GetString(Resource.String.cancel), (s, e) => { });
            permBuilder.Create()?.Show();
            return;
        }

        Toast.MakeText(activity, "正在启动安装程序...", ToastLength.Short)?.Show();
        var installResult = await installer.InstallAsync(apkPath);
        if (IsActivityUnavailable(activity)) return;

        if (!installResult.Success)
        {
            var failBuilder = new AlertDialog.Builder(activity);
            failBuilder.SetTitle("⚠️ 启动安装失败");
            failBuilder.SetMessage(
                $"{installResult.Message}\n\n" +
                $"安装包已保存在 {locationLabel}，您可以直接在文件管理器中打开安装。");
            failBuilder.SetPositiveButton(activity.GetString(Resource.String.ok), (s, e) => { });
            failBuilder.Create()?.Show();
        }
    }

    private static string FormatReleaseNotes(string rawNotes)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
            return string.Empty;

        var cleaned = HtmlCommentRegex().Replace(rawNotes, string.Empty).Trim();
        const int maxLength = 700;
        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd() + "\n...";
        }
        return cleaned;
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 0) return "未知";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private static int DpToPx(Activity activity, int dp)
    {
        var density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
        return (int)Math.Round(dp * density);
    }

    private static bool IsActivityUnavailable(Activity activity) =>
        activity.IsFinishing || activity.IsDestroyed;

    private static void SafeDismiss(Activity activity, AlertDialog dialog)
    {
        try
        {
            if (!IsActivityUnavailable(activity) && dialog.IsShowing)
            {
                dialog.Dismiss();
            }
        }
        catch
        {
            // 忽略窗口已分离时的关闭异常
        }
    }
}
