namespace TvFileExplorer.Models;

/// <summary>
/// 网络共享信息模型
/// </summary>
public class NetworkShareInfo
{
    /// <summary>服务器地址 (IP 或 主机名)</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>共享名称</summary>
    public string ShareName { get; set; } = string.Empty;

    /// <summary>显示名称</summary>
    public string DisplayName => string.IsNullOrEmpty(ShareName)
        ? Host
        : $"{Host}/{ShareName}";

    /// <summary>SMB 协议版本</summary>
    public SmbProtocolVersion ProtocolVersion { get; set; } = SmbProtocolVersion.Auto;

    /// <summary>是否需要认证</summary>
    public bool RequiresAuth { get; set; } = true;

    /// <summary>用户名</summary>
    public string? Username { get; set; }

    /// <summary>密码（仅内存中使用）</summary>
    public string? Password { get; set; }

    /// <summary>是否为工作组主机（通过 NetBIOS 发现）</summary>
    public bool IsWorkgroupHost { get; set; }
}

/// <summary>
/// SMB 协议版本
/// </summary>
public enum SmbProtocolVersion
{
    Auto,
    SMB1,
    SMB2,
    SMB3
}
