using System.Text.Json.Serialization;

namespace TvFileExplorer.Models;

/// <summary>
/// 网络共享协议类型
/// </summary>
public enum NetworkProtocol
{
    Smb = 0,
    Ftp = 1
}

/// <summary>
/// 网络共享信息模型（支持 SMB 与 FTP）
/// </summary>
public class NetworkShareInfo
{
    /// <summary>唯一标识（用于持久化记忆和主界面快捷入口绑定）</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>用户自定义别名（可选）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>网络协议类型（SMB / FTP）</summary>
    public NetworkProtocol Protocol { get; set; } = NetworkProtocol.Smb;

    /// <summary>服务器地址 (IP 或 主机名)</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>自定义端口（0 表示使用协议默认端口：SMB 445，FTP 21）</summary>
    public int Port { get; set; }

    /// <summary>SMB 共享名称（可为空，连接后自动列举）或 FTP 初始目录（如 /）</summary>
    public string ShareName { get; set; } = string.Empty;

    /// <summary>SMB 协议版本</summary>
    public SmbProtocolVersion ProtocolVersion { get; set; } = SmbProtocolVersion.Auto;

    /// <summary>是否使用匿名/访客登录</summary>
    public bool UseAnonymous { get; set; }

    /// <summary>是否需要认证</summary>
    public bool RequiresAuth { get; set; } = true;

    /// <summary>用户名</summary>
    public string? Username { get; set; }

    /// <summary>密码（支持记住配置）</summary>
    public string? Password { get; set; }

    /// <summary>FTP 是否使用被动模式 (PASV/EPSV)</summary>
    public bool UsePassiveMode { get; set; } = true;

    /// <summary>是否为局域网扫描发现的主机</summary>
    public bool IsWorkgroupHost { get; set; }

    /// <summary>实际生效端口</summary>
    [JsonIgnore]
    public int EffectivePort => Port > 0 ? Port : (Protocol == NetworkProtocol.Ftp ? 21 : 445);

    /// <summary>协议标签</summary>
    [JsonIgnore]
    public string ProtocolTag => Protocol == NetworkProtocol.Ftp ? "FTP" : "SMB";

    /// <summary>显示名称</summary>
    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
                return Name.Trim();

            var hostPart = Port > 0 && Port != (Protocol == NetworkProtocol.Ftp ? 21 : 445)
                ? $"{Host}:{Port}"
                : Host;

            return string.IsNullOrWhiteSpace(ShareName) || ShareName == "/"
                ? hostPart
                : $"{hostPart}/{ShareName.TrimStart('/')}";
        }
    }

    /// <summary>用于去重的端点标识</summary>
    [JsonIgnore]
    public string EndpointKey =>
        $"{Protocol}:{Host.Trim().ToLowerInvariant()}:{EffectivePort}:{ShareName.Trim().Trim('/')}";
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
