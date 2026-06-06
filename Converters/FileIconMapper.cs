using TvFileExplorer.Models;

namespace TvFileExplorer.Converters;

/// <summary>
/// 文件图标映射器
/// 将文件类型映射到对应的 Emoji 图标（TV 友好）
/// </summary>
public static class FileIconMapper
{
    /// <summary>获取文件类型对应的图标文本</summary>
    public static string GetIcon(FileType fileType)
    {
        return fileType switch
        {
            FileType.Folder => "📁",
            FileType.Video => "🎬",
            FileType.Audio => "🎵",
            FileType.Image => "🖼️",
            FileType.Document => "📄",
            FileType.Apk => "📦",
            FileType.Archive => "🗜️",
            _ => "📄",
        };
    }

    /// <summary>获取文件类型的颜色资源 ID</summary>
    public static int GetColorResource(FileType fileType)
    {
        return fileType switch
        {
            FileType.Folder => Resource.Color.tv_folder_icon,
            FileType.Video => Resource.Color.tv_video_icon,
            FileType.Audio => Resource.Color.tv_audio_icon,
            FileType.Image => Resource.Color.tv_image_icon,
            FileType.Apk => Resource.Color.tv_apk_icon,
            FileType.Document => Resource.Color.tv_doc_icon,
            FileType.Archive => Resource.Color.tv_text_secondary,
            _ => Resource.Color.tv_text_secondary,
        };
    }

    /// <summary>根据文件扩展名获取图标</summary>
    public static string GetIconByExtension(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".apk" => "📦",
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" => "🎬",
            ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" => "🎵",
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" => "🖼️",
            ".txt" or ".pdf" or ".doc" or ".docx" => "📄",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "🗜️",
            _ => "📄",
        };
    }
}
