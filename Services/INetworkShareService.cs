using TvFileExplorer.Models;

namespace TvFileExplorer.Services;

/// <summary>
/// 网络共享服务接口 (SMB/CIFS 与 FTP)
/// </summary>
public interface INetworkShareService
{
    /// <summary>最近一次操作失败的详细错误信息</summary>
    string? LastError { get; }

    /// <summary>扫描局域网中的 SMB / FTP 主机</summary>
    Task<List<NetworkShareInfo>> ScanNetworkAsync(CancellationToken cancellationToken = default);

    /// <summary>连接到网络共享</summary>
    Task<bool> ConnectAsync(NetworkShareInfo shareInfo);

    /// <summary>断开连接</summary>
    Task DisconnectAsync(NetworkShareInfo shareInfo);

    /// <summary>列举共享文件夹</summary>
    Task<List<string>> ListSharesAsync(string host);

    /// <summary>获取网络共享中的文件列表</summary>
    Task<List<FileItem>> GetFilesAsync(NetworkShareInfo shareInfo, string remotePath);

    /// <summary>从网络共享下载文件到本地</summary>
    Task<Models.FileOperationResult> DownloadAsync(NetworkShareInfo shareInfo,
        string remotePath, string localPath,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>上传本地文件到网络共享</summary>
    Task<Models.FileOperationResult> UploadAsync(NetworkShareInfo shareInfo,
        string localPath, string remotePath,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>在网络共享中创建文件夹</summary>
    Task<Models.FileOperationResult> CreateDirectoryAsync(NetworkShareInfo shareInfo, string remotePath);

    /// <summary>在网络共享中删除文件</summary>
    Task<Models.FileOperationResult> DeleteAsync(NetworkShareInfo shareInfo, string remotePath);

    /// <summary>检查是否已连接</summary>
    bool IsConnected(NetworkShareInfo shareInfo);
}
