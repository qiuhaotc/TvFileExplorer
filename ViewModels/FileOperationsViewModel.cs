using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.ViewModels;

/// <summary>
/// 文件操作 ViewModel
/// </summary>
public partial class FileOperationsViewModel : ObservableObject
{
    private readonly IFileSystemService _fileSystemService;

    public FileOperationsViewModel(IFileSystemService fileSystemService)
    {
        _fileSystemService = fileSystemService;
    }

    [ObservableProperty]
    private bool _isOperationInProgress;

    [ObservableProperty]
    private string _operationStatus = string.Empty;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _newFolderName = string.Empty;

    [ObservableProperty]
    private string _renameText = string.Empty;

    /// <summary>复制文件</summary>
    public async Task<FileOperationResult> CopyAsync(string source, string destination)
    {
        IsOperationInProgress = true;
        OperationStatus = "复制中...";
        Progress = 0;

        try
        {
            var progress = new Progress<double>(p =>
            {
                Progress = p;
                OperationStatus = $"复制中... {p:F0}%";
            });

            var result = await _fileSystemService.CopyAsync(source, destination, progress);
            OperationStatus = result.Success ? "复制完成" : $"复制失败: {result.Message}";
            return result;
        }
        finally
        {
            IsOperationInProgress = false;
        }
    }

    /// <summary>移动文件</summary>
    public async Task<FileOperationResult> MoveAsync(string source, string destination)
    {
        IsOperationInProgress = true;
        OperationStatus = "移动中...";

        try
        {
            var result = await _fileSystemService.MoveAsync(source, destination);
            OperationStatus = result.Success ? "移动完成" : $"移动失败: {result.Message}";
            return result;
        }
        finally
        {
            IsOperationInProgress = false;
        }
    }

    /// <summary>删除文件</summary>
    public async Task<FileOperationResult> DeleteAsync(string path)
    {
        IsOperationInProgress = true;
        OperationStatus = "删除中...";

        try
        {
            var result = await _fileSystemService.DeleteAsync(path);
            OperationStatus = result.Success ? "删除完成" : $"删除失败: {result.Message}";
            return result;
        }
        finally
        {
            IsOperationInProgress = false;
        }
    }

    /// <summary>重命名文件</summary>
    public async Task<FileOperationResult> RenameAsync(string oldPath, string newName)
    {
        IsOperationInProgress = true;
        OperationStatus = "重命名中...";

        try
        {
            var result = await _fileSystemService.RenameAsync(oldPath, newName);
            OperationStatus = result.Success ? "重命名完成" : $"重命名失败: {result.Message}";
            return result;
        }
        finally
        {
            IsOperationInProgress = false;
        }
    }

    /// <summary>创建文件夹</summary>
    public async Task<FileOperationResult> CreateFolderAsync(string path)
    {
        IsOperationInProgress = true;
        OperationStatus = "创建文件夹...";

        try
        {
            var result = await _fileSystemService.CreateDirectoryAsync(path);
            OperationStatus = result.Success ? "文件夹已创建" : $"创建失败: {result.Message}";
            return result;
        }
        finally
        {
            IsOperationInProgress = false;
        }
    }

    /// <summary>批量删除</summary>
    public async Task<int> BatchDeleteAsync(IEnumerable<FileItem> files)
    {
        IsOperationInProgress = true;
        int successCount = 0;
        var fileList = files.ToList();

        for (int i = 0; i < fileList.Count; i++)
        {
            OperationStatus = $"删除中... ({i + 1}/{fileList.Count})";
            Progress = (double)(i + 1) / fileList.Count * 100;

            var result = await _fileSystemService.DeleteAsync(fileList[i].FullPath);
            if (result.Success) successCount++;
        }

        OperationStatus = $"已删除 {successCount}/{fileList.Count} 个项目";
        IsOperationInProgress = false;
        return successCount;
    }
}
