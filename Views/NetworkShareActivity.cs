using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Adapters;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.Views;

/// <summary>
/// 网络共享 Activity — 扫描、连接、浏览 SMB 共享文件
/// TV 遥控器 D-pad 导航适配
/// </summary>
[Activity(
    Theme = "@style/Theme.TvFileExplorer",
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.ScreenSize |
                           ConfigChanges.Orientation |
                           ConfigChanges.Keyboard |
                           ConfigChanges.KeyboardHidden)]
public class NetworkShareActivity : Activity
{
    private INetworkShareService? _networkService;
    private IFileSystemService? _fileSystemService;

    // Views
    private TextView? _titleView;
    private TextView? _statusView;
    private LinearLayout? _connectPanel;
    private EditText? _inputHost;
    private EditText? _inputShare;
    private EditText? _inputUsername;
    private EditText? _inputPassword;
    private Button? _btnScan;
    private Button? _btnConnect;
    private Button? _btnClose;
    private RecyclerView? _fileRecyclerView;
    private RecyclerView? _hostRecyclerView;
    private LinearLayout? _emptyState;
    private LinearLayout? _loadingState;
    private LinearLayout? _bottomBar;
    private Button? _btnMenu;
    private Button? _btnDownload;
    private Button? _btnDisconnect;
    private FileGridAdapter? _fileAdapter;
    private FileGridAdapter? _hostAdapter;

    private NetworkShareInfo? _currentShare;
    private List<FileItem> _remoteFiles = new();
    private string _currentRemotePath = string.Empty;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_network_share);

        _networkService = MainApplication.Services.GetRequiredService<INetworkShareService>();
        _fileSystemService = MainApplication.Services.GetRequiredService<IFileSystemService>();

        InitializeViews();
        SetupEvents();

        // SMB 功能开发中提示
        Toast.MakeText(this, "⚠️ SMB 网络共享功能开发中，部分功能可能不稳定", ToastLength.Long)?.Show();
    }

    private void InitializeViews()
    {
        _titleView = FindViewById<TextView>(Resource.Id.networkTitle)!;
        _statusView = FindViewById<TextView>(Resource.Id.networkStatusText)!;
        _connectPanel = FindViewById<LinearLayout>(Resource.Id.connectPanel)!;
        _inputHost = FindViewById<EditText>(Resource.Id.inputHost)!;
        _inputShare = FindViewById<EditText>(Resource.Id.inputShare)!;
        _inputUsername = FindViewById<EditText>(Resource.Id.inputUsername)!;
        _inputPassword = FindViewById<EditText>(Resource.Id.inputPassword)!;
        _btnScan = FindViewById<Button>(Resource.Id.btnScan)!;
        _btnConnect = FindViewById<Button>(Resource.Id.btnConnect)!;
        _btnClose = FindViewById<Button>(Resource.Id.btnNetworkClose)!;
        _fileRecyclerView = FindViewById<RecyclerView>(Resource.Id.networkFileRecyclerView)!;
        _hostRecyclerView = FindViewById<RecyclerView>(Resource.Id.discoveredHostRecyclerView)!;
        _emptyState = FindViewById<LinearLayout>(Resource.Id.emptyNetworkState)!;
        _loadingState = FindViewById<LinearLayout>(Resource.Id.networkLoadingState)!;
        _bottomBar = FindViewById<LinearLayout>(Resource.Id.networkBottomBar)!;
        _btnMenu = FindViewById<Button>(Resource.Id.btnNetworkMenu)!;
        _btnDownload = FindViewById<Button>(Resource.Id.btnNetworkDownload)!;
        _btnDisconnect = FindViewById<Button>(Resource.Id.btnNetworkDisconnect)!;
    }

    private void SetupEvents()
    {
        _btnClose!.Click += (s, e) => Finish();

        _btnScan!.Click += async (s, e) => await ScanNetworkAsync();
        _btnConnect!.Click += async (s, e) => await ConnectAsync();

        _btnDisconnect!.Click += async (s, e) => await DisconnectAsync();
        _btnDownload!.Click += async (s, e) => await DownloadSelectedAsync();
        _btnMenu!.Click += (s, e) => ShowNetworkMenu();
    }

    private async Task ScanNetworkAsync()
    {
        if (_networkService == null) return;

        ShowLoading();
        _statusView!.Text = "扫描中...";

        try
        {
            var hosts = await _networkService.ScanNetworkAsync();
            _statusView.Text = hosts.Count > 0 ? $"发现 {hosts.Count} 台主机" : "未发现主机";

            if (hosts.Count > 0)
            {
                SetupHostList(hosts);
            }
            else
            {
                ShowEmptyState();
            }
        }
        catch (Exception ex)
        {
            _statusView.Text = $"扫描失败: {ex.Message}";
            ShowEmptyState();
        }
    }

    private async Task ConnectAsync()
    {
        if (_networkService == null) return;

        var host = _inputHost?.Text?.Trim();
        if (string.IsNullOrEmpty(host))
        {
            Toast.MakeText(this, "请输入主机地址", ToastLength.Short)?.Show();
            return;
        }

        ShowLoading();
        _statusView!.Text = "连接中...";

        var shareInfo = new NetworkShareInfo
        {
            Host = host,
            ShareName = _inputShare?.Text?.Trim() ?? string.Empty,
            Username = _inputUsername?.Text?.Trim() ?? "guest",
            Password = _inputPassword?.Text?.Trim(),
        };

        var success = await _networkService.ConnectAsync(shareInfo);
        if (success)
        {
            _currentShare = shareInfo;
            _statusView.Text = "已连接";
            _titleView!.Text = $"🌐 {shareInfo.DisplayName}";
            _connectPanel!.Visibility = ViewStates.Gone;
            _bottomBar!.Visibility = ViewStates.Visible;

            await LoadRemoteFilesAsync();
        }
        else
        {
            _statusView.Text = "连接失败，请检查地址和凭据";
            ShowEmptyState();
        }
    }

    private async Task DisconnectAsync()
    {
        if (_currentShare != null && _networkService != null)
        {
            await _networkService.DisconnectAsync(_currentShare);
        }

        _currentShare = null;
        _remoteFiles.Clear();
        _fileAdapter?.UpdateFiles(_remoteFiles);

        _connectPanel!.Visibility = ViewStates.Visible;
        _bottomBar!.Visibility = ViewStates.Gone;
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _hostRecyclerView!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Visible;
        _statusView!.Text = "未连接";
        _titleView!.Text = "🌐 网络共享";
    }

    private async Task LoadRemoteFilesAsync()
    {
        if (_networkService == null || _currentShare == null) return;

        ShowLoading();
        try
        {
            _remoteFiles = await _networkService.GetFilesAsync(_currentShare, _currentRemotePath);
            SetupFileList(_remoteFiles);

            _statusView!.Text = $"{_remoteFiles.Count} 个项目";
            _titleView!.Text = $"🌐 {_currentShare.DisplayName}{_currentRemotePath.Replace('\\', '/')}";
        }
        catch (Exception ex)
        {
            _statusView!.Text = $"加载失败: {ex.Message}";
            ShowEmptyState();
        }
    }

    private void SetupFileList(List<FileItem> files)
    {
        _fileAdapter = new FileGridAdapter(files, isGridView: false, onItemClick: OnRemoteFileClicked, onItemLongClick: OnRemoteFileLongClicked);
        _fileRecyclerView!.SetAdapter(_fileAdapter);
        _fileRecyclerView.SetLayoutManager(new LinearLayoutManager(this));
        TvFocusHelper.SetupForTv(_fileRecyclerView);

        _fileRecyclerView.Visibility = ViewStates.Visible;
        _hostRecyclerView!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Gone;
        _loadingState!.Visibility = ViewStates.Gone;
    }

    private void SetupHostList(List<NetworkShareInfo> hosts)
    {
        // 将主机转为 FileItem 显示
        var hostItems = hosts.Select(h => new FileItem
        {
            Name = h.DisplayName,
            FullPath = h.Host,
            IsDirectory = true,
        }).ToList();

        _hostAdapter = new FileGridAdapter(hostItems, isGridView: false, onItemClick: OnHostClicked);
        _hostRecyclerView!.SetAdapter(_hostAdapter);
        _hostRecyclerView.SetLayoutManager(new LinearLayoutManager(this));
        TvFocusHelper.SetupForTv(_hostRecyclerView);

        _hostRecyclerView.Visibility = ViewStates.Visible;
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Gone;
        _loadingState!.Visibility = ViewStates.Gone;
    }

    private async void OnHostClicked(FileItem hostItem)
    {
        // 点击扫描到的主机：自动填充并连接
        if (_inputHost != null)
            _inputHost.Text = hostItem.FullPath;
        await ConnectAsync();
    }

    private async void OnRemoteFileClicked(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;

        if (file.IsDirectory)
        {
            // 进入子目录
            _currentRemotePath = file.FullPath;
            await LoadRemoteFilesAsync();
        }
        else
        {
            // 下载到本地
            var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
            var localPath = System.IO.Path.Combine(localDir, "Download", file.Name);

            _statusView!.Text = "下载中...";
            var result = await _networkService.DownloadAsync(_currentShare, file.FullPath, localPath);
            _statusView.Text = result.Success ? $"已下载: {file.Name}" : $"下载失败: {result.Message}";
            Toast.MakeText(this, result.Success ? "下载完成" : result.Message, ToastLength.Short)?.Show();
        }
    }

    private void OnRemoteFileLongClicked(FileItem file)
    {
        // 远程文件长按：下载或删除
        var options = new[] { "下载到本地", "删除远程文件" };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(file.Name);
        // 使用自定义布局确保 TV 遥控器导航时焦点高亮可见
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            if (e.Which == 0)
            {
                await DownloadFileAsync(file);
            }
            else if (e.Which == 1)
            {
                await DeleteRemoteFileAsync(file);
            }
        });
        builder.SetNegativeButton("取消", (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task DownloadFileAsync(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;
        var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
        var localPath = System.IO.Path.Combine(localDir, "Download", file.Name);
        _statusView!.Text = "下载中...";
        var result = await _networkService.DownloadAsync(_currentShare, file.FullPath, localPath);
        _statusView.Text = result.Success ? "下载完成" : result.Message;
        Toast.MakeText(this, result.Success ? "下载完成" : result.Message, ToastLength.Short)?.Show();
    }

    private async Task DeleteRemoteFileAsync(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("删除远程文件");
        builder.SetMessage($"确定要删除 \"{file.Name}\" 吗？此操作不可恢复。");
        builder.SetPositiveButton("删除", async (s, e) =>
        {
            var result = await _networkService.DeleteAsync(_currentShare, file.FullPath);
            Toast.MakeText(this, result.Success ? "已删除" : result.Message, ToastLength.Short)?.Show();
            await LoadRemoteFilesAsync();
        });
        builder.SetNegativeButton("取消", (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task DownloadSelectedAsync()
    {
        // 下载当前所有文件(简单实现：逐个下载到 Download 目录)
        var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
        var downloadDir = System.IO.Path.Combine(localDir, "Download");

        if (_currentShare == null || _networkService == null || _remoteFiles.Count == 0)
        {
            Toast.MakeText(this, "没有可下载的文件", ToastLength.Short)?.Show();
            return;
        }

        var nonDirFiles = _remoteFiles.Where(f => !f.IsDirectory).ToList();
        if (nonDirFiles.Count == 0)
        {
            Toast.MakeText(this, "没有可下载的文件", ToastLength.Short)?.Show();
            return;
        }

        int success = 0;
        foreach (var file in nonDirFiles)
        {
            _statusView!.Text = $"下载中... {file.Name}";
            var result = await _networkService.DownloadAsync(_currentShare, file.FullPath,
                System.IO.Path.Combine(downloadDir, file.Name));
            if (result.Success) success++;
        }

        _statusView.Text = $"下载完成: {success}/{nonDirFiles.Count}";
        Toast.MakeText(this, $"已下载 {success} 个文件", ToastLength.Short)?.Show();
    }

    private void ShowNetworkMenu()
    {
        var options = new[] { "返回上级", "刷新", "断开连接" };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("操作");
        // 使用自定义布局确保 TV 遥控器导航时焦点高亮可见
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            switch (e.Which)
            {
                case 0: // 返回上级
                    if (!string.IsNullOrEmpty(_currentRemotePath))
                    {
                        _currentRemotePath = _currentRemotePath.Contains('\\')
                            ? _currentRemotePath[.._currentRemotePath.LastIndexOf('\\')]
                            : string.Empty;
                        await LoadRemoteFilesAsync();
                    }
                    break;
                case 1: // 刷新
                    await LoadRemoteFilesAsync();
                    break;
                case 2: // 断开
                    await DisconnectAsync();
                    break;
            }
        });
        builder.SetNegativeButton("取消", (s, e) => { });
        builder.Create()?.Show();
    }

    private void ShowLoading()
    {
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _hostRecyclerView!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Gone;
        _loadingState!.Visibility = ViewStates.Visible;
    }

    private void ShowEmptyState()
    {
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _hostRecyclerView!.Visibility = ViewStates.Gone;
        _loadingState!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Visible;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.Back)
        {
            if (_currentShare != null && !string.IsNullOrEmpty(_currentRemotePath))
            {
                // 返回上级目录
                _currentRemotePath = _currentRemotePath.Contains('\\')
                    ? _currentRemotePath[.._currentRemotePath.LastIndexOf('\\')]
                    : string.Empty;
                _ = LoadRemoteFilesAsync();
                return true;
            }
            if (_currentShare != null)
            {
                _ = DisconnectAsync();
                return true;
            }
            Finish();
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }
}
