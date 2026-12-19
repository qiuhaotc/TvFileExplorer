using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TvFileExplorer.Helpers;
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
        OperationStatus = LocaleHelper.GetString(Resource.String.op_copying);
        Progress = 0;

        try
        {
            var progress = new Progress<double>(p =>
            {
                Progress = p;
                OperationStatus = LocaleHelper.GetString(Resource.String.op_copying_progress, $"{p:F0}");
            });

            var result = await _fileSystemService.CopyAsync(source, destination, progress);
            OperationStatus = result.Success
                ? LocaleHelper.GetString(Resource.String.op_copy_done)
                : LocaleHelper.GetString(Resource.String.op_copy_failed, result.Message);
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
        OperationStatus = LocaleHelper.GetString(Resource.String.op_moving);

        try
        {
            var result = await _fileSystemService.MoveAsync(source, destination);
            OperationStatus = result.Success
                ? LocaleHelper.GetString(Resource.String.op_move_done)
                : LocaleHelper.GetString(Resource.String.op_move_failed, result.Message);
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
        OperationStatus = LocaleHelper.GetString(Resource.String.op_deleting);

        try
        {
            var result = await _fileSystemService.DeleteAsync(path);
            OperationStatus = result.Success
                ? LocaleHelper.GetString(Resource.String.op_delete_done)
                : LocaleHelper.GetString(Resource.String.delete_failed, result.Message);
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
        OperationStatus = LocaleHelper.GetString(Resource.String.op_renaming);

        try
        {
            var result = await _fileSystemService.RenameAsync(oldPath, newName);
            OperationStatus = result.Success
                ? LocaleHelper.GetString(Resource.String.op_rename_done)
                : LocaleHelper.GetString(Resource.String.rename_failed, result.Message);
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
        OperationStatus = LocaleHelper.GetString(Resource.String.op_creating_folder);

        try
        {
            var result = await _fileSystemService.CreateDirectoryAsync(path);
            OperationStatus = result.Success
                ? LocaleHelper.GetString(Resource.String.op_folder_created)
                : LocaleHelper.GetString(Resource.String.create_failed, result.Message);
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
            OperationStatus = LocaleHelper.GetString(Resource.String.op_deleting_progress, i + 1, fileList.Count);
            Progress = (double)(i + 1) / fileList.Count * 100;

            var result = await _fileSystemService.DeleteAsync(fileList[i].FullPath);
            if (result.Success) successCount++;
        }

        OperationStatus = LocaleHelper.GetString(Resource.String.op_deleted_count, successCount, fileList.Count);
        IsOperationInProgress = false;
        return successCount;
    }
}
