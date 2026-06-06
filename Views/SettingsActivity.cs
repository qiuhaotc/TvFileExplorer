using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;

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
    private const string PrefName = "TvFileExplorerPrefs";
    private const string KeySortMode = "SortMode";
    private const string KeySortAscending = "SortAscending";
    private const string KeyShowHidden = "ShowHiddenFiles";
    private const string KeyDefaultGridView = "DefaultGridView";
    private const string KeyDebugEnabled = "DebugEnabled";
    private const string KeyThemeMode = "ThemeMode";

    private Spinner? _sortModeSpinner;
    private Spinner? _themeModeSpinner;
    private CheckBox? _checkSortAscending;
    private CheckBox? _checkShowHidden;
    private CheckBox? _checkDefaultGridView;
    private CheckBox? _checkDebugEnabled;
    private Button? _btnClose;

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
        var prefs = GetSharedPreferences(PrefName, FileCreationMode.Private);

        var sortMode = prefs.GetString(KeySortMode, "Name");
        var sortIndex = sortMode switch
        {
            "Name" => 0, "Size" => 1, "Date" => 2, "Type" => 3, _ => 0
        };
        _sortModeSpinner?.SetSelection(sortIndex);

        var themeMode = prefs.GetString(KeyThemeMode, "Light");
        var themeIndex = themeMode switch
        {
            "Light" => 0, "Dark" => 1, "System" => 2, _ => 0
        };
        _themeModeSpinner?.SetSelection(themeIndex);

        _checkSortAscending!.Checked = prefs.GetBoolean(KeySortAscending, true);
        _checkShowHidden!.Checked = prefs.GetBoolean(KeyShowHidden, false);
        _checkDefaultGridView!.Checked = prefs.GetBoolean(KeyDefaultGridView, true);
        _checkDebugEnabled!.Checked = prefs.GetBoolean(KeyDebugEnabled, true);
    }

    private void SetupEvents()
    {
        _btnClose!.Click += (s, e) =>
        {
            SavePreferences();
            Finish();
        };

        // Spinner: TV 遥控器上拦截确认键 → 弹 AlertDialog 选单
        // AdapterView（Spinner 父类）不允许 setOnClickListener，改用 OnKeyListener
        _sortModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowSortModeDialog()));
        _themeModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowThemeModeDialog()));

        // Spinner 选择变化时保存
        _sortModeSpinner.ItemSelected += (s, e) => SavePreferences();
        _themeModeSpinner.ItemSelected += (s, e) => SavePreferences();

        // 实时保存
        _checkSortAscending!.CheckedChange += (s, e) => SavePreferences();
        _checkShowHidden!.CheckedChange += (s, e) => SavePreferences();
        _checkDefaultGridView!.CheckedChange += (s, e) => SavePreferences();
        _checkDebugEnabled!.CheckedChange += (s, e) => SavePreferences();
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
            _sortModeSpinner!.SetSelection(e.Which);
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
            _themeModeSpinner!.SetSelection(e.Which);
            SavePreferences();
        });
        builder.SetNegativeButton(GetString(Resource.String.cancel), (s, e) => { });
        builder.Create()?.Show();
    }

    private void SavePreferences()
    {
        var prefs = GetSharedPreferences(PrefName, FileCreationMode.Private);
        var editor = prefs.Edit()!;

        var sortMode = _sortModeSpinner?.SelectedItemPosition switch
        {
            0 => "Name", 1 => "Size", 2 => "Date", 3 => "Type", _ => "Name"
        };
        editor.PutString(KeySortMode, sortMode);
        editor.PutBoolean(KeySortAscending, _checkSortAscending?.Checked ?? true);
        editor.PutBoolean(KeyShowHidden, _checkShowHidden?.Checked ?? false);
        editor.PutBoolean(KeyDefaultGridView, _checkDefaultGridView?.Checked ?? true);
        editor.PutBoolean(KeyDebugEnabled, _checkDebugEnabled?.Checked ?? true);

        var themeMode = _themeModeSpinner?.SelectedItemPosition switch
        {
            0 => "Light", 1 => "Dark", 2 => "System", _ => "Light"
        };
        editor.PutString(KeyThemeMode, themeMode);

        editor.Apply();
    }

    /// <summary>读取默认排序方式</summary>
    public static string GetSortMode(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetString(KeySortMode, "Name") ?? "Name";
    }

    /// <summary>读取排序方向</summary>
    public static bool GetSortAscending(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetBoolean(KeySortAscending, true);
    }

    /// <summary>读取是否显示隐藏文件</summary>
    public static bool GetShowHiddenFiles(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetBoolean(KeyShowHidden, false);
    }

    /// <summary>读取默认视图模式</summary>
    public static bool GetDefaultGridView(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetBoolean(KeyDefaultGridView, true);
    }

    /// <summary>读取是否启用调试信息</summary>
    public static bool GetDebugEnabled(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetBoolean(KeyDebugEnabled, true);
    }

    /// <summary>读取主题模式</summary>
    public static string GetThemeMode(Context context)
    {
        return context.GetSharedPreferences(PrefName, FileCreationMode.Private)
            .GetString(KeyThemeMode, "Light") ?? "Light";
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
