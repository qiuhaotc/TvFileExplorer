using Android.App;
using TvFileExplorer.Models;

namespace TvFileExplorer.Helpers;

/// <summary>
/// 网络文件下载到本地前的同名文件覆盖确认弹窗助手
/// </summary>
public static class DownloadConflictHelper
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm";

    /// <summary>
    /// 若本地目标路径已存在同名文件，弹窗列出本地与远程文件的大小、修改日期差异并询问是否覆盖。
    /// </summary>
    /// <returns>true 表示继续下载（本地不存在或用户确认覆盖）；false 表示用户取消下载。</returns>
    public static async Task<bool> ConfirmOverwriteIfExistsAsync(Activity activity, string localPath, FileItem remoteFile)
    {
        if (!File.Exists(localPath))
            return true;

        var unknown = activity.GetString(Resource.String.unknown);

        var localSize = unknown;
        var localTime = unknown;
        try
        {
            var localInfo = new FileInfo(localPath);
            localSize = FileSizeConverter.FormatSize(localInfo.Length);
            localTime = localInfo.LastWriteTime.ToString(TimeFormat);
        }
        catch
        {
            // 读取本地文件信息失败时保持“未知”，不影响覆盖确认流程
        }

        var remoteSize = FileSizeConverter.FormatSize(remoteFile.Size);
        var remoteTime = remoteFile.LastModified != DateTime.MinValue
            ? remoteFile.LastModified.ToString(TimeFormat)
            : unknown;

        var message = string.Format(
            activity.GetString(Resource.String.download_overwrite_message),
            remoteFile.Name,
            localSize,
            localTime,
            remoteSize,
            remoteTime);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var builder = new AlertDialog.Builder(activity);
        builder.SetTitle(activity.GetString(Resource.String.download_overwrite_title));
        builder.SetMessage(message);
        builder.SetPositiveButton(activity.GetString(Resource.String.download_overwrite_confirm), (s, e) => tcs.TrySetResult(true));
        builder.SetNegativeButton(activity.GetString(Resource.String.cancel), (s, e) => tcs.TrySetResult(false));
        builder.SetCancelable(true);

        var dialog = builder.Create();
        if (dialog == null)
            return false;

        // 返回键或外部 dismiss 均视为取消覆盖
        dialog.CancelEvent += (s, e) => tcs.TrySetResult(false);
        dialog.DismissEvent += (s, e) => tcs.TrySetResult(false);
        dialog.Show();

        return await tcs.Task;
    }
}
