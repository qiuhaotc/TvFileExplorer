using System.Globalization;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Java.Util;

namespace TvFileExplorer.Helpers;

/// <summary>
/// 应用语言管理与本地化辅助类（支持跟随系统 / 简体中文 / English，持久化保存并即时热切换）
/// </summary>
public static class LocaleHelper
{
    public const string LanguageSystem = "System";
    public const string LanguageChinese = "zh";
    public const string LanguageEnglish = "en";

    private static Context? _localizedAppContext;

    /// <summary>
    /// 解析当前应生效的 Android Locale（System 模式读取 Android 系统真实 Locale，避免受应用内覆写影响）
    /// </summary>
    public static Locale ResolveTargetLocale(Context context)
    {
        var mode = AppPreferences.GetLanguageMode(context);
        return mode switch
        {
            LanguageChinese => Locale.SimplifiedChinese ?? Locale.ForLanguageTag("zh-CN"),
            LanguageEnglish => Locale.English ?? Locale.ForLanguageTag("en"),
            _ => GetSystemLocale()
        };
    }

    /// <summary>
    /// 获取当前生效语言的唯一键（用于 Activity.OnResume 检测语言或系统语言是否已变更）
    /// </summary>
    public static string GetEffectiveLanguageKey(Context context)
    {
        var mode = AppPreferences.GetLanguageMode(context);
        var locale = ResolveTargetLocale(context);
        return $"{mode}:{locale.ToLanguageTag()}";
    }

    /// <summary>
    /// 供各 Activity 在 AttachBaseContext 中调用，返回已绑定目标语言的 Context
    /// </summary>
    public static Context WrapContext(Context baseContext)
    {
        var targetLocale = ResolveTargetLocale(baseContext);
        ApplyDotNetAndJavaLocale(targetLocale);

        var config = CreateLocalizedConfiguration(baseContext.Resources?.Configuration, targetLocale);
        return baseContext.CreateConfigurationContext(config) ?? baseContext;
    }

    /// <summary>
    /// 刷新应用级本地化 Context（在 Application 启动、系统配置变更、或用户切换语言时调用）
    /// </summary>
    public static void RefreshAppLocale(Context context)
    {
        var appContext = context.ApplicationContext ?? context;
        var targetLocale = ResolveTargetLocale(appContext);
        ApplyDotNetAndJavaLocale(targetLocale);

        var config = CreateLocalizedConfiguration(appContext.Resources?.Configuration, targetLocale);
        _localizedAppContext = appContext.CreateConfigurationContext(config) ?? appContext;
    }

    /// <summary>
    /// 获取当前语言的本地化 Context（供非 Activity 的 ViewModel / Service / Adapter 使用）
    /// </summary>
    public static Context GetLocalizedContext(Context? fallback = null)
    {
        if (_localizedAppContext != null)
            return _localizedAppContext;

        if (fallback != null)
        {
            RefreshAppLocale(fallback);
            return _localizedAppContext ?? fallback;
        }

        return Android.App.Application.Context;
    }

    /// <summary>按当前应用语言读取字符串资源</summary>
    public static string GetString(int resId)
    {
        return GetLocalizedContext().GetString(resId);
    }

    /// <summary>按当前应用语言读取并格式化字符串资源（使用 .NET {0} 占位符）</summary>
    public static string GetString(int resId, params object?[] args)
    {
        var template = GetString(resId);
        return string.Format(CultureInfo.CurrentUICulture, template, args);
    }

    private static Locale GetSystemLocale()
    {
        var systemLocales = Resources.System?.Configuration?.Locales;
        if (systemLocales != null && !systemLocales.IsEmpty)
        {
            var first = systemLocales.Get(0);
            if (first != null)
                return first;
        }

        return Locale.Default;
    }

    private static Configuration CreateLocalizedConfiguration(Configuration? baseConfig, Locale targetLocale)
    {
        var config = baseConfig != null ? new Configuration(baseConfig) : new Configuration();
        config.SetLocale(targetLocale);
        // 强制使用单元素 LocaleList，防止系统语言作为第二候选项渗入资源解析
        config.Locales = new LocaleList(targetLocale);
        return config;
    }

    private static void ApplyDotNetAndJavaLocale(Locale targetLocale)
    {
        try
        {
            Locale.Default = targetLocale;
            var lang = targetLocale.Language;
            var cultureName = string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase)
                ? "zh-CN"
                : "en-US";
            var culture = new CultureInfo(cultureName);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch
        {
            // 忽略特定设备上的区域设置异常
        }
    }
}
