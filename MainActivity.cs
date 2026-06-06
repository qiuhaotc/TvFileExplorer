using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using AndroidX.RecyclerView.Widget;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Adapters;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using TvFileExplorer.ViewModels;

namespace TvFileExplorer;

[Activity(
    Theme = "@style/Theme.TvFileExplorer",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Landscape,
    Exported = true,
    ConfigurationChanges = ConfigChanges.ScreenSize |
                           ConfigChanges.Orientation |
                           ConfigChanges.Keyboard |
                           ConfigChanges.KeyboardHidden)]
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[] { Intent.CategoryLauncher, Intent.CategoryLeanbackLauncher })]
public class MainActivity : Activity
{
    private const int PermissionRequestCode = 1001;

    private FileExplorerViewModel? _viewModel;
    private FileOperationsViewModel? _operationsViewModel;
    private RecyclerView? _recyclerView;
    private FileGridAdapter? _adapter;
    private TextView? _statusText;
    private TextView? _freeSpaceText;
    private TextView? _viewModeIndicator;
    private LinearLayout? _pathBreadcrumbLayout;
    private LinearLayout? _clipboardBar;
    private TextView? _clipboardText;
    private Button? _btnMenu;
    private Button? _btnSearch;
    private Button? _btnSort;
    private Button? _btnViewMode;
    private Button? _btnBack;
    private Button? _btnPaste;
    private Button? _btnClearClipboard;

    // 侧边导航
    private RecyclerView? _shortcutsRecyclerView;
    private RecyclerView? _subdirRecyclerView;
    private FileGridAdapter? _shortcutsAdapter;
    private FileGridAdapter? _subdirAdapter;

    // 双击后退退出追踪
    private DateTime _lastBackPressTime;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // 显式设置主题（亮/暗），必须在 base.OnCreate 之前
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        // 从 DI 获取 ViewModels
        _viewModel = MainApplication.Services.GetRequiredService<FileExplorerViewModel>();
        _operationsViewModel = MainApplication.Services.GetRequiredService<FileOperationsViewModel>();

        InitializeViews();
        SetupRecyclerView();
        SetupSidebarRecyclerViews();
        BindViewModel();
        SetupButtonEvents();

        // 先加载快捷入口
        _ = _viewModel.LoadShortcutsCommand.ExecuteAsync(null);

        // 检查并请求权限（权限就绪后会自动调用 TryLoadDirectory）
        // 注意：不要在 OnCreate 末尾无条件调用 TryLoadDirectory，
        // 因为权限不足时加载只会看到空目录
        CheckAndRequestPermissions();
    }

    private void InitializeViews()
    {
        _statusText = FindViewById<TextView>(Resource.Id.statusText)!;
        _freeSpaceText = FindViewById<TextView>(Resource.Id.freeSpaceText)!;
        _viewModeIndicator = FindViewById<TextView>(Resource.Id.viewModeIndicator)!;
        _pathBreadcrumbLayout = FindViewById<LinearLayout>(Resource.Id.pathBreadcrumbLayout)!;
        _recyclerView = FindViewById<RecyclerView>(Resource.Id.fileRecyclerView)!;
        _clipboardBar = FindViewById<LinearLayout>(Resource.Id.clipboardBar)!;
        _clipboardText = FindViewById<TextView>(Resource.Id.clipboardText)!;
        _btnMenu = FindViewById<Button>(Resource.Id.btnMenu)!;
        _btnSearch = FindViewById<Button>(Resource.Id.btnSearch)!;
        _btnSort = FindViewById<Button>(Resource.Id.btnSort)!;
        _btnViewMode = FindViewById<Button>(Resource.Id.btnViewMode)!;
        _btnBack = FindViewById<Button>(Resource.Id.btnBack)!;
        _btnPaste = FindViewById<Button>(Resource.Id.btnPaste)!;
        _btnClearClipboard = FindViewById<Button>(Resource.Id.btnClearClipboard)!;

        // 侧边导航
        _shortcutsRecyclerView = FindViewById<RecyclerView>(Resource.Id.shortcutsRecyclerView)!;
        _subdirRecyclerView = FindViewById<RecyclerView>(Resource.Id.subdirRecyclerView)!;
    }

    private void SetupSidebarRecyclerViews()
    {
        // 快捷入口侧边列表（限制最多显示 3 项，超出滚动）
        _shortcutsAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnShortcutClicked);
        _shortcutsRecyclerView!.SetAdapter(_shortcutsAdapter);
        _shortcutsRecyclerView.SetLayoutManager(new LinearLayoutManager(this));
        _shortcutsRecyclerView.HasFixedSize = false; // wrap_content 需要动态测量
        TvFocusHelper.SetupForTv(_shortcutsRecyclerView);
        // 限制最大可见项数为 3，超出时可滚动
        _shortcutsRecyclerView.ViewTreeObserver!.GlobalLayout += (s, e) =>
        {
            var itemCount = _shortcutsAdapter?.ItemCount ?? 0;
            if (itemCount > 3)
            {
                var singleItemHeight = (int)(48 * Resources!.DisplayMetrics!.Density + 0.5f);
                var maxHeight = singleItemHeight * 3 + 8; // 3 项 + padding
                var layoutParams = _shortcutsRecyclerView.LayoutParameters;
                if (layoutParams != null && layoutParams.Height != maxHeight)
                {
                    layoutParams.Height = maxHeight;
                    _shortcutsRecyclerView.LayoutParameters = layoutParams;
                }
            }
        };

        // 子目录侧边列表
        _subdirAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnSubdirectoryClicked);
        _subdirRecyclerView!.SetAdapter(_subdirAdapter);
        _subdirRecyclerView.SetLayoutManager(new LinearLayoutManager(this));
        TvFocusHelper.SetupForTv(_subdirRecyclerView);
    }

    private void SetupRecyclerView()
    {
        _adapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: true,
            onItemClick: OnFileClicked,
            onItemLongClick: OnFileLongClicked);

        _recyclerView!.SetAdapter(_adapter);
        TvFocusHelper.SetupForTv(_recyclerView);

        // 默认使用网格布局 (4列)
        _recyclerView.SetLayoutManager(new GridLayoutManager(this, 4));
    }

    private void BindViewModel()
    {
        if (_viewModel == null) return;

        _viewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(FileExplorerViewModel.Files))
            {
                _adapter?.UpdateFiles(_viewModel.Files.ToList());
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.StatusText))
            {
                _statusText!.Text = _viewModel.StatusText;
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.FreeSpaceText))
            {
                _freeSpaceText!.Text = _viewModel.FreeSpaceText;
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.IsGridView))
            {
                UpdateViewMode();
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.IsMultiSelectMode))
            {
                if (_adapter != null)
                    _adapter.IsMultiSelectMode = _viewModel.IsMultiSelectMode;
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.PathBreadcrumbs))
            {
                UpdateBreadcrumbs();
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.HasClipboardFiles))
            {
                UpdateClipboardBar();
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.Subdirectories))
            {
                _subdirAdapter?.UpdateFiles(_viewModel.Subdirectories.ToList());
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.Shortcuts))
            {
                _shortcutsAdapter?.UpdateFiles(_viewModel.Shortcuts.ToList());
            }
            else if (e.PropertyName == nameof(FileExplorerViewModel.IsAtRoot))
            {
                UpdateBackButtonState();
            }
        };
    }

    private void UpdateBackButtonState()
    {
        if (_btnBack != null && _viewModel != null)
        {
            _btnBack.Text = _viewModel.IsAtRoot ? "退出" : "返回";
        }
    }

    private void SetupButtonEvents()
    {
        _btnMenu!.Click += (s, e) => ShowFileOperationsMenu();
        _btnSearch!.Click += (s, e) => ShowSearchDialog();
        _btnSort!.Click += (s, e) => ShowSortMenu();
        _btnViewMode!.Click += (s, e) =>
        {
            _viewModel?.ToggleViewModeCommand.Execute(null);
        };
        _btnBack!.Click += async (s, e) =>
        {
            await HandleBackAsync();
        };
        _btnPaste!.Click += async (s, e) =>
        {
            if (_viewModel != null)
                await _viewModel.PasteFromClipboardCommand.ExecuteAsync(null);
        };
        _btnClearClipboard!.Click += (s, e) =>
        {
            _viewModel?.ClearClipboardCommand.Execute(null);
        };
        _clipboardBar!.Click += async (s, e) =>
        {
            if (_viewModel != null)
                await _viewModel.PasteFromClipboardCommand.ExecuteAsync(null);
        };
    }

    private async Task HandleBackAsync()
    {
        if (_viewModel == null) return;

        if (_viewModel.HasClipboardFiles)
        {
            _viewModel.ClearClipboardCommand.Execute(null);
            return;
        }

        if (_viewModel.IsMultiSelectMode)
        {
            _viewModel.ToggleMultiSelectCommand.Execute(null);
            if (_adapter != null)
                _adapter.IsMultiSelectMode = false;
            return;
        }

        if (_viewModel.IsAtRoot)
        {
            // 根目录：双击退出
            var now = DateTime.Now;
            if ((now - _lastBackPressTime).TotalMilliseconds < 2000)
            {
                Finish();
                return;
            }
            _lastBackPressTime = now;
            ShowToast("再按一次退出应用");
        }
        else
        {
            await _viewModel.NavigateUpCommand.ExecuteAsync(null);
        }
    }

    private void OnShortcutClicked(FileItem shortcut)
    {
        if (_viewModel == null || shortcut.IsDirectory == false) return;

        // 如果是存储设备（非文件夹路径），尝试打开
        _viewModel.CurrentPath = shortcut.FullPath;
        _ = _viewModel.LoadDirectoryCommand.ExecuteAsync(null);
    }

    private void OnSubdirectoryClicked(FileItem subdir)
    {
        if (_viewModel == null || !subdir.IsDirectory) return;

        _viewModel.CurrentPath = subdir.FullPath;
        _ = _viewModel.LoadDirectoryCommand.ExecuteAsync(null);
    }

    #region 权限管理

    private bool _hasShownPermissionDialog = false;
    private const string DebugTag = "TvFileExplorer.Permission";

    private void CheckAndRequestPermissions()
    {
        var sdkInt = Build.VERSION.SdkInt;
        DebugToast($"SDK 版本: {sdkInt}, IsExternalStorageManager: {Android.OS.Environment.IsExternalStorageManager}");

        if (sdkInt >= BuildVersionCodes.R)
        {
            // Android 11+: 优先检查 MANAGE_EXTERNAL_STORAGE
            if (!Android.OS.Environment.IsExternalStorageManager)
            {
                // 实际文件访问测试：即使 IsExternalStorageManager 返回 false，
                // 某些 TV 设备上权限可能实际已生效
                if (CanActuallyReadExternalStorage())
                {
                    DebugToast("实际文件读取测试通过，跳过权限弹窗");
                    TryLoadDirectory();
                    return;
                }

                DebugToast("无文件访问权限，开始请求...");
                RequestManageStoragePermission();
                return;
            }

            DebugToast("MANAGE_EXTERNAL_STORAGE 已授权");
        }
        else if (sdkInt >= BuildVersionCodes.M)
        {
            // Android 6-10: 检查 READ/WRITE 权限
            var permissions = new List<string>();
            if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.ReadExternalStorage) != Permission.Granted)
                permissions.Add(Manifest.Permission.ReadExternalStorage);
            if (ContextCompat.CheckSelfPermission(this, Manifest.Permission.WriteExternalStorage) != Permission.Granted)
                permissions.Add(Manifest.Permission.WriteExternalStorage);

            if (permissions.Count > 0)
            {
                DebugToast($"请求 {permissions.Count} 个权限...");
                ActivityCompat.RequestPermissions(this, permissions.ToArray(), PermissionRequestCode);
                return;
            }

            DebugToast("READ/WRITE_EXTERNAL_STORAGE 已授权");
        }

        // 权限已就绪，直接加载
        TryLoadDirectory();
    }

    /// <summary>
    /// 实际测试是否能读取外部存储中的文件
    /// </summary>
    private bool CanActuallyReadExternalStorage()
    {
        try
        {
            var externalDir = Android.OS.Environment.ExternalStorageDirectory;
            if (externalDir == null || !externalDir.Exists())
            {
                DebugToast($"ExternalStorageDir 为空或不存在");
                return false;
            }

            DebugToast($"ExternalStorageDir: {externalDir.AbsolutePath}");

            var files = externalDir.ListFiles();
            if (files == null || files.Length == 0)
            {
                DebugToast("ListFiles 返回 null 或空数组");
                return false;
            }

            DebugToast($"根目录项目数: {files.Length}");

            int fileCount = 0, dirCount = 0;
            foreach (var f in files)
            {
                if (f.IsFile) fileCount++;
                else if (f.IsDirectory) dirCount++;
            }
            DebugToast($"文件: {fileCount}, 文件夹: {dirCount}");

            // 如果能看到非目录文件，说明权限确实生效
            if (fileCount > 0)
                return true;

            // 只有目录没有文件 → 权限可能不足（Android 11+ 无权限时的典型表现）
            if (dirCount > 0 && fileCount == 0)
            {
                // 尝试深入一层检查
                foreach (var f in files)
                {
                    if (f.IsDirectory && f.CanRead())
                    {
                        try
                        {
                            var subFiles = f.ListFiles();
                            if (subFiles != null)
                            {
                                foreach (var sf in subFiles)
                                {
                                    if (sf.IsFile) return true;
                                }
                            }
                        }
                        catch { }
                    }
                }
                DebugToast("只有目录无文件 → 权限不足");
                return false;
            }

            return fileCount > 0;
        }
        catch (Exception ex)
        {
            DebugToast($"读取测试异常: {ex.Message}");
            return false;
        }
    }

    private void RequestManageStoragePermission()
    {
        try
        {
            // 策略1：优先使用 MANAGE_EXTERNAL_STORAGE Intent
            Intent? intent = null;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
            {
                // Android 14+: per-app 权限 Intent
                intent = new Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission);
                intent.SetData(Android.Net.Uri.Parse($"package:{PackageName}"));
                DebugToast("使用 ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION (Android 14+)");
            }
            else
            {
                // Android 11-13
                intent = new Intent(Android.Provider.Settings.ActionManageAllFilesAccessPermission);
                DebugToast("使用 ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION (Android 11-13)");
            }

            if (intent.ResolveActivity(PackageManager!) != null)
            {
                DebugToast("Intent 可解析，跳转设置页面");
                _hasShownPermissionDialog = true;
                StartActivityForResult(intent, PermissionRequestCode);
            }
            else
            {
                DebugToast("Intent 无法解析，尝试降级方案");
                TryFallbackPermissions();
            }
        }
        catch (ActivityNotFoundException)
        {
            DebugToast("ActivityNotFoundException，尝试降级方案");
            TryFallbackPermissions();
        }
        catch (Exception ex)
        {
            DebugToast($"异常: {ex.Message}，尝试降级");
            TryFallbackPermissions();
        }
    }

    /// <summary>
    /// MANAGE_EXTERNAL_STORAGE Intent 不可用时，尝试降级权限方案
    /// - Android 13+: 请求 READ_MEDIA_* 权限（至少能读媒体文件）
    /// - Android 11-12: 请求 READ/WRITE_EXTERNAL_STORAGE（虽然 deprecated 但仍有效）
    /// </summary>
    private void TryFallbackPermissions()
    {
        var permissions = new List<string>();

        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            // Android 13+: 使用细粒度媒体权限
            DebugToast("降级：请求 READ_MEDIA_* 权限");
            permissions.Add(Manifest.Permission.ReadMediaImages);
            permissions.Add(Manifest.Permission.ReadMediaVideo);
            permissions.Add(Manifest.Permission.ReadMediaAudio);
        }
        else if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            // Android 11-12: READ/WRITE_EXTERNAL_STORAGE 仍然有效
            DebugToast("降级：请求 READ/WRITE_EXTERNAL_STORAGE");
            permissions.Add(Manifest.Permission.ReadExternalStorage);
            permissions.Add(Manifest.Permission.WriteExternalStorage);
        }

        if (permissions.Count > 0)
        {
            var ungranted = permissions
                .Where(p => ContextCompat.CheckSelfPermission(this, p) != Permission.Granted)
                .ToList();

            if (ungranted.Count > 0)
            {
                DebugToast($"请求降级权限: {string.Join(", ", ungranted.Select(p => p.Split('.').Last()))}");
                ActivityCompat.RequestPermissions(this, ungranted.ToArray(), PermissionRequestCode);
                return;
            }
            DebugToast("降级权限已全部授予");
        }

        // 所有尝试都失败，显示手动引导
        ShowManualPermissionGuide();
    }

    private void ShowManualPermissionGuide()
    {
        if (_hasShownPermissionDialog) return;
        _hasShownPermissionDialog = true;

        DebugToast("显示手动权限引导对话框");

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("需要文件访问权限");
        builder.SetMessage(
            "此设备无法通过常规方式授予文件访问权限。\n\n" +
            "请手动操作：\n" +
            "1. 打开系统「设置」→「应用」\n" +
            "2. 找到「TvFileExplorer」\n" +
            "3. 「权限」→ 开启「所有文件访问」或「文件和媒体」\n\n" +
            "提示：部分 TV 设备需要在\n" +
            "「设置」→「应用」→「特殊应用权限」→「所有文件访问」中查找。");
        builder.SetPositiveButton("打开应用设置", (s, e) =>
        {
            try
            {
                var intent = new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings);
                intent.SetData(Android.Net.Uri.Parse($"package:{PackageName}"));
                if (intent.ResolveActivity(PackageManager!) != null)
                {
                    StartActivity(intent);
                }
            }
            catch { }
            TryLoadDirectory();
        });
        builder.SetNegativeButton("稍后再说", (s, e) =>
        {
            TryLoadDirectory();
        });
        builder.SetCancelable(false);
        builder.Create()?.Show();
    }

    protected override void OnResume()
    {
        base.OnResume();

        // 从设置返回后重新检查权限
        if (_hasShownPermissionDialog && _viewModel is { IsLoading: false } && _viewModel.Files.Count == 0)
        {
            DebugToast("OnResume: 重新检查权限状态");
            bool hasAccess = Android.OS.Environment.IsExternalStorageManager || CanActuallyReadExternalStorage();
            DebugToast($"OnResume 权限检查: IsExternalStorageManager={Android.OS.Environment.IsExternalStorageManager}, CanRead={CanActuallyReadExternalStorage()}");

            if (hasAccess)
            {
                DebugToast("权限已生效，开始加载");
                _hasShownPermissionDialog = false;
                TryLoadDirectory();
            }
            else
            {
                DebugToast("权限仍未生效，尝试降级");
                TryFallbackPermissions();
            }
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

        if (requestCode == PermissionRequestCode)
        {
            var statusStr = string.Join(", ", permissions.Select((p, i) =>
                $"{p.Split('.').Last()}={grantResults[i]}"));
            DebugToast($"权限结果: {statusStr}");

            TryLoadDirectory();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == PermissionRequestCode)
        {
            DebugToast($"OnActivityResult: result={resultCode}");
            DebugToast($"IsExternalStorageManager={Android.OS.Environment.IsExternalStorageManager}");

            bool hasAccess = Android.OS.Environment.IsExternalStorageManager || CanActuallyReadExternalStorage();
            DebugToast($"实际访问能力: {hasAccess}");

            if (hasAccess)
            {
                DebugToast("权限已生效！加载目录");
                _hasShownPermissionDialog = false;
                TryLoadDirectory();
            }
            else
            {
                DebugToast("权限仍未生效");
                // 先尝试加载看看（可能有部分权限）
                TryLoadDirectory();
                // 然后尝试降级方案
                TryFallbackPermissions();
            }
        }
    }

    private void TryLoadDirectory()
    {
        if (_viewModel == null || _viewModel.IsLoading) return;
        _ = _viewModel.LoadDirectoryCommand.ExecuteAsync(null);
        _ = _viewModel.LoadShortcutsCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// 调试用：弹出 Toast 显示权限诊断信息
    /// 可通过设置中的「调试信息」开关关闭
    /// </summary>
    private void DebugToast(string message)
    {
        // 检查调试开关（默认开启）
        if (!Views.SettingsActivity.GetDebugEnabled(this))
            return;

        Android.Util.Log.Info(DebugTag, message);
        Toast.MakeText(this, $"[调试] {message}", ToastLength.Long)?.Show();
    }

    #endregion

    private async void OnFileClicked(FileItem file)
    {
        if (_viewModel == null) return;

        if (_viewModel.IsMultiSelectMode)
        {
            _viewModel.ToggleFileSelectionCommand.Execute(file);
            _adapter?.ToggleSelection(_viewModel.Files.IndexOf(file));
            return;
        }

        if (file.IsDirectory)
        {
            await _viewModel.NavigateToFolderCommand.ExecuteAsync(file);
        }
        else if (file.FileType == FileType.Apk)
        {
            // APK 文件：直接弹窗处理，避免 TV 上启动 FilePreviewActivity 失败
            ShowToast($"已选择: {file.Name}");
            await ShowApkActionDialogAsync(file);
        }
        else
        {
            // 其他文件：使用预览 Activity 或系统应用打开
            var previewService = MainApplication.Services.GetRequiredService<Services.IFilePreviewService>();

            if (previewService.CanPreview(file.FullPath))
            {
                try
                {
                    var intent = new Android.Content.Intent(this, typeof(Views.FilePreviewActivity));
                    intent.PutExtra("filePath", file.FullPath);
                    StartActivity(intent);
                }
                catch (Exception ex)
                {
                    DebugToast($"无法打开预览: {ex.Message}");
                    await previewService.OpenFileAsync(file.FullPath);
                }
            }
            else
            {
                await previewService.OpenFileAsync(file.FullPath);
            }
        }
    }

    private async Task ShowApkActionDialogAsync(FileItem file)
    {
        // 使用按钮而非 SetItems 列表 — TV 上列表项不可见/不可聚焦
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"📱 {file.Name}");
        builder.SetMessage($"大小: {file.FormattedSize}\n\n请选择操作：");

        builder.SetPositiveButton("⬇ 安装", async (s, e) =>
        {
            await InstallApkAsync(file.FullPath);
        });
        builder.SetNeutralButton("📦 查看信息", async (s, e) =>
        {
            await ShowApkInfoDialogAsync(file.FullPath);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });

        builder.Create()?.Show();
    }

    private async Task ShowApkInfoDialogAsync(string apkPath)
    {
        var previewService = MainApplication.Services.GetRequiredService<Services.IFilePreviewService>();
        var apkInfo = await previewService.GetApkInfoAsync(apkPath);

        if (apkInfo == null)
        {
            ShowToast("无法解析 APK 信息");
            return;
        }

        var info = $"应用名: {apkInfo.AppName}\n" +
                   $"包名: {apkInfo.PackageName}\n" +
                   $"版本: {apkInfo.VersionName} ({apkInfo.VersionCode})\n" +
                   $"大小: {Models.FileSizeConverter.FormatSize(apkInfo.Size)}\n" +
                   $"权限数量: {apkInfo.Permissions.Count}";

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("📦 APK 信息");
        builder.SetMessage(info);
        builder.SetPositiveButton("⬇ 安装", async (s, e) =>
        {
            await InstallApkAsync(apkPath);
        });
        builder.SetNeutralButton("📂 系统打开", async (s, e) =>
        {
            var previewService2 = MainApplication.Services.GetRequiredService<Services.IFilePreviewService>();
            await previewService2.OpenFileAsync(apkPath);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task InstallApkAsync(string apkPath)
    {
        var installer = MainApplication.Services.GetRequiredService<Services.IApkInstallerService>();

        // 检查安装权限
        var hasPermission = await installer.HasInstallPermissionAsync();
        if (!hasPermission)
        {
            var builder = new AlertDialog.Builder(this);
            builder.SetTitle("需要安装权限");
            builder.SetMessage("请在设置中允许从未知来源安装应用");
            builder.SetPositiveButton("去设置", (s, e) =>
            {
                installer.RequestInstallPermission();
            });
            builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
            builder.Create()?.Show();
            return;
        }

        ShowToast("开始安装...");
        var result = await installer.InstallAsync(apkPath);
        ShowToast(result.Success ? "安装已提交" : $"安装失败: {result.Message}");
    }

    private void OnFileLongClicked(FileItem file)
    {
        if (_viewModel == null) return;

        if (_viewModel.IsMultiSelectMode)
        {
            _viewModel.ToggleFileSelectionCommand.Execute(file);
            _adapter?.ToggleSelection(_viewModel.Files.IndexOf(file));
            return;
        }

        // 单选长按：弹出上下文菜单
        ShowFileContextMenu(file);
    }

    private void ShowFileContextMenu(FileItem file)
    {
        var options = new List<string>
        {
            GetString(Resource.String.menu_rename),
            GetString(Resource.String.menu_copy),
            GetString(Resource.String.menu_move),
            GetString(Resource.String.menu_delete),
            GetString(Resource.String.menu_multi_select),
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"📄 {file.Name}");
        // 使用自定义布局确保 TV 遥控器导航时焦点高亮可见
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            switch (e.Which)
            {
                case 0: // 重命名
                    await ShowRenameDialogAsync(file);
                    break;
                case 1: // 复制
                    if (_viewModel != null)
                    {
                        _viewModel.CopyToClipboardCommand.Execute(new List<FileItem> { file });
                    }
                    break;
                case 2: // 移动
                    if (_viewModel != null)
                    {
                        _viewModel.MoveToClipboardCommand.Execute(new List<FileItem> { file });
                    }
                    break;
                case 3: // 删除
                    await ShowSingleDeleteConfirmDialogAsync(file);
                    break;
                case 4: // 多选
                    if (_viewModel != null)
                    {
                        _viewModel.ToggleMultiSelectCommand.Execute(null);
                        _viewModel.ToggleFileSelectionCommand.Execute(file);
                        if (_adapter != null)
                            _adapter.IsMultiSelectMode = true;
                    }
                    break;
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task ShowRenameDialogAsync(FileItem file)
    {
        if (_operationsViewModel == null) return;

        var input = new EditText(this)
        {
            Text = file.Name,
            TextSize = 24,
        };
        input.SetSelectAllOnFocus(true);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"✏️ {GetString(Resource.String.rename_title)}");
        builder.SetView(input);
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var newName = input.Text?.Trim();
            if (!string.IsNullOrEmpty(newName) && newName != file.Name && _viewModel != null)
            {
                var result = await _operationsViewModel.RenameAsync(file.FullPath, newName);
                ShowToast(result.Success ? "重命名成功" : $"重命名失败: {result.Message}");
                await _viewModel.RefreshCommand.ExecuteAsync(null);
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task ShowSingleDeleteConfirmDialogAsync(FileItem file)
    {
        if (_operationsViewModel == null) return;

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"🗑️ {GetString(Resource.String.confirm_delete)}");
        builder.SetMessage($"确定要删除 \"{file.Name}\" 吗？");
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var result = await _operationsViewModel.DeleteAsync(file.FullPath);
            ShowToast(result.Success ? "已删除" : $"删除失败: {result.Message}");
            if (_viewModel != null)
                await _viewModel.RefreshCommand.ExecuteAsync(null);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void ShowFileOperationsMenu()
    {
        if (_viewModel == null) return;

        var options = new List<string>();

        // 剪贴板模式
        if (_viewModel.HasClipboardFiles)
        {
            options.Add(GetString(Resource.String.menu_paste));
            options.Add("清空剪贴板");
            options.Add(GetString(Resource.String.menu_new_folder));
            options.Add(GetString(Resource.String.menu_refresh));
        }
        // 多选模式
        else if (_viewModel.IsMultiSelectMode && _viewModel.SelectedFiles.Count > 0)
        {
            options.Add(GetString(Resource.String.menu_copy));
            options.Add(GetString(Resource.String.menu_move));
            options.Add(GetString(Resource.String.menu_delete));
            options.Add(GetString(Resource.String.menu_select_all));
            options.Add("退出多选");
        }
        // 普通模式
        else
        {
            options.Add(GetString(Resource.String.menu_multi_select));
            options.Add(GetString(Resource.String.menu_new_folder));
            options.Add(GetString(Resource.String.menu_refresh));
            options.Add("🌐 网络共享");
            options.Add("⚙️ 设置");
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("📋 操作菜单");
        // 使用自定义布局确保 TV 遥控器导航时焦点高亮可见
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            await HandleMenuAction(options[e.Which]);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task HandleMenuAction(string action)
    {
        if (_viewModel == null || _operationsViewModel == null) return;

        var multiSelect = GetString(Resource.String.menu_multi_select);
        var newFolder = GetString(Resource.String.menu_new_folder);
        var selectAll = GetString(Resource.String.menu_select_all);
        var copy = GetString(Resource.String.menu_copy);
        var move = GetString(Resource.String.menu_move);
        var delete = GetString(Resource.String.menu_delete);
        var paste = GetString(Resource.String.menu_paste);
        var refresh = GetString(Resource.String.menu_refresh);

        if (action == refresh)
        {
            await _viewModel.RefreshCommand.ExecuteAsync(null);
        }
        else if (action == multiSelect)
        {
            _viewModel.ToggleMultiSelectCommand.Execute(null);
            if (_adapter != null)
                _adapter.IsMultiSelectMode = _viewModel.IsMultiSelectMode;
        }
        else if (action == newFolder)
        {
            await ShowNewFolderDialogAsync();
        }
        else if (action == selectAll)
        {
            _viewModel.SelectAllCommand.Execute(null);
            _adapter?.SelectAll();
        }
        else if (action == delete && _viewModel.SelectedFiles.Count > 0)
        {
            await ShowDeleteConfirmDialogAsync();
        }
        else if (action == copy && _viewModel.SelectedFiles.Count > 0)
        {
            _viewModel.CopyToClipboardCommand.Execute(_viewModel.SelectedFiles.ToList());
            if (_adapter != null)
                _adapter.IsMultiSelectMode = false;
        }
        else if (action == move && _viewModel.SelectedFiles.Count > 0)
        {
            _viewModel.MoveToClipboardCommand.Execute(_viewModel.SelectedFiles.ToList());
            if (_adapter != null)
                _adapter.IsMultiSelectMode = false;
        }
        else if (action == paste)
        {
            await _viewModel.PasteFromClipboardCommand.ExecuteAsync(null);
        }
        else if (action == "清空剪贴板")
        {
            _viewModel.ClearClipboardCommand.Execute(null);
        }
        else if (action == "退出多选")
        {
            _viewModel.ToggleMultiSelectCommand.Execute(null);
            if (_adapter != null)
                _adapter.IsMultiSelectMode = false;
        }
        else if (action == "🌐 网络共享")
        {
            StartActivity(new Android.Content.Intent(this, typeof(Views.NetworkShareActivity)));
        }
        else if (action == "⚙️ 设置")
        {
            StartActivity(new Android.Content.Intent(this, typeof(Views.SettingsActivity)));
        }
    }

    private void ShowSearchDialog()
    {
        if (_viewModel == null) return;

        var input = new EditText(this)
        {
            Hint = GetString(Resource.String.search_hint),
            TextSize = 24,
            Text = _viewModel.SearchQuery,
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"🔍 {GetString(Resource.String.search_title)}");
        builder.SetView(input);
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var query = input.Text?.Trim() ?? string.Empty;
            await _viewModel.SearchCommand.ExecuteAsync(query);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.SetNeutralButton("清除", async (s, e) =>
        {
            await _viewModel.SearchCommand.ExecuteAsync(string.Empty);
        });
        builder.Create()?.Show();
    }

    private void ShowSortMenu()
    {
        if (_viewModel == null) return;

        var sortOptions = new List<string>
        {
            GetString(Resource.String.menu_sort_name),
            GetString(Resource.String.menu_sort_size),
            GetString(Resource.String.menu_sort_date),
            GetString(Resource.String.menu_sort_type),
        };

        // 标记当前排序
        var currentSortName = _viewModel.SortMode switch
        {
            FileSortMode.Name => GetString(Resource.String.menu_sort_name),
            FileSortMode.Size => GetString(Resource.String.menu_sort_size),
            FileSortMode.Date => GetString(Resource.String.menu_sort_date),
            FileSortMode.Type => GetString(Resource.String.menu_sort_type),
            _ => "",
        };
        var arrow = _viewModel.SortAscending ? GetString(Resource.String.sort_asc) : GetString(Resource.String.sort_desc);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"↕ 排序方式 (当前: {currentSortName} {arrow})");
        // 使用自定义布局确保 TV 遥控器导航时焦点高亮可见
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, sortOptions);
        builder.SetAdapter(adapter, (s, e) =>
        {
            string mode = e.Which switch
            {
                0 => nameof(FileSortMode.Name),
                1 => nameof(FileSortMode.Size),
                2 => nameof(FileSortMode.Date),
                3 => nameof(FileSortMode.Type),
                _ => nameof(FileSortMode.Name),
            };
            _viewModel.ChangeSortModeCommand.Execute(mode);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void UpdateClipboardBar()
    {
        if (_viewModel == null || _clipboardBar == null || _clipboardText == null) return;

        if (_viewModel.HasClipboardFiles)
        {
            _clipboardBar.Visibility = ViewStates.Visible;
            var count = _viewModel.ClipboardFiles.Count;
            var opType = _viewModel.ClipboardOperation == FileOperationType.Move
                ? GetString(Resource.String.clipboard_move)
                : GetString(Resource.String.clipboard_copy);
            _clipboardText.Text = string.Format(opType, count);
        }
        else
        {
            _clipboardBar.Visibility = ViewStates.Gone;
        }
    }

    private async Task ShowNewFolderDialogAsync()
    {
        var input = new EditText(this)
        {
            Hint = "文件夹名称",
            TextSize = 24,
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("📁 新建文件夹");
        builder.SetView(input);
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var folderName = input.Text?.Trim();
            if (!string.IsNullOrEmpty(folderName) && _viewModel != null)
            {
                var newPath = Path.Combine(_viewModel.CurrentPath, folderName);
                await _operationsViewModel!.CreateFolderAsync(newPath);
                await _viewModel.RefreshCommand.ExecuteAsync(null);
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task ShowDeleteConfirmDialogAsync()
    {
        if (_viewModel == null || _viewModel.SelectedFiles.Count == 0) return;

        var fileNames = string.Join("\n", _viewModel.SelectedFiles.Take(5).Select(f => $"• {f.Name}"));
        if (_viewModel.SelectedFiles.Count > 5)
            fileNames += $"\n... 及其他 {_viewModel.SelectedFiles.Count - 5} 个项目";

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"🗑️ {GetString(Resource.String.confirm_delete)}");
        builder.SetMessage($"确定要删除以下文件？\n\n{fileNames}");
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var files = _viewModel.SelectedFiles.ToList();
            await _operationsViewModel!.BatchDeleteAsync(files);
            _viewModel.ToggleMultiSelectCommand.Execute(null);
            await _viewModel.RefreshCommand.ExecuteAsync(null);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void UpdateViewMode()
    {
        if (_viewModel == null || _recyclerView == null) return;

        if (_viewModel.IsGridView)
        {
            _recyclerView.SetLayoutManager(new GridLayoutManager(this, 4));
            _viewModeIndicator!.Text = "⊞ 网格";
            _btnViewMode!.Text = "☰ 列表";
        }
        else
        {
            _recyclerView.SetLayoutManager(new LinearLayoutManager(this));
            _viewModeIndicator!.Text = "☰ 列表";
            _btnViewMode!.Text = "⊞ 网格";
        }

        // 重新创建 adapter 以切换布局
        _adapter = new FileGridAdapter(
            _viewModel.Files.ToList(),
            isGridView: _viewModel.IsGridView,
            onItemClick: OnFileClicked,
            onItemLongClick: OnFileLongClicked)
        {
            IsMultiSelectMode = _viewModel.IsMultiSelectMode
        };

        _recyclerView.SetAdapter(_adapter);
    }

    private void UpdateBreadcrumbs()
    {
        if (_viewModel == null || _pathBreadcrumbLayout == null) return;

        _pathBreadcrumbLayout.RemoveAllViews();

        var breadcrumbs = _viewModel.PathBreadcrumbs;
        for (int i = 0; i < breadcrumbs.Count; i++)
        {
            var crumb = breadcrumbs[i];
            var displayName = i == 0 ? "🏠" : crumb.Split('/').LastOrDefault() ?? crumb;

            var textView = new TextView(this)
            {
                Text = i < breadcrumbs.Count - 1 ? $"{displayName}  ›  " : displayName,
                TextSize = 20,
            };
            textView.SetTextColor(Android.Graphics.Color.White);
            textView.Focusable = true;
            textView.FocusableInTouchMode = true;
            textView.Clickable = true;

            var pathToNavigate = crumb;
            textView.Click += async (s, e) =>
            {
                if (_viewModel != null)
                    await _viewModel.NavigateToPathCommand.ExecuteAsync(pathToNavigate);
            };

            _pathBreadcrumbLayout.AddView(textView);
        }
    }

    private void ShowToast(string message)
    {
        Toast.MakeText(this, message, ToastLength.Short)?.Show();
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        // 处理遥控器返回键
        if (keyCode == Keycode.Back)
        {
            _ = HandleBackAsync();
            return true;
        }

        // 处理菜单键（遥控器 Menu 键）
        if (keyCode == Keycode.Menu)
        {
            ShowFileOperationsMenu();
            return true;
        }

        // 搜索键
        if (keyCode == Keycode.Search || (keyCode == Keycode.F && e?.IsCtrlPressed == true))
        {
            ShowSearchDialog();
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }
}
