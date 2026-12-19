using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TvFileExplorer.Helpers;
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
    private string _statusText = LocaleHelper.GetString(Resource.String.network_status_disconnected);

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
        StatusText = LocaleHelper.GetString(Resource.String.vm_scanning);

        try
        {
            var hosts = await _networkService.ScanNetworkAsync();
            DiscoveredHosts = new ObservableCollection<NetworkShareInfo>(hosts);
            StatusText = LocaleHelper.GetString(Resource.String.vm_found_hosts, hosts.Count);
        }
        catch (Exception ex)
        {
            StatusText = LocaleHelper.GetString(Resource.String.network_scan_failed, ex.Message);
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
            StatusText = LocaleHelper.GetString(Resource.String.vm_enter_host);
            return;
        }

        IsScanning = true;
        StatusText = LocaleHelper.GetString(Resource.String.network_status_connecting);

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
                StatusText = LocaleHelper.GetString(Resource.String.network_status_connected);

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
                StatusText = LocaleHelper.GetString(Resource.String.network_connect_failed_default);
            }
        }
        catch (Exception ex)
        {
            StatusText = LocaleHelper.GetString(Resource.String.network_connect_failed, ex.Message);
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
            StatusText = LocaleHelper.GetString(Resource.String.vm_disconnected);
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
            StatusText = LocaleHelper.GetString(Resource.String.items_count, files.Count);
        }
        catch (Exception ex)
        {
            StatusText = LocaleHelper.GetString(Resource.String.network_load_failed, ex.Message);
        }
    }

    /// <summary>下载文件</summary>
    public async Task<bool> DownloadAsync(string remotePath, string localPath)
    {
        if (SelectedShare == null) return false;

        IsScanning = true;
        StatusText = LocaleHelper.GetString(Resource.String.vm_downloading);

        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText = LocaleHelper.GetString(Resource.String.vm_downloading_progress, $"{p:F0}");
            });

            var result = await _networkService.DownloadAsync(SelectedShare, remotePath, localPath, progress);
            StatusText = result.Success
                ? LocaleHelper.GetString(Resource.String.vm_download_done)
                : LocaleHelper.GetString(Resource.String.download_failed, result.Message);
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
        StatusText = LocaleHelper.GetString(Resource.String.vm_uploading);

        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText = LocaleHelper.GetString(Resource.String.vm_uploading_progress, $"{p:F0}");
            });

            var result = await _networkService.UploadAsync(SelectedShare, localPath, remotePath, progress);
            StatusText = result.Success
                ? LocaleHelper.GetString(Resource.String.vm_upload_done)
                : LocaleHelper.GetString(Resource.String.vm_upload_failed, result.Message);
            return result.Success;
        }
        finally
        {
            IsScanning = false;
        }
    }
}
