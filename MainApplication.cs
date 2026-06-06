using Android.App;
using Android.Content;
using Android.Runtime;
using AndroidX.AppCompat.App;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Services;
using TvFileExplorer.ViewModels;
using TvFileExplorer.Views;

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
        services.AddSingleton<INetworkShareService, AndroidSmbService>();
        services.AddSingleton<IApkInstallerService, AndroidApkInstaller>();

        Services = services.BuildServiceProvider();
    }

    /// <summary>
    /// 根据用户偏好返回应使用的主题资源 ID
    /// 每个 Activity 应在 base.OnCreate 之前调用 SetTheme(GetAppTheme(this))
    /// </summary>
    public static int GetAppTheme(Context context)
    {
        var prefs = context.GetSharedPreferences("TvFileExplorerPrefs", FileCreationMode.Private);
        var themeMode = prefs?.GetString("ThemeMode", "Light") ?? "Light";
        return themeMode == "Dark"
            ? Resource.Style.Theme_TvFileExplorer_Dark
            : Resource.Style.Theme_TvFileExplorer;
    }
}
