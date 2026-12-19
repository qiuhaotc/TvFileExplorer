using TvFileExplorer.Models;

namespace TvFileExplorer.Services;

/// <summary>
/// 统一网络共享服务路由器：根据协议自动分发至 SMB 服务或 FTP 服务
/// </summary>
public class UnifiedNetworkShareService : INetworkShareService
{
    private readonly AndroidSmbService _smbService;
    private readonly AndroidFtpService _ftpService;
    private string? _lastError;

    public UnifiedNetworkShareService(AndroidSmbService smbService, AndroidFtpService ftpService)
    {
        _smbService = smbService;
        _ftpService = ftpService;
    }

    public string? LastError => _lastError;

    private INetworkShareService GetService(NetworkShareInfo shareInfo) =>
        shareInfo.Protocol == NetworkProtocol.Ftp ? _ftpService : _smbService;

    public async Task<List<NetworkShareInfo>> ScanNetworkAsync(CancellationToken cancellationToken = default)
    {
        var smbTask = _smbService.ScanNetworkAsync(cancellationToken);
        var ftpTask = _ftpService.ScanNetworkAsync(cancellationToken);

        var results = await Task.WhenAll(smbTask, ftpTask);
        var combined = new List<NetworkShareInfo>();
        combined.AddRange(results[0]);
        combined.AddRange(results[1]);

        _lastError = combined.Count == 0 ? (_smbService.LastError ?? _ftpService.LastError) : null;
        return combined;
    }

    public async Task<bool> ConnectAsync(NetworkShareInfo shareInfo)
    {
        var svc = GetService(shareInfo);
        var ok = await svc.ConnectAsync(shareInfo);
        _lastError = ok ? null : svc.LastError;
        return ok;
    }

    public Task DisconnectAsync(NetworkShareInfo shareInfo)
    {
        return GetService(shareInfo).DisconnectAsync(shareInfo);
    }

    public Task<List<string>> ListSharesAsync(string host)
    {
        return _smbService.ListSharesAsync(host);
    }

    public async Task<List<FileItem>> GetFilesAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        var svc = GetService(shareInfo);
        var files = await svc.GetFilesAsync(shareInfo, remotePath);
        _lastError = svc.LastError;
        return files;
    }

    public async Task<FileOperationResult> DownloadAsync(
        NetworkShareInfo shareInfo,
        string remotePath,
        string localPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var svc = GetService(shareInfo);
        var res = await svc.DownloadAsync(shareInfo, remotePath, localPath, progress, cancellationToken);
        _lastError = res.Success ? null : res.Message;
        return res;
    }

    public async Task<FileOperationResult> UploadAsync(
        NetworkShareInfo shareInfo,
        string localPath,
        string remotePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var svc = GetService(shareInfo);
        var res = await svc.UploadAsync(shareInfo, localPath, remotePath, progress, cancellationToken);
        _lastError = res.Success ? null : res.Message;
        return res;
    }

    public async Task<FileOperationResult> CreateDirectoryAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        var svc = GetService(shareInfo);
        var res = await svc.CreateDirectoryAsync(shareInfo, remotePath);
        _lastError = res.Success ? null : res.Message;
        return res;
    }

    public async Task<FileOperationResult> DeleteAsync(NetworkShareInfo shareInfo, string remotePath)
    {
        var svc = GetService(shareInfo);
        var res = await svc.DeleteAsync(shareInfo, remotePath);
        _lastError = res.Success ? null : res.Message;
        return res;
    }

    public bool IsConnected(NetworkShareInfo shareInfo)
    {
        return GetService(shareInfo).IsConnected(shareInfo);
    }
}
