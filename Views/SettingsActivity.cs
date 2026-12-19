using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Helpers;
using TvFileExplorer.Services;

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
    private Spinner? _languageModeSpinner;
    private CheckBox? _checkSortAscending;
    private CheckBox? _checkShowHidden;
    private CheckBox? _checkDefaultGridView;
    private CheckBox? _checkDebugEnabled;
    private Button? _btnClose;
    private Button? _btnCheckUpdate;
    private TextView? _txtAppVersion;

    private bool _isInitializing = true;
    private int _selectedSortIndex;
    private int _selectedThemeIndex;
    private int _selectedLanguageIndex;

    protected override void AttachBaseContext(Context? @base)
    {
        base.AttachBaseContext(@base != null ? LocaleHelper.WrapContext(@base) : @base);
    }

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
        _languageModeSpinner = FindViewById<Spinner>(Resource.Id.spinnerLanguageMode)!;
        _checkSortAscending = FindViewById<CheckBox>(Resource.Id.checkSortAscending)!;
        _checkShowHidden = FindViewById<CheckBox>(Resource.Id.checkShowHidden)!;
        _checkDefaultGridView = FindViewById<CheckBox>(Resource.Id.checkDefaultGridView)!;
        _checkDebugEnabled = FindViewById<CheckBox>(Resource.Id.checkDebugEnabled)!;
        _btnClose = FindViewById<Button>(Resource.Id.btnSettingsClose)!;
        _btnCheckUpdate = FindViewById<Button>(Resource.Id.btnCheckUpdate);
        _txtAppVersion = FindViewById<TextView>(Resource.Id.txtAppVersion);
        if (_txtAppVersion != null)
        {
            var updateService = MainApplication.Services.GetRequiredService<IAppUpdateService>();
            _txtAppVersion.Text = string.Format(GetString(Resource.String.settings_version_value), updateService.GetCurrentVersionTag());
        }

        // 排序方式下拉
        var sortOptions = new[]
        {
            GetString(Resource.String.settings_sort_name),
            GetString(Resource.String.settings_sort_size),
            GetString(Resource.String.settings_sort_date),
            GetString(Resource.String.settings_sort_type),
        };
        var sortAdapter = new ArrayAdapter<string>(this,
            Resource.Layout.item_spinner, Android.Resource.Id.Text1, sortOptions);
        sortAdapter.SetDropDownViewResource(Resource.Layout.item_spinner_dropdown);
        _sortModeSpinner.Adapter = sortAdapter;

        // 主题模式下拉
        var themeOptions = new[]
        {
            GetString(Resource.String.settings_theme_light),
            GetString(Resource.String.settings_theme_dark),
            GetString(Resource.String.settings_theme_system),
        };
        var themeAdapter = new ArrayAdapter<string>(this,
            Resource.Layout.item_spinner, Android.Resource.Id.Text1, themeOptions);
        themeAdapter.SetDropDownViewResource(Resource.Layout.item_spinner_dropdown);
        _themeModeSpinner.Adapter = themeAdapter;

        // 语言模式下拉（简体中文与 English 始终以母语显示，避免误切后难以切回）
        var languageOptions = new[]
        {
            GetString(Resource.String.settings_language_system),
            GetString(Resource.String.settings_language_zh),
            GetString(Resource.String.settings_language_en),
        };
        var languageAdapter = new ArrayAdapter<string>(this,
            Resource.Layout.item_spinner, Android.Resource.Id.Text1, languageOptions);
        languageAdapter.SetDropDownViewResource(Resource.Layout.item_spinner_dropdown);
        _languageModeSpinner.Adapter = languageAdapter;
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

        var languageMode = AppPreferences.GetLanguageMode(this);
        _selectedLanguageIndex = languageMode switch
        {
            LocaleHelper.LanguageSystem => 0,
            LocaleHelper.LanguageChinese => 1,
            LocaleHelper.LanguageEnglish => 2,
            _ => 0
        };
        _languageModeSpinner?.SetSelection(_selectedLanguageIndex, false);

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

        if (_btnCheckUpdate != null)
        {
            _btnCheckUpdate.Click += async (s, e) =>
            {
                await AppUpdateDialogHelper.CheckAndPromptUpdateAsync(this);
            };
        }

        // Spinner: TV 遥控器上拦截确认键 → 弹 AlertDialog 选单
        _sortModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowSortModeDialog()));
        _themeModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowThemeModeDialog()));
        _languageModeSpinner!.SetOnKeyListener(new SpinnerKeyListener(() => ShowLanguageModeDialog()));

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
        _languageModeSpinner.ItemSelected += (s, e) =>
        {
            if (_isInitializing) return;
            if (e.Position != _selectedLanguageIndex)
            {
                _selectedLanguageIndex = e.Position;
                SavePreferences();
                LocaleHelper.RefreshAppLocale(this);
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
        var options = new[]
        {
            GetString(Resource.String.settings_sort_name),
            GetString(Resource.String.settings_sort_size),
            GetString(Resource.String.settings_sort_date),
            GetString(Resource.String.settings_sort_type),
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.settings_default_sort));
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
        var options = new[]
        {
            GetString(Resource.String.settings_theme_light),
            GetString(Resource.String.settings_theme_dark),
            GetString(Resource.String.settings_theme_system),
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.settings_theme_mode));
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

    private void ShowLanguageModeDialog()
    {
        var options = new[]
        {
            GetString(Resource.String.settings_language_system),
            GetString(Resource.String.settings_language_zh),
            GetString(Resource.String.settings_language_en),
        };

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle(GetString(Resource.String.settings_language));
        var adapter = new ArrayAdapter<string>(this, Resource.Layout.item_dialog_menu, Android.Resource.Id.Text1, options);
        builder.SetAdapter(adapter, (s, e) =>
        {
            bool changed = _selectedLanguageIndex != e.Which;
            _selectedLanguageIndex = e.Which;
            _languageModeSpinner!.SetSelection(e.Which, false);
            SavePreferences();
            if (changed)
            {
                LocaleHelper.RefreshAppLocale(this);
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
        var languageMode = _selectedLanguageIndex switch
        {
            0 => LocaleHelper.LanguageSystem,
            1 => LocaleHelper.LanguageChinese,
            2 => LocaleHelper.LanguageEnglish,
            _ => LocaleHelper.LanguageSystem
        };

        AppPreferences.SaveAllSettings(
            this,
            sortMode,
            _checkSortAscending?.Checked ?? true,
            _checkShowHidden?.Checked ?? false,
            _checkDefaultGridView?.Checked ?? true,
            _checkDebugEnabled?.Checked ?? false,
            themeMode,
            languageMode);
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

    /// <summary>读取应用语言模式</summary>
    public static string GetLanguageMode(Context context) => AppPreferences.GetLanguageMode(context);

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
