using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Android.Util;
using SMBLibrary;
using SMBLibrary.Client;
using SMBLibrary.SMB1;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using SmbFileAttributes = SMBLibrary.FileAttributes;

namespace TvFileExplorer.Services;

/// <summary>
/// Android SMB 网络共享服务 — 基于 SMBLibrary 实现
/// 支持 SMB2/SMB3 与 SMB1 自动回退、匿名/凭据登录、未指定共享名时自动列举共享、自动重连
/// </summary>
public class AndroidSmbService : INetworkShareService
{
    private readonly Dictionary<string, ISMBClient> _activeClients = new();
    private readonly object _lock = new();

    public string? LastError { get; private set; }

    public Task<List<NetworkShareInfo>> ScanNetworkAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var hosts = new List<NetworkShareInfo>();
            try
            {
                var localIp = GetLocalIPAddress();
                if (localIp == null)
                {
                    LastError = LocaleHelper.GetString(Resource.String.smb_err_no_local_ip);
                    Log.Warn("TvSMB", LastError);
                    return hosts;
                }

                var parts = localIp.ToString().Split('.');
                if (parts.Length == 4)
                {
                    var prefix = $"{parts[0]}.{parts[1]}.{parts[2]}.";
                    var options = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 32,
                        CancellationToken = cancellationToken
                    };

                    Parallel.For(1, 255, options, i =>
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        var testIp = $"{prefix}{i}";
                        if (testIp == localIp.ToString()) return;

                        if (TryDetectTcpPort(testIp, 445, 350) || TryDetectTcpPort(testIp, 139, 350))
                        {
                            lock (hosts)
                            {
                                hosts.Add(new NetworkShareInfo
                                {
                                    Protocol = NetworkProtocol.Smb,
                                    Host = testIp,
                                    Port = 445,
                                    ShareName = string.Empty,
                                    IsWorkgroupHost = true,
                                });
                            }
                        }
                    });
                }

                hosts = hosts.OrderBy(h => h.Host, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                LastError = LocaleHelper.GetString(Resource.String.network_scan_failed, ex.Message);
                Log.Error("TvSMB", LastError);
            }

            return hosts;
        }, cancellationToken);
    }

    public Task<bool> ConnectAsync(NetworkShareInfo shareInfo)
    {
        return Task.Run(() => ConnectInternal(shareInfo));
    }

    private bool ConnectInternal(NetworkShareInfo shareInfo)
    {
        LastError = null;
        try
        {
            if (string.IsNullOrWhiteSpace(shareInfo.Host))
            {
                LastError = LocaleHelper.GetString(Resource.String.smb_err_empty_host);
                return false;
            }

            if (!TryResolveIp(shareInfo.Host.Trim(), out var ipAddress))
            {
                LastError = LocaleHelper.GetString(Resource.String.smb_err_resolve_host, shareInfo.Host);
                return false;
            }

            DisconnectInternal(shareInfo);

            var protocolCandidates = shareInfo.ProtocolVersion switch
            {
                SmbProtocolVersion.SMB1 => new[] { SmbProtocolVersion.SMB1 },
                SmbProtocolVersion.SMB2 => new[] { SmbProtocolVersion.SMB2 },
                SmbProtocolVersion.SMB3 => new[] { SmbProtocolVersion.SMB2 },
                _ => new[] { SmbProtocolVersion.SMB2, SmbProtocolVersion.SMB1 },
            };

            string lastReason = LocaleHelper.GetString(Resource.String.smb_err_unreachable);

            foreach (var proto in protocolCandidates)
            {
                foreach (var transport in new[] { SMBTransportType.DirectTCPTransport, SMBTransportType.NetBiosOverTCP })
                {
                    ISMBClient client = proto == SmbProtocolVersion.SMB1
                        ? new SMB1Client()
                        : new SMB2Client();

                    bool tcpConnected = false;
                    try
                    {
                        tcpConnected = client.Connect(ipAddress!, transport);
                    }
                    catch (Exception ex)
                    {
                        lastReason = LocaleHelper.GetString(Resource.String.smb_err_tcp, ex.Message);
                        tcpConnected = false;
                    }

                    if (!tcpConnected)
                    {
                        SafeDisconnect(client);
                        continue;
                    }

                    if (!TryLogin(client, shareInfo, out var loginStatus))
                    {
                        lastReason = LocaleHelper.GetString(Resource.String.smb_err_auth, loginStatus);
                        SafeDisconnect(client);
                        if (loginStatus == NTStatus.STATUS_LOGON_FAILURE ||
                            loginStatus == NTStatus.STATUS_ACCESS_DENIED)
                        {
                            break;
                        }
                        continue;
                    }

                    var configuredShare = NormalizeShareName(shareInfo.ShareName);
                    if (!string.IsNullOrEmpty(configuredShare))
                    {
                        var testStore = client.TreeConnect(configuredShare, out var treeStatus);
                        if (treeStatus != NTStatus.STATUS_SUCCESS || testStore == null)
                        {
                            lastReason = LocaleHelper.GetString(Resource.String.smb_err_open_share, configuredShare, treeStatus);
                            SafeDisconnect(client);
                            LastError = lastReason;
                            return false;
                        }
                        try { testStore.Disconnect(); } catch { }
                    }

                    var key = GetClientKey(shareInfo);
                    lock (_lock)
                    {
                        _activeClients[key] = client;
                    }

                    Log.Info("TvSMB", $"SMB 连接成功: {shareInfo.DisplayName} ({proto}/{transport})");
                    LastError = null;
                    return true;
                }
            }

            LastError = lastReason;
            return false;
        }
        catch (Exception ex)
        {
            LastError = LocaleHelper.GetString(Resource.String.smb_err_connect_exception, ex.Message);
            Log.Error("TvSMB", LastError);
            return false;
        }
    }

    private static bool TryLogin(ISMBClient client, NetworkShareInfo shareInfo, out NTStatus lastStatus)
    {
        lastStatus = NTStatus.STATUS_LOGON_FAILURE;

        var rawUser = shareInfo.UseAnonymous ? string.Empty : (shareInfo.Username?.Trim() ?? string.Empty);
        var rawPass = shareInfo.UseAnonymous ? string.Empty : (shareInfo.Password ?? string.Empty);

        var attempts = new List<(string Domain, string User, string Pass)>();

        if (!string.IsNullOrEmpty(rawUser))
        {
            string domain = string.Empty;
            string user = rawUser;
            if (rawUser.Contains('\\'))
            {
                var parts = rawUser.Split('\\', 2);
                domain = parts[0];
                user = parts[1];
            }
            attempts.Add((domain, user, rawPass));

            if (user.Equals("guest", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(rawPass))
            {
                attempts.Add((string.Empty, string.Empty, string.Empty));
            }
        }
        else
        {
            attempts.Add((string.Empty, string.Empty, string.Empty));
            attempts.Add((string.Empty, "Guest", string.Empty));
        }

        foreach (var (domain, user, pass) in attempts)
        {
            try
            {
                lastStatus = client.Login(domain, user, pass);
                if (lastStatus == NTStatus.STATUS_SUCCESS)
                    return true;
            }
            catch
            {
                lastStatus = NTStatus.STATUS_LOGON_FAILURE;
            }
        }

        return false;
    }

    public Task DisconnectAsync(NetworkShareInfo shareInfo)
    {
        DisconnectInternal(shareInfo);
        return Task.CompletedTask;
    }

    private void DisconnectInternal(NetworkShareInfo shareInfo)
    {
        var key = GetClientKey(shareInfo);
        lock (_lock)
        {
            if (_activeClients.TryGetValue(key, out var client))
            {
                SafeDisconnect(client);
                _activeClients.Remove(key);
            }
        }
    }

    public Task<List<string>> ListSharesAsync(string host)
    {
        return Task.Run(() =>
        {
            var shares = new List<string>();
            ISMBClient? client = null;
            lock (_lock)
            {
                client = _activeClients.FirstOrDefault(kv =>
                    kv.Key.StartsWith(host + "|", StringComparison.OrdinalIgnoreCase)).Value;
            }
            if (client == null) return shares;
            return ListSharesInternal(client);
        });
    }

    public Task<List<FileItem>> GetFilesAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            LastError = null;
            var client = EnsureConnected(shareInfo);
            if (client == null)
            {
                LastError ??= LocaleHelper.GetString(Resource.String.smb_err_not_connected);
                return new List<FileItem>();
            }

            var result = GetFilesCore(client, shareInfo, remotePath, out bool shouldRetry);
            if (shouldRetry)
            {
                Log.Info("TvSMB", "检测到 SMB 连接失效，尝试自动重连...");
                if (ConnectInternal(shareInfo))
                {
                    client = GetClient(shareInfo);
                    if (client != null)
                        result = GetFilesCore(client, shareInfo, remotePath, out _);
                }
            }

            return result;
        });
    }

    private List<FileItem> GetFilesCore(ISMBClient client, NetworkShareInfo shareInfo, string remotePath, out bool shouldRetry)
    {
        shouldRetry = false;
        var files = new List<FileItem>();

        var (actualShare, relativeSubPath) = ResolveShareAndSubPath(shareInfo, remotePath);

        if (string.IsNullOrEmpty(actualShare))
        {
            var shareNames = ListSharesInternal(client);
            if (shareNames.Count == 0 && !client.IsConnected)
            {
                shouldRetry = true;
                return files;
            }

            foreach (var name in shareNames)
            {
                files.Add(new FileItem
                {
                    Name = name,
                    FullPath = "/" + name,
                    IsDirectory = true,
                    NetworkShareId = shareInfo.Id,
                    NetworkProtocol = NetworkProtocol.Smb,
                    Subtitle = LocaleHelper.GetString(Resource.String.smb_share_dir),
                });
            }

            return files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        ISMBFileStore? fileStore = null;
        try
        {
            fileStore = client.TreeConnect(actualShare, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS || fileStore == null)
            {
                if (!client.IsConnected)
                {
                    shouldRetry = true;
                    return files;
                }
                LastError = LocaleHelper.GetString(Resource.String.smb_err_open_share, actualShare, treeStatus);
                Log.Warn("TvSMB", LastError);
                return files;
            }

            var entries = QueryDirectoryEntries(fileStore, relativeSubPath, out var queryErr);
            if (entries == null)
            {
                if (!client.IsConnected)
                {
                    shouldRetry = true;
                    return files;
                }
                LastError = queryErr ?? LocaleHelper.GetString(Resource.String.smb_err_read_dir);
                return files;
            }

            foreach (var entry in entries)
            {
                if (entry.FileName == "." || entry.FileName == "..") continue;
                bool isDir = (entry.FileAttributes & SmbFileAttributes.Directory) == SmbFileAttributes.Directory;
                string virtualPath = BuildVirtualPath(shareInfo, actualShare, relativeSubPath, entry.FileName);

                var lastModified = entry.LastWriteTime != DateTime.MinValue
                    ? NormalizeLocalTime(entry.LastWriteTime)
                    : (entry.CreationTime != DateTime.MinValue ? NormalizeLocalTime(entry.CreationTime) : DateTime.MinValue);
                var createdTime = entry.CreationTime != DateTime.MinValue
                    ? NormalizeLocalTime(entry.CreationTime)
                    : DateTime.MinValue;

                files.Add(new FileItem
                {
                    Name = entry.FileName,
                    FullPath = virtualPath,
                    IsDirectory = isDir,
                    Size = isDir ? 0 : entry.EndOfFile,
                    LastModified = lastModified,
                    CreatedTime = createdTime,
                    IsHidden = (entry.FileAttributes & SmbFileAttributes.Hidden) == SmbFileAttributes.Hidden,
                    NetworkShareId = shareInfo.Id,
                    NetworkProtocol = NetworkProtocol.Smb,
                });
            }
        }
        catch (Exception ex)
        {
            if (!client.IsConnected)
                shouldRetry = true;
            LastError = LocaleHelper.GetString(Resource.String.smb_err_read_dir_exception, ex.Message);
            Log.Error("TvSMB", LastError);
        }
        finally
        {
            if (fileStore != null)
            {
                try { fileStore.Disconnect(); } catch { }
            }
        }

        return files
            .OrderByDescending(f => f.IsDirectory)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<FileDirectoryQueryResult>? QueryDirectoryEntries(
        ISMBFileStore fileStore,
        string relativeSubPath,
        out string? error)
    {
        error = null;

        // SMB1 与 SMB2 的 QueryDirectory 行为不同，分别处理
        if (fileStore is SMB1FileStore smb1Store)
        {
            string pattern = string.IsNullOrEmpty(relativeSubPath)
                ? @"\*"
                : @"\" + relativeSubPath + @"\*";

            var status = smb1Store.QueryDirectory(
                out var entries,
                pattern,
                FindInformationLevel.SMB_FIND_FILE_BOTH_DIRECTORY_INFO);

            if (status == NTStatus.STATUS_SUCCESS || status == NTStatus.STATUS_NO_MORE_FILES)
            {
                var results = new List<FileDirectoryQueryResult>();
                if (entries != null)
                {
                    foreach (var e in entries)
                    {
                        if (e is FindFileBothDirectoryInfo both && !string.IsNullOrEmpty(both.FileName))
                        {
                            results.Add(new FileDirectoryQueryResult
                            {
                                FileName = both.FileName,
                                FileAttributes = ConvertSmb1Attributes(both.ExtFileAttributes),
                                EndOfFile = both.EndOfFile,
                                CreationTime = both.CreationTime ?? DateTime.MinValue,
                                LastWriteTime = both.LastWriteTime ?? DateTime.MinValue,
                            });
                        }
                    }
                }
                return results;
            }

            error = LocaleHelper.GetString(Resource.String.smb_err_smb1_list, status);
            return null;
        }

        // SMB2 / SMB3：路径绝不可带前导反斜杠，根目录必须是 ""
        object? dirHandle = null;
        try
        {
            var openStatus = fileStore.CreateFile(
                out dirHandle,
                out _,
                relativeSubPath,
                AccessMask.GENERIC_READ,
                SmbFileAttributes.Directory,
                ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete,
                CreateDisposition.FILE_OPEN,
                CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                null);

            if (openStatus != NTStatus.STATUS_SUCCESS || dirHandle == null)
            {
                openStatus = fileStore.CreateFile(
                    out dirHandle,
                    out _,
                    relativeSubPath,
                    (AccessMask)DirectoryAccessMask.FILE_LIST_DIRECTORY | AccessMask.SYNCHRONIZE,
                    SmbFileAttributes.Directory,
                    ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete,
                    CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                    null);
            }

            if (openStatus != NTStatus.STATUS_SUCCESS || dirHandle == null)
            {
                error = LocaleHelper.GetString(Resource.String.smb_err_open_remote_dir, relativeSubPath, openStatus);
                Log.Warn("TvSMB", error);
                return null;
            }

            foreach (var infoClass in new[]
            {
                FileInformationClass.FileDirectoryInformation,
                FileInformationClass.FileBothDirectoryInformation,
                FileInformationClass.FileFullDirectoryInformation
            })
            {
                var queryStatus = fileStore.QueryDirectory(out var entries, dirHandle, "*", infoClass);
                if (queryStatus == NTStatus.STATUS_SUCCESS || queryStatus == NTStatus.STATUS_NO_MORE_FILES)
                {
                    return NormalizeEntries(entries);
                }
            }

            return new List<FileDirectoryQueryResult>();
        }
        catch (Exception ex)
        {
            error = LocaleHelper.GetString(Resource.String.smb_err_query_dir_exception, ex.Message);
            Log.Error("TvSMB", error);
            return null;
        }
        finally
        {
            if (dirHandle != null)
            {
                try { fileStore.CloseFile(dirHandle); } catch { }
            }
        }
    }

    private static SmbFileAttributes ConvertSmb1Attributes(ExtendedFileAttributes ext)
    {
        SmbFileAttributes result = 0;
        if ((ext & ExtendedFileAttributes.Directory) != 0) result |= SmbFileAttributes.Directory;
        if ((ext & ExtendedFileAttributes.Hidden) != 0) result |= SmbFileAttributes.Hidden;
        if ((ext & ExtendedFileAttributes.ReadOnly) != 0) result |= SmbFileAttributes.ReadOnly;
        return result;
    }

    private static List<FileDirectoryQueryResult> NormalizeEntries(List<QueryDirectoryFileInformation>? entries)
    {
        var results = new List<FileDirectoryQueryResult>();
        if (entries == null) return results;

        foreach (var entry in entries)
        {
            if (entry == null) continue;

            string fileName = string.Empty;
            SmbFileAttributes attributes = 0;
            long endOfFile = 0;
            DateTime creationTime = DateTime.MinValue;
            DateTime lastWriteTime = DateTime.MinValue;

            if (entry is FileDirectoryInformation dir)
            {
                fileName = dir.FileName ?? string.Empty;
                attributes = dir.FileAttributes;
                endOfFile = dir.EndOfFile;
                creationTime = dir.CreationTime;
                lastWriteTime = dir.LastWriteTime;
            }
            else if (entry is FileBothDirectoryInformation both)
            {
                fileName = both.FileName ?? string.Empty;
                attributes = both.FileAttributes;
                endOfFile = both.EndOfFile;
                creationTime = both.CreationTime;
                lastWriteTime = both.LastWriteTime;
            }
            else if (entry is FileFullDirectoryInformation full)
            {
                fileName = full.FileName ?? string.Empty;
                attributes = full.FileAttributes;
                endOfFile = full.EndOfFile;
                creationTime = full.CreationTime;
                lastWriteTime = full.LastWriteTime;
            }
            else if (entry is FileIdBothDirectoryInformation idBoth)
            {
                fileName = idBoth.FileName ?? string.Empty;
                attributes = idBoth.FileAttributes;
                endOfFile = idBoth.EndOfFile;
                creationTime = idBoth.CreationTime;
                lastWriteTime = idBoth.LastWriteTime;
            }

            if (!string.IsNullOrEmpty(fileName))
            {
                results.Add(new FileDirectoryQueryResult
                {
                    FileName = fileName,
                    FileAttributes = attributes,
                    EndOfFile = endOfFile,
                    CreationTime = creationTime,
                    LastWriteTime = lastWriteTime,
                });
            }
        }

        return results;
    }

    public async Task<FileOperationResult> DownloadAsync(
        NetworkShareInfo shareInfo,
        string remotePath,
        string localPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var client = EnsureConnected(shareInfo);
                if (client == null) return FileOperationResult.Fail(LastError ?? "未连接到 SMB 服务器");

                var (actualShare, subPath) = ResolveShareAndSubPath(shareInfo, remotePath);
                if (string.IsNullOrEmpty(actualShare) || string.IsNullOrEmpty(subPath))
                    return FileOperationResult.Fail("无效的远程文件路径");

                var fileStore = client.TreeConnect(actualShare, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail($"无法连接共享 \"{actualShare}\" ({status})");

                try
                {
                    string smbFilePath = fileStore is SMB1FileStore ? @"\" + subPath : subPath;
                    var cs = fileStore.CreateFile(
                        out var handle,
                        out _,
                        smbFilePath,
                        AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE,
                        SmbFileAttributes.Normal,
                        ShareAccess.Read,
                        CreateDisposition.FILE_OPEN,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                        null);

                    if (cs != NTStatus.STATUS_SUCCESS || handle == null)
                        return FileOperationResult.Fail($"无法打开远程文件 ({cs})");

                    try
                    {
                        long totalSize = 0;
                        if (fileStore.GetFileInformation(out var fileInfo, handle, FileInformationClass.FileStandardInformation) == NTStatus.STATUS_SUCCESS
                            && fileInfo is FileStandardInformation stdInfo)
                        {
                            totalSize = stdInfo.EndOfFile;
                        }

                        var dir = Path.GetDirectoryName(localPath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            Directory.CreateDirectory(dir);

                        using var localStream = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None);
                        long offset = 0;
                        int chunkSize = (int)Math.Min(65536, Math.Max(4096, client.MaxReadSize));

                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var rs = fileStore.ReadFile(out var data, handle, offset, chunkSize);
                            if (rs != NTStatus.STATUS_SUCCESS && rs != NTStatus.STATUS_END_OF_FILE)
                                return FileOperationResult.Fail($"读取远程文件失败 ({rs})");

                            if (data == null || data.Length == 0) break;

                            localStream.Write(data, 0, data.Length);
                            offset += data.Length;

                            if (totalSize > 0)
                                progress?.Report(Math.Min(100, (double)offset / totalSize * 100));

                            if (rs == NTStatus.STATUS_END_OF_FILE) break;
                        }

                        progress?.Report(100);
                        return FileOperationResult.Ok();
                    }
                    finally
                    {
                        try { fileStore.CloseFile(handle); } catch { }
                    }
                }
                finally
                {
                    try { fileStore.Disconnect(); } catch { }
                }
            }
            catch (OperationCanceledException)
            {
                return FileOperationResult.Fail("下载已取消");
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail("下载失败", ex.Message);
            }
        }, cancellationToken);
    }

    public async Task<FileOperationResult> UploadAsync(
        NetworkShareInfo shareInfo,
        string localPath,
        string remotePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(localPath))
                    return FileOperationResult.Fail("本地文件不存在");

                var client = EnsureConnected(shareInfo);
                if (client == null) return FileOperationResult.Fail(LastError ?? "未连接到 SMB 服务器");

                var (actualShare, subPath) = ResolveShareAndSubPath(shareInfo, remotePath);
                if (string.IsNullOrEmpty(actualShare) || string.IsNullOrEmpty(subPath))
                    return FileOperationResult.Fail("请先进入具体的共享目录再上传");

                var fileStore = client.TreeConnect(actualShare, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail($"无法连接共享 \"{actualShare}\" ({status})");

                try
                {
                    long totalSize = new FileInfo(localPath).Length;
                    string smbFilePath = fileStore is SMB1FileStore ? @"\" + subPath : subPath;

                    var cs = fileStore.CreateFile(
                        out var handle,
                        out _,
                        smbFilePath,
                        AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE,
                        SmbFileAttributes.Normal,
                        ShareAccess.None,
                        CreateDisposition.FILE_OVERWRITE_IF,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                        null);

                    if (cs != NTStatus.STATUS_SUCCESS || handle == null)
                        return FileOperationResult.Fail($"无法创建远程文件 ({cs})");

                    try
                    {
                        using var localStream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                        long totalWritten = 0;
                        int chunkSize = (int)Math.Min(65536, Math.Max(4096, client.MaxWriteSize));
                        var buffer = new byte[chunkSize];
                        int bytesRead;

                        while ((bytesRead = localStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            byte[] data = bytesRead == buffer.Length ? buffer : buffer[..bytesRead];
                            var ws = fileStore.WriteFile(out _, handle, totalWritten, data);
                            if (ws != NTStatus.STATUS_SUCCESS)
                                return FileOperationResult.Fail($"写入远程文件失败 ({ws})");

                            totalWritten += bytesRead;
                            if (totalSize > 0)
                                progress?.Report(Math.Min(100, (double)totalWritten / totalSize * 100));
                        }

                        progress?.Report(100);
                        return FileOperationResult.Ok();
                    }
                    finally
                    {
                        try { fileStore.CloseFile(handle); } catch { }
                    }
                }
                finally
                {
                    try { fileStore.Disconnect(); } catch { }
                }
            }
            catch (OperationCanceledException)
            {
                return FileOperationResult.Fail("上传已取消");
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail("上传失败", ex.Message);
            }
        }, cancellationToken);
    }

    public Task<FileOperationResult> CreateDirectoryAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                var client = EnsureConnected(shareInfo);
                if (client == null) return FileOperationResult.Fail(LastError ?? "未连接到 SMB 服务器");

                var (actualShare, subPath) = ResolveShareAndSubPath(shareInfo, remotePath);
                if (string.IsNullOrEmpty(actualShare) || string.IsNullOrEmpty(subPath))
                    return FileOperationResult.Fail("请先进入具体的共享目录再新建文件夹");

                var fileStore = client.TreeConnect(actualShare, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail($"无法连接共享 \"{actualShare}\" ({status})");

                try
                {
                    string smbPath = fileStore is SMB1FileStore ? @"\" + subPath : subPath;
                    var cs = fileStore.CreateFile(
                        out var handle,
                        out _,
                        smbPath,
                        AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE,
                        SmbFileAttributes.Directory,
                        ShareAccess.Read | ShareAccess.Write,
                        CreateDisposition.FILE_CREATE,
                        CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                        null);

                    if (cs == NTStatus.STATUS_SUCCESS && handle != null)
                        fileStore.CloseFile(handle);

                    return cs == NTStatus.STATUS_SUCCESS
                        ? FileOperationResult.Ok()
                        : FileOperationResult.Fail($"创建文件夹失败 ({cs})");
                }
                finally
                {
                    try { fileStore.Disconnect(); } catch { }
                }
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail("创建失败", ex.Message);
            }
        });
    }

    public Task<FileOperationResult> DeleteAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                var client = EnsureConnected(shareInfo);
                if (client == null) return FileOperationResult.Fail(LastError ?? "未连接到 SMB 服务器");

                var (actualShare, subPath) = ResolveShareAndSubPath(shareInfo, remotePath);
                if (string.IsNullOrEmpty(actualShare) || string.IsNullOrEmpty(subPath))
                    return FileOperationResult.Fail("不能删除共享根目录");

                var fileStore = client.TreeConnect(actualShare, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail($"无法连接共享 \"{actualShare}\" ({status})");

                try
                {
                    string smbPath = fileStore is SMB1FileStore ? @"\" + subPath : subPath;

                    var cs = fileStore.CreateFile(
                        out var handle,
                        out _,
                        smbPath,
                        AccessMask.DELETE | AccessMask.SYNCHRONIZE,
                        0,
                        ShareAccess.Delete,
                        CreateDisposition.FILE_OPEN,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_DELETE_ON_CLOSE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                        null);

                    if (cs == NTStatus.STATUS_FILE_IS_A_DIRECTORY)
                    {
                        cs = fileStore.CreateFile(
                            out handle,
                            out _,
                            smbPath,
                            AccessMask.DELETE | AccessMask.SYNCHRONIZE,
                            SmbFileAttributes.Directory,
                            ShareAccess.Delete,
                            CreateDisposition.FILE_OPEN,
                            CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_DELETE_ON_CLOSE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                            null);
                    }

                    if (cs == NTStatus.STATUS_SUCCESS && handle != null)
                        fileStore.CloseFile(handle);

                    return cs == NTStatus.STATUS_SUCCESS
                        ? FileOperationResult.Ok()
                        : FileOperationResult.Fail($"删除失败 ({cs})");
                }
                finally
                {
                    try { fileStore.Disconnect(); } catch { }
                }
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail("删除失败", ex.Message);
            }
        });
    }

    public bool IsConnected(NetworkShareInfo shareInfo)
    {
        var client = GetClient(shareInfo);
        return client != null && client.IsConnected;
    }

    #region Helpers

    private ISMBClient? EnsureConnected(NetworkShareInfo shareInfo)
    {
        var client = GetClient(shareInfo);
        if (client != null && client.IsConnected)
            return client;

        return ConnectInternal(shareInfo) ? GetClient(shareInfo) : null;
    }

    private ISMBClient? GetClient(NetworkShareInfo si)
    {
        var key = GetClientKey(si);
        lock (_lock)
        {
            return _activeClients.TryGetValue(key, out var c) ? c : null;
        }
    }

    private static string GetClientKey(NetworkShareInfo si)
    {
        return $"{si.Host.Trim().ToLowerInvariant()}|{si.EffectivePort}|{si.ShareName.Trim()}|{si.Username?.Trim() ?? ""}";
    }

    private static string NormalizeShareName(string? shareName)
    {
        if (string.IsNullOrWhiteSpace(shareName)) return string.Empty;
        return shareName.Trim().Trim('/', '\\');
    }

    private static (string ShareName, string RelativeSubPath) ResolveShareAndSubPath(
        NetworkShareInfo shareInfo,
        string? remotePath)
    {
        var configuredShare = NormalizeShareName(shareInfo.ShareName);
        var cleanPath = (remotePath ?? string.Empty).Replace('\\', '/').Trim('/');

        if (!string.IsNullOrEmpty(configuredShare))
        {
            return (configuredShare, cleanPath.Replace('/', '\\'));
        }

        if (string.IsNullOrEmpty(cleanPath))
            return (string.Empty, string.Empty);

        var slashIdx = cleanPath.IndexOf('/');
        if (slashIdx < 0)
            return (cleanPath, string.Empty);

        var shareName = cleanPath[..slashIdx];
        var subPath = cleanPath[(slashIdx + 1)..].Replace('/', '\\');
        return (shareName, subPath);
    }

    private static string BuildVirtualPath(
        NetworkShareInfo shareInfo,
        string actualShare,
        string relativeSubPath,
        string fileName)
    {
        var subUnix = relativeSubPath.Replace('\\', '/').Trim('/');
        if (!string.IsNullOrEmpty(NormalizeShareName(shareInfo.ShareName)))
        {
            return string.IsNullOrEmpty(subUnix) ? "/" + fileName : "/" + subUnix + "/" + fileName;
        }

        return string.IsNullOrEmpty(subUnix)
            ? $"/{actualShare}/{fileName}"
            : $"/{actualShare}/{subUnix}/{fileName}";
    }

    private static List<string> ListSharesInternal(ISMBClient client)
    {
        var shares = new List<string>();
        try
        {
            var listed = client.ListShares(out var status);
            if (status == NTStatus.STATUS_SUCCESS && listed != null)
            {
                foreach (var s in listed)
                {
                    if (!string.IsNullOrWhiteSpace(s) && !s.EndsWith("$"))
                        shares.Add(s);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TvSMB", $"列举共享失败: {ex.Message}");
        }
        return shares;
    }

    private static bool TryResolveIp(string host, out IPAddress? ipAddress)
    {
        if (IPAddress.TryParse(host, out ipAddress))
            return true;

        try
        {
            var addresses = Dns.GetHostAddresses(host);
            ipAddress = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                        ?? addresses.FirstOrDefault();
            return ipAddress != null;
        }
        catch
        {
            ipAddress = null;
            return false;
        }
    }

    private static DateTime NormalizeLocalTime(DateTime value)
    {
        if (value == DateTime.MinValue) return DateTime.MinValue;
        return value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : value;
    }

    private static void SafeDisconnect(ISMBClient? client)
    {
        if (client == null) return;
        try { client.Logoff(); } catch { }
        try { client.Disconnect(); } catch { }
    }

    internal static bool TryDetectTcpPort(string ip, int port, int timeoutMs)
    {
        try
        {
            using var tcp = new TcpClient();
            var ar = tcp.BeginConnect(ip, port, null, null);
            if (ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(timeoutMs)))
            {
                tcp.EndConnect(ar);
                return true;
            }
        }
        catch { }
        return false;
    }

    internal static IPAddress? GetLocalIPAddress()
    {
        try
        {
            IPAddress? fallbackPrivate = null;
            IPAddress? fallbackAny = null;

            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.OperationalStatus != OperationalStatus.Up) continue;

                var ifName = (ni.Name ?? string.Empty).ToLowerInvariant();
                bool isVirtualOrCellular =
                    ifName.StartsWith("tun") ||
                    ifName.StartsWith("tap") ||
                    ifName.StartsWith("ppp") ||
                    ifName.StartsWith("rmnet") ||
                    ifName.StartsWith("ccmni") ||
                    ifName.StartsWith("pdp") ||
                    ifName.StartsWith("docker") ||
                    ifName.StartsWith("veth");

                foreach (var ip in ni.GetIPProperties().UnicastAddresses)
                {
                    var addr = ip.Address;
                    if (addr.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr))
                        continue;

                    var bytes = addr.GetAddressBytes();
                    // 跳过链路本地地址 169.254.x.x
                    if (bytes[0] == 169 && bytes[1] == 254)
                        continue;

                    bool isLanPrivate =
                        (bytes[0] == 192 && bytes[1] == 168) ||
                        (bytes[0] == 10) ||
                        (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31);

                    if (!isVirtualOrCellular && bytes[0] == 192 && bytes[1] == 168)
                        return addr;

                    if (!isVirtualOrCellular && isLanPrivate && fallbackPrivate == null)
                        fallbackPrivate = addr;

                    if (fallbackAny == null)
                        fallbackAny = addr;
                }
            }

            if (fallbackPrivate != null) return fallbackPrivate;
            if (fallbackAny != null) return fallbackAny;

            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip;
            }
        }
        catch { }
        return null;
    }

    private sealed class FileDirectoryQueryResult
    {
        public string FileName { get; set; } = string.Empty;
        public SmbFileAttributes FileAttributes { get; set; }
        public long EndOfFile { get; set; }
        public DateTime CreationTime { get; set; } = DateTime.MinValue;
        public DateTime LastWriteTime { get; set; } = DateTime.MinValue;
    }

    #endregion
}

