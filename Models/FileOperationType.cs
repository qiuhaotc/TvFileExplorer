namespace TvFileExplorer.Models;

/// <summary>
/// 文件操作类型
/// </summary>
public enum FileOperationType
{
    Copy,
    Move,
    Delete,
    Rename,
    CreateFolder,
    Select,
    SelectAll,
}

/// <summary>
/// 文件操作结果
/// </summary>
public class FileOperationResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public string? ErrorDetail { get; set; }

    public static FileOperationResult Ok() => new() { Success = true };
    public static FileOperationResult Fail(string message, string? detail = null) =>
        new() { Success = false, Message = message, ErrorDetail = detail };
}
