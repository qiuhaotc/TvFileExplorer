namespace TvFileExplorer.Models;

/// <summary>
/// 文件/文件夹模型
/// </summary>
public class FileItem
{
    /// <summary>文件或文件夹名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>完整路径</summary>
    public string FullPath { get; set; } = string.Empty;

    /// <summary>是否为文件夹</summary>
    public bool IsDirectory { get; set; }

    /// <summary>文件大小（字节）</summary>
    public long Size { get; set; }

    /// <summary>最后修改时间</summary>
    public DateTime LastModified { get; set; }

    /// <summary>创建时间</summary>
    public DateTime CreatedTime { get; set; }

    /// <summary>文件扩展名（小写）</summary>
    public string Extension => IsDirectory ? string.Empty : Path.GetExtension(Name)?.ToLowerInvariant() ?? string.Empty;

    /// <summary>是否为隐藏文件</summary>
    public bool IsHidden { get; set; }

    /// <summary>是否可读</summary>
    public bool IsReadable { get; set; } = true;

    /// <summary>关联的已保存网络共享 ID（用于主界面快捷入口与远程浏览）</summary>
    public string? NetworkShareId { get; set; }

    /// <summary>网络协议类型（仅网络入口/远程项使用）</summary>
    public NetworkProtocol? NetworkProtocol { get; set; }

    /// <summary>是否为快捷导航里的网络共享根入口</summary>
    public bool IsNetworkShareEntry { get; set; }

    /// <summary>副标题/自定义描述（如侧边快捷入口显示 SMB/FTP 地址）</summary>
    public string? Subtitle { get; set; }

    /// <summary>文件类型分类</summary>
    public FileType FileType => ClassifyFile();

    /// <summary>格式化后的文件大小</summary>
    public string FormattedSize => FileSizeConverter.FormatSize(Size);

    /// <summary>根据扩展名分类文件类型</summary>
    private FileType ClassifyFile()
    {
        if (IsDirectory) return FileType.Folder;

        return Extension switch
        {
            ".apk" => FileType.Apk,
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" or ".m3u8" => FileType.Video,
            ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" or ".m4a" => FileType.Audio,
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".heic" => FileType.Image,
            ".txt" or ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".csv" or ".json" or ".xml" or ".html" or ".md" => FileType.Document,
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" => FileType.Archive,
            _ => FileType.Other,
        };
    }
}

/// <summary>
/// 文件类型分类
/// </summary>
public enum FileType
{
    Folder,
    Video,
    Audio,
    Image,
    Document,
    Apk,
    Archive,
    Other
}

/// <summary>
/// 文件大小格式化工具
/// </summary>
public static class FileSizeConverter
{
    private static readonly string[] SizeUnits = { "B", "KB", "MB", "GB", "TB" };

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes == 0) return "0 B";

        int unitIndex = 0;
        double size = bytes;

        while (size >= 1024 && unitIndex < SizeUnits.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{size:F0} {SizeUnits[unitIndex]}"
            : $"{size:F1} {SizeUnits[unitIndex]}";
    }
}
