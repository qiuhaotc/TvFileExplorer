using System.Collections.ObjectModel;
using Android.Content;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.ViewModels;

/// <summary>
/// 文件浏览 ViewModel（统一支持本地存储与已配置的 SMB / FTP 网上邻居）
/// </summary>
public partial class FileExplorerViewModel : ObservableObject
{
    private readonly IFileSystemService _fileSystemService;
    private readonly INetworkShareService _networkShareService;
    private readonly NetworkShareStore _networkShareStore;
    private readonly IServiceProvider _serviceProvider;
    private readonly Context _context;

    private string _lastLocalPath = "/storage/emulated/0";

    public FileExplorerViewModel(
        IFileSystemService fileSystemService,
        INetworkShareService networkShareService,
        NetworkShareStore networkShareStore,
        IServiceProvider serviceProvider)
    {
        _fileSystemService = fileSystemService;
        _networkShareService = networkShareService;
        _networkShareStore = networkShareStore;
        _serviceProvider = serviceProvider;
        _context = serviceProvider.GetRequiredService<Context>();

        // 从持久化配置中加载偏好
        var sortMode = AppPreferences.GetSortMode(_context);
        if (Enum.TryParse<FileSortMode>(sortMode, out var parsed))
            _sortMode = parsed;
        _sortAscending = AppPreferences.GetSortAscending(_context);
        _showHiddenFiles = AppPreferences.GetShowHiddenFiles(_context);
        _isGridView = AppPreferences.GetDefaultGridView(_context);
    }

    /// <summary>当前浏览的网络共享（为空表示浏览本地文件系统）</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsingNetwork))]
    private NetworkShareInfo? _activeNetworkShare;

    /// <summary>是否正在浏览网上邻居</summary>
    public bool IsBrowsingNetwork => ActiveNetworkShare != null;

    /// <summary>剪贴板来源网络共享（用于从网络复制后粘贴到本地）</summary>
    public NetworkShareInfo? ClipboardSourceShare { get; private set; }

    /// <summary>从设置页返回后重新加载偏好，如有变化则即时生效</summary>
    public bool ReloadPreferences()
    {
        bool needReloadDir = false;

        var sortModeStr = AppPreferences.GetSortMode(_context);
        if (Enum.TryParse<FileSortMode>(sortModeStr, out var parsedSort) && parsedSort != SortMode)
        {
            SortMode = parsedSort;
            needReloadDir = true;
        }

        var sortAsc = AppPreferences.GetSortAscending(_context);
        if (sortAsc != SortAscending)
        {
            SortAscending = sortAsc;
            needReloadDir = true;
        }

        var showHidden = AppPreferences.GetShowHiddenFiles(_context);
        if (showHidden != ShowHiddenFiles)
        {
            ShowHiddenFiles = showHidden;
            needReloadDir = true;
        }

        var isGrid = AppPreferences.GetDefaultGridView(_context);
        if (isGrid != IsGridView)
        {
            IsGridView = isGrid;
        }

        if (needReloadDir && !IsLoading)
        {
            _ = LoadDirectoryAsync();
        }

        return needReloadDir;
    }

    // ===== Observable Properties =====

    /// <summary>当前目录路径</summary>
    [ObservableProperty]
    private string _currentPath = "/storage/emulated/0";

    /// <summary>当前目录下的文件列表</summary>
    [ObservableProperty]
    private ObservableCollection<FileItem> _files = new();

    /// <summary>当前目录下的子目录列表（用于侧边导航）</summary>
    [ObservableProperty]
    private ObservableCollection<FileItem> _subdirectories = new();

    /// <summary>快捷入口列表（内部存储、USB等）</summary>
    [ObservableProperty]
    private ObservableCollection<FileItem> _shortcuts = new();

    /// <summary>当前选中的文件</summary>
    [ObservableProperty]
    private FileItem? _selectedFile;

    /// <summary>是否为网格视图模式</summary>
    [ObservableProperty]
    private bool _isGridView = true;

    /// <summary>是否正在加载</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>是否处于多选模式</summary>
    [ObservableProperty]
    private bool _isMultiSelectMode;

    /// <summary>已选中的文件集合</summary>
    [ObservableProperty]
    private ObservableCollection<FileItem> _selectedFiles = new();

    /// <summary>路径面包屑列表</summary>
    [ObservableProperty]
    private ObservableCollection<string> _pathBreadcrumbs = new();

    /// <summary>状态信息文本</summary>
    [ObservableProperty]
    private string _statusText = LocaleHelper.GetString(Resource.String.ready);

    /// <summary>剩余空间</summary>
    [ObservableProperty]
    private string _freeSpaceText = string.Empty;

    /// <summary>是否为根目录（不能再后退）</summary>
    [ObservableProperty]
    private bool _isAtRoot;

    /// <summary>排序方式</summary>
    [ObservableProperty]
    private FileSortMode _sortMode = FileSortMode.Name;

    /// <summary>是否升序</summary>
    [ObservableProperty]
    private bool _sortAscending = true;

    /// <summary>是否显示隐藏文件</summary>
    [ObservableProperty]
    private bool _showHiddenFiles;

    /// <summary>搜索关键词</summary>
    [ObservableProperty]
    private string _searchQuery = string.Empty;

    // ===== 剪贴板 =====

    /// <summary>剪贴板中的文件列表（用于复制/移动）</summary>
    [ObservableProperty]
    private List<FileItem> _clipboardFiles = new();

    /// <summary>剪贴板操作类型</summary>
    [ObservableProperty]
    private FileOperationType? _clipboardOperation;

    /// <summary>剪贴板是否有内容</summary>
    [ObservableProperty]
    private bool _hasClipboardFiles;

    // ===== Commands =====

    /// <summary>加载当前目录（自动区分本地文件系统与 SMB/FTP 网上邻居）</summary>
    [RelayCommand]
    private async Task LoadDirectoryAsync()
    {
        if (IsLoading) return;

        IsLoading = true;
        StatusText = IsBrowsingNetwork
            ? LocaleHelper.GetString(Resource.String.reading_share, ActiveNetworkShare!.DisplayName)
            : LocaleHelper.GetString(Resource.String.loading);

        try
        {
            List<FileItem> files;

            if (ActiveNetworkShare != null)
            {
                files = await _networkShareService.GetFilesAsync(ActiveNetworkShare, CurrentPath);
                if (!ShowHiddenFiles)
                    files = files.Where(f => !f.IsHidden).ToList();

                files = ApplySort(files);

                if (!string.IsNullOrWhiteSpace(SearchQuery))
                {
                    files = files.Where(f =>
                        f.Name.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)).ToList();
                }

                Files = new ObservableCollection<FileItem>(files);
                Subdirectories = new ObservableCollection<FileItem>(files.Where(f => f.IsDirectory));
                UpdateBreadcrumbs();

                // 网上邻居浏览时，按返回可逐级返回并最终回到本地目录，不直接触发双击退出
                IsAtRoot = false;
                FreeSpaceText = $"{ActiveNetworkShare.ProtocolTag} · {ActiveNetworkShare.Host}";
                StatusText = !string.IsNullOrEmpty(_networkShareService.LastError) && files.Count == 0
                    ? LocaleHelper.GetString(Resource.String.network_load_failed, _networkShareService.LastError)
                    : LocaleHelper.GetString(Resource.String.items_count, files.Count);
            }
            else
            {
                _lastLocalPath = CurrentPath;
                files = await _fileSystemService.GetFilesAsync(CurrentPath, ShowHiddenFiles);
                files = ApplySort(files);

                if (!string.IsNullOrWhiteSpace(SearchQuery))
                {
                    files = files.Where(f =>
                        f.Name.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)).ToList();
                }

                Files = new ObservableCollection<FileItem>(files);

                // 提取子目录用于侧边导航
                var subdirs = files.Where(f => f.IsDirectory).ToList();
                Subdirectories = new ObservableCollection<FileItem>(subdirs);

                // 更新面包屑
                UpdateBreadcrumbs();

                var parent = _fileSystemService.GetParentPath(CurrentPath);
                IsAtRoot = parent == null
                    || !await _fileSystemService.ExistsAsync(parent)
                    || IsSystemLevelPath(parent);

                try
                {
                    var freeSpace = await _fileSystemService.GetFreeSpaceAsync(CurrentPath);
                    FreeSpaceText = LocaleHelper.GetString(Resource.String.free_space, Models.FileSizeConverter.FormatSize(freeSpace));
                }
                catch { FreeSpaceText = string.Empty; }

                StatusText = LocaleHelper.GetString(Resource.String.items_count, files.Count);
            }
        }
        catch (Exception ex)
        {
            StatusText = LocaleHelper.GetString(Resource.String.network_load_failed, ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>加载快捷入口（驱动器列表 + 已保存的 SMB / FTP 网上邻居）</summary>
    [RelayCommand]
    private async Task LoadShortcutsAsync()
    {
        try
        {
            var shortcuts = new List<FileItem>();
            var drives = await _fileSystemService.GetDrivesAsync();
            var localStorageLabel = LocaleHelper.GetString(Resource.String.local_storage);
            foreach (var d in drives)
            {
                d.Subtitle = localStorageLabel;
                shortcuts.Add(d);
            }

            // 将已配置且保存成功的网上邻居（SMB / FTP）直接展示在主界面左侧快捷导航中
            var savedShares = _networkShareStore.GetAll();
            foreach (var share in savedShares)
            {
                shortcuts.Add(new FileItem
                {
                    Name = share.DisplayName,
                    FullPath = "/",
                    IsDirectory = true,
                    NetworkShareId = share.Id,
                    NetworkProtocol = share.Protocol,
                    IsNetworkShareEntry = true,
                    Subtitle = $"{share.ProtocolTag} · {share.Host}",
                });
            }

            Shortcuts = new ObservableCollection<FileItem>(shortcuts);
        }
        catch
        {
            // 静默失败
        }
    }

    /// <summary>在主界面直接打开指定的已保存网络共享（SMB / FTP）</summary>
    public async Task<bool> OpenNetworkShareAsync(NetworkShareInfo share)
    {
        if (IsLoading) return false;

        if (!IsBrowsingNetwork && !string.IsNullOrEmpty(CurrentPath))
            _lastLocalPath = CurrentPath;

        IsLoading = true;
        StatusText = LocaleHelper.GetString(Resource.String.connecting_share, share.ProtocolTag, share.DisplayName);

        try
        {
            bool connected = _networkShareService.IsConnected(share)
                             || await _networkShareService.ConnectAsync(share);

            if (!connected)
            {
                StatusText = LocaleHelper.GetString(
                    Resource.String.network_connect_failed,
                    _networkShareService.LastError ?? LocaleHelper.GetString(Resource.String.network_connect_failed_default));
                return false;
            }

            ActiveNetworkShare = share;
            CurrentPath = "/";
            SearchQuery = string.Empty;
        }
        finally
        {
            IsLoading = false;
        }

        await LoadDirectoryAsync();
        return true;
    }

    /// <summary>根据 ID 打开已保存的网络共享</summary>
    public async Task<bool> OpenNetworkShareByIdAsync(string shareId)
    {
        var share = _networkShareStore.GetById(shareId);
        if (share == null)
        {
            StatusText = LocaleHelper.GetString(Resource.String.share_config_not_found);
            return false;
        }
        return await OpenNetworkShareAsync(share);
    }

    /// <summary>切换回本地存储路径</summary>
    public async Task NavigateToLocalPathAsync(string localPath)
    {
        ActiveNetworkShare = null;
        SearchQuery = string.Empty;
        CurrentPath = localPath;
        await LoadDirectoryAsync();
    }

    /// <summary>进入文件夹</summary>
    [RelayCommand]
    private async Task NavigateToFolderAsync(FileItem? folder)
    {
        if (folder == null || !folder.IsDirectory) return;

        CurrentPath = folder.FullPath;
        await LoadDirectoryAsync();
    }

    /// <summary>返回上一级</summary>
    [RelayCommand]
    private async Task NavigateUpAsync()
    {
        if (ActiveNetworkShare != null)
        {
            var trimmed = (CurrentPath ?? "/").Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(trimmed))
            {
                // 网络共享根目录按返回 -> 回到上次本地目录
                await NavigateToLocalPathAsync(_lastLocalPath);
                return;
            }

            int lastSlash = trimmed.LastIndexOf('/');
            CurrentPath = lastSlash > 0 ? "/" + trimmed[..lastSlash] : "/";
            await LoadDirectoryAsync();
            return;
        }

        var parent = _fileSystemService.GetParentPath(CurrentPath);
        if (parent != null && await _fileSystemService.ExistsAsync(parent))
        {
            CurrentPath = parent;
            await LoadDirectoryAsync();
        }
    }

    /// <summary>导航到指定路径</summary>
    [RelayCommand]
    private async Task NavigateToPathAsync(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        CurrentPath = path;
        await LoadDirectoryAsync();
    }

    /// <summary>切换网格/列表视图并持久化记忆</summary>
    [RelayCommand]
    private void ToggleViewMode()
    {
        IsGridView = !IsGridView;
        AppPreferences.SetDefaultGridView(_context, IsGridView);
    }

    /// <summary>切换多选模式</summary>
    [RelayCommand]
    private void ToggleMultiSelect()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode)
        {
            SelectedFiles.Clear();
        }
    }

    /// <summary>选择/取消选择文件</summary>
    [RelayCommand]
    private void ToggleFileSelection(FileItem? file)
    {
        if (file == null || !IsMultiSelectMode) return;

        if (SelectedFiles.Contains(file))
            SelectedFiles.Remove(file);
        else
            SelectedFiles.Add(file);
    }

    /// <summary>全选</summary>
    [RelayCommand]
    private void SelectAll()
    {
        SelectedFiles.Clear();
        foreach (var file in Files)
        {
            SelectedFiles.Add(file);
        }
    }

    /// <summary>刷新</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadDirectoryAsync();
    }

    /// <summary>搜索</summary>
    [RelayCommand]
    private async Task SearchAsync(string? query)
    {
        SearchQuery = query ?? string.Empty;
        await LoadDirectoryAsync();
    }

    /// <summary>改变排序方式并持久化记忆</summary>
    [RelayCommand]
    private void ChangeSortMode(string? mode)
    {
        if (Enum.TryParse<FileSortMode>(mode, out var sortMode))
        {
            if (SortMode == sortMode)
                SortAscending = !SortAscending;
            else
            {
                SortMode = sortMode;
                SortAscending = true;
            }

            // 立即记忆排序方式和排序方向
            AppPreferences.SetSortMode(_context, SortMode.ToString());
            AppPreferences.SetSortAscending(_context, SortAscending);

            _ = LoadDirectoryAsync();
        }
    }

    /// <summary>复制文件到剪贴板</summary>
    [RelayCommand]
    private void CopyToClipboard(List<FileItem>? files)
    {
        if (files == null || files.Count == 0) return;
        ClipboardFiles = new List<FileItem>(files);
        ClipboardSourceShare = ActiveNetworkShare;
        ClipboardOperation = FileOperationType.Copy;
        HasClipboardFiles = true;
        IsMultiSelectMode = false;
        SelectedFiles.Clear();
    }

    /// <summary>移动文件到剪贴板</summary>
    [RelayCommand]
    private void MoveToClipboard(List<FileItem>? files)
    {
        if (files == null || files.Count == 0) return;
        ClipboardFiles = new List<FileItem>(files);
        ClipboardSourceShare = ActiveNetworkShare;
        ClipboardOperation = FileOperationType.Move;
        HasClipboardFiles = true;
        IsMultiSelectMode = false;
        SelectedFiles.Clear();
    }

    /// <summary>粘贴剪贴板文件到当前目录（支持本地互拷、网络下载到本地、本地上传到网络）</summary>
    [RelayCommand]
    private async Task PasteFromClipboardAsync()
    {
        if (!HasClipboardFiles || ClipboardFiles.Count == 0 || ClipboardOperation == null) return;

        IsLoading = true;
        StatusText = LocaleHelper.GetString(Resource.String.pasting);

        try
        {
            var operationsVm = _serviceProvider.GetRequiredService<FileOperationsViewModel>();
            bool isMove = ClipboardOperation == FileOperationType.Move;
            int successCount = 0;
            int failCount = 0;

            for (int i = 0; i < ClipboardFiles.Count; i++)
            {
                var file = ClipboardFiles[i];
                FileOperationResult result;

                if (ClipboardSourceShare != null && ActiveNetworkShare == null)
                {
                    // 网络 -> 本地：下载
                    if (file.IsDirectory)
                    {
                        result = FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_remote_folder_copy_unsupported));
                    }
                    else
                    {
                        var destPath = System.IO.Path.Combine(CurrentPath ?? "/storage/emulated/0", file.Name);
                        result = await _networkShareService.DownloadAsync(ClipboardSourceShare, file.FullPath, destPath);
                        if (result.Success && isMove)
                            await _networkShareService.DeleteAsync(ClipboardSourceShare, file.FullPath);
                    }
                }
                else if (ClipboardSourceShare == null && ActiveNetworkShare != null)
                {
                    // 本地 -> 网络：上传
                    if (file.IsDirectory)
                    {
                        result = FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_folder_upload_unsupported));
                    }
                    else
                    {
                        var cleanDir = (CurrentPath ?? "/").Replace('\\', '/').Trim('/');
                        var remoteDest = string.IsNullOrEmpty(cleanDir) ? "/" + file.Name : $"/{cleanDir}/{file.Name}";
                        result = await _networkShareService.UploadAsync(ActiveNetworkShare, file.FullPath, remoteDest);
                        if (result.Success && isMove)
                            await operationsVm.DeleteAsync(file.FullPath);
                    }
                }
                else if (ClipboardSourceShare == null && ActiveNetworkShare == null)
                {
                    // 本地 -> 本地
                    var destPath = System.IO.Path.Combine(CurrentPath ?? "/storage/emulated/0", file.Name);
                    result = isMove
                        ? await operationsVm.MoveAsync(file.FullPath, destPath)
                        : await operationsVm.CopyAsync(file.FullPath, destPath);
                }
                else
                {
                    result = FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_share_to_share_copy_unsupported));
                }

                if (result.Success) successCount++;
                else failCount++;

                StatusText = LocaleHelper.GetString(Resource.String.pasting_progress, i + 1, ClipboardFiles.Count);
            }

            StatusText = failCount > 0
                ? LocaleHelper.GetString(Resource.String.paste_done_with_fail, successCount, failCount)
                : LocaleHelper.GetString(Resource.String.paste_done, successCount);

            if (isMove)
                ClearClipboard();
        }
        catch (Exception ex)
        {
            StatusText = LocaleHelper.GetString(Resource.String.paste_failed, ex.Message);
        }
        finally
        {
            IsLoading = false;
            await LoadDirectoryAsync();
        }
    }

    /// <summary>清空剪贴板</summary>
    [RelayCommand]
    private void ClearClipboard()
    {
        ClipboardFiles.Clear();
        ClipboardSourceShare = null;
        ClipboardOperation = null;
        HasClipboardFiles = false;
    }

    // ===== Private Helpers =====

    /// <summary>
    /// 判断路径是否属于系统级目录（不应让用户后退进入）
    /// </summary>
    private static bool IsSystemLevelPath(string path)
    {
        // 标准化路径
        var normalized = path.TrimEnd('/');
        if (string.IsNullOrEmpty(normalized)) return true;

        // 文件系统根
        if (normalized == "/") return true;

        // 常见系统级父目录
        string[] systemPaths =
        {
            "/storage/emulated",
            "/storage",
            "/mnt",
            "/data",
            "/system",
            "/dev",
            "/proc",
            "/sys",
        };

        return systemPaths.Contains(normalized);
    }

    private void UpdateBreadcrumbs()
    {
        var crumbs = new List<string> { "/" };
        var parts = (CurrentPath ?? "/").Split('/', StringSplitOptions.RemoveEmptyEntries);
        var accumulated = "/";

        foreach (var part in parts)
        {
            accumulated = accumulated == "/"
                ? $"/{part}"
                : $"{accumulated}/{part}";
            crumbs.Add(accumulated);
        }

        PathBreadcrumbs = new ObservableCollection<string>(crumbs);
    }

    private List<FileItem> ApplySort(List<FileItem> files)
    {
        // 文件夹始终在前
        var sorted = SortMode switch
        {
            FileSortMode.Name => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase),
            FileSortMode.Size => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Size)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Size),
            FileSortMode.Date => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.LastModified)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.LastModified),
            FileSortMode.Type => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Extension, StringComparer.OrdinalIgnoreCase)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Extension, StringComparer.OrdinalIgnoreCase),
            _ => files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
        };

        return sorted.ToList();
    }
}

/// <summary>
/// 文件排序方式
/// </summary>
public enum FileSortMode
{
    Name,
    Size,
    Date,
    Type,
}
