using TvFileExplorer.Models;

namespace TvFileExplorer.Services;

/// <summary>
/// 文件系统服务接口
/// </summary>
public interface IFileSystemService
{
    /// <summary>获取指定目录下的文件和文件夹</summary>
    Task<List<FileItem>> GetFilesAsync(string directoryPath, bool includeHidden = false);

    /// <summary>获取存储设备列表</summary>
    Task<List<FileItem>> GetDrivesAsync();

    /// <summary>复制文件/文件夹</summary>
    Task<FileOperationResult> CopyAsync(string source, string destination,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>移动文件/文件夹</summary>
    Task<FileOperationResult> MoveAsync(string source, string destination);

    /// <summary>删除文件/文件夹</summary>
    Task<FileOperationResult> DeleteAsync(string path);

    /// <summary>重命名文件/文件夹</summary>
    Task<FileOperationResult> RenameAsync(string oldPath, string newName);

    /// <summary>创建新文件夹</summary>
    Task<FileOperationResult> CreateDirectoryAsync(string path);

    /// <summary>检查路径是否存在</summary>
    Task<bool> ExistsAsync(string path);

    /// <summary>获取剩余可用空间</summary>
    Task<long> GetFreeSpaceAsync(string path);

    /// <summary>获取父目录路径</summary>
    string? GetParentPath(string path);
}
