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
/// 网上邻居 Activity — 支持 SMB 与 FTP 协议的连接、扫描、记忆持久化与远程文件浏览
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
    private NetworkShareStore? _shareStore;

    // Header
    private TextView? _titleView;
    private TextView? _statusView;
    private Button? _btnClose;

    // Connect panel (left & right)
    private LinearLayout? _connectPanel;
    private TextView? _emptySavedHint;
    private RecyclerView? _savedSharesRecyclerView;
    private TextView? _discoveredTitle;
    private RecyclerView? _hostRecyclerView;
    private Button? _btnScan;

    // Form controls
    private Button? _btnProtocolSmb;
    private Button? _btnProtocolFtp;
    private EditText? _inputName;
    private EditText? _inputHost;
    private EditText? _inputPort;
    private TextView? _labelShare;
    private EditText? _inputShare;
    private CheckBox? _checkAnonymous;
    private LinearLayout? _rowUsername;
    private LinearLayout? _rowPassword;
    private EditText? _inputUsername;
    private EditText? _inputPassword;
    private Button? _btnConnect;
    private Button? _btnOpenInMain;

    // Remote browser area
    private FrameLayout? _remoteArea;
    private RecyclerView? _fileRecyclerView;
    private LinearLayout? _emptyState;
    private TextView? _emptyNetworkMessage;
    private LinearLayout? _loadingState;
    private TextView? _loadingMessage;
    private LinearLayout? _bottomBar;
    private Button? _btnMenu;
    private Button? _btnDownload;
    private Button? _btnBrowseInMain;
    private Button? _btnDisconnect;

    // Adapters & State
    private FileGridAdapter? _savedAdapter;
    private FileGridAdapter? _hostAdapter;
    private FileGridAdapter? _fileAdapter;

    private NetworkProtocol _selectedProtocol = NetworkProtocol.Smb;
    private string? _editingShareId;
    private List<NetworkShareInfo> _savedShares = new();
    private List<NetworkShareInfo> _discoveredHosts = new();
    private NetworkShareInfo? _currentShare;
    private List<FileItem> _remoteFiles = new();
    private string _currentRemotePath = "/";

    protected override void AttachBaseContext(Context? @base)
    {
        base.AttachBaseContext(@base != null ? LocaleHelper.WrapContext(@base) : @base);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_network_share);

        _networkService = MainApplication.Services.GetRequiredService<INetworkShareService>();
        _shareStore = MainApplication.Services.GetRequiredService<NetworkShareStore>();

        InitializeViews();
        SetupRecyclerViews();
        SetupEvents();
        UpdateProtocolUi(NetworkProtocol.Smb);
        RefreshSavedSharesList();
    }

    private void InitializeViews()
    {
        _titleView = FindViewById<TextView>(Resource.Id.networkTitle)!;
        _statusView = FindViewById<TextView>(Resource.Id.networkStatusText)!;
        _btnClose = FindViewById<Button>(Resource.Id.btnNetworkClose)!;

        _connectPanel = FindViewById<LinearLayout>(Resource.Id.connectPanel)!;
        _emptySavedHint = FindViewById<TextView>(Resource.Id.emptySavedHint)!;
        _savedSharesRecyclerView = FindViewById<RecyclerView>(Resource.Id.savedSharesRecyclerView)!;
        _discoveredTitle = FindViewById<TextView>(Resource.Id.discoveredTitle)!;
        _hostRecyclerView = FindViewById<RecyclerView>(Resource.Id.discoveredHostRecyclerView)!;
        _btnScan = FindViewById<Button>(Resource.Id.btnScan)!;

        _btnProtocolSmb = FindViewById<Button>(Resource.Id.btnProtocolSmb)!;
        _btnProtocolFtp = FindViewById<Button>(Resource.Id.btnProtocolFtp)!;
        _inputName = FindViewById<EditText>(Resource.Id.inputName)!;
        _inputHost = FindViewById<EditText>(Resource.Id.inputHost)!;
        _inputPort = FindViewById<EditText>(Resource.Id.inputPort)!;
        _labelShare = FindViewById<TextView>(Resource.Id.labelShare)!;
        _inputShare = FindViewById<EditText>(Resource.Id.inputShare)!;
        _checkAnonymous = FindViewById<CheckBox>(Resource.Id.checkAnonymous)!;
        _rowUsername = FindViewById<LinearLayout>(Resource.Id.rowUsername)!;
        _rowPassword = FindViewById<LinearLayout>(Resource.Id.rowPassword)!;
        _inputUsername = FindViewById<EditText>(Resource.Id.inputUsername)!;
        _inputPassword = FindViewById<EditText>(Resource.Id.inputPassword)!;
        _btnConnect = FindViewById<Button>(Resource.Id.btnConnect)!;
        _btnOpenInMain = FindViewById<Button>(Resource.Id.btnOpenInMain)!;

        _remoteArea = FindViewById<FrameLayout>(Resource.Id.remoteArea)!;
        _fileRecyclerView = FindViewById<RecyclerView>(Resource.Id.networkFileRecyclerView)!;
        _emptyState = FindViewById<LinearLayout>(Resource.Id.emptyNetworkState)!;
        _emptyNetworkMessage = FindViewById<TextView>(Resource.Id.emptyNetworkMessage)!;
        _loadingState = FindViewById<LinearLayout>(Resource.Id.networkLoadingState)!;
        _loadingMessage = FindViewById<TextView>(Resource.Id.loadingMessage)!;
        _bottomBar = FindViewById<LinearLayout>(Resource.Id.networkBottomBar)!;
        _btnMenu = FindViewById<Button>(Resource.Id.btnNetworkMenu)!;
        _btnDownload = FindViewById<Button>(Resource.Id.btnNetworkDownload)!;
        _btnBrowseInMain = FindViewById<Button>(Resource.Id.btnBrowseInMain)!;
        _btnDisconnect = FindViewById<Button>(Resource.Id.btnNetworkDisconnect)!;
    }

    private void SetupRecyclerViews()
    {
        // 已保存列表
        _savedAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnSavedShareClicked,
            onItemLongClick: OnSavedShareLongClicked);
        _savedSharesRecyclerView!.SetAdapter(_savedAdapter);
        TvFocusHelper.SetupForTv(_savedSharesRecyclerView);
        _savedSharesRecyclerView.SetLayoutManager(new TvLinearLayoutManager(this, _savedSharesRecyclerView)
        {
            OnFocusUpBoundary = () => _btnScan,
            OnFocusDownBoundary = () => _hostRecyclerView?.Visibility == ViewStates.Visible
                ? TvFocusHelper.FindBestFocusTarget(_hostRecyclerView)
                : null,
            OnFocusRightBoundary = () => _btnProtocolSmb,
        });

        // 局域网扫描主机列表
        _hostAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnDiscoveredHostClicked);
        _hostRecyclerView!.SetAdapter(_hostAdapter);
        TvFocusHelper.SetupForTv(_hostRecyclerView);
        _hostRecyclerView.SetLayoutManager(new TvLinearLayoutManager(this, _hostRecyclerView)
        {
            OnFocusUpBoundary = () => TvFocusHelper.FindBestFocusTarget(_savedSharesRecyclerView, preferLast: true) ?? _btnScan,
            OnFocusRightBoundary = () => _inputHost,
        });

        // 远程文件列表
        _fileAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnRemoteFileClicked,
            onItemLongClick: OnRemoteFileLongClicked,
            showDetailedMeta: true);
        _fileRecyclerView!.SetAdapter(_fileAdapter);
        TvFocusHelper.SetupForTv(_fileRecyclerView);
        _fileRecyclerView.SetLayoutManager(new TvLinearLayoutManager(this, _fileRecyclerView)
        {
            OnFocusUpBoundary = () => _btnClose,
            OnFocusDownBoundary = () => _btnMenu,
        });
    }

    private void SetupEvents()
    {
        _btnClose!.Click += (s, e) => Finish();

        _btnProtocolSmb!.Click += (s, e) => UpdateProtocolUi(NetworkProtocol.Smb);
        _btnProtocolFtp!.Click += (s, e) => UpdateProtocolUi(NetworkProtocol.Ftp);

        _checkAnonymous!.CheckedChange += (s, e) => UpdateAnonymousVisibility(e.IsChecked);

        _btnScan!.Click += async (s, e) => await ScanNetworkAsync();
        _btnConnect!.Click += async (s, e) => await ConnectFromFormAsync(openInMainOnSuccess: false);
        _btnOpenInMain!.Click += async (s, e) => await ConnectFromFormAsync(openInMainOnSuccess: true);

        _btnDisconnect!.Click += async (s, e) => await DisconnectAsync();
        _btnDownload!.Click += async (s, e) => await DownloadSelectedAsync();
        _btnMenu!.Click += (s, e) => ShowNetworkMenu();
        _btnBrowseInMain!.Click += (s, e) =>
        {
            if (_currentShare != null)
            {
                ReturnToMainAndOpenShare(_currentShare);
            }
        };
    }

    private void UpdateProtocolUi(NetworkProtocol protocol)
    {
        _selectedProtocol = protocol;
        bool isFtp = protocol == NetworkProtocol.Ftp;

        _btnProtocolSmb!.Text = isFtp ? "🌐 SMB" : "✓ 🌐 SMB";
        _btnProtocolFtp!.Text = isFtp ? "✓ 📡 FTP" : "📡 FTP";

        _inputPort!.Hint = isFtp ? "21" : "445";
        _labelShare!.Text = GetString(isFtp ? Resource.String.network_label_initial_path : Resource.String.network_label_share);
        _inputShare!.Hint = GetString(isFtp ? Resource.String.network_hint_initial_path : Resource.String.network_hint_share);
    }

    private void UpdateAnonymousVisibility(bool isAnonymous)
    {
        var vis = isAnonymous ? ViewStates.Gone : ViewStates.Visible;
        if (_rowUsername != null) _rowUsername.Visibility = vis;
        if (_rowPassword != null) _rowPassword.Visibility = vis;
    }

    private void RefreshSavedSharesList()
    {
        _savedShares = _shareStore?.GetAll() ?? new List<NetworkShareInfo>();
        var items = _savedShares.Select(s => new FileItem
        {
            Name = s.DisplayName,
            FullPath = s.Id,
            IsDirectory = true,
            NetworkShareId = s.Id,
            NetworkProtocol = s.Protocol,
            IsNetworkShareEntry = true,
            Subtitle = $"{s.ProtocolTag} · {s.Host}:{s.EffectivePort}",
        }).ToList();

        _savedAdapter?.UpdateFiles(items);
        if (_emptySavedHint != null)
            _emptySavedHint.Visibility = items.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void FillFormFromShare(NetworkShareInfo share, bool isEditing)
    {
        _editingShareId = isEditing ? share.Id : null;
        UpdateProtocolUi(share.Protocol);
        _inputName!.Text = share.Name;
        _inputHost!.Text = share.Host;
        _inputPort!.Text = share.Port > 0 ? share.Port.ToString() : string.Empty;
        _inputShare!.Text = share.ShareName;
        _checkAnonymous!.Checked = share.UseAnonymous;
        UpdateAnonymousVisibility(share.UseAnonymous);
        _inputUsername!.Text = share.Username ?? string.Empty;
        _inputPassword!.Text = share.Password ?? string.Empty;
    }

    private NetworkShareInfo? BuildShareFromForm()
    {
        var host = _inputHost?.Text?.Trim();
        if (string.IsNullOrEmpty(host))
        {
            Toast.MakeText(this, GetString(Resource.String.network_error_enter_host), ToastLength.Short)?.Show();
            _inputHost?.RequestFocus();
            return null;
        }

        int port = 0;
        var portText = _inputPort?.Text?.Trim();
        if (!string.IsNullOrEmpty(portText) && (!int.TryParse(portText, out port) || port <= 0 || port > 65535))
        {
            Toast.MakeText(this, GetString(Resource.String.network_error_invalid_port), ToastLength.Short)?.Show();
            _inputPort?.RequestFocus();
            return null;
        }

        bool isAnon = _checkAnonymous?.Checked ?? false;

        return new NetworkShareInfo
        {
            Id = _editingShareId ?? Guid.NewGuid().ToString("N"),
            Name = _inputName?.Text?.Trim() ?? string.Empty,
            Protocol = _selectedProtocol,
            Host = host,
            Port = port,
            ShareName = _inputShare?.Text?.Trim() ?? string.Empty,
            UseAnonymous = isAnon,
            Username = isAnon ? string.Empty : (_inputUsername?.Text?.Trim() ?? string.Empty),
            Password = isAnon ? string.Empty : (_inputPassword?.Text ?? string.Empty),
        };
    }

    private async Task ScanNetworkAsync()
    {
        if (_networkService == null) return;

        _statusView!.Text = GetString(Resource.String.network_scanning);
        _btnScan!.Enabled = false;

        try
        {
            _discoveredHosts = await _networkService.ScanNetworkAsync();
            _statusView.Text = _discoveredHosts.Count > 0
                ? string.Format(GetString(Resource.String.network_scan_found), _discoveredHosts.Count)
                : GetString(Resource.String.network_scan_none);

            if (_discoveredHosts.Count > 0)
            {
                var hostItems = _discoveredHosts.Select((h, idx) => new FileItem
                {
                    Name = $"{h.Host} ({h.ProtocolTag})",
                    FullPath = idx.ToString(),
                    IsDirectory = true,
                    NetworkProtocol = h.Protocol,
                    IsNetworkShareEntry = true,
                    Subtitle = string.Format(GetString(Resource.String.network_port_subtitle), h.EffectivePort),
                }).ToList();

                _hostAdapter?.UpdateFiles(hostItems);
                _discoveredTitle!.Visibility = ViewStates.Visible;
                _hostRecyclerView!.Visibility = ViewStates.Visible;
            }
            else
            {
                _discoveredTitle!.Visibility = ViewStates.Gone;
                _hostRecyclerView!.Visibility = ViewStates.Gone;
            }
        }
        catch (Exception ex)
        {
            _statusView.Text = string.Format(GetString(Resource.String.network_scan_failed), ex.Message);
        }
        finally
        {
            _btnScan.Enabled = true;
        }
    }

    private void OnDiscoveredHostClicked(FileItem hostItem)
    {
        if (int.TryParse(hostItem.FullPath, out int idx) && idx >= 0 && idx < _discoveredHosts.Count)
        {
            var discovered = _discoveredHosts[idx];
            FillFormFromShare(discovered, isEditing: false);
            _statusView!.Text = string.Format(GetString(Resource.String.network_filled_host), discovered.ProtocolTag, discovered.Host);
            _btnConnect?.RequestFocus();
        }
    }

    private async void OnSavedShareClicked(FileItem item)
    {
        var share = _savedShares.FirstOrDefault(s => s.Id == item.NetworkShareId);
        if (share == null) return;

        FillFormFromShare(share, isEditing: true);
        await ConnectAndBrowseAsync(share, openInMainOnSuccess: false);
    }

    private void OnSavedShareLongClicked(FileItem item)
    {
        var share = _savedShares.FirstOrDefault(s => s.Id == item.NetworkShareId);
        if (share == null) return;

        var options = new[]
        {
            GetString(Resource.String.network_saved_open_main),
            GetString(Resource.String.network_saved_connect),
            GetString(Resource.String.network_saved_edit),
            GetString(Resource.String.network_saved_delete),
        };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"{(share.Protocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {share.DisplayName}");
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            switch (e.Which)
            {
                case 0:
                    await ConnectAndBrowseAsync(share, openInMainOnSuccess: true);
                    break;
                case 1:
                    await ConnectAndBrowseAsync(share, openInMainOnSuccess: false);
                    break;
                case 2:
                    FillFormFromShare(share, isEditing: true);
                    _inputHost?.RequestFocus();
                    break;
                case 3:
                    _shareStore?.Delete(share.Id);
                    RefreshSavedSharesList();
                    Toast.MakeText(this, GetString(Resource.String.network_config_deleted), ToastLength.Short)?.Show();
                    break;
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task ConnectFromFormAsync(bool openInMainOnSuccess)
    {
        var shareInfo = BuildShareFromForm();
        if (shareInfo == null) return;

        await ConnectAndBrowseAsync(shareInfo, openInMainOnSuccess);
    }

    private async Task ConnectAndBrowseAsync(NetworkShareInfo shareInfo, bool openInMainOnSuccess)
    {
        if (_networkService == null) return;

        _connectPanel!.Visibility = ViewStates.Gone;
        _remoteArea!.Visibility = ViewStates.Visible;
        ShowLoading(string.Format(GetString(Resource.String.network_connecting_detail), shareInfo.ProtocolTag, shareInfo.Host, shareInfo.EffectivePort));
        _statusView!.Text = GetString(Resource.String.network_status_connecting);

        var success = await _networkService.ConnectAsync(shareInfo);
        if (success)
        {
            // 连接成功 -> 自动持久化记忆，主界面快捷导航将自动显示该网上邻居
            var saved = _shareStore?.SaveOrUpdate(shareInfo) ?? shareInfo;
            _editingShareId = saved.Id;
            RefreshSavedSharesList();

            Toast.MakeText(this, GetString(Resource.String.network_connected_saved_toast), ToastLength.Short)?.Show();

            if (openInMainOnSuccess)
            {
                ReturnToMainAndOpenShare(saved);
                return;
            }

            _currentShare = saved;
            _currentRemotePath = "/";
            _statusView.Text = GetString(Resource.String.network_status_connected);
            _titleView!.Text = $"{(saved.Protocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {saved.DisplayName}";
            _bottomBar!.Visibility = ViewStates.Visible;

            await LoadRemoteFilesAsync();
        }
        else
        {
            var errMsg = _networkService.LastError ?? GetString(Resource.String.network_connect_failed_default);
            _statusView.Text = string.Format(GetString(Resource.String.network_connect_failed), errMsg);
            Toast.MakeText(this, string.Format(GetString(Resource.String.network_connect_failed), errMsg), ToastLength.Long)?.Show();

            // 返回表单界面方便修改参数
            _remoteArea.Visibility = ViewStates.Gone;
            _connectPanel.Visibility = ViewStates.Visible;
            _btnConnect?.RequestFocus();
        }
    }

    private void ReturnToMainAndOpenShare(NetworkShareInfo share)
    {
        var resultIntent = new Intent();
        resultIntent.PutExtra("openShareId", share.Id);
        SetResult(Result.Ok, resultIntent);
        Finish();
    }

    private async Task DisconnectAsync()
    {
        if (_currentShare != null && _networkService != null)
        {
            await _networkService.DisconnectAsync(_currentShare);
        }

        _currentShare = null;
        _currentRemotePath = "/";
        _remoteFiles.Clear();
        _fileAdapter?.UpdateFiles(_remoteFiles);

        _remoteArea!.Visibility = ViewStates.Gone;
        _bottomBar!.Visibility = ViewStates.Gone;
        _connectPanel!.Visibility = ViewStates.Visible;
        _statusView!.Text = GetString(Resource.String.network_status_disconnected);
        _titleView!.Text = GetString(Resource.String.network_title);
        RefreshSavedSharesList();
    }

    private async Task LoadRemoteFilesAsync()
    {
        if (_networkService == null || _currentShare == null) return;

        ShowLoading(GetString(Resource.String.network_loading_remote));
        try
        {
            _remoteFiles = await _networkService.GetFilesAsync(_currentShare, _currentRemotePath);
            _fileAdapter?.UpdateFiles(_remoteFiles);

            var pathDisplay = _currentRemotePath == "/" ? "" : _currentRemotePath;
            _titleView!.Text = $"{(_currentShare.Protocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {_currentShare.DisplayName}{pathDisplay}";

            if (_remoteFiles.Count > 0)
            {
                _statusView!.Text = string.Format(GetString(Resource.String.items_count), _remoteFiles.Count);
                _fileRecyclerView!.Visibility = ViewStates.Visible;
                _emptyState!.Visibility = ViewStates.Gone;
                _loadingState!.Visibility = ViewStates.Gone;
                _fileRecyclerView.Post(() => TvFocusHelper.FindBestFocusTarget(_fileRecyclerView)?.RequestFocus());
            }
            else
            {
                var err = _networkService.LastError;
                _statusView!.Text = string.IsNullOrEmpty(err)
                    ? string.Format(GetString(Resource.String.items_count), 0)
                    : string.Format(GetString(Resource.String.network_read_failed), err);
                _emptyNetworkMessage!.Text = string.IsNullOrEmpty(err)
                    ? GetString(Resource.String.network_empty_remote)
                    : string.Format(GetString(Resource.String.network_read_failed), err);
                ShowEmptyState();
            }
        }
        catch (Exception ex)
        {
            _statusView!.Text = string.Format(GetString(Resource.String.network_load_failed), ex.Message);
            _emptyNetworkMessage!.Text = string.Format(GetString(Resource.String.network_load_failed), ex.Message);
            ShowEmptyState();
        }
    }

    private async void OnRemoteFileClicked(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;

        if (file.IsDirectory)
        {
            _currentRemotePath = file.FullPath;
            await LoadRemoteFilesAsync();
        }
        else
        {
            await DownloadFileAsync(file);
        }
    }

    private void OnRemoteFileLongClicked(FileItem file)
    {
        var options = file.IsDirectory
            ? new[] { GetString(Resource.String.network_remote_enter_dir), GetString(Resource.String.network_remote_delete_dir) }
            : new[] { GetString(Resource.String.action_download_only), GetString(Resource.String.network_remote_delete_file) };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(file.Name);
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            if (file.IsDirectory)
            {
                if (e.Which == 0)
                {
                    _currentRemotePath = file.FullPath;
                    await LoadRemoteFilesAsync();
                }
                else if (e.Which == 1)
                {
                    await DeleteRemoteFileAsync(file);
                }
            }
            else
            {
                if (e.Which == 0)
                    await DownloadFileAsync(file);
                else if (e.Which == 1)
                    await DeleteRemoteFileAsync(file);
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task DownloadFileAsync(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;
        var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
        var localPath = Path.Combine(localDir, "Download", file.Name);

        // 目标位置已有同名文件时先列出本地/远程大小与日期差异，确认后再覆盖
        if (!await DownloadConflictHelper.ConfirmOverwriteIfExistsAsync(this, localPath, file))
            return;

        _statusView!.Text = string.Format(GetString(Resource.String.downloading_file), file.Name);
        var progress = new Progress<double>(p =>
        {
            RunOnUiThread(() => _statusView.Text = string.Format(GetString(Resource.String.downloading_file_progress), file.Name, $"{p:F0}"));
        });

        var result = await _networkService.DownloadAsync(_currentShare, file.FullPath, localPath, progress);
        _statusView.Text = result.Success
            ? string.Format(GetString(Resource.String.downloaded_status), file.Name)
            : string.Format(GetString(Resource.String.download_failed), result.Message);
        Toast.MakeText(
            this,
            result.Success ? string.Format(GetString(Resource.String.downloaded_to_download), file.Name) : result.Message,
            ToastLength.Short)?.Show();
    }

    private async Task DeleteRemoteFileAsync(FileItem file)
    {
        if (_currentShare == null || _networkService == null) return;

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.confirm_delete_remote_title));
        builder.SetMessage(string.Format(GetString(Resource.String.network_confirm_delete_remote), file.Name));
        builder.SetPositiveButton(GetString(Resource.String.delete), async (s, e) =>
        {
            var result = await _networkService.DeleteAsync(_currentShare, file.FullPath);
            Toast.MakeText(this, result.Success ? GetString(Resource.String.delete_success) : result.Message, ToastLength.Short)?.Show();
            await LoadRemoteFilesAsync();
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task DownloadSelectedAsync()
    {
        var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
        var downloadDir = Path.Combine(localDir, "Download");

        if (_currentShare == null || _networkService == null || _remoteFiles.Count == 0)
        {
            Toast.MakeText(this, GetString(Resource.String.network_no_downloadable_files), ToastLength.Short)?.Show();
            return;
        }

        var nonDirFiles = _remoteFiles.Where(f => !f.IsDirectory).ToList();
        if (nonDirFiles.Count == 0)
        {
            Toast.MakeText(this, GetString(Resource.String.network_no_downloadable_files), ToastLength.Short)?.Show();
            return;
        }

        int success = 0;
        foreach (var file in nonDirFiles)
        {
            var destPath = Path.Combine(downloadDir, file.Name);
            // 目标位置已有同名文件时逐个确认是否覆盖，取消则跳过该文件
            if (!await DownloadConflictHelper.ConfirmOverwriteIfExistsAsync(this, destPath, file))
                continue;

            if (_statusView != null) _statusView.Text = string.Format(GetString(Resource.String.network_downloading_item), file.Name);
            var result = await _networkService.DownloadAsync(_currentShare, file.FullPath, destPath);
            if (result.Success) success++;
        }

        if (_statusView != null) _statusView.Text = string.Format(GetString(Resource.String.network_download_batch_done), success, nonDirFiles.Count);
        Toast.MakeText(this, string.Format(GetString(Resource.String.network_download_batch_toast), success), ToastLength.Short)?.Show();
    }

    private void ShowNetworkMenu()
    {
        var options = new[]
        {
            GetString(Resource.String.network_menu_up),
            GetString(Resource.String.network_menu_refresh),
            GetString(Resource.String.network_menu_new_folder),
            GetString(Resource.String.network_menu_browse_main),
            GetString(Resource.String.network_menu_disconnect),
        };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.network_menu_title));
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            switch (e.Which)
            {
                case 0:
                    await NavigateUpRemoteAsync();
                    break;
                case 1:
                    await LoadRemoteFilesAsync();
                    break;
                case 2:
                    ShowNewRemoteFolderDialog();
                    break;
                case 3:
                    if (_currentShare != null)
                        ReturnToMainAndOpenShare(_currentShare);
                    break;
                case 4:
                    await DisconnectAsync();
                    break;
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void ShowNewRemoteFolderDialog()
    {
        if (_currentShare == null || _networkService == null) return;

        var input = new EditText(this)
        {
            Hint = GetString(Resource.String.new_folder_hint),
            TextSize = 22,
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.network_new_folder_title));
        builder.SetView(input);
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var name = input.Text?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                var cleanDir = (_currentRemotePath ?? "/").Replace('\\', '/').Trim('/');
                var targetPath = string.IsNullOrEmpty(cleanDir) ? "/" + name : $"/{cleanDir}/{name}";
                var res = await _networkService.CreateDirectoryAsync(_currentShare, targetPath);
                Toast.MakeText(this, res.Success ? GetString(Resource.String.network_created_success) : res.Message, ToastLength.Short)?.Show();
                await LoadRemoteFilesAsync();
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task NavigateUpRemoteAsync()
    {
        var trimmed = (_currentRemotePath ?? "/").Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(trimmed))
        {
            await DisconnectAsync();
            return;
        }

        int lastSlash = trimmed.LastIndexOf('/');
        _currentRemotePath = lastSlash > 0 ? "/" + trimmed[..lastSlash] : "/";
        await LoadRemoteFilesAsync();
    }

    private void ShowLoading(string message)
    {
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Gone;
        _loadingMessage!.Text = message;
        _loadingState!.Visibility = ViewStates.Visible;
    }

    private void ShowEmptyState()
    {
        _fileRecyclerView!.Visibility = ViewStates.Gone;
        _loadingState!.Visibility = ViewStates.Gone;
        _emptyState!.Visibility = ViewStates.Visible;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.Back)
        {
            if (_currentShare != null)
            {
                _ = NavigateUpRemoteAsync();
                return true;
            }
            Finish();
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }
}
