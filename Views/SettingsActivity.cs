using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using TvFileExplorer.Helpers;

namespace TvFileExplorer.Views;

/// <summary>
/// 设置 Activity — 排序偏好、视图偏好、关于信息
/// TV 遥控器 D-pad 导航适配
/// </summary>
[Activity(
    Theme = "@style/Theme.TvFileExplorer",
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.ScreenSize |
                           ConfigChanges.Orientation |
                           ConfigChanges.Keyboard |
                           ConfigChanges.KeyboardHidden)]
public class SettingsActivity : Activity
{
    private Spinner? _sortModeSpinner;
    private Spinner? _themeModeSpinner;
    private CheckBox? _checkSortAscending;
    private CheckBox? _checkShowHidden;
    private CheckBox? _checkDefaultGridView;
    private CheckBox? _checkDebugEnabled;
    private Button? _btnClose;
    private TextView? _txtAppVersion;

    private bool _isInitializing = true;
    private int _selectedSortIndex;
    private int _selectedThemeIndex;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_settings);

        InitializeViews();
        LoadPreferences();
        SetupEvents();
    }

    private void InitializeViews()
    {
        _sortModeSpinner = FindViewById<Spinner>(Resource.Id.spinnerSortMode)!;
        _themeModeSpinner = FindViewById<Spinner>(Resource.Id.spinnerThemeMode)!;
        _checkSortAscending = FindViewById<CheckBox>(Resource.Id.checkSortAscending)!;
        _checkShowHidden = FindViewById<CheckBox>(Resource.Id.checkShowHidden)!;
        _checkDefaultGridView = FindViewById<CheckBox>(Resource.Id.checkDefaultGridView)!;
        _checkDebugEnabled = FindViewById<CheckBox>(Resource.Id.checkDebugEnabled)!;
        _btnClose = FindViewById<Button>(Resource.Id.btnSettingsClose)!;
        _txtAppVersion = FindViewById<TextView>(Resource.Id.txtAppVersion);
        if (_txtAppVersion != null)
        {
            _txtAppVersion.Text = $"版本 {GetAppVersionTag()}";
        }

        // 排序方式下拉
        var sortOptions = new[] { "按名称", "按大小", "按日期", "按类型" };
        var sortAdapter = new ArrayAdapter<string>(this,
            Resource.Layout.item_spinner, Android.Resource.Id.Text1, sortOptions);
        sortAdapter.SetDropDownViewResource(Resource.Layout.item_spinner_dropdown);
        _sortModeSpinner.Adapter = sortAdapter;

        // 主题模式下拉
        var themeOptions = new[] { "亮色", "暗色", "跟随系统" };
        var themeAdapter = new ArrayAdapter<string>(this,
            Resource.Layout.item_spinner, Android.Resource.Id.Text1, themeOptions);
        themeAdapter.SetDropDownViewResource(Resource.Layout.item_spinner_dropdown);
        _themeModeSpinner.Adapter = themeAdapter;
    }

    private void LoadPreferences()
    {
        _isInitializing = true;

        var sortMode = AppPreferences.GetSortMode(this);
        _selectedSortIndex = sortMode switch
        {
            "Name" => 0, "Size" => 1, "Date" => 2, "Type" => 3, _ => 0
        };
        _sortModeSpinner?.SetSelection(_selectedSortIndex, false);

        var themeMode = AppPreferences.GetThemeMode(this);
        _selectedThemeIndex = themeMode switch
        {
            "Light" => 0, "Dark" => 1, "System" => 2, _ => 0
        };
        _themeModeSpinner?.SetSelection(_selectedThemeIndex, false);

        _checkSortAscending!.Checked = AppPreferences.GetSortAscending(this);
        _checkShowHidden!.Checked = AppPreferences.GetShowHiddenFiles(this);
        _checkDefaultGridView!.Checked = AppPreferences.GetDefaultGridView(this);
        _checkDebugEnabled!.Checked = AppPreferences.GetDebugEnabled(this);

        // 等待首次布局/Spinner 初始 ItemSelected 完成后再允许保存
        _sortModeSpinner?.Post(() => _isInitializing = false);
    }

    private void SetupEvents()
    {
        _btnClose!.Click += (s, e) =>
        {
            SavePreferences();
            Finish();
        };

        // Spinner: TV 遥控器上拦截确认键 → 弹 AlertDialog 选单
        _sortModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowSortModeDialog()));
        _themeModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowThemeModeDialog()));

        // Spinner 选择变化时保存（过滤初始化期间的异步回调）
        _sortModeSpinner.ItemSelected += (s, e) =>
        {
            if (_isInitializing) return;
            if (e.Position != _selectedSortIndex)
            {
                _selectedSortIndex = e.Position;
                SavePreferences();
            }
        };
        _themeModeSpinner.ItemSelected += (s, e) =>
        {
            if (_isInitializing) return;
            if (e.Position != _selectedThemeIndex)
            {
                _selectedThemeIndex = e.Position;
                SavePreferences();
                Recreate();
            }
        };

        // 实时保存
        _checkSortAscending!.CheckedChange += (s, e) => { if (!_isInitializing) SavePreferences(); };
        _checkShowHidden!.CheckedChange += (s, e) => { if (!_isInitializing) SavePreferences(); };
        _checkDefaultGridView!.CheckedChange += (s, e) => { if (!_isInitializing) SavePreferences(); };
        _checkDebugEnabled!.CheckedChange += (s, e) => { if (!_isInitializing) SavePreferences(); };
    }

    protected override void OnPause()
    {
        base.OnPause();
        if (!_isInitializing)
        {
            SavePreferences();
        }
    }

    /// <summary>拦截 D-pad 确认键并触发回调，阻止 Spinner 原生下拉</summary>
    private class SpinnerKeyListener : Java.Lang.Object, View.IOnKeyListener
    {
        private readonly Action _onSelect;
        public SpinnerKeyListener(Action onSelect) => _onSelect = onSelect;

        public bool OnKey(View? v, Keycode keyCode, KeyEvent? e)
        {
            if (e?.Action == KeyEventActions.Down &&
                (keyCode == Keycode.DpadCenter || keyCode == Keycode.Enter || keyCode == Keycode.NumpadEnter))
            {
                _onSelect();
                return true; // 消费事件，阻止 Spinner 默认下拉
            }
            return false;
        }
    }

    private void ShowSortModeDialog()
    {
        var options = new[] { "按名称", "按大小", "按日期", "按类型" };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("默认排序方式");
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, (s, e) =>
        {
            _selectedSortIndex = e.Which;
            _sortModeSpinner!.SetSelection(e.Which, false);
            SavePreferences();
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void ShowThemeModeDialog()
    {
        var options = new[] { "亮色", "暗色", "跟随系统" };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("主题模式");
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, (s, e) =>
        {
            bool changed = _selectedThemeIndex != e.Which;
            _selectedThemeIndex = e.Which;
            _themeModeSpinner!.SetSelection(e.Which, false);
            SavePreferences();
            if (changed)
            {
                Recreate();
            }
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void SavePreferences()
    {
        var sortMode = _selectedSortIndex switch
        {
            0 => "Name", 1 => "Size", 2 => "Date", 3 => "Type", _ => "Name"
        };
        var themeMode = _selectedThemeIndex switch
        {
            0 => "Light", 1 => "Dark", 2 => "System", _ => "Light"
        };

        AppPreferences.SaveAllSettings(
            this,
            sortMode,
            _checkSortAscending?.Checked ?? true,
            _checkShowHidden?.Checked ?? false,
            _checkDefaultGridView?.Checked ?? true,
            _checkDebugEnabled?.Checked ?? false,
            themeMode);
    }

    /// <summary>读取默认排序方式</summary>
    public static string GetSortMode(Context context) => AppPreferences.GetSortMode(context);

    /// <summary>读取排序方向</summary>
    public static bool GetSortAscending(Context context) => AppPreferences.GetSortAscending(context);

    /// <summary>读取是否显示隐藏文件</summary>
    public static bool GetShowHiddenFiles(Context context) => AppPreferences.GetShowHiddenFiles(context);

    /// <summary>读取默认视图模式</summary>
    public static bool GetDefaultGridView(Context context) => AppPreferences.GetDefaultGridView(context);

    /// <summary>读取是否启用调试信息</summary>
    public static bool GetDebugEnabled(Context context) => AppPreferences.GetDebugEnabled(context);

    /// <summary>读取主题模式</summary>
    public static string GetThemeMode(Context context) => AppPreferences.GetThemeMode(context);

    private string GetAppVersionTag()
    {
        try
        {
            PackageInfo? info = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? PackageManager?.GetPackageInfo(PackageName!, PackageManager.PackageInfoFlags.Of(0L))
#pragma warning disable CA1422
                : PackageManager?.GetPackageInfo(PackageName!, 0);
#pragma warning restore CA1422

            var versionName = info?.VersionName?.Trim();
            if (!string.IsNullOrEmpty(versionName))
            {
                return versionName.StartsWith('v') || versionName.StartsWith('V')
                    ? versionName
                    : $"v{versionName}";
            }
        }
        catch
        {
            // 回退至程序集版本号
        }

        var assemblyVersion = typeof(SettingsActivity).Assembly.GetName().Version;
        return assemblyVersion != null
            ? $"v{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}"
            : "v0.0.0";
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.Back)
        {
            SavePreferences();
            Finish();
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }
}
