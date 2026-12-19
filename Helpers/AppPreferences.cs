using Android.Content;

namespace TvFileExplorer.Helpers;

/// <summary>
/// 应用偏好与配置持久化管理器
/// 统一使用同步 Commit() 落盘，防止 TV 设备异常断电或快速退出时丢配置
/// </summary>
public static class AppPreferences
{
    public const string PrefName = "TvFileExplorerPrefs";

    private const string KeySortMode = "SortMode";
    private const string KeySortAscending = "SortAscending";
    private const string KeyShowHidden = "ShowHiddenFiles";
    private const string KeyDefaultGridView = "DefaultGridView";
    private const string KeyDebugEnabled = "DebugEnabled";
    private const string KeyThemeMode = "ThemeMode";
    private const string KeyLanguageMode = "LanguageMode";
    private const string KeySavedNetworkShares = "SavedNetworkSharesJson";

    private static ISharedPreferences GetPrefs(Context context)
    {
        var appContext = context.ApplicationContext ?? context;
        return appContext.GetSharedPreferences(PrefName, FileCreationMode.Private)!;
    }

    public static string GetSortMode(Context context)
    {
        return GetPrefs(context).GetString(KeySortMode, "Name") ?? "Name";
    }

    public static void SetSortMode(Context context, string sortMode)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutString(KeySortMode, sortMode);
        editor.Commit();
    }

    public static bool GetSortAscending(Context context)
    {
        return GetPrefs(context).GetBoolean(KeySortAscending, true);
    }

    public static void SetSortAscending(Context context, bool ascending)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutBoolean(KeySortAscending, ascending);
        editor.Commit();
    }

    public static bool GetShowHiddenFiles(Context context)
    {
        return GetPrefs(context).GetBoolean(KeyShowHidden, false);
    }

    public static void SetShowHiddenFiles(Context context, bool showHidden)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutBoolean(KeyShowHidden, showHidden);
        editor.Commit();
    }

    public static bool GetDefaultGridView(Context context)
    {
        return GetPrefs(context).GetBoolean(KeyDefaultGridView, true);
    }

    public static void SetDefaultGridView(Context context, bool isGridView)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutBoolean(KeyDefaultGridView, isGridView);
        editor.Commit();
    }

    public static bool GetDebugEnabled(Context context)
    {
        return GetPrefs(context).GetBoolean(KeyDebugEnabled, false);
    }

    public static void SetDebugEnabled(Context context, bool enabled)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutBoolean(KeyDebugEnabled, enabled);
        editor.Commit();
    }

    public static string GetThemeMode(Context context)
    {
        return GetPrefs(context).GetString(KeyThemeMode, "Light") ?? "Light";
    }

    public static void SetThemeMode(Context context, string themeMode)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutString(KeyThemeMode, themeMode);
        editor.Commit();
    }

    public static string GetLanguageMode(Context context)
    {
        return GetPrefs(context).GetString(KeyLanguageMode, "System") ?? "System";
    }

    public static void SetLanguageMode(Context context, string languageMode)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutString(KeyLanguageMode, languageMode);
        editor.Commit();
    }

    public static string GetSavedNetworkSharesJson(Context context)
    {
        return GetPrefs(context).GetString(KeySavedNetworkShares, "[]") ?? "[]";
    }

    public static void SetSavedNetworkSharesJson(Context context, string json)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutString(KeySavedNetworkShares, json);
        editor.Commit();
    }

    /// <summary>批量保存设置页全部配置</summary>
    public static void SaveAllSettings(
        Context context,
        string sortMode,
        bool sortAscending,
        bool showHidden,
        bool defaultGridView,
        bool debugEnabled,
        string themeMode,
        string languageMode)
    {
        var editor = GetPrefs(context).Edit()!;
        editor.PutString(KeySortMode, sortMode);
        editor.PutBoolean(KeySortAscending, sortAscending);
        editor.PutBoolean(KeyShowHidden, showHidden);
        editor.PutBoolean(KeyDefaultGridView, defaultGridView);
        editor.PutBoolean(KeyDebugEnabled, debugEnabled);
        editor.PutString(KeyThemeMode, themeMode);
        editor.PutString(KeyLanguageMode, languageMode);
        editor.Commit();
    }
}
