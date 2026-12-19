using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Android.Content;
using Android.Content.PM;
using TvFileExplorer.Helpers;

namespace TvFileExplorer.Services;

/// <summary>
/// 基于 GitHub Releases 的应用检查升级与下载服务（零反射 JSON 解析，兼容 TrimMode=full）
/// </summary>
public sealed class GitHubAppUpdateService : IAppUpdateService
{
    private const string RepoOwner = "qiuhaotc";
    private const string RepoName = "TvFileExplorer";
    private static readonly string LatestReleaseApiUrl =
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private readonly Context _context;

    public GitHubAppUpdateService(Context context)
    {
        _context = context?.ApplicationContext ?? context ?? throw new ArgumentNullException(nameof(context));
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        var client = new HttpClient(handler)
        {
            // 按请求分别使用独立 CancellationTokenSource 控制超时，避免大文件下载被短超时打断
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TvFileExplorer", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    public string GetCurrentVersion()
    {
        try
        {
            var packageName = _context.PackageName;
            if (!string.IsNullOrEmpty(packageName))
            {
                PackageInfo? info = OperatingSystem.IsAndroidVersionAtLeast(33)
                    ? _context.PackageManager?.GetPackageInfo(packageName, PackageManager.PackageInfoFlags.Of(0L))
#pragma warning disable CA1422
                    : _context.PackageManager?.GetPackageInfo(packageName, 0);
#pragma warning restore CA1422

                var versionName = info?.VersionName?.Trim();
                if (!string.IsNullOrEmpty(versionName))
                {
                    return NormalizeVersionString(versionName);
                }
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("TvFileExplorer", $"读取应用版本失败，将回退至程序集版本: {ex.Message}");
        }

        var assemblyVersion = typeof(GitHubAppUpdateService).Assembly.GetName().Version;
        return assemblyVersion != null
            ? $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}"
            : "0.0.0";
    }

    public string GetCurrentVersionTag()
    {
        var version = GetCurrentVersion();
        return version.StartsWith('v') || version.StartsWith('V') ? version : $"v{version}";
    }

    public async Task<AppUpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            using var response = await SharedHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_no_release));
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_rate_limit));
            }

            if (!response.IsSuccessStatusCode)
            {
                return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_http, (int)response.StatusCode));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            var root = doc.RootElement;

            var tagName = GetStringProperty(root, "tag_name");
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_missing_tag));
            }

            var releaseName = GetStringProperty(root, "name");
            var releaseNotes = GetStringProperty(root, "body");
            var htmlUrl = GetStringProperty(root, "html_url");

            DateTimeOffset? publishedAt = null;
            var publishedAtStr = GetStringProperty(root, "published_at");
            if (DateTimeOffset.TryParse(publishedAtStr, out var parsedDate))
            {
                publishedAt = parsedDate;
            }

            // 查找 APK 资产（优先 *Signed.apk，其次任意 *.apk）及可选的 release-metadata.json
            string? apkName = null;
            string? apkUrl = null;
            long apkSize = 0;
            string? metadataUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = GetStringProperty(asset, "name");
                    var url = GetStringProperty(asset, "browser_download_url");
                    var size = GetInt64Property(asset, "size");

                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                        continue;

                    if (name.Equals("release-metadata.json", StringComparison.OrdinalIgnoreCase))
                    {
                        metadataUrl = url;
                        continue;
                    }

                    if (!name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var isSigned = name.EndsWith("Signed.apk", StringComparison.OrdinalIgnoreCase);
                    if (apkUrl == null || isSigned)
                    {
                        apkName = name;
                        apkUrl = url;
                        apkSize = size;
                        if (isSigned)
                        {
                            // 找到签名 APK 后继续扫描仅为了顺带拿到 release-metadata.json
                        }
                    }
                }
            }

            var currentVersionStr = GetCurrentVersion();
            var latestVersionStr = NormalizeVersionString(tagName);
            var hasUpdate = CompareSemVer(latestVersionStr, currentVersionStr) > 0;

            // 发现新版本且存在 release-metadata.json 时，尝试获取预期 SHA-256 用于下载后完整性校验
            string? expectedSha256 = null;
            if (hasUpdate && !string.IsNullOrWhiteSpace(metadataUrl))
            {
                expectedSha256 = await TryFetchExpectedSha256Async(metadataUrl, timeoutCts.Token).ConfigureAwait(false);
            }

            var normalizedTag = tagName.StartsWith('v') || tagName.StartsWith('V')
                ? tagName
                : $"v{latestVersionStr}";

            var updateInfo = new AppUpdateInfo
            {
                CurrentVersion = currentVersionStr,
                LatestVersion = latestVersionStr,
                LatestTag = normalizedTag,
                ReleaseName = string.IsNullOrWhiteSpace(releaseName) ? normalizedTag : releaseName,
                ReleaseNotes = releaseNotes.Trim(),
                AssetName = apkName ?? string.Empty,
                DownloadUrl = apkUrl ?? string.Empty,
                AssetSize = apkSize,
                ExpectedSha256 = expectedSha256,
                HtmlUrl = htmlUrl,
                PublishedAt = publishedAt,
                HasUpdate = hasUpdate
            };

            return AppUpdateCheckResult.Ok(updateInfo);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_check_cancelled));
        }
        catch (OperationCanceledException)
        {
            return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_timeout));
        }
        catch (HttpRequestException ex)
        {
            return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_network, ex.Message));
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("TvFileExplorer", $"检查更新异常: {ex}");
            return AppUpdateCheckResult.Fail(LocaleHelper.GetString(Resource.String.update_err_generic, ex.Message));
        }
    }

    public async Task<AppUpdateDownloadResult> DownloadLatestApkAsync(
        AppUpdateInfo updateInfo,
        IProgress<AppUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (updateInfo == null || string.IsNullOrWhiteSpace(updateInfo.DownloadUrl))
        {
            return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_no_apk));
        }

        var safeFileName = BuildApkFileName(updateInfo);
        var (targetDir, displayPrefix) = ResolveDownloadDirectory();
        var targetPath = Path.Combine(targetDir, safeFileName);
        var tempPath = targetPath + ".part";

        try
        {
            Directory.CreateDirectory(targetDir);

            // 若目标 APK 已存在且通过 SHA-256 校验，直接复用，避免重复下载
            if (File.Exists(targetPath) && !string.IsNullOrWhiteSpace(updateInfo.ExpectedSha256))
            {
                var existingHash = await ComputeFileSha256Async(targetPath, cancellationToken).ConfigureAwait(false);
                if (existingHash.Equals(updateInfo.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    var existingSize = new FileInfo(targetPath).Length;
                    progress?.Report(new AppUpdateDownloadProgress
                    {
                        BytesDownloaded = existingSize,
                        TotalBytes = existingSize
                    });
                    return AppUpdateDownloadResult.Ok(targetPath, $"{displayPrefix}/{safeFileName}", reused: true);
                }
            }

            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(TimeSpan.FromSeconds(30));

            using var request = new HttpRequestMessage(HttpMethod.Get, updateInfo.DownloadUrl);
            using var response = await SharedHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                connectCts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_download_http, (int)response.StatusCode));
            }

            var totalBytes = response.Content.Headers.ContentLength ?? updateInfo.AssetSize;
            long downloadedBytes = 0;
            var lastReportTick = Environment.TickCount64;
            int lastReportedPercent = -1;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var localStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                int bytesRead;

                progress?.Report(new AppUpdateDownloadProgress
                {
                    BytesDownloaded = 0,
                    TotalBytes = totalBytes
                });

                while ((bytesRead = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    downloadedBytes += bytesRead;

                    var now = Environment.TickCount64;
                    var percent = totalBytes > 0 ? (int)(downloadedBytes * 100 / totalBytes) : -1;
                    if (now - lastReportTick >= 150 || (percent >= 0 && percent != lastReportedPercent))
                    {
                        lastReportTick = now;
                        lastReportedPercent = percent;
                        progress?.Report(new AppUpdateDownloadProgress
                        {
                            BytesDownloaded = downloadedBytes,
                            TotalBytes = totalBytes
                        });
                    }
                }

                await localStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            // 校验文件大小（如果服务端提供了准确长度）
            if (totalBytes > 0 && downloadedBytes != totalBytes)
            {
                TryDeleteFile(tempPath);
                return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_incomplete));
            }

            // 校验 SHA-256（若 release-metadata.json 提供了哈希）
            if (!string.IsNullOrWhiteSpace(updateInfo.ExpectedSha256))
            {
                var actualHash = await ComputeFileSha256Async(tempPath, cancellationToken).ConfigureAwait(false);
                if (!actualHash.Equals(updateInfo.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(tempPath);
                    return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_sha256));
                }
            }

            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }
            File.Move(tempPath, targetPath);

            progress?.Report(new AppUpdateDownloadProgress
            {
                BytesDownloaded = downloadedBytes,
                TotalBytes = totalBytes > 0 ? totalBytes : downloadedBytes
            });

            return AppUpdateDownloadResult.Ok(targetPath, $"{displayPrefix}/{safeFileName}");
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_download_cancelled));
        }
        catch (HttpRequestException ex)
        {
            TryDeleteFile(tempPath);
            return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_download_network, ex.Message));
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            Android.Util.Log.Error("TvFileExplorer", $"下载更新包异常: {ex}");
            return AppUpdateDownloadResult.Fail(LocaleHelper.GetString(Resource.String.update_err_download_generic, ex.Message));
        }
    }

    private (string DirectoryPath, string DisplayPrefix) ResolveDownloadDirectory()
    {
        // 优先公共 Download 目录（/storage/emulated/0/Download），与主界面的 Download 快捷目录保持一致
#pragma warning disable CA1422
        var externalRoot = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
#pragma warning restore CA1422
        var publicDownloadDir = Path.Combine(externalRoot, "Download");

        if (CanWriteToDirectory(publicDownloadDir))
        {
            return (publicDownloadDir, "Download");
        }

        // 若当前尚未授予公共存储写入权限，自动回退至应用专属外部 Download 目录，保证仍可顺利下载安装
        var appDownloadDir = _context.GetExternalFilesDir(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath
                             ?? Path.Combine(_context.CacheDir?.AbsolutePath ?? Path.GetTempPath(), "Download");
        Directory.CreateDirectory(appDownloadDir);
        return (appDownloadDir, LocaleHelper.GetString(Resource.String.update_app_download_dir));
    }

    private static bool CanWriteToDirectory(string dirPath)
    {
        try
        {
            Directory.CreateDirectory(dirPath);
            var probePath = Path.Combine(dirPath, $".tvfe_write_probe_{Guid.NewGuid():N}");
            using (File.Create(probePath)) { }
            File.Delete(probePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildApkFileName(AppUpdateInfo updateInfo)
    {
        var tag = string.IsNullOrWhiteSpace(updateInfo.LatestTag)
            ? $"v{updateInfo.LatestVersion}"
            : updateInfo.LatestTag.Trim();

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleanTag = new string(tag.Where(c => !invalidChars.Contains(c)).ToArray());
        if (string.IsNullOrWhiteSpace(cleanTag))
        {
            cleanTag = "latest";
        }

        return $"TvFileExplorer-{cleanTag}.apk";
    }

    private static async Task<string?> TryFetchExpectedSha256Async(string metadataUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, metadataUrl);
            using var response = await SharedHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var sha = GetStringProperty(doc.RootElement, "apkSha256").Trim();
            return sha.Length == 64 ? sha : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var hashBytes = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 忽略临时文件清理失败
        }
    }

    private static string GetStringProperty(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static long GetInt64Property(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val))
        {
            return val;
        }
        return 0;
    }

    internal static string NormalizeVersionString(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        // 去除预发布或构建元数据后缀（如 -beta.1、+build）
        var separatorIndex = trimmed.IndexOfAny(['-', '+']);
        if (separatorIndex > 0)
        {
            trimmed = trimmed[..separatorIndex];
        }

        return string.IsNullOrWhiteSpace(trimmed) ? "0.0.0" : trimmed;
    }

    internal static int CompareSemVer(string left, string right)
    {
        var l = ParseVersionParts(left);
        var r = ParseVersionParts(right);

        var cmp = l.Major.CompareTo(r.Major);
        if (cmp != 0) return cmp;

        cmp = l.Minor.CompareTo(r.Minor);
        if (cmp != 0) return cmp;

        return l.Patch.CompareTo(r.Patch);
    }

    private static (int Major, int Minor, int Patch) ParseVersionParts(string version)
    {
        var normalized = NormalizeVersionString(version);
        var parts = normalized.Split('.', StringSplitOptions.RemoveEmptyEntries);

        int major = parts.Length > 0 && int.TryParse(parts[0], out var m) ? m : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
        return (major, minor, patch);
    }
}
