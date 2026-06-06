using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.ViewModels;

/// <summary>
/// 网络共享 ViewModel
/// </summary>
public partial class NetworkShareViewModel : ObservableObject
{
    private readonly INetworkShareService _networkService;

    public NetworkShareViewModel(INetworkShareService networkService)
    {
        _networkService = networkService;
    }

    [ObservableProperty]
    private ObservableCollection<NetworkShareInfo> _discoveredHosts = new();

    [ObservableProperty]
    private ObservableCollection<FileItem> _remoteFiles = new();

    [ObservableProperty]
    private NetworkShareInfo? _selectedShare;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _statusText = "未连接";

    [ObservableProperty]
    private string _username = "guest";

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _hostInput = string.Empty;

    [ObservableProperty]
    private string _remotePath = string.Empty;

    /// <summary>扫描局域网</summary>
    [RelayCommand]
    private async Task ScanNetworkAsync()
    {
        IsScanning = true;
        StatusText = "扫描中...";

        try
        {
            // TODO: 第五阶段实现 - 使用 SMBLibrary 进行 NetBIOS 广播
            var hosts = await _networkService.ScanNetworkAsync();
            DiscoveredHosts = new ObservableCollection<NetworkShareInfo>(hosts);
            StatusText = $"发现 {hosts.Count} 台主机";
        }
        catch (Exception ex)
        {
            StatusText = $"扫描失败: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>连接到网络共享</summary>
    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (string.IsNullOrWhiteSpace(HostInput))
        {
            StatusText = "请输入主机地址";
            return;
        }

        IsScanning = true;
        StatusText = "连接中...";

        try
        {
            var shareInfo = new NetworkShareInfo
            {
                Host = HostInput.Trim(),
                ShareName = RemotePath?.Trim() ?? string.Empty,
                Username = Username?.Trim() ?? "guest",
                Password = Password?.Trim() ?? string.Empty,
            };

            var success = await _networkService.ConnectAsync(shareInfo);
            if (success)
            {
                IsConnected = true;
                SelectedShare = shareInfo;
                StatusText = "已连接";

                // 如果未指定共享名，先列出可用共享
                if (string.IsNullOrEmpty(shareInfo.ShareName))
                {
                    var shares = await _networkService.ListSharesAsync(shareInfo.Host);
                    if (shares.Count > 0)
                    {
                        shareInfo.ShareName = shares[0];
                        SelectedShare = shareInfo;
                    }
                }

                await LoadRemoteFilesAsync();
            }
            else
            {
                StatusText = "连接失败，请检查地址和凭据";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"连接失败: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>断开连接</summary>
    [RelayCommand]
    private async Task DisconnectAsync()
    {
        if (SelectedShare != null)
        {
            await _networkService.DisconnectAsync(SelectedShare);
            IsConnected = false;
            SelectedShare = null;
            RemoteFiles.Clear();
            StatusText = "已断开";
        }
    }

    /// <summary>加载远程文件列表</summary>
    [RelayCommand]
    private async Task LoadRemoteFilesAsync()
    {
        if (SelectedShare == null) return;

        try
        {
            var files = await _networkService.GetFilesAsync(SelectedShare, RemotePath);
            RemoteFiles = new ObservableCollection<FileItem>(files);
            StatusText = $"{files.Count} 个项目";
        }
        catch (Exception ex)
        {
            StatusText = $"加载失败: {ex.Message}";
        }
    }

    /// <summary>下载文件</summary>
    public async Task<bool> DownloadAsync(string remotePath, string localPath)
    {
        if (SelectedShare == null) return false;

        IsScanning = true;
        StatusText = "下载中...";

        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText = $"下载中... {p:F0}%";
            });

            var result = await _networkService.DownloadAsync(SelectedShare, remotePath, localPath, progress);
            StatusText = result.Success ? "下载完成" : $"下载失败: {result.Message}";
            return result.Success;
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>上传文件</summary>
    public async Task<bool> UploadAsync(string localPath, string remotePath)
    {
        if (SelectedShare == null) return false;

        IsScanning = true;
        StatusText = "上传中...";

        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText = $"上传中... {p:F0}%";
            });

            var result = await _networkService.UploadAsync(SelectedShare, localPath, remotePath, progress);
            StatusText = result.Success ? "上传完成" : $"上传失败: {result.Message}";
            return result.Success;
        }
        finally
        {
            IsScanning = false;
        }
    }
}
