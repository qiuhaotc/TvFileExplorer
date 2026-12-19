using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Android.Util;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;

namespace TvFileExplorer.Services;

/// <summary>
/// 原生 FTP 网络共享服务（零第三方依赖，支持 UTF-8、EPSV/PASV、MLSD + Unix/Windows LIST 解析）
/// 完美兼容 .NET Android TrimMode=full
/// </summary>
public class AndroidFtpService : INetworkShareService
{
    private const int ConnectTimeoutMs = 8000;
    private const int IoTimeoutMs = 15000;

    // 仅追踪已验证连接的配置状态（FTP 每次操作建立轻量级独立会话，彻底避免多线程/空闲断线死锁）
    private readonly HashSet<string> _connectedKeys = new();
    private readonly object _lock = new();

    public string? LastError { get; private set; }

    public async Task<List<NetworkShareInfo>> ScanNetworkAsync(CancellationToken cancellationToken = default)
    {
        var hosts = new List<NetworkShareInfo>();
        try
        {
            var localIp = AndroidSmbService.GetLocalIPAddress();
            var localIpStr = localIp?.ToString();
            if (string.IsNullOrEmpty(localIpStr)) return hosts;

            var parts = localIpStr.Split('.');
            if (parts.Length != 4) return hosts;

            var prefix = $"{parts[0]}.{parts[1]}.{parts[2]}.";
            using var semaphore = new SemaphoreSlim(64, 64);
            var tasks = new List<Task>(254);

            for (int i = 1; i <= 254; i++)
            {
                var testIp = $"{prefix}{i}";
                if (testIp == localIpStr) continue;

                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (await TryDetectTcpPortAsync(testIp, 21, 500, cancellationToken).ConfigureAwait(false))
                        {
                            lock (hosts)
                            {
                                hosts.Add(new NetworkShareInfo
                                {
                                    Protocol = NetworkProtocol.Ftp,
                                    Host = testIp,
                                    Port = 21,
                                    ShareName = "/",
                                    IsWorkgroupHost = true,
                                });
                            }
                        }
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }, cancellationToken));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
            hosts = hosts.OrderBy(h => h.Host, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (OperationCanceledException)
        {
            // 扫描取消
        }
        catch (Exception ex)
        {
            LastError = LocaleHelper.GetString(Resource.String.ftp_err_scan, ex.Message);
            Log.Error("TvFTP", LastError);
        }
        return hosts;
    }

    private static async Task<bool> TryDetectTcpPortAsync(string ip, int port, int timeoutMs, CancellationToken cancellationToken)
    {
        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutMs);
            await tcp.ConnectAsync(ip, port, timeoutCts.Token).ConfigureAwait(false);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    public Task<bool> ConnectAsync(NetworkShareInfo shareInfo)
    {
        return Task.Run(() =>
        {
            LastError = null;
            try
            {
                using var session = OpenSession(shareInfo);
                var initialPath = CombineFtpPath(shareInfo.ShareName, string.Empty);
                if (!string.IsNullOrEmpty(initialPath) && initialPath != "/")
                {
                    var cwdResp = session.SendCommand($"CWD {initialPath}");
                    if (!cwdResp.IsSuccess)
                    {
                        LastError = LocaleHelper.GetString(Resource.String.ftp_err_initial_dir, initialPath, cwdResp.Message);
                        return false;
                    }
                }

                lock (_lock)
                {
                    _connectedKeys.Add(GetKey(shareInfo));
                }

                Log.Info("TvFTP", $"FTP 连接成功: {shareInfo.DisplayName}");
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Log.Warn("TvFTP", $"FTP 连接失败: {ex.Message}");
                return false;
            }
        });
    }

    public Task DisconnectAsync(NetworkShareInfo shareInfo)
    {
        lock (_lock)
        {
            _connectedKeys.Remove(GetKey(shareInfo));
        }
        return Task.CompletedTask;
    }

    public Task<List<string>> ListSharesAsync(string host)
    {
        return Task.FromResult(new List<string> { "/" });
    }

    public Task<List<FileItem>> GetFilesAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            LastError = null;
            var items = new List<FileItem>();
            try
            {
                using var session = OpenSession(shareInfo);
                var fullFtpPath = CombineFtpPath(shareInfo.ShareName, remotePath);

                // 先 CWD 到目标目录，避免路径带空格时 LIST/MLSD 参数兼容问题
                var cwd = session.SendCommand($"CWD {fullFtpPath}");
                if (!cwd.IsSuccess)
                {
                    LastError = LocaleHelper.GetString(Resource.String.ftp_err_enter_dir, fullFtpPath, cwd.Message);
                    return items;
                }

                // 优先尝试 MLSD（标准化机器可读）
                List<string>? mlsdLines = TryListingCommand(session, "MLSD");
                if (mlsdLines != null)
                {
                    items = ParseMlsdListing(mlsdLines, shareInfo, remotePath);
                }
                else
                {
                    // 回退到 LIST
                    var listLines = TryListingCommand(session, "LIST");
                    if (listLines != null)
                    {
                        items = ParseClassicListing(listLines, shareInfo, remotePath);
                    }
                    else
                    {
                        LastError = LocaleHelper.GetString(Resource.String.ftp_err_no_list_cmd);
                    }
                }

                lock (_lock)
                {
                    _connectedKeys.Add(GetKey(shareInfo));
                }
            }
            catch (Exception ex)
            {
                LastError = LocaleHelper.GetString(Resource.String.ftp_err_read_dir, ex.Message);
                Log.Error("TvFTP", LastError);
            }

            return items
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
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
                using var session = OpenSession(shareInfo);
                var fullFtpPath = CombineFtpPath(shareInfo.ShareName, remotePath);

                // 尝试获取文件大小用于进度条
                long totalSize = 0;
                var sizeResp = session.SendCommand($"SIZE {fullFtpPath}");
                if (sizeResp.Code == 213)
                {
                    var tokens = sizeResp.Message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length >= 2 && long.TryParse(tokens[1], out var parsedSize))
                        totalSize = parsedSize;
                }

                using var dataClient = session.OpenPassiveDataConnection();
                var retrResp = session.SendCommand($"RETR {fullFtpPath}");
                if (!retrResp.IsPreliminary)
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_cannot_download, retrResp.Message));

                var dir = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                using (var dataStream = dataClient.GetStream())
                using (var localStream = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    dataStream.ReadTimeout = IoTimeoutMs;
                    var buffer = new byte[65536];
                    long totalRead = 0;
                    int read;
                    while ((read = dataStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        localStream.Write(buffer, 0, read);
                        totalRead += read;
                        if (totalSize > 0)
                            progress?.Report(Math.Min(100, (double)totalRead / totalSize * 100));
                    }
                }

                var finalResp = session.ReadResponse();
                if (!finalResp.IsSuccess)
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_download_incomplete, finalResp.Message));

                progress?.Report(100);
                return FileOperationResult.Ok();
            }
            catch (OperationCanceledException)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_download_cancelled));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_download_failed), ex.Message);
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
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_local_not_found));

                using var session = OpenSession(shareInfo);
                var fullFtpPath = CombineFtpPath(shareInfo.ShareName, remotePath);
                long totalSize = new FileInfo(localPath).Length;

                using var dataClient = session.OpenPassiveDataConnection();
                var storResp = session.SendCommand($"STOR {fullFtpPath}");
                if (!storResp.IsPreliminary)
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_cannot_upload, storResp.Message));

                using (var dataStream = dataClient.GetStream())
                using (var localStream = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    dataStream.WriteTimeout = IoTimeoutMs;
                    var buffer = new byte[65536];
                    long totalWritten = 0;
                    int read;
                    while ((read = localStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        dataStream.Write(buffer, 0, read);
                        totalWritten += read;
                        if (totalSize > 0)
                            progress?.Report(Math.Min(100, (double)totalWritten / totalSize * 100));
                    }
                    dataStream.Flush();
                }

                var finalResp = session.ReadResponse();
                if (!finalResp.IsSuccess)
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_upload_failed_detail, finalResp.Message));

                progress?.Report(100);
                return FileOperationResult.Ok();
            }
            catch (OperationCanceledException)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_upload_cancelled));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_upload_failed), ex.Message);
            }
        }, cancellationToken);
    }

    public Task<FileOperationResult> CreateDirectoryAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                using var session = OpenSession(shareInfo);
                var fullFtpPath = CombineFtpPath(shareInfo.ShareName, remotePath);
                var resp = session.SendCommand($"MKD {fullFtpPath}");
                return resp.IsSuccess
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_create_dir, resp.Message));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_create_failed), ex.Message);
            }
        });
    }

    public Task<FileOperationResult> DeleteAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        return Task.Run(() =>
        {
            try
            {
                using var session = OpenSession(shareInfo);
                var fullFtpPath = CombineFtpPath(shareInfo.ShareName, remotePath);

                // 先按文件删除
                var resp = session.SendCommand($"DELE {fullFtpPath}");
                if (resp.IsSuccess) return FileOperationResult.Ok();

                // 失败则尝试按目录删除
                var rmdResp = session.SendCommand($"RMD {fullFtpPath}");
                return rmdResp.IsSuccess
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.ftp_err_delete_failed_detail, rmdResp.Message));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_delete_failed), ex.Message);
            }
        });
    }

    public bool IsConnected(NetworkShareInfo shareInfo)
    {
        lock (_lock)
        {
            return _connectedKeys.Contains(GetKey(shareInfo));
        }
    }

    #region FTP Protocol Session

    private static FtpSession OpenSession(NetworkShareInfo shareInfo)
    {
        if (string.IsNullOrWhiteSpace(shareInfo.Host))
            throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.smb_err_empty_host));

        var host = shareInfo.Host.Trim();
        var port = shareInfo.EffectivePort;

        var session = new FtpSession(host, port);
        try
        {
            session.Connect();

            string user = shareInfo.UseAnonymous || string.IsNullOrWhiteSpace(shareInfo.Username)
                ? "anonymous"
                : shareInfo.Username.Trim();
            string pass = shareInfo.UseAnonymous || string.IsNullOrWhiteSpace(shareInfo.Username)
                ? "anonymous@tv.local"
                : (shareInfo.Password ?? string.Empty);

            var userResp = session.SendCommand($"USER {user}");
            if (userResp.Code == 331)
            {
                var passResp = session.SendCommand($"PASS {pass}");
                if (!passResp.IsSuccess)
                    throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.ftp_err_login_failed, passResp.Code, passResp.Message));
            }
            else if (!userResp.IsSuccess)
            {
                throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.ftp_err_user_rejected, userResp.Code, userResp.Message));
            }

            // 尝试启用 UTF-8 支持中文文件名（不支持的服务器会返回 5xx，安全忽略）
            try { session.SendCommand("OPTS UTF8 ON"); } catch { }

            // 使用二进制模式
            session.SendCommand("TYPE I");

            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static List<string>? TryListingCommand(FtpSession session, string command)
    {
        try
        {
            using var dataClient = session.OpenPassiveDataConnection();
            var resp = session.SendCommand(command);
            if (!resp.IsPreliminary)
                return null;

            var lines = new List<string>();
            using (var stream = dataClient.GetStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                stream.ReadTimeout = IoTimeoutMs;
                while (reader.ReadLine() is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        lines.Add(line);
                }
            }

            session.ReadResponse();
            return lines;
        }
        catch
        {
            return null;
        }
    }

    private sealed class FtpSession : IDisposable
    {
        private readonly string _host;
        private readonly int _port;
        private TcpClient? _controlClient;
        private StreamReader? _reader;
        private StreamWriter? _writer;

        public FtpSession(string host, int port)
        {
            _host = host;
            _port = port;
        }

        public void Connect()
        {
            _controlClient = new TcpClient();
            var ar = _controlClient.BeginConnect(_host, _port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(ConnectTimeoutMs)))
            {
                throw new TimeoutException(LocaleHelper.GetString(Resource.String.ftp_err_timeout, _host, _port));
            }
            _controlClient.EndConnect(ar);
            _controlClient.ReceiveTimeout = IoTimeoutMs;
            _controlClient.SendTimeout = IoTimeoutMs;

            var stream = _controlClient.GetStream();
            _reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
            _writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true
            };

            var welcome = ReadResponse();
            if (!welcome.IsSuccess)
                throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.ftp_err_refused, welcome.Message));
        }

        public FtpResponse SendCommand(string command)
        {
            if (_writer == null)
                throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.ftp_err_no_control));

            _writer.WriteLine(command);
            return ReadResponse();
        }

        public FtpResponse ReadResponse()
        {
            if (_reader == null)
                throw new InvalidOperationException(LocaleHelper.GetString(Resource.String.ftp_err_no_control));

            var sb = new StringBuilder();
            int code = 0;
            string? firstLine = _reader.ReadLine();
            if (firstLine == null)
                throw new IOException(LocaleHelper.GetString(Resource.String.ftp_err_disconnected));

            sb.AppendLine(firstLine);
            if (firstLine.Length >= 3 && int.TryParse(firstLine[..3], out code))
            {
                // 处理多行响应（如 220-Welcome... 直到 220 Done）
                if (firstLine.Length >= 4 && firstLine[3] == '-')
                {
                    string endPrefix = $"{code:000} ";
                    while (_reader.ReadLine() is { } line)
                    {
                        sb.AppendLine(line);
                        if (line.StartsWith(endPrefix, StringComparison.Ordinal))
                            break;
                    }
                }
            }

            return new FtpResponse(code, sb.ToString().Trim());
        }

        public TcpClient OpenPassiveDataConnection()
        {
            // 优先 EPSV（完美穿透 NAT，直接返回端口）
            var epsv = SendCommand("EPSV");
            if (epsv.Code == 229)
            {
                var match = Regex.Match(epsv.Message, @"\|\|\|(\d+)\|");
                if (match.Success && int.TryParse(match.Groups[1].Value, out int dataPort))
                {
                    return ConnectDataSocket(_host, dataPort);
                }
            }

            // 回退 PASV
            var pasv = SendCommand("PASV");
            if (pasv.Code != 227)
                throw new InvalidOperationException($"进入被动模式失败: {pasv.Message}");

            var m = Regex.Match(pasv.Message, @"(\d+),(\d+),(\d+),(\d+),(\d+),(\d+)");
            if (!m.Success)
                throw new InvalidOperationException($"无法解析 PASV 地址: {pasv.Message}");

            int p1 = int.Parse(m.Groups[5].Value);
            int p2 = int.Parse(m.Groups[6].Value);
            int port = p1 * 256 + p2;

            // 使用控制连接对应的服务器 Host（规避路由器/NAS 返回 0.0.0.0 或内网虚拟 IP 的坑）
            return ConnectDataSocket(_host, port);
        }

        private static TcpClient ConnectDataSocket(string host, int port)
        {
            var client = new TcpClient();
            var ar = client.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(ConnectTimeoutMs)))
            {
                client.Dispose();
                throw new TimeoutException($"连接数据端口 {host}:{port} 超时");
            }
            client.EndConnect(ar);
            client.ReceiveTimeout = IoTimeoutMs;
            client.SendTimeout = IoTimeoutMs;
            return client;
        }

        public void Dispose()
        {
            try { _writer?.WriteLine("QUIT"); } catch { }
            try { _writer?.Dispose(); } catch { }
            try { _reader?.Dispose(); } catch { }
            try { _controlClient?.Dispose(); } catch { }
        }
    }

    private readonly record struct FtpResponse(int Code, string Message)
    {
        public bool IsPreliminary => Code >= 100 && Code < 200;
        public bool IsSuccess => Code >= 200 && Code < 300;
    }

    #endregion

    #region Directory Listing Parsers

    private static List<FileItem> ParseMlsdListing(List<string> lines, NetworkShareInfo shareInfo, string currentVirtualPath)
    {
        var items = new List<FileItem>();
        foreach (var line in lines)
        {
            int spaceIdx = line.IndexOf(' ');
            if (spaceIdx <= 0 || spaceIdx >= line.Length - 1) continue;

            var factsPart = line[..spaceIdx];
            var name = line[(spaceIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;

            bool isDir = false;
            long size = 0;
            DateTime modified = DateTime.MinValue;
            DateTime created = DateTime.MinValue;

            foreach (var fact in factsPart.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = fact.IndexOf('=');
                if (eq <= 0) continue;
                var key = fact[..eq].Trim().ToLowerInvariant();
                var val = fact[(eq + 1)..].Trim();

                if (key == "type")
                {
                    if (val.Equals("cdir", StringComparison.OrdinalIgnoreCase) ||
                        val.Equals("pdir", StringComparison.OrdinalIgnoreCase))
                    {
                        name = string.Empty;
                        break;
                    }
                    isDir = val.Equals("dir", StringComparison.OrdinalIgnoreCase);
                }
                else if (key == "size" && long.TryParse(val, out var s))
                {
                    size = s;
                }
                else if (key == "modify" && val.Length >= 14)
                {
                    if (DateTime.TryParseExact(val[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
                    {
                        modified = dt.ToLocalTime();
                    }
                }
                else if (key == "create" && val.Length >= 14)
                {
                    if (DateTime.TryParseExact(val[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
                    {
                        created = dt.ToLocalTime();
                    }
                }
            }

            if (string.IsNullOrEmpty(name)) continue;

            items.Add(new FileItem
            {
                Name = name,
                FullPath = BuildChildVirtualPath(currentVirtualPath, name),
                IsDirectory = isDir,
                Size = isDir ? 0 : size,
                LastModified = modified,
                CreatedTime = created,
                IsHidden = name.StartsWith('.'),
                NetworkShareId = shareInfo.Id,
                NetworkProtocol = NetworkProtocol.Ftp,
            });
        }

        return items;
    }

    private static readonly Regex UnixListRegex = new(
        @"^([d\-lcbps])([rwxstST\-]{9})\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(\w{3}\s+\d{1,2}\s+(?:\d{2}:\d{2}|\d{4}))\s+(.+)$",
        RegexOptions.Compiled);

    private static readonly Regex DosListRegex = new(
        @"^(\d{2}-\d{2}-\d{2,4})\s+(\d{2}:\d{2}(?:AM|PM)?)\s+(<DIR>|\d+)\s+(.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static List<FileItem> ParseClassicListing(List<string> lines, NetworkShareInfo shareInfo, string currentVirtualPath)
    {
        var items = new List<FileItem>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("total ", StringComparison.OrdinalIgnoreCase))
                continue;

            bool isDir = false;
            long size = 0;
            DateTime modified = DateTime.MinValue;
            string name = string.Empty;

            var unix = UnixListRegex.Match(line);
            if (unix.Success)
            {
                char typeChar = unix.Groups[1].Value[0];
                isDir = typeChar == 'd' || typeChar == 'l';
                long.TryParse(unix.Groups[3].Value, out size);
                name = unix.Groups[5].Value.Trim();
                if (typeChar == 'l' && name.Contains(" -> "))
                    name = name[..name.IndexOf(" -> ", StringComparison.Ordinal)];
                DateTime.TryParse(unix.Groups[4].Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out modified);
            }
            else
            {
                var dos = DosListRegex.Match(line);
                if (dos.Success)
                {
                    var sizeOrDir = dos.Groups[3].Value;
                    isDir = sizeOrDir.Equals("<DIR>", StringComparison.OrdinalIgnoreCase);
                    if (!isDir) long.TryParse(sizeOrDir, out size);
                    name = dos.Groups[4].Value.Trim();
                    DateTime.TryParse($"{dos.Groups[1].Value} {dos.Groups[2].Value}", CultureInfo.InvariantCulture, DateTimeStyles.None, out modified);
                }
            }

            if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                continue;

            items.Add(new FileItem
            {
                Name = name,
                FullPath = BuildChildVirtualPath(currentVirtualPath, name),
                IsDirectory = isDir,
                Size = isDir ? 0 : size,
                LastModified = modified,
                IsHidden = name.StartsWith('.'),
                NetworkShareId = shareInfo.Id,
                NetworkProtocol = NetworkProtocol.Ftp,
            });
        }

        return items;
    }

    private static string CombineFtpPath(string? baseDir, string? subPath)
    {
        var b = (baseDir ?? string.Empty).Replace('\\', '/').Trim('/');
        var s = (subPath ?? string.Empty).Replace('\\', '/').Trim('/');

        if (string.IsNullOrEmpty(b) && string.IsNullOrEmpty(s)) return "/";
        if (string.IsNullOrEmpty(b)) return "/" + s;
        if (string.IsNullOrEmpty(s)) return "/" + b;
        return "/" + b + "/" + s;
    }

    private static string BuildChildVirtualPath(string currentVirtualPath, string childName)
    {
        var clean = (currentVirtualPath ?? string.Empty).Replace('\\', '/').Trim('/');
        return string.IsNullOrEmpty(clean) ? "/" + childName : "/" + clean + "/" + childName;
    }

    private static string GetKey(NetworkShareInfo si)
    {
        return $"{si.Host.Trim().ToLowerInvariant()}|{si.EffectivePort}|{si.ShareName.Trim()}|{si.Username?.Trim() ?? ""}";
    }

    #endregion
}
