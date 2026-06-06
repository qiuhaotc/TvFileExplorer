using System.Collections.ObjectModel;
using Android.Content;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Models;
using TvFileExplorer.Services;
using TvFileExplorer.Views;

namespace TvFileExplorer.ViewModels;

/// <summary>
/// 文件浏览 ViewModel
/// </summary>
public partial class FileExplorerViewModel : ObservableObject
{
    private readonly IFileSystemService _fileSystemService;
    private readonly IServiceProvider _serviceProvider;

    public FileExplorerViewModel(IFileSystemService fileSystemService, IServiceProvider serviceProvider)
    {
        _fileSystemService = fileSystemService;
        _serviceProvider = serviceProvider;

        // 从设置中加载偏好
        var context = serviceProvider.GetRequiredService<Context>();
        var sortMode = SettingsActivity.GetSortMode(context);
        if (Enum.TryParse<FileSortMode>(sortMode, out var parsed))
            _sortMode = parsed;
        _sortAscending = SettingsActivity.GetSortAscending(context);
        _showHiddenFiles = SettingsActivity.GetShowHiddenFiles(context);
        _isGridView = SettingsActivity.GetDefaultGridView(context);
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
    private string _statusText = "就绪";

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

    /// <summary>加载当前目录</summary>
    [RelayCommand]
    private async Task LoadDirectoryAsync()
    {
        if (IsLoading) return;

        IsLoading = true;
        StatusText = "加载中...";

        try
        {
            var files = await _fileSystemService.GetFilesAsync(CurrentPath, ShowHiddenFiles);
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

            // 检查是否为文件系统根目录（不可再后退的层级）
            // 如果是常见存储根目录（如 /storage/emulated/0），其父目录不可浏览，也应视为根
            var parent = _fileSystemService.GetParentPath(CurrentPath);
            IsAtRoot = parent == null
                || !await _fileSystemService.ExistsAsync(parent)
                || IsSystemLevelPath(parent);

            // 获取剩余空间
            try
            {
                var freeSpace = await _fileSystemService.GetFreeSpaceAsync(CurrentPath);
                FreeSpaceText = $"剩余: {Models.FileSizeConverter.FormatSize(freeSpace)}";
            }
            catch { FreeSpaceText = string.Empty; }

            StatusText = $"{files.Count} 个项目";
        }
        catch (Exception ex)
        {
            StatusText = $"加载失败: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>加载快捷入口（驱动器列表）</summary>
    [RelayCommand]
    private async Task LoadShortcutsAsync()
    {
        try
        {
            var drives = await _fileSystemService.GetDrivesAsync();
            Shortcuts = new ObservableCollection<FileItem>(drives);
        }
        catch
        {
            // 静默失败
        }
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

    /// <summary>切换网格/列表视图</summary>
    [RelayCommand]
    private void ToggleViewMode()
    {
        IsGridView = !IsGridView;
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

    /// <summary>改变排序方式</summary>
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
            _ = LoadDirectoryAsync();
        }
    }

    /// <summary>复制文件到剪贴板</summary>
    [RelayCommand]
    private void CopyToClipboard(List<FileItem>? files)
    {
        if (files == null || files.Count == 0) return;
        ClipboardFiles = new List<FileItem>(files);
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
        ClipboardOperation = FileOperationType.Move;
        HasClipboardFiles = true;
        IsMultiSelectMode = false;
        SelectedFiles.Clear();
    }

    /// <summary>粘贴剪贴板文件到当前目录</summary>
    [RelayCommand]
    private async Task PasteFromClipboardAsync()
    {
        if (!HasClipboardFiles || ClipboardFiles.Count == 0 || ClipboardOperation == null) return;

        IsLoading = true;
        StatusText = "粘贴中...";

        try
        {
            var operationsVm = _serviceProvider.GetRequiredService<FileOperationsViewModel>();
            bool isMove = ClipboardOperation == FileOperationType.Move;
            int successCount = 0;
            int failCount = 0;

            for (int i = 0; i < ClipboardFiles.Count; i++)
            {
                var file = ClipboardFiles[i];
                var destPath = System.IO.Path.Combine(CurrentPath, file.Name);

                FileOperationResult result;
                if (isMove)
                {
                    result = await operationsVm.MoveAsync(file.FullPath, destPath);
                }
                else
                {
                    result = await operationsVm.CopyAsync(file.FullPath, destPath);
                }

                if (result.Success) successCount++;
                else failCount++;

                StatusText = $"粘贴中... ({i + 1}/{ClipboardFiles.Count})";
            }

            StatusText = $"粘贴完成: {successCount} 成功{(failCount > 0 ? $", {failCount} 失败" : "")}";

            if (isMove)
                ClearClipboard();
        }
        catch (Exception ex)
        {
            StatusText = $"粘贴失败: {ex.Message}";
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
        PathBreadcrumbs.Clear();
        var parts = CurrentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var accumulated = "/";
        PathBreadcrumbs.Add(accumulated);

        foreach (var part in parts)
        {
            accumulated = accumulated == "/"
                ? $"/{part}"
                : $"{accumulated}/{part}";
            PathBreadcrumbs.Add(accumulated);
        }
    }

    private List<FileItem> ApplySort(List<FileItem> files)
    {
        // 文件夹始终在前
        var sorted = SortMode switch
        {
            FileSortMode.Name => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Name)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Name),
            FileSortMode.Size => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Size)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Size),
            FileSortMode.Date => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.LastModified)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.LastModified),
            FileSortMode.Type => SortAscending
                ? files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Extension)
                : files.OrderByDescending(f => f.IsDirectory).ThenByDescending(f => f.Extension),
            _ => files.OrderByDescending(f => f.IsDirectory).ThenBy(f => f.Name),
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
