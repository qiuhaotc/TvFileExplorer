using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using Android.Content;
using Android.OS;
using Java.IO;

namespace TvFileExplorer.Services;

/// <summary>
/// Android 文件系统服务实现
/// 混合使用 SAF (Storage Access Framework) 和 java.io.File
/// </summary>
public class AndroidFileService : IFileSystemService
{
    private readonly Context _context;

    public AndroidFileService(Context context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public async Task<List<FileItem>> GetFilesAsync(string directoryPath, bool includeHidden = false)
    {
        return await Task.Run(() =>
        {
            var items = new List<FileItem>();
            var dir = new Java.IO.File(directoryPath);

            if (!dir.Exists() || !dir.IsDirectory)
                return items;

            var files = dir.ListFiles();
            if (files == null) return items;

            foreach (var file in files)
            {
                if (!includeHidden && file.IsHidden)
                    continue;

                try
                {
                    // 逐个获取文件属性，用 try-catch 包裹避免权限不足时单个文件导致整体崩溃
                    long size = 0;
                    long lastModified = 0;
                    DateTime createdTime = DateTime.MinValue;
                    bool isReadable = false;

                    try { size = file.IsDirectory ? 0 : file.Length(); } catch { }
                    try { lastModified = file.LastModified(); } catch { }
                    try { createdTime = TryGetCreatedTime(file); } catch { }
                    try { isReadable = file.CanRead(); } catch { }

                    items.Add(new FileItem
                    {
                        Name = file.Name ?? "Unknown",
                        FullPath = file.AbsolutePath ?? string.Empty,
                        IsDirectory = file.IsDirectory,
                        Size = size,
                        LastModified = lastModified > 0
                            ? DateTimeOffset.FromUnixTimeMilliseconds(lastModified).LocalDateTime
                            : DateTime.MinValue,
                        CreatedTime = createdTime,
                        IsHidden = file.IsHidden,
                        IsReadable = isReadable,
                    });
                }
                catch
                {
                    // 即使获取属性失败，也添加基本信息
                    items.Add(new FileItem
                    {
                        Name = file.Name ?? "Unknown",
                        FullPath = file.AbsolutePath ?? string.Empty,
                        IsDirectory = file.IsDirectory,
                        Size = 0,
                        LastModified = DateTime.MinValue,
                        IsHidden = file.IsHidden,
                        IsReadable = false,
                    });
                }
            }

            // 排序：文件夹在前，按名称排序
            return items
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });
    }

    public Task<List<FileItem>> GetDrivesAsync()
    {
        return Task.Run(() =>
        {
            var drives = new List<FileItem>();

            // 方法1: 使用 StorageManager API（推荐，Android 原生方式）
            try
            {
                var storageManager = _context.GetSystemService(Context.StorageService) as Android.OS.Storage.StorageManager;
                if (storageManager != null)
                {
                    var storageVolumes = storageManager.StorageVolumes;
                    if (storageVolumes != null)
                    {
                        foreach (var volume in storageVolumes)
                        {
                            if (volume == null) continue;

                            var state = volume.State;
                            // 只显示已挂载的卷
                            if (state == null || (!state.Contains("mounted", StringComparison.OrdinalIgnoreCase) &&
                                                  !state.Contains("Mounted", StringComparison.OrdinalIgnoreCase)))
                                continue;

                            var volumePath = volume.Directory?.AbsolutePath;
                            if (string.IsNullOrEmpty(volumePath)) continue;

                            // 判断是否为内部存储
                            bool isInternal = volume.IsPrimary;
                            string? description = null;
                            try { description = volume.GetDescription(_context); } catch { }

                            string displayName;
                            if (isInternal)
                                displayName = LocaleHelper.GetString(Resource.String.internal_storage);
                            else if (!string.IsNullOrEmpty(description))
                                displayName = description;
                            else if (!string.IsNullOrEmpty(volume.Uuid))
                                displayName = $"USB ({volume.Uuid})";
                            else
                                displayName = LocaleHelper.GetString(Resource.String.external_storage);

                            if (!drives.Any(d => d.FullPath == volumePath))
                            {
                                drives.Add(new FileItem
                                {
                                    Name = displayName,
                                    FullPath = volumePath,
                                    IsDirectory = true,
                                });
                            }
                        }
                    }
                }
            }
            catch
            {
                // StorageManager 不可用时回退
            }

            // 方法2: 如果没有找到任何存储卷，回退到传统方法
            if (drives.Count == 0)
            {
                // 内部存储
                var primaryStorage = Android.OS.Environment.ExternalStorageDirectory;
                if (primaryStorage != null && primaryStorage.Exists())
                {
                    drives.Add(new FileItem
                    {
                        Name = LocaleHelper.GetString(Resource.String.internal_storage),
                        FullPath = primaryStorage.AbsolutePath ?? "/storage/emulated/0",
                        IsDirectory = true,
                    });
                }

                // 检查 /storage 下的外部存储设备
                var storageDir = new Java.IO.File("/storage");
                var storageFiles = storageDir.ListFiles();
                if (storageFiles != null)
                {
                    foreach (var file in storageFiles)
                    {
                        if (file.IsDirectory &&
                            file.Name != "emulated" &&
                            file.Name != "self" &&
                            file.CanRead() &&
                            !drives.Any(d => d.FullPath == file.AbsolutePath))
                        {
                            drives.Add(new FileItem
                            {
                                Name = file.Name ?? LocaleHelper.GetString(Resource.String.external_storage),
                                FullPath = file.AbsolutePath ?? string.Empty,
                                IsDirectory = true,
                            });
                        }
                    }
                }

                // 也尝试 /mnt/media_rw 路径（部分设备U盘挂载点）
                var mntDir = new Java.IO.File("/mnt/media_rw");
                var mntFiles = mntDir.ListFiles();
                if (mntFiles != null)
                {
                    foreach (var file in mntFiles)
                    {
                        if (file.IsDirectory && file.CanRead() &&
                            !drives.Any(d => d.FullPath == file.AbsolutePath))
                        {
                            drives.Add(new FileItem
                            {
                                Name = $"USB: {file.Name}",
                                FullPath = file.AbsolutePath ?? string.Empty,
                                IsDirectory = true,
                            });
                        }
                    }
                }
            }

            return drives;
        });
    }

    public async Task<FileOperationResult> CopyAsync(string source, string destination,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var srcFile = new Java.IO.File(source);
                var destFile = new Java.IO.File(destination);

                if (!srcFile.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_source_not_found));

                if (srcFile.IsDirectory)
                {
                    CopyDirectory(srcFile, destFile, progress, cancellationToken);
                }
                else
                {
                    CopyFile(srcFile, destFile);
                    progress?.Report(100);
                }

                return FileOperationResult.Ok();
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_copy_failed), ex.Message);
            }
        }, cancellationToken);
    }

    public Task<FileOperationResult> MoveAsync(string source, string destination)
    {
        return Task.Run(() =>
        {
            try
            {
                var srcFile = new Java.IO.File(source);
                var destFile = new Java.IO.File(destination);

                if (!srcFile.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_source_not_found));

                bool success = srcFile.RenameTo(destFile);
                return success
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_move_try_copy));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_move_failed), ex.Message);
            }
        });
    }

    public Task<FileOperationResult> DeleteAsync(string path)
    {
        return Task.Run(() =>
        {
            try
            {
                var file = new Java.IO.File(path);
                if (!file.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_file_not_found));

                bool success = DeleteRecursive(file);
                return success
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_delete_failed));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_delete_failed), ex.Message);
            }
        });
    }

    public Task<FileOperationResult> RenameAsync(string oldPath, string newName)
    {
        return Task.Run(() =>
        {
            try
            {
                var oldFile = new Java.IO.File(oldPath);
                if (!oldFile.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_file_not_found));

                var parentDir = oldFile.ParentFile;
                var newFile = new Java.IO.File(parentDir, newName);

                if (newFile.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_target_exists));

                bool success = oldFile.RenameTo(newFile);
                return success
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_rename_failed));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_rename_failed), ex.Message);
            }
        });
    }

    public Task<FileOperationResult> CreateDirectoryAsync(string path)
    {
        return Task.Run(() =>
        {
            try
            {
                var dir = new Java.IO.File(path);
                if (dir.Exists())
                    return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_folder_exists));

                bool success = dir.Mkdirs();
                return success
                    ? FileOperationResult.Ok()
                    : FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_create_folder_failed));
            }
            catch (Exception ex)
            {
                return FileOperationResult.Fail(LocaleHelper.GetString(Resource.String.err_create_folder_failed), ex.Message);
            }
        });
    }

    public Task<bool> ExistsAsync(string path)
    {
        return Task.FromResult(new Java.IO.File(path).Exists());
    }

    public Task<long> GetFreeSpaceAsync(string path)
    {
        return Task.Run(() =>
        {
            var file = new Java.IO.File(path);
            return file.FreeSpace; // 或使用 StatFs
        });
    }

    public string? GetParentPath(string path)
    {
        var file = new Java.IO.File(path);
        var parent = file.ParentFile;
        return parent?.AbsolutePath;
    }

    #region Private Helpers

    private static void CopyFile(Java.IO.File source, Java.IO.File dest)
    {
        using var inputStream = new FileInputStream(source);
        using var outputStream = new FileOutputStream(dest);
        var buffer = new byte[8192];
        int bytesRead;
        while ((bytesRead = inputStream.Read(buffer)) != -1)
        {
            outputStream.Write(buffer, 0, bytesRead);
        }
    }

    private static void CopyDirectory(Java.IO.File source, Java.IO.File dest,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!dest.Exists())
            dest.Mkdirs();

        var files = source.ListFiles();
        if (files == null) return;

        long totalSize = GetDirectorySize(source);
        long copiedSize = 0;

        for (int i = 0; i < files.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var srcFile = files[i];
            var destFile = new Java.IO.File(dest, srcFile.Name ?? "unknown");

            if (srcFile.IsDirectory)
            {
                CopyDirectory(srcFile, destFile, progress, cancellationToken);
            }
            else
            {
                CopyFile(srcFile, destFile);
                copiedSize += srcFile.Length();
            }

            if (totalSize > 0)
                progress?.Report((double)copiedSize / totalSize * 100);
        }
    }

    private static long GetDirectorySize(Java.IO.File directory)
    {
        long size = 0;
        var files = directory.ListFiles();
        if (files == null) return 0;

        foreach (var file in files)
        {
            if (file.IsDirectory)
                size += GetDirectorySize(file);
            else
                size += file.Length();
        }
        return size;
    }

    private static DateTime TryGetCreatedTime(Java.IO.File file)
    {
        var path = file.AbsolutePath;
        if (string.IsNullOrEmpty(path)) return DateTime.MinValue;

        try
        {
            var created = file.IsDirectory
                ? System.IO.Directory.GetCreationTime(path)
                : System.IO.File.GetCreationTime(path);
            if (created.Year > 1970)
                return created;
        }
        catch { }

        return DateTime.MinValue;
    }

    private static bool DeleteRecursive(Java.IO.File fileOrDirectory)
    {
        if (fileOrDirectory.IsDirectory)
        {
            var children = fileOrDirectory.ListFiles();
            if (children != null)
            {
                foreach (var child in children)
                {
                    DeleteRecursive(child);
                }
            }
        }
        return fileOrDirectory.Delete();
    }

    #endregion
}
