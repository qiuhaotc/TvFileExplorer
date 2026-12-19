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

    // 主题与语言追踪（用于从设置页返回或系统语言变更时热重载）
    private string _appliedThemeMode = "Light";
    private string _appliedLanguageKey = string.Empty;

    // 双击后退退出追踪
    private DateTime _lastBackPressTime;

    // 导航到新目录后自动将焦点移到右侧文件区第一项（避免 NotifyDataSetChanged 导致焦点回退到顶栏退出/返回按钮）
    private bool _pendingFocusFirstFile = true;

    private const int NetworkShareRequestCode = 2001;

    protected override void AttachBaseContext(Context? @base)
    {
        base.AttachBaseContext(@base != null ? LocaleHelper.WrapContext(@base) : @base);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // 显式设置主题（亮/暗/跟随系统），必须在 base.OnCreate 之前
        _appliedThemeMode = AppPreferences.GetThemeMode(this);
        _appliedLanguageKey = LocaleHelper.GetEffectiveLanguageKey(this);
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        // 从 DI 获取 ViewModels
        _viewModel = MainApplication.Services.GetRequiredService<FileExplorerViewModel>();
        _operationsViewModel = MainApplication.Services.GetRequiredService<FileOperationsViewModel>();

        InitializeViews();
        SetupRecyclerView();
        SetupSidebarRecyclerViews();
        SetupTopBarFocusNavigation();
        BindViewModel();
        SetupButtonEvents();

        // 先加载快捷入口（包含本地存储 + 已保存的 SMB/FTP 网上邻居）
        _ = _viewModel.LoadShortcutsCommand.ExecuteAsync(null);

        // 检查并请求权限（权限就绪后会自动调用 TryLoadDirectory）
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
        // 快捷入口侧边列表（本地存储 + 已保存的 SMB/FTP 网上邻居，超过 4 项可滚动）
        _shortcutsAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnShortcutClicked,
            onItemLongClick: OnShortcutLongClicked);
        _shortcutsRecyclerView!.SetAdapter(_shortcutsAdapter);
        TvFocusHelper.SetupForTv(_shortcutsRecyclerView);
        _shortcutsRecyclerView.HasFixedSize = false;

        var shortcutsLm = new TvLinearLayoutManager(this, _shortcutsRecyclerView)
        {
            OnFocusUpBoundary = () => _btnBack,
            OnFocusDownBoundary = () => TvFocusHelper.FindBestFocusTarget(_subdirRecyclerView),
            OnFocusRightBoundary = () => TvFocusHelper.FindBestFocusTarget(_recyclerView),
            OnFocusLeftBoundary = null,
        };
        _shortcutsRecyclerView.SetLayoutManager(shortcutsLm);

        // 子目录侧边列表（到底锁定，绝不在未滚完或末尾时误跳顶部“退出”按钮）
        _subdirAdapter = new FileGridAdapter(
            new List<FileItem>(),
            isGridView: false,
            onItemClick: OnSubdirectoryClicked);
        _subdirRecyclerView!.SetAdapter(_subdirAdapter);
        TvFocusHelper.SetupForTv(_subdirRecyclerView);

        var subdirLm = new TvLinearLayoutManager(this, _subdirRecyclerView)
        {
            OnFocusUpBoundary = () => TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView, preferLast: true) ?? _btnBack,
            OnFocusDownBoundary = null, // 锁住底部边界，防止跳回顶部退出按钮
            OnFocusRightBoundary = () => TvFocusHelper.FindBestFocusTarget(_recyclerView),
            OnFocusLeftBoundary = null,
        };
        _subdirRecyclerView.SetLayoutManager(subdirLm);
    }

    private void UpdateShortcutsContainerHeight(int itemCount)
    {
        if (_shortcutsRecyclerView == null) return;
        var layoutParams = _shortcutsRecyclerView.LayoutParameters;
        if (layoutParams == null) return;

        int targetHeight;
        if (itemCount > 4)
        {
            var singleItemHeight = (int)(60 * Resources!.DisplayMetrics!.Density + 0.5f);
            targetHeight = singleItemHeight * 4 + 8;
        }
        else
        {
            targetHeight = ViewGroup.LayoutParams.WrapContent;
        }

        if (layoutParams.Height != targetHeight)
        {
            layoutParams.Height = targetHeight;
            _shortcutsRecyclerView.LayoutParameters = layoutParams;
        }
    }

    private void SetupRecyclerView()
    {
        TvFocusHelper.SetupForTv(_recyclerView!);
        // 严格按照已记忆的视图模式（网格/列表）初始化，不再硬编码网格
        UpdateViewMode();
    }

    private View? GetTopFocusTargetForFileArea()
    {
        if (_clipboardBar?.Visibility == ViewStates.Visible && _btnPaste != null)
            return _btnPaste;
        return _btnMenu;
    }

    private void SetupTopBarFocusNavigation()
    {
        // 从“返回/退出”按 下 -> 直接进入左侧快捷导航或子目录第一项
        _btnBack?.SetOnKeyListener(new DpadDownKeyListener(() =>
        {
            var target = TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView)
                         ?? TvFocusHelper.FindBestFocusTarget(_subdirRecyclerView)
                         ?? TvFocusHelper.FindBestFocusTarget(_recyclerView);
            return target?.RequestFocus() ?? false;
        }));

        // 从“菜单/搜索/排序/视图”按 下 -> 一步到位直接选中右侧文件区（或剪贴板按钮），不再出现空焦点
        var rightDownListener = new DpadDownKeyListener(() =>
        {
            if (_clipboardBar?.Visibility == ViewStates.Visible && _btnPaste != null)
                return _btnPaste.RequestFocus();

            var target = TvFocusHelper.FindBestFocusTarget(_recyclerView)
                         ?? TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView)
                         ?? TvFocusHelper.FindBestFocusTarget(_subdirRecyclerView);
            return target?.RequestFocus() ?? false;
        });

        _btnMenu?.SetOnKeyListener(rightDownListener);
        _btnSearch?.SetOnKeyListener(rightDownListener);
        _btnSort?.SetOnKeyListener(rightDownListener);
        _btnViewMode?.SetOnKeyListener(rightDownListener);

        // 剪贴板栏按 上/下 同样确定性导航
        _btnPaste?.SetOnKeyListener(new DpadDownKeyListener(() =>
        {
            var target = TvFocusHelper.FindBestFocusTarget(_recyclerView)
                         ?? TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView);
            return target?.RequestFocus() ?? false;
        }));
    }

    private sealed class DpadDownKeyListener : Java.Lang.Object, View.IOnKeyListener
    {
        private readonly Func<bool> _onDown;
        public DpadDownKeyListener(Func<bool> onDown) => _onDown = onDown;

        public bool OnKey(View? v, Keycode keyCode, KeyEvent? e)
        {
            if (e?.Action == KeyEventActions.Down && keyCode == Keycode.DpadDown)
            {
                return _onDown();
            }
            return false;
        }
    }

    private void BindViewModel()
    {
        if (_viewModel == null) return;

        _viewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(FileExplorerViewModel.Files))
            {
                _adapter?.UpdateFiles(_viewModel.Files.ToList());
                if (_pendingFocusFirstFile)
                {
                    _pendingFocusFirstFile = false;
                    FocusFirstFileItem();
                }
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
                var list = _viewModel.Shortcuts.ToList();
                _shortcutsAdapter?.UpdateFiles(list);
                UpdateShortcutsContainerHeight(list.Count);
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
            _btnBack.Text = GetString(_viewModel.IsAtRoot ? Resource.String.btn_exit : Resource.String.btn_back);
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
            ShowToast(GetString(Resource.String.press_back_again_to_exit));
        }
        else
        {
            _pendingFocusFirstFile = true;
            await _viewModel.NavigateUpCommand.ExecuteAsync(null);
        }
    }

    /// <summary>
    /// 导航进入目录后将 TV 焦点稳定定位到右侧文件区第一个文件/文件夹，
    /// 防止 RecyclerView 刷新导致焦点丢失并回退到左上角“退出/返回”按钮
    /// </summary>
    private void FocusFirstFileItem()
    {
        if (_recyclerView == null || _adapter == null) return;

        if (_adapter.ItemCount == 0)
        {
            _recyclerView.Post(() =>
            {
                if (IsFinishing || IsDestroyed) return;
                var fallback = (_viewModel is { IsAtRoot: false } ? (View?)_btnBack : null)
                               ?? TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView)
                               ?? _btnBack;
                fallback?.RequestFocus();
            });
            return;
        }

        _recyclerView.ScrollToPosition(0);
        _recyclerView.Post(() =>
        {
            if (IsFinishing || IsDestroyed) return;
            var first = _recyclerView.GetLayoutManager()?.FindViewByPosition(0)
                        ?? TvFocusHelper.FindBestFocusTarget(_recyclerView);
            if (first != null)
            {
                first.RequestFocus();
            }
            else
            {
                _recyclerView.Post(() =>
                {
                    if (IsFinishing || IsDestroyed) return;
                    (_recyclerView.GetLayoutManager()?.FindViewByPosition(0)
                     ?? TvFocusHelper.FindBestFocusTarget(_recyclerView))?.RequestFocus();
                });
            }
        });
    }

    private async void OnShortcutClicked(FileItem shortcut)
    {
        if (_viewModel == null || !shortcut.IsDirectory) return;

        _pendingFocusFirstFile = true;

        // 如果是已配置的网上邻居（SMB / FTP），直接在主界面连接并浏览
        if (shortcut.IsNetworkShareEntry && !string.IsNullOrEmpty(shortcut.NetworkShareId))
        {
            var ok = await _viewModel.OpenNetworkShareByIdAsync(shortcut.NetworkShareId);
            if (!ok)
            {
                _pendingFocusFirstFile = false;
                ShowToast(_viewModel.StatusText);
            }
            return;
        }

        // 本地存储设备：切回本地模式
        await _viewModel.NavigateToLocalPathAsync(shortcut.FullPath);
    }

    private void OnShortcutLongClicked(FileItem shortcut)
    {
        if (!shortcut.IsNetworkShareEntry || string.IsNullOrEmpty(shortcut.NetworkShareId))
            return;

        var options = new[]
        {
            GetString(Resource.String.shortcut_open_share),
            GetString(Resource.String.shortcut_manage_shares),
            GetString(Resource.String.shortcut_remove_share),
        };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"{(shortcut.NetworkProtocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {shortcut.Name}");
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            if (e.Which == 0)
            {
                if (_viewModel != null)
                {
                    _pendingFocusFirstFile = true;
                    var ok = await _viewModel.OpenNetworkShareByIdAsync(shortcut.NetworkShareId);
                    if (!ok)
                    {
                        _pendingFocusFirstFile = false;
                        ShowToast(_viewModel.StatusText);
                    }
                }
            }
            else if (e.Which == 1)
            {
                var intent = new Intent(this, typeof(Views.NetworkShareActivity));
                StartActivityForResult(intent, NetworkShareRequestCode);
            }
            else if (e.Which == 2)
            {
                var store = MainApplication.Services.GetRequiredService<Services.NetworkShareStore>();
                store.Delete(shortcut.NetworkShareId);
                ShowToast(GetString(Resource.String.shortcut_removed));
                if (_viewModel != null)
                {
                    if (_viewModel.ActiveNetworkShare?.Id == shortcut.NetworkShareId)
                    {
                        await _viewModel.NavigateToLocalPathAsync("/storage/emulated/0");
                    }
                    await _viewModel.LoadShortcutsCommand.ExecuteAsync(null);
                }
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void OnSubdirectoryClicked(FileItem subdir)
    {
        if (_viewModel == null || !subdir.IsDirectory) return;

        _pendingFocusFirstFile = true;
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
        builder.SetTitle(GetString(Resource.String.storage_permission_title));
        builder.SetMessage(GetString(Resource.String.storage_permission_guide));
        builder.SetPositiveButton(GetString(Resource.String.open_app_settings), (s, e) =>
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
        builder.SetNegativeButton(GetString(Resource.String.later), (s, e) =>
        {
            TryLoadDirectory();
        });
        builder.SetCancelable(false);
        builder.Create()?.Show();
    }

    protected override void OnResume()
    {
        base.OnResume();

        // 若用户在设置页更改了主题或语言（或系统语言变化），立即重建主界面使其生效
        var latestTheme = AppPreferences.GetThemeMode(this);
        var latestLanguageKey = LocaleHelper.GetEffectiveLanguageKey(this);
        if (!string.Equals(latestTheme, _appliedThemeMode, StringComparison.Ordinal) ||
            !string.Equals(latestLanguageKey, _appliedLanguageKey, StringComparison.Ordinal))
        {
            LocaleHelper.RefreshAppLocale(this);
            Recreate();
            return;
        }

        // 同步设置页改动的排序、隐藏文件、默认网格/列表偏好
        _viewModel?.ReloadPreferences();

        // 刷新左侧快捷导航（确保新配置或删除的 SMB / FTP 网上邻居立即反映在主界面）
        if (_viewModel != null)
        {
            _ = _viewModel.LoadShortcutsCommand.ExecuteAsync(null);
        }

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

        if (requestCode == NetworkShareRequestCode && resultCode == Result.Ok && data != null)
        {
            var openShareId = data.GetStringExtra("openShareId");
            if (!string.IsNullOrEmpty(openShareId) && _viewModel != null)
            {
                _pendingFocusFirstFile = true;
                _ = _viewModel.LoadShortcutsCommand.ExecuteAsync(null);
                _ = _viewModel.OpenNetworkShareByIdAsync(openShareId);
            }
            return;
        }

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
        Toast.MakeText(this, string.Format(GetString(Resource.String.debug_prefix), message), ToastLength.Long)?.Show();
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
            _pendingFocusFirstFile = true;
            await _viewModel.NavigateToFolderCommand.ExecuteAsync(file);
            return;
        }

        // 网络共享远程文件：提供下载 / 下载并打开（或安装 APK）
        if (_viewModel.IsBrowsingNetwork && _viewModel.ActiveNetworkShare != null)
        {
            ShowRemoteFileActionDialog(_viewModel.ActiveNetworkShare, file);
            return;
        }

        if (file.FileType == FileType.Apk)
        {
            // APK 文件：直接弹窗处理，避免 TV 上启动 FilePreviewActivity 失败
            ShowToast(string.Format(GetString(Resource.String.selected_file), file.Name));
            await ShowApkActionDialogAsync(file);
        }
        else
        {
            // 其他文件：使用预览 Activity 或系统应用打开
            await OpenLocalFileAsync(file.FullPath);
        }
    }

    private async Task OpenLocalFileAsync(string localFilePath)
    {
        var previewService = MainApplication.Services.GetRequiredService<Services.IFilePreviewService>();

        if (previewService.CanPreview(localFilePath))
        {
            try
            {
                var intent = new Android.Content.Intent(this, typeof(Views.FilePreviewActivity));
                intent.PutExtra("filePath", localFilePath);
                StartActivity(intent);
            }
            catch (Exception ex)
            {
                DebugToast($"无法打开预览: {ex.Message}");
                await previewService.OpenFileAsync(localFilePath);
            }
        }
        else
        {
            await previewService.OpenFileAsync(localFilePath);
        }
    }

    private void ShowRemoteFileActionDialog(NetworkShareInfo share, FileItem file)
    {
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"{(share.Protocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {file.Name}");
        builder.SetMessage(string.Format(GetString(Resource.String.remote_file_action_message), file.FormattedSize, share.ProtocolTag, share.DisplayName));

        if (file.FileType == FileType.Apk)
        {
            builder.SetPositiveButton(GetString(Resource.String.action_download_and_install), async (s, e) =>
            {
                var localPath = await DownloadRemoteFileToDownloadsAsync(share, file);
                if (!string.IsNullOrEmpty(localPath))
                {
                    await InstallApkAsync(localPath);
                }
            });
        }
        else
        {
            builder.SetPositiveButton(GetString(Resource.String.action_download_and_open), async (s, e) =>
            {
                var localPath = await DownloadRemoteFileToDownloadsAsync(share, file);
                if (!string.IsNullOrEmpty(localPath))
                {
                    await OpenLocalFileAsync(localPath);
                }
            });
        }

        builder.SetNeutralButton(GetString(Resource.String.action_download_only), async (s, e) =>
        {
            await DownloadRemoteFileToDownloadsAsync(share, file);
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private async Task<string?> DownloadRemoteFileToDownloadsAsync(NetworkShareInfo share, FileItem file)
    {
        var networkService = MainApplication.Services.GetRequiredService<Services.INetworkShareService>();
        var localDir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
        var downloadDir = Path.Combine(localDir, "Download");
        var localPath = Path.Combine(downloadDir, file.Name);

        // 目标位置已有同名文件时先列出本地/远程大小与日期差异，确认后再覆盖
        if (!await DownloadConflictHelper.ConfirmOverwriteIfExistsAsync(this, localPath, file))
            return null;

        ShowToast(string.Format(GetString(Resource.String.download_starting), file.Name));
        if (_statusText != null) _statusText.Text = string.Format(GetString(Resource.String.downloading_file), file.Name);

        var progress = new Progress<double>(p =>
        {
            RunOnUiThread(() =>
            {
                if (_statusText != null) _statusText.Text = string.Format(GetString(Resource.String.downloading_file_progress), file.Name, $"{p:F0}");
            });
        });

        var result = await networkService.DownloadAsync(share, file.FullPath, localPath, progress);
        if (result.Success)
        {
            ShowToast(string.Format(GetString(Resource.String.downloaded_to_download), file.Name));
            if (_statusText != null) _statusText.Text = string.Format(GetString(Resource.String.downloaded_status), file.Name);
            return localPath;
        }

        ShowToast(string.Format(GetString(Resource.String.download_failed), result.Message));
        if (_statusText != null) _statusText.Text = string.Format(GetString(Resource.String.download_failed), result.Message);
        return null;
    }

    private async Task ShowApkActionDialogAsync(FileItem file)
    {
        // 使用按钮而非 SetItems 列表 — TV 上列表项不可见/不可聚焦
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"📱 {file.Name}");
        builder.SetMessage(string.Format(GetString(Resource.String.apk_action_message), file.FormattedSize));

        builder.SetPositiveButton(GetString(Resource.String.action_install), async (s, e) =>
        {
            await InstallApkAsync(file.FullPath);
        });
        builder.SetNeutralButton(GetString(Resource.String.action_view_info), async (s, e) =>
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
            ShowToast(GetString(Resource.String.apk_parse_failed));
            return;
        }

        var info = string.Format(
            GetString(Resource.String.apk_info_detail),
            apkInfo.AppName,
            apkInfo.PackageName,
            apkInfo.VersionName,
            apkInfo.VersionCode,
            Models.FileSizeConverter.FormatSize(apkInfo.Size),
            apkInfo.Permissions.Count);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.apk_info_title));
        builder.SetMessage(info);
        builder.SetPositiveButton(GetString(Resource.String.action_install), async (s, e) =>
        {
            await InstallApkAsync(apkPath);
        });
        builder.SetNeutralButton(GetString(Resource.String.action_open_with_system), async (s, e) =>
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
            builder.SetTitle(GetString(Resource.String.install_permission_title));
            builder.SetMessage(GetString(Resource.String.install_permission_message));
            builder.SetPositiveButton(GetString(Resource.String.go_to_settings), (s, e) =>
            {
                installer.RequestInstallPermission();
            });
            builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
            builder.Create()?.Show();
            return;
        }

        ShowToast(GetString(Resource.String.install_starting));
        var result = await installer.InstallAsync(apkPath);
        ShowToast(result.Success
            ? GetString(Resource.String.install_submitted)
            : string.Format(GetString(Resource.String.install_failed), result.Message));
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

        if (_viewModel.IsBrowsingNetwork && _viewModel.ActiveNetworkShare != null)
        {
            ShowRemoteFileContextMenu(_viewModel.ActiveNetworkShare, file);
            return;
        }

        // 单选长按：弹出上下文菜单
        ShowFileContextMenu(file);
    }

    private void ShowRemoteFileContextMenu(NetworkShareInfo share, FileItem file)
    {
        var downloadLabel = GetString(Resource.String.action_download_only);
        var copyLabel = GetString(Resource.String.action_copy_to_local_clipboard);
        var deleteLabel = GetString(Resource.String.action_delete_remote);

        var options = new List<string>();
        if (!file.IsDirectory)
        {
            options.Add(downloadLabel);
            options.Add(copyLabel);
        }
        options.Add(deleteLabel);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"🌐 {file.Name}");
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, async (s, e) =>
        {
            var selected = options[e.Which];
            if (selected == downloadLabel)
            {
                await DownloadRemoteFileToDownloadsAsync(share, file);
            }
            else if (selected == copyLabel)
            {
                _viewModel?.CopyToClipboardCommand.Execute(new List<FileItem> { file });
                ShowToast(GetString(Resource.String.remote_copied_hint));
            }
            else if (selected == deleteLabel)
            {
                var confirm = new AlertDialog.Builder(this);
                confirm.SetTitle(GetString(Resource.String.confirm_delete_remote_title));
                confirm.SetMessage(string.Format(GetString(Resource.String.confirm_delete_remote_message), file.Name));
                confirm.SetPositiveButton(GetString(Resource.String.ok), async (cs, ce) =>
                {
                    var netSvc = MainApplication.Services.GetRequiredService<Services.INetworkShareService>();
                    var res = await netSvc.DeleteAsync(share, file.FullPath);
                    ShowToast(res.Success
                        ? GetString(Resource.String.delete_success)
                        : string.Format(GetString(Resource.String.delete_failed), res.Message));
                    if (_viewModel != null)
                        await _viewModel.RefreshCommand.ExecuteAsync(null);
                });
                confirm.SetNegativeButton(GetString(Resource.String.cancel), (cs, ce) => { });
                confirm.Create()?.Show();
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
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
                ShowToast(result.Success
                    ? GetString(Resource.String.rename_success)
                    : string.Format(GetString(Resource.String.rename_failed), result.Message));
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
        builder.SetMessage(string.Format(GetString(Resource.String.confirm_delete_single), file.Name));
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var result = await _operationsViewModel.DeleteAsync(file.FullPath);
            ShowToast(result.Success
                ? GetString(Resource.String.delete_success)
                : string.Format(GetString(Resource.String.delete_failed), result.Message));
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
            options.Add(GetString(Resource.String.menu_clear_clipboard));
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
            options.Add(GetString(Resource.String.menu_exit_multi_select));
        }
        // 普通模式
        else
        {
            options.Add(GetString(Resource.String.menu_multi_select));
            options.Add(GetString(Resource.String.menu_new_folder));
            options.Add(GetString(Resource.String.menu_refresh));
            options.Add(GetString(Resource.String.menu_network_share));
            options.Add(GetString(Resource.String.menu_check_update));
            options.Add(GetString(Resource.String.menu_settings));
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.menu_title));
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
        var exitMultiSelect = GetString(Resource.String.menu_exit_multi_select);
        var newFolder = GetString(Resource.String.menu_new_folder);
        var selectAll = GetString(Resource.String.menu_select_all);
        var copy = GetString(Resource.String.menu_copy);
        var move = GetString(Resource.String.menu_move);
        var delete = GetString(Resource.String.menu_delete);
        var paste = GetString(Resource.String.menu_paste);
        var clearClipboard = GetString(Resource.String.menu_clear_clipboard);
        var refresh = GetString(Resource.String.menu_refresh);
        var networkShare = GetString(Resource.String.menu_network_share);
        var checkUpdate = GetString(Resource.String.menu_check_update);
        var settings = GetString(Resource.String.menu_settings);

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
        else if (action == clearClipboard)
        {
            _viewModel.ClearClipboardCommand.Execute(null);
        }
        else if (action == exitMultiSelect)
        {
            _viewModel.ToggleMultiSelectCommand.Execute(null);
            if (_adapter != null)
                _adapter.IsMultiSelectMode = false;
        }
        else if (action == networkShare)
        {
            var intent = new Android.Content.Intent(this, typeof(Views.NetworkShareActivity));
            StartActivityForResult(intent, NetworkShareRequestCode);
        }
        else if (action == checkUpdate)
        {
            await AppUpdateDialogHelper.CheckAndPromptUpdateAsync(this);
        }
        else if (action == settings)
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
        builder.SetNeutralButton(GetString(Resource.String.clear), async (s, e) =>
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
        builder.SetTitle(string.Format(GetString(Resource.String.sort_dialog_title), currentSortName, arrow));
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
            Hint = GetString(Resource.String.new_folder_hint),
            TextSize = 24,
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.new_folder_title));
        builder.SetView(input);
        builder.SetPositiveButton(GetString(Resource.String.ok), async (s, e) =>
        {
            var folderName = input.Text?.Trim();
            if (!string.IsNullOrEmpty(folderName) && _viewModel != null)
            {
                if (_viewModel.IsBrowsingNetwork && _viewModel.ActiveNetworkShare != null)
                {
                    var netSvc = MainApplication.Services.GetRequiredService<Services.INetworkShareService>();
                    var cleanDir = (_viewModel.CurrentPath ?? "/").Replace('\\', '/').Trim('/');
                    var remoteNewPath = string.IsNullOrEmpty(cleanDir) ? "/" + folderName : $"/{cleanDir}/{folderName}";
                    var res = await netSvc.CreateDirectoryAsync(_viewModel.ActiveNetworkShare, remoteNewPath);
                    ShowToast(res.Success
                        ? GetString(Resource.String.folder_created)
                        : string.Format(GetString(Resource.String.create_failed), res.Message));
                }
                else
                {
                    var newPath = Path.Combine(_viewModel.CurrentPath, folderName);
                    await _operationsViewModel!.CreateFolderAsync(newPath);
                }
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
            fileNames += string.Format(GetString(Resource.String.confirm_delete_more), _viewModel.SelectedFiles.Count - 5);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle($"🗑️ {GetString(Resource.String.confirm_delete)}");
        builder.SetMessage(string.Format(GetString(Resource.String.confirm_delete_batch), fileNames));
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
            var gridLm = new TvGridLayoutManager(this, 4, _recyclerView)
            {
                OnFocusUpBoundary = GetTopFocusTargetForFileArea,
                OnFocusDownBoundary = null, // 锁住最后一行（含左下角），绝不斜跳到侧边子目录菜单
                OnFocusLeftBoundary = () =>
                    TvFocusHelper.FindBestFocusTarget(_subdirRecyclerView)
                    ?? TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView),
                OnFocusRightBoundary = null,
            };
            _recyclerView.SetLayoutManager(gridLm);
            _viewModeIndicator!.Text = GetString(Resource.String.view_grid);
            _btnViewMode!.Text = GetString(Resource.String.view_list);
        }
        else
        {
            var listLm = new TvLinearLayoutManager(this, _recyclerView)
            {
                OnFocusUpBoundary = GetTopFocusTargetForFileArea,
                OnFocusDownBoundary = null, // 锁住最后一项，绝不乱跳
                OnFocusLeftBoundary = () =>
                    TvFocusHelper.FindBestFocusTarget(_subdirRecyclerView)
                    ?? TvFocusHelper.FindBestFocusTarget(_shortcutsRecyclerView),
                OnFocusRightBoundary = null,
            };
            _recyclerView.SetLayoutManager(listLm);
            _viewModeIndicator!.Text = GetString(Resource.String.view_list);
            _btnViewMode!.Text = GetString(Resource.String.view_grid);
        }

        // 重新创建 adapter 以切换布局
        _adapter = new FileGridAdapter(
            _viewModel.Files.ToList(),
            isGridView: _viewModel.IsGridView,
            onItemClick: OnFileClicked,
            onItemLongClick: OnFileLongClicked,
            showDetailedMeta: true)
        {
            IsMultiSelectMode = _viewModel.IsMultiSelectMode
        };

        _recyclerView.SetAdapter(_adapter);
    }

    private void UpdateBreadcrumbs()
    {
        if (_viewModel == null || _pathBreadcrumbLayout == null) return;

        _pathBreadcrumbLayout.RemoveAllViews();

        // 从当前主题读取主文字颜色，兼容亮色与暗色主题
        var typedValue = new Android.Util.TypedValue();
        Theme?.ResolveAttribute(Android.Resource.Attribute.TextColorPrimary, typedValue, true);
        var textColor = typedValue.ResourceId != 0
            ? ContextCompat.GetColor(this, typedValue.ResourceId)
            : typedValue.Data;

        var breadcrumbs = _viewModel.PathBreadcrumbs;
        var activeShare = _viewModel.ActiveNetworkShare;

        for (int i = 0; i < breadcrumbs.Count; i++)
        {
            var crumb = breadcrumbs[i];
            string displayName;
            if (i == 0)
            {
                displayName = activeShare != null
                    ? $"{(activeShare.Protocol == NetworkProtocol.Ftp ? "📡" : "🌐")} {activeShare.DisplayName}"
                    : "🏠";
            }
            else
            {
                displayName = crumb.Split('/').LastOrDefault() ?? crumb;
            }

            // 面包屑仅作展示与触摸点击，设为不可聚焦以防止顶栏按“下”时落入隐形焦点
            var textView = new TextView(this)
            {
                Text = i < breadcrumbs.Count - 1 ? $"{displayName}  ›  " : displayName,
                TextSize = 18,
                Focusable = false,
                FocusableInTouchMode = false,
                Clickable = true,
            };
            textView.SetTextColor(new Android.Graphics.Color(textColor));

            var pathToNavigate = crumb;
            textView.Click += async (s, e) =>
            {
                if (_viewModel != null)
                {
                    _pendingFocusFirstFile = true;
                    await _viewModel.NavigateToPathCommand.ExecuteAsync(pathToNavigate);
                }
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
