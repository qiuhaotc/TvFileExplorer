using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using TvFileExplorer.Models;
using SMBLibrary;
using SMBLibrary.Client;
using SmbFileAttributes = SMBLibrary.FileAttributes;
using Android.Util;

namespace TvFileExplorer.Services;

/// <summary>
/// Android SMB 网络共享服务 — 基于 SMBLibrary 实现
/// 支持 SMB1/SMB2/SMB3 协议，TCP 445 / NetBIOS 139 端口
/// </summary>
public class AndroidSmbService : INetworkShareService
{
    private readonly Dictionary<string, ISMBClient> _activeClients = new();
    private readonly Dictionary<string, NetworkShareInfo> _activeShares = new();
    private readonly object _lock = new();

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
                    Log.Warn("TvSMB", "无法获取本机 IP，扫描终止");
                    return hosts;
                }

                Log.Debug("TvSMB", $"开始扫描局域网，本机: {localIp}");

                var parts = localIp.ToString().Split('.');
                if (parts.Length == 4)
                {
                    var prefix = $"{parts[0]}.{parts[1]}.{parts[2]}.";
                    var options = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 20,
                        CancellationToken = cancellationToken
                    };
                    Parallel.For(1, 255, options, i =>
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        var testIp = $"{prefix}{i}";
                        if (TryDetectSMB(testIp, out var hostName))
                        {
                            lock (hosts)
                            {
                                hosts.Add(new NetworkShareInfo
                                {
                                    Host = testIp,
                                    ShareName = hostName ?? testIp,
                                    IsWorkgroupHost = true,
                                });
                            }
                        }
                    });
                }

                Log.Debug("TvSMB", $"扫描完成，发现 {hosts.Count} 台主机");
            }
            catch (Exception ex)
            {
                Log.Error("TvSMB", $"扫描异常: {ex.Message}");
            }
            return hosts;
        }, cancellationToken);
    }

    public Task<bool> ConnectAsync(NetworkShareInfo shareInfo)
    {
        return Task.Run(() =>
        {
            try
            {
                IPAddress ipAddress;
                if (!IPAddress.TryParse(shareInfo.Host, out var parsed))
                {
                    try
                    {
                        Log.Debug("TvSMB", $"DNS 解析: {shareInfo.Host}");
                        var addresses = Dns.GetHostAddresses(shareInfo.Host);
                        ipAddress = addresses.FirstOrDefault()
                            ?? throw new Exception("无法解析主机名");
                    }
                    catch (Exception ex)
                    {
                        Log.Error("TvSMB", $"DNS 解析失败: {ex.Message}");
                        return false;
                    }
                }
                else
                {
                    ipAddress = parsed;
                }

                Log.Debug("TvSMB", $"尝试连接 {ipAddress}...");

                ISMBClient client = shareInfo.ProtocolVersion switch
                {
                    SmbProtocolVersion.SMB1 => new SMB1Client(),
                    SmbProtocolVersion.SMB2 => new SMB2Client(),
                    SmbProtocolVersion.SMB3 => new SMB2Client(),
                    _ => new SMB2Client(),
                };

                // 先尝试 445（SMB2/3 Direct TCP），再尝试 139（NetBIOS）
                bool connected = false;
                foreach (var port in new[] { SMBTransportType.DirectTCPTransport, SMBTransportType.NetBiosOverTCP })
                {
                    try
                    {
                        connected = client.Connect(ipAddress, port);
                        if (connected)
                        {
                            Log.Debug("TvSMB", $"已连接 {ipAddress}:{(port == SMBTransportType.DirectTCPTransport ? 445 : 139)}");
                            break;
                        }
                    }
                    catch { }
                }

                if (!connected)
                {
                    Log.Warn("TvSMB", $"无法连接到 {ipAddress}");
                    return false;
                }

                var username = shareInfo.Username ?? "guest";
                var password = shareInfo.Password ?? string.Empty;
                var domain = string.Empty;

                if (username.Contains('\\'))
                {
                    var parts = username.Split('\\', 2);
                    domain = parts[0];
                    username = parts[1];
                }

                var status = client.Login(domain, username, password);
                if (status != NTStatus.STATUS_SUCCESS)
                {
                    Log.Warn("TvSMB", $"登录失败: {status}, 用户={username}");
                    client.Disconnect();
                    return false;
                }

                Log.Debug("TvSMB", $"登录成功: {username}@{ipAddress}");

                var key = GetClientKey(shareInfo);
                lock (_lock)
                {
                    // 存储两份：按 host 和按 host/shareName
                    _activeClients[key] = client;
                    if (!string.IsNullOrEmpty(shareInfo.Host))
                        _activeClients[shareInfo.Host] = client;
                    _activeShares[key] = shareInfo;
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("TvSMB", $"连接异常: {ex.Message}");
                return false;
            }
        });
    }

    public Task DisconnectAsync(NetworkShareInfo shareInfo)
    {
        var key = GetClientKey(shareInfo);
        lock (_lock)
        {
            if (_activeClients.TryGetValue(key, out var client))
            {
                try { client.Disconnect(); } catch { }
                _activeClients.Remove(key);
                _activeClients.Remove(shareInfo.Host);
            }
            _activeShares.Remove(key);
        }
        return Task.CompletedTask;
    }

    public Task<List<string>> ListSharesAsync(string host)
    {
        return Task.Run(() =>
        {
            var shares = new List<string>();
            var client = GetClientForHost(host);
            if (client == null) return shares;
            try
            {
                var listed = client.ListShares(out var status);
                if (status == NTStatus.STATUS_SUCCESS && listed != null)
                {
                    foreach (var s in listed)
                        if (!s.EndsWith("$")) shares.Add(s);
                }
            }
            catch { }
            return shares;
        });
    }

    public Task<List<FileItem>> GetFilesAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            var files = new List<FileItem>();
            var client = GetClient(shareInfo);
            if (client == null)
            {
                Log.Warn("TvSMB", $"GetFilesAsync: 未找到客户端 {shareInfo.Host}/{shareInfo.ShareName}");
                return files;
            }

            try
            {
                var shareName = shareInfo.ShareName;
                if (string.IsNullOrEmpty(shareName))
                {
                    // 如果没有指定共享名，先尝试列举可用共享
                    var shares = ListSharesInternal(client);
                    Log.Debug("TvSMB", $"自动检测共享: 发现 {shares.Count} 个, 列表=[{string.Join(", ", shares)}]");
                    if (shares.Count > 0)
                        shareName = shares[0];
                    else
                    {
                        Log.Warn("TvSMB", "无法自动检测共享名，且未指定 ShareName");
                        return files;
                    }
                }

                Log.Debug("TvSMB", $"TreeConnect 到共享: {shareName}");
                var fileStore = client.TreeConnect(shareName, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                {
                    Log.Warn("TvSMB", $"TreeConnect 失败: {status}, 共享名={shareName}");

                    // 回退：尝试列出可用共享并使用第一个
                    var shares = ListSharesInternal(client);
                    Log.Debug("TvSMB", $"TreeConnect 回退: 发现共享 {string.Join(", ", shares)}");
                    if (shares.Count > 0 && !shares.Contains(shareName))
                    {
                        shareName = shares[0];
                        fileStore = client.TreeConnect(shareName, out status);
                        if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                        {
                            Log.Warn("TvSMB", $"TreeConnect 回退也失败: {status}, 共享={shareName}");
                            return files;
                        }
                    }
                    else
                    {
                        return files;
                    }
                }

                Log.Debug("TvSMB", $"TreeConnect 成功: {shareName}");

                try
                {
                    // 规范化 SMB 路径
                    var searchPath = NormalizeSmbPath(remotePath);
                    Log.Debug("TvSMB", $"列出目录: 共享={shareName}, 路径={searchPath}");

                    // 尝试列出目录内容
                    var entries = QueryDirectoryEntries(fileStore, searchPath);
                    if (entries != null && entries.Count > 0)
                    {
                        Log.Debug("TvSMB", $"QueryDirectory 返回 {entries.Count} 个条目");
                        foreach (var entry in entries)
                        {
                            if (entry.FileName == "." || entry.FileName == "..") continue;
                            var isDir = (entry.FileAttributes & SmbFileAttributes.Directory) == SmbFileAttributes.Directory;
                            var filePath = BuildSmbFilePath(remotePath, entry.FileName);

                            files.Add(new FileItem
                            {
                                Name = entry.FileName,
                                FullPath = filePath,
                                IsDirectory = isDir,
                                Size = isDir ? 0 : entry.EndOfFile,
                                LastModified = entry.LastWriteTime != DateTime.MinValue
                                    ? entry.LastWriteTime
                                    : (entry.CreationTime != DateTime.MinValue ? entry.CreationTime : DateTime.MinValue),
                                IsHidden = (entry.FileAttributes & SmbFileAttributes.Hidden) == SmbFileAttributes.Hidden,
                            });
                        }
                    }
                    else if (entries != null && entries.Count == 0)
                    {
                        Log.Debug("TvSMB", "目录为空（0 个条目）");
                    }
                    else
                    {
                        Log.Warn("TvSMB", $"QueryDirectory 返回 null（可能 CreateFile 失败或查询失败）");
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("TvSMB", $"列出目录异常: {ex.Message}\n{ex.StackTrace}");
                }
                finally
                {
                    try { fileStore.Disconnect(); } catch { }
                }
            }
            catch (Exception ex)
            {
                Log.Error("TvSMB", $"GetFilesAsync 异常: {ex.Message}\n{ex.StackTrace}");
            }

            Log.Debug("TvSMB", $"GetFilesAsync 返回 {files.Count} 个文件");
            return files
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
    }

    /// <summary>
    /// 列举目录条目，支持多种 SMB 信息类回退
    /// </summary>
    private static List<FileDirectoryQueryResult>? QueryDirectoryEntries(ISMBFileStore fileStore, string searchPath)
    {
        // 打开目录句柄
        object? dirHandle = null;
        try
        {
            Log.Debug("TvSMB", $"CreateFile 打开目录: {searchPath}");
            var openStatus = fileStore.CreateFile(
                out dirHandle, out _,
                searchPath,
                AccessMask.GENERIC_READ,
                SmbFileAttributes.Directory,
                ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete,
                CreateDisposition.FILE_OPEN,
                CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT,
                null);

            if (openStatus != NTStatus.STATUS_SUCCESS || dirHandle == null)
            {
                Log.Warn("TvSMB", $"CreateFile 失败: {openStatus}, 路径={searchPath}");
                return null;
            }

            Log.Debug("TvSMB", "CreateFile 成功，开始 QueryDirectory...");

            // 尝试 FileBothDirectoryInformation（SMB2 首选）
            var queryStatus = fileStore.QueryDirectory(
                out var entries, dirHandle, "*",
                FileInformationClass.FileBothDirectoryInformation);

            if (queryStatus == NTStatus.STATUS_SUCCESS && entries != null && entries.Count > 0)
            {
                Log.Debug("TvSMB", $"FileBothDirectoryInformation 成功: {entries.Count} 条目");
                return NormalizeEntries(entries);
            }
            else
            {
                Log.Debug("TvSMB", $"FileBothDirectoryInformation: status={queryStatus}, count={entries?.Count ?? 0}");
            }

            // 回退：FileDirectoryInformation（SMB1 兼容）
            queryStatus = fileStore.QueryDirectory(
                out entries, dirHandle, "*",
                FileInformationClass.FileDirectoryInformation);

            if (queryStatus == NTStatus.STATUS_SUCCESS && entries != null && entries.Count > 0)
            {
                Log.Debug("TvSMB", $"FileDirectoryInformation 成功: {entries.Count} 条目");
                return NormalizeEntries(entries);
            }
            else
            {
                Log.Debug("TvSMB", $"FileDirectoryInformation: status={queryStatus}, count={entries?.Count ?? 0}");
            }

            // 回退：FileFullDirectoryInformation
            queryStatus = fileStore.QueryDirectory(
                out entries, dirHandle, "*",
                FileInformationClass.FileFullDirectoryInformation);

            if (queryStatus == NTStatus.STATUS_SUCCESS && entries != null && entries.Count > 0)
            {
                Log.Debug("TvSMB", $"FileFullDirectoryInformation 成功: {entries.Count} 条目");
                return NormalizeEntries(entries);
            }
            else
            {
                Log.Debug("TvSMB", $"FileFullDirectoryInformation: status={queryStatus}, count={entries?.Count ?? 0}");
            }

            // 无条目（可能是空目录）
            Log.Debug("TvSMB", "所有 QueryDirectory 信息类均无数据（可能为空目录）");
            return new List<FileDirectoryQueryResult>();
        }
        catch (Exception ex)
        {
            Log.Error("TvSMB", $"QueryDirectoryEntries 异常: {ex.Message}\n{ex.StackTrace}");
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

    /// <summary>
    /// 将 SMBLibrary 的 QueryDirectoryFileInformation 统一转换为自定义结果类型
    /// </summary>
    private static List<FileDirectoryQueryResult> NormalizeEntries(List<QueryDirectoryFileInformation> entries)
    {
        var results = new List<FileDirectoryQueryResult>();
        foreach (var entry in entries)
        {
            if (entry == null) continue;

            string fileName;
            SmbFileAttributes attributes = 0;
            long endOfFile = 0;
            DateTime creationTime = DateTime.MinValue;
            DateTime lastWriteTime = DateTime.MinValue;

            // 根据实际类型提取属性
            if (entry is FileBothDirectoryInformation both)
            {
                fileName = both.FileName ?? string.Empty;
                attributes = both.FileAttributes;
                endOfFile = both.EndOfFile;
                creationTime = both.CreationTime;
                lastWriteTime = both.LastWriteTime;
            }
            else if (entry is FileDirectoryInformation dir)
            {
                fileName = dir.FileName ?? string.Empty;
                attributes = dir.FileAttributes;
                endOfFile = dir.EndOfFile;
                creationTime = dir.CreationTime;
                lastWriteTime = dir.LastWriteTime;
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
            else
            {
                // 使用反射回退
                var fileNameProp = entry.GetType().GetProperty("FileName");
                fileName = (fileNameProp?.GetValue(entry) as string) ?? string.Empty;

                var attrProp = entry.GetType().GetProperty("FileAttributes");
                attributes = attrProp != null ? (SmbFileAttributes)(attrProp.GetValue(entry) ?? 0) : 0;

                var sizeProp = entry.GetType().GetProperty("EndOfFile") ?? entry.GetType().GetProperty("AllocationSize");
                endOfFile = sizeProp != null ? Convert.ToInt64(sizeProp.GetValue(entry) ?? 0) : 0;

                var lwProp = entry.GetType().GetProperty("LastWriteTime");
                if (lwProp?.GetValue(entry) is DateTime lw)
                    lastWriteTime = lw;

                var ctProp = entry.GetType().GetProperty("CreationTime");
                if (ctProp?.GetValue(entry) is DateTime ct)
                    creationTime = ct;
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

    private static string NormalizeSmbPath(string remotePath)
    {
        if (string.IsNullOrEmpty(remotePath))
            return @"\";

        // 统一使用反斜杠（SMB 路径格式）
        var path = remotePath.Replace('/', '\\');

        // 确保以 \ 开头
        if (!path.StartsWith(@"\"))
            path = @"\" + path;

        // 移除末尾多余的反斜杠（保留根目录的单个反斜杠）
        path = path.TrimEnd('\\');
        if (path.Length == 0)
            path = @"\";

        return path;
    }

    private static string BuildSmbFilePath(string currentPath, string fileName)
    {
        var basePath = NormalizeSmbPath(currentPath);
        if (basePath == @"\")
            return @"\" + fileName;
        return basePath + @"\" + fileName;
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
                    if (!s.EndsWith("$")) shares.Add(s);
            }
        }
        catch { }
        return shares;
    }

    /// <summary>
    /// 统一的目录查询结果类型（用于多种 SMB 信息类）
    /// </summary>
    private class FileDirectoryQueryResult
    {
        public string FileName { get; set; } = string.Empty;
        public SmbFileAttributes FileAttributes { get; set; }
        public long EndOfFile { get; set; }
        public DateTime CreationTime { get; set; } = DateTime.MinValue;
        public DateTime LastWriteTime { get; set; } = DateTime.MinValue;
    }

    public async Task<FileOperationResult> DownloadAsync(NetworkShareInfo shareInfo,
        string remotePath, string localPath,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var client = GetClient(shareInfo);
                if (client == null) return FileOperationResult.Fail("未连接到服务器");
                var fileStore = client.TreeConnect(shareInfo.ShareName, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail("无法连接共享");
                try
                {
                    object? handle;
                    var cs = fileStore.CreateFile(out handle, out _, remotePath,
                        AccessMask.GENERIC_READ, 0, ShareAccess.Read,
                        CreateDisposition.FILE_OPEN,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                    if (cs != NTStatus.STATUS_SUCCESS || handle == null)
                        return FileOperationResult.Fail("无法打开远程文件");
                    try
                    {
                        fileStore.GetFileInformation(out var fileInfo, handle, FileInformationClass.FileStandardInformation);
                        long totalSize = (fileInfo as FileStandardInformation)?.EndOfFile ?? 0;
                        using var localStream = new FileStream(localPath, FileMode.Create, FileAccess.Write);
                        long totalRead = 0, offset = 0;
                        var buffer = new byte[65536];
                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var rs = fileStore.ReadFile(out var data, handle, offset, buffer.Length);
                            if (data == null || data.Length == 0) break;
                            localStream.Write(data, 0, data.Length);
                            offset += data.Length;
                            totalRead += data.Length;
                            if (totalSize > 0) progress?.Report((double)totalRead / totalSize * 100);
                            if (rs == NTStatus.STATUS_END_OF_FILE) break;
                        }
                        progress?.Report(100);
                        return FileOperationResult.Ok();
                    }
                    finally { fileStore.CloseFile(handle); }
                }
                finally { fileStore.Disconnect(); }
            }
            catch (OperationCanceledException) { return FileOperationResult.Fail("下载已取消"); }
            catch (Exception ex) { return FileOperationResult.Fail("下载失败", ex.Message); }
        }, cancellationToken);
    }

    public async Task<FileOperationResult> UploadAsync(NetworkShareInfo shareInfo,
        string localPath, string remotePath,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(localPath)) return FileOperationResult.Fail("本地文件不存在");
                var client = GetClient(shareInfo);
                if (client == null) return FileOperationResult.Fail("未连接到服务器");
                var fileStore = client.TreeConnect(shareInfo.ShareName, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail("无法连接共享");
                try
                {
                    long totalSize = new System.IO.FileInfo(localPath).Length;
                    object? handle;
                    var cs = fileStore.CreateFile(out handle, out _, remotePath,
                        AccessMask.GENERIC_WRITE | AccessMask.GENERIC_READ, 0,
                        ShareAccess.None, CreateDisposition.FILE_OVERWRITE_IF,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                    if (cs != NTStatus.STATUS_SUCCESS || handle == null)
                        return FileOperationResult.Fail("无法创建远程文件");
                    try
                    {
                        using var localStream = new FileStream(localPath, FileMode.Open, FileAccess.Read);
                        long totalWritten = 0;
                        var buffer = new byte[65536];
                        int bytesRead;
                        while ((bytesRead = localStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var data = new byte[bytesRead];
                            Array.Copy(buffer, data, bytesRead);
                            var ws = fileStore.WriteFile(out _, handle, totalWritten, data);
                            if (ws != NTStatus.STATUS_SUCCESS)
                                return FileOperationResult.Fail("写入失败");
                            totalWritten += bytesRead;
                            progress?.Report((double)totalWritten / totalSize * 100);
                        }
                        progress?.Report(100);
                        return FileOperationResult.Ok();
                    }
                    finally { fileStore.CloseFile(handle); }
                }
                finally { fileStore.Disconnect(); }
            }
            catch (OperationCanceledException) { return FileOperationResult.Fail("上传已取消"); }
            catch (Exception ex) { return FileOperationResult.Fail("上传失败", ex.Message); }
        }, cancellationToken);
    }

    public Task<FileOperationResult> CreateDirectoryAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                var client = GetClient(shareInfo);
                if (client == null) return FileOperationResult.Fail("未连接到服务器");
                var fileStore = client.TreeConnect(shareInfo.ShareName, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail("无法连接共享");
                try
                {
                    object? handle;
                    var cs = fileStore.CreateFile(out handle, out _, remotePath,
                        AccessMask.GENERIC_WRITE, SmbFileAttributes.Directory,
                        ShareAccess.None, CreateDisposition.FILE_CREATE,
                        CreateOptions.FILE_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                    if (cs == NTStatus.STATUS_SUCCESS && handle != null)
                        fileStore.CloseFile(handle);
                    return cs == NTStatus.STATUS_SUCCESS
                        ? FileOperationResult.Ok()
                        : FileOperationResult.Fail("创建文件夹失败");
                }
                finally { fileStore.Disconnect(); }
            }
            catch (Exception ex) { return FileOperationResult.Fail("创建失败", ex.Message); }
        });
    }

    public Task<FileOperationResult> DeleteAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                var client = GetClient(shareInfo);
                if (client == null) return FileOperationResult.Fail("未连接到服务器");
                var fileStore = client.TreeConnect(shareInfo.ShareName, out var status);
                if (status != NTStatus.STATUS_SUCCESS || fileStore == null)
                    return FileOperationResult.Fail("无法连接共享");
                try
                {
                    object? handle;
                    var cs = fileStore.CreateFile(out handle, out _, remotePath,
                        AccessMask.DELETE, 0, ShareAccess.None,
                        CreateDisposition.FILE_OPEN,
                        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_DELETE_ON_CLOSE
                        | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                    if (cs == NTStatus.STATUS_SUCCESS && handle != null)
                        fileStore.CloseFile(handle);
                    return cs == NTStatus.STATUS_SUCCESS
                        ? FileOperationResult.Ok()
                        : FileOperationResult.Fail("删除失败");
                }
                finally { fileStore.Disconnect(); }
            }
            catch (Exception ex) { return FileOperationResult.Fail("删除失败", ex.Message); }
        });
    }

    public bool IsConnected(NetworkShareInfo shareInfo)
    {
        lock (_lock) { return _activeClients.ContainsKey(GetClientKey(shareInfo)); }
    }

    #region Helpers

    private ISMBClient? GetClient(NetworkShareInfo si)
    {
        lock (_lock)
        {
            // 尝试 host/shareName 精确匹配
            var fullKey = GetClientKey(si);
            if (_activeClients.TryGetValue(fullKey, out var c))
                return c;

            // 尝试仅 host 匹配
            if (!string.IsNullOrEmpty(si.Host) && _activeClients.TryGetValue(si.Host, out c))
                return c;

            // 遍历查找匹配 host 的任意客户端
            foreach (var kv in _activeClients)
            {
                if (kv.Key.StartsWith(si.Host + "/") || kv.Key == si.Host)
                    return kv.Value;
            }
        }
        return null;
    }

    private ISMBClient? GetClientForHost(string host)
    {
        return GetClient(new NetworkShareInfo { Host = host });
    }

    private static string GetClientKey(NetworkShareInfo si) => $"{si.Host}/{si.ShareName}";

    private static bool TryDetectSMB(string ip, out string? hostName)
    {
        hostName = null;
        try
        {
            // 先尝试 SMB 端口 445 (SMB2/3)，再尝试 139 (NetBIOS)
            foreach (var port in new[] { 445, 139 })
            {
                try
                {
                    using var tcp = new TcpClient();
                    var ar = tcp.BeginConnect(ip, port, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(500)))
                    {
                        tcp.EndConnect(ar);
                        hostName = ip;
                        Log.Debug("TvSMB", $"发现 SMB 主机: {ip}:{port}");
                        return true;
                    }
                }
                catch
                {
                    // 端口不可达，尝试下一个
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// 获取本机局域网 IP 地址（遍历网络接口，Android 兼容）
    /// </summary>
    private static IPAddress? GetLocalIPAddress()
    {
        try
        {
            // 方案1：遍历网络接口（Android 上最可靠）
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                // 跳过回环、隧道、未连接的接口
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;

                foreach (var ip in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork
                        && !IPAddress.IsLoopback(ip.Address))
                    {
                        Log.Debug("TvSMB", $"本机 IP: {ip.Address} (接口: {ni.Name})");
                        return ip.Address;
                    }
                }
            }

            // 方案2：回退到 DNS 方式
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(ip))
                {
                    Log.Debug("TvSMB", $"本机 IP (DNS): {ip}");
                    return ip;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TvSMB", $"获取本机 IP 失败: {ex.Message}");
        }
        return null;
    }

    #endregion
}

