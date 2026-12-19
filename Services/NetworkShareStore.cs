using System.Text.Json;
using System.Text.Json.Serialization;
using Android.Content;
using Android.Util;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;

namespace TvFileExplorer.Services;

/// <summary>
/// System.Text.Json 源生成上下文，确保 TrimMode=full 下无反射裁剪风险
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = false, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<NetworkShareInfo>))]
internal partial class NetworkShareJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 已保存网络共享（SMB / FTP）的持久化存储服务
/// </summary>
public class NetworkShareStore
{
    private readonly Context _context;
    private readonly object _lock = new();

    public NetworkShareStore(Context context)
    {
        _context = context.ApplicationContext ?? context;
    }

    /// <summary>获取全部已保存的网络共享配置</summary>
    public List<NetworkShareInfo> GetAll()
    {
        lock (_lock)
        {
            try
            {
                var json = AppPreferences.GetSavedNetworkSharesJson(_context);
                if (string.IsNullOrWhiteSpace(json))
                    return new List<NetworkShareInfo>();

                var list = JsonSerializer.Deserialize(json, NetworkShareJsonContext.Default.ListNetworkShareInfo);
                return list ?? new List<NetworkShareInfo>();
            }
            catch (Exception ex)
            {
                Log.Warn("TvNetStore", $"反序列化网络共享配置失败: {ex.Message}");
                return new List<NetworkShareInfo>();
            }
        }
    }

    /// <summary>根据 ID 查询配置</summary>
    public NetworkShareInfo? GetById(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return GetAll().FirstOrDefault(s => s.Id == id);
    }

    /// <summary>新增或更新配置（按 Id 或 EndpointKey 去重）</summary>
    public NetworkShareInfo SaveOrUpdate(NetworkShareInfo share)
    {
        lock (_lock)
        {
            var list = GetAll();
            if (string.IsNullOrWhiteSpace(share.Id))
                share.Id = Guid.NewGuid().ToString("N");

            var existingIndex = list.FindIndex(s => s.Id == share.Id);
            if (existingIndex < 0)
            {
                existingIndex = list.FindIndex(s =>
                    string.Equals(s.EndpointKey, share.EndpointKey, StringComparison.OrdinalIgnoreCase));
            }

            if (existingIndex >= 0)
            {
                share.Id = list[existingIndex].Id;
                list[existingIndex] = share;
            }
            else
            {
                list.Add(share);
            }

            SaveAllInternal(list);
            return share;
        }
    }

    /// <summary>删除指定配置</summary>
    public void Delete(string id)
    {
        lock (_lock)
        {
            var list = GetAll();
            if (list.RemoveAll(s => s.Id == id) > 0)
            {
                SaveAllInternal(list);
            }
        }
    }

    private void SaveAllInternal(List<NetworkShareInfo> list)
    {
        try
        {
            var json = JsonSerializer.Serialize(list, NetworkShareJsonContext.Default.ListNetworkShareInfo);
            AppPreferences.SetSavedNetworkSharesJson(_context, json);
        }
        catch (Exception ex)
        {
            Log.Error("TvNetStore", $"保存网络共享配置失败: {ex.Message}");
        }
    }
}
