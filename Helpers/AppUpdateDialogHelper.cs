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
            Toast.MakeText(activity, activity.GetString(Resource.String.update_check_cancelled), ToastLength.Short)?.Show();
            return;
        }

        if (!checkResult.Success || checkResult.UpdateInfo == null)
        {
            ShowCheckFailedDialog(activity, checkResult.ErrorMessage ?? activity.GetString(Resource.String.update_unknown_error));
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
            Text = activity.GetString(Resource.String.update_checking_message),
            TextSize = 18
        };
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = DpToPx(activity, 16)
        };
        layout.AddView(text, lp);

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(activity.GetString(Resource.String.update_checking_title));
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
        builder.SetTitle(activity.GetString(Resource.String.update_check_failed_title));
        builder.SetMessage(errorMessage);
        builder.SetPositiveButton(activity.GetString(Resource.String.retry), async (s, e) => await CheckAndPromptUpdateAsync(activity));
        builder.SetNegativeButton(activity.GetString(Resource.String.close), (s, e) => { });
        builder.Create()?.Show();
    }

    private static void ShowUpToDateDialog(Activity activity, AppUpdateInfo info)
    {
        if (IsActivityUnavailable(activity)) return;

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(activity.GetString(Resource.String.update_up_to_date_title));
        builder.SetMessage(string.Format(
            activity.GetString(Resource.String.update_up_to_date_message),
            info.CurrentVersion,
            info.LatestTag));
        builder.SetPositiveButton(activity.GetString(Resource.String.ok), (s, e) => { });
        builder.Create()?.Show();
    }

    private static void ShowUpdateAvailableDialog(Activity activity, AppUpdateInfo info)
    {
        if (IsActivityUnavailable(activity)) return;

        var sizeText = info.AssetSize > 0
            ? FormatFileSize(activity, info.AssetSize)
            : activity.GetString(Resource.String.unknown);
        var notes = FormatReleaseNotes(info.ReleaseNotes);

        var message = string.Format(
            activity.GetString(Resource.String.update_available_message),
            info.CurrentVersion,
            info.LatestTag,
            sizeText);

        if (!string.IsNullOrWhiteSpace(notes))
        {
            message += string.Format(activity.GetString(Resource.String.update_release_notes_header), notes);
        }

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(string.Format(activity.GetString(Resource.String.update_available_title), info.LatestTag));
        builder.SetMessage(message);

        if (!string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            builder.SetPositiveButton(activity.GetString(Resource.String.update_btn_download_install), async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload: true);
            });
            builder.SetNeutralButton(activity.GetString(Resource.String.update_btn_download_only), async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload: false);
            });
            builder.SetNegativeButton(activity.GetString(Resource.String.update_btn_not_now), (s, e) => { });
        }
        else
        {
            builder.SetMessage(message + activity.GetString(Resource.String.update_no_apk_notice));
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
            Text = string.Format(activity.GetString(Resource.String.update_downloading_target), info.LatestTag),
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
            Text = info.AssetSize > 0
                ? string.Format(activity.GetString(Resource.String.update_downloading_progress), "0 B", FormatFileSize(activity, info.AssetSize), 0)
                : activity.GetString(Resource.String.update_downloading_connecting),
            TextSize = 15
        };
        var progressTextLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = DpToPx(activity, 8)
        };
        layout.AddView(txtProgress, progressTextLp);

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(string.Format(activity.GetString(Resource.String.update_downloading_title), info.LatestTag));
        builder.SetView(layout);
        builder.SetCancelable(false);
        builder.SetNegativeButton(activity.GetString(Resource.String.update_btn_cancel_download), (s, e) => cts.Cancel());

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
                    txtProgress.Text = string.Format(
                        activity.GetString(Resource.String.update_downloading_progress),
                        FormatFileSize(activity, p.BytesDownloaded),
                        FormatFileSize(activity, p.TotalBytes),
                        percent);
                }
                else
                {
                    progressBar.Indeterminate = true;
                    txtProgress.Text = string.Format(
                        activity.GetString(Resource.String.update_downloading_bytes),
                        FormatFileSize(activity, p.BytesDownloaded));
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
                Toast.MakeText(activity, activity.GetString(Resource.String.update_download_cancelled), ToastLength.Short)?.Show();
                return;
            }

            var errBuilder = new AlertDialog.Builder(activity);
            errBuilder.SetTitle(activity.GetString(Resource.String.update_download_failed_title));
            errBuilder.SetMessage(downloadResult.ErrorMessage ?? activity.GetString(Resource.String.update_download_failed_default));
            errBuilder.SetPositiveButton(activity.GetString(Resource.String.retry), async (s, e) =>
            {
                await DownloadAndOptionallyInstallAsync(activity, info, installAfterDownload);
            });
            errBuilder.SetNegativeButton(activity.GetString(Resource.String.close), (s, e) => { });
            errBuilder.Create()?.Show();
            return;
        }

        var locationLabel = downloadResult.DisplayLocation ?? downloadResult.LocalFilePath;
        if (!installAfterDownload)
        {
            var doneBuilder = new AlertDialog.Builder(activity);
            doneBuilder.SetTitle(activity.GetString(Resource.String.update_download_done_title));
            doneBuilder.SetMessage(string.Format(
                activity.GetString(downloadResult.ReusedExistingFile
                    ? Resource.String.update_download_done_reused
                    : Resource.String.update_download_done_saved),
                locationLabel));
            doneBuilder.SetPositiveButton(activity.GetString(Resource.String.update_btn_install_now), async (s, e) =>
            {
                await InstallDownloadedApkAsync(activity, downloadResult.LocalFilePath, locationLabel);
            });
            doneBuilder.SetNegativeButton(activity.GetString(Resource.String.update_btn_install_later), (s, e) => { });
            doneBuilder.Create()?.Show();
            return;
        }

        Toast.MakeText(
            activity,
            string.Format(
                activity.GetString(downloadResult.ReusedExistingFile
                    ? Resource.String.update_toast_reused
                    : Resource.String.update_toast_downloaded),
                locationLabel),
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
            permBuilder.SetTitle(activity.GetString(Resource.String.install_permission_title));
            permBuilder.SetMessage(string.Format(
                activity.GetString(Resource.String.update_install_permission_message),
                locationLabel));
            permBuilder.SetPositiveButton(activity.GetString(Resource.String.go_to_settings), (s, e) =>
            {
                installer.RequestInstallPermission();
            });
            permBuilder.SetNeutralButton(activity.GetString(Resource.String.update_btn_install_now), async (s, e) =>
            {
                await InstallDownloadedApkAsync(activity, apkPath, locationLabel);
            });
            permBuilder.SetNegativeButton(activity.GetString(Resource.String.cancel), (s, e) => { });
            permBuilder.Create()?.Show();
            return;
        }

        Toast.MakeText(activity, activity.GetString(Resource.String.update_launching_installer), ToastLength.Short)?.Show();
        var installResult = await installer.InstallAsync(apkPath);
        if (IsActivityUnavailable(activity)) return;

        if (!installResult.Success)
        {
            var failBuilder = new AlertDialog.Builder(activity);
            failBuilder.SetTitle(activity.GetString(Resource.String.update_install_failed_title));
            failBuilder.SetMessage(string.Format(
                activity.GetString(Resource.String.update_install_failed_message),
                installResult.Message,
                locationLabel));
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

    private static string FormatFileSize(Activity activity, long bytes)
    {
        if (bytes < 0) return activity.GetString(Resource.String.unknown);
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
