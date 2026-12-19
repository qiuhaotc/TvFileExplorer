using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Runtime;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Helpers;
using TvFileExplorer.Services;
using TvFileExplorer.ViewModels;

namespace TvFileExplorer;

[Application]
public class MainApplication : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public MainApplication(IntPtr handle, JniHandleOwnership ownerShip)
        : base(handle, ownerShip)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();

        // 初始化应用语言（默认跟随系统，或恢复用户已保存的语言偏好）
        LocaleHelper.RefreshAppLocale(this);

        var services = new ServiceCollection();

        // 注册 Application Context
        services.AddSingleton<Context>(this);
        services.AddSingleton<Application>(this);

        // 注册 ViewModels
        services.AddTransient<FileExplorerViewModel>();
        services.AddTransient<FileOperationsViewModel>();
        services.AddTransient<PreviewViewModel>();
        services.AddTransient<NetworkShareViewModel>();

        // 注册 Services
        services.AddSingleton<IFileSystemService, AndroidFileService>();
        services.AddSingleton<IFilePreviewService, AndroidPreviewService>();
        services.AddSingleton<AndroidSmbService>();
        services.AddSingleton<AndroidFtpService>();
        services.AddSingleton<INetworkShareService, UnifiedNetworkShareService>();
        services.AddSingleton<NetworkShareStore>();
        services.AddSingleton<IApkInstallerService, AndroidApkInstaller>();
        services.AddSingleton<IAppUpdateService, GitHubAppUpdateService>();

        Services = services.BuildServiceProvider();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        LocaleHelper.RefreshAppLocale(this);
    }

    /// <summary>
    /// 根据用户偏好返回应使用的主题资源 ID（支持亮色 / 暗色 / 跟随系统）
    /// 每个 Activity 应在 base.OnCreate 之前调用 SetTheme(GetAppTheme(this))
    /// </summary>
    public static int GetAppTheme(Context context)
    {
        var themeMode = AppPreferences.GetThemeMode(context);
        if (themeMode == "Dark")
            return Resource.Style.Theme_TvFileExplorer_Dark;

        if (themeMode == "System")
        {
            var uiMode = context.Resources?.Configuration?.UiMode ?? UiMode.NightUndefined;
            if ((uiMode & UiMode.NightMask) == UiMode.NightYes)
                return Resource.Style.Theme_TvFileExplorer_Dark;
        }

        return Resource.Style.Theme_TvFileExplorer;
    }
}
