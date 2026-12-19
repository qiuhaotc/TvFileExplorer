using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.Views;

/// <summary>
/// 文件预览 Activity - 支持图片、视频、文本预览
/// TV 遥控器 D-pad 导航适配
/// </summary>
[Activity(
    Theme = "@style/Theme.TvFileExplorer",
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.ScreenSize |
                           ConfigChanges.Orientation |
                           ConfigChanges.Keyboard |
                           ConfigChanges.KeyboardHidden)]
public class FilePreviewActivity : Activity
{
    private IFilePreviewService? _previewService;
    private string? _currentFilePath;
    private List<string>? _imageFiles;
    private int _currentImageIndex = -1;

    // Views
    private TextView? _previewTitle;
    private TextView? _previewCounter;
    private Button? _btnAction;
    private Button? _btnClose;
    private ImageView? _previewImage;
    private LinearLayout? _videoLayout;
    private ScrollView? _textScroll;
    private TextView? _previewText;
    private LinearLayout? _genericLayout;
    private TextView? _genericFileName;
    private TextView? _genericFileInfo;

    protected override void AttachBaseContext(Context? @base)
    {
        base.AttachBaseContext(@base != null ? LocaleHelper.WrapContext(@base) : @base);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        SetTheme(MainApplication.GetAppTheme(this));

        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_file_preview);

        _previewService = MainApplication.Services.GetRequiredService<IFilePreviewService>();

        InitializeViews();
        SetupEvents();

        // 从 Intent 获取文件路径
        _currentFilePath = Intent?.GetStringExtra("filePath");
        if (!string.IsNullOrEmpty(_currentFilePath))
        {
            _ = LoadPreviewAsync(_currentFilePath);
        }
    }

    private void InitializeViews()
    {
        _previewTitle = FindViewById<TextView>(Resource.Id.previewTitle)!;
        _previewCounter = FindViewById<TextView>(Resource.Id.previewCounter)!;
        _btnAction = FindViewById<Button>(Resource.Id.btnPreviewAction)!;
        _btnClose = FindViewById<Button>(Resource.Id.btnPreviewClose)!;
        _previewImage = FindViewById<ImageView>(Resource.Id.previewImage)!;
        _videoLayout = FindViewById<LinearLayout>(Resource.Id.videoPreviewLayout)!;
        _textScroll = FindViewById<ScrollView>(Resource.Id.textPreviewScroll)!;
        _previewText = FindViewById<TextView>(Resource.Id.previewText)!;
        _genericLayout = FindViewById<LinearLayout>(Resource.Id.genericPreviewLayout)!;
        _genericFileName = FindViewById<TextView>(Resource.Id.genericFileName)!;
        _genericFileInfo = FindViewById<TextView>(Resource.Id.genericFileInfo)!;
    }

    private void SetupEvents()
    {
        _btnClose!.Click += (s, e) => Finish();

        _btnAction!.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                _ = _previewService?.OpenFileAsync(_currentFilePath);
            }
        };

        _videoLayout!.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
                _ = _previewService?.OpenFileAsync(_currentFilePath);
        };

        _genericLayout!.Click += (s, e) =>
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
                _ = _previewService?.OpenFileAsync(_currentFilePath);
        };
    }

    private async Task LoadPreviewAsync(string filePath)
    {
        _currentFilePath = filePath;
        var file = new Java.IO.File(filePath);
        var fileName = file.Name ?? "Unknown";
        var extension = System.IO.Path.GetExtension(filePath).ToLowerInvariant();

        // 隐藏所有视图
        HideAllViews();

        switch (extension)
        {
            case ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp":
                await LoadImagePreviewAsync(filePath, fileName);
                break;

            case ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm":
                LoadVideoPreview(fileName);
                break;

            case ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".html" or ".log":
                await LoadTextPreviewAsync(filePath, fileName);
                break;

            case ".apk":
                // APK 直接走系统打开，不在应用内安装
                _ = _previewService?.OpenFileAsync(filePath);
                Finish();
                return;

            default:
                LoadGenericPreview(fileName, file.Length());
                break;
        }
    }

    private void HideAllViews()
    {
        if (_previewImage != null) _previewImage.Visibility = ViewStates.Gone;
        if (_videoLayout != null) _videoLayout.Visibility = ViewStates.Gone;
        if (_textScroll != null) _textScroll.Visibility = ViewStates.Gone;
        if (_genericLayout != null) _genericLayout.Visibility = ViewStates.Gone;
    }

    private async Task LoadImagePreviewAsync(string filePath, string fileName)
    {
        _previewTitle!.Text = $"🖼️ {fileName}";
        _btnAction!.Text = GetString(Resource.String.preview_open_system);

        if (_previewService == null) return;

        // 获取同目录下的所有图片
        var dir = System.IO.Path.GetDirectoryName(filePath) ?? string.Empty;
        _imageFiles = await _previewService.GetImageListAsync(dir, filePath);
        _currentImageIndex = _imageFiles.IndexOf(filePath);

        if (_currentImageIndex < 0)
        {
            _imageFiles = new List<string> { filePath };
            _currentImageIndex = 0;
        }

        await ShowImageAtIndex(_currentImageIndex);

        // 显示图片
        _previewImage!.Visibility = ViewStates.Visible;
    }

    private async Task ShowImageAtIndex(int index)
    {
        if (_imageFiles == null || index < 0 || index >= _imageFiles.Count) return;

        _currentImageIndex = index;
        var imagePath = _imageFiles[index];

        try
        {
            var bitmap = await BitmapFactory.DecodeFileAsync(imagePath);
            if (bitmap != null && _previewImage != null)
            {
                _previewImage.SetImageBitmap(bitmap);
            }
        }
        catch
        {
            // 图片加载失败
        }

        UpdateImageCounter();
    }

    private void UpdateImageCounter()
    {
        if (_imageFiles == null || _imageFiles.Count <= 1)
        {
            if (_previewCounter != null) _previewCounter.Text = string.Empty;
        }
        else
        {
            if (_previewCounter != null)
                _previewCounter.Text = $"{_currentImageIndex + 1} / {_imageFiles.Count}";
        }
    }

    private void LoadVideoPreview(string fileName)
    {
        _previewTitle!.Text = $"🎬 {fileName}";
        _btnAction!.Text = GetString(Resource.String.preview_play);
        _videoLayout!.Visibility = ViewStates.Visible;
    }

    private async Task LoadTextPreviewAsync(string filePath, string fileName)
    {
        _previewTitle!.Text = $"📄 {fileName}";
        _btnAction!.Text = GetString(Resource.String.preview_open_system);

        if (_previewService != null)
        {
            var content = await _previewService.ReadTextContentAsync(filePath);
            if (_previewText != null)
                _previewText.Text = content ?? GetString(Resource.String.preview_text_error);
        }

        _textScroll!.Visibility = ViewStates.Visible;
    }

    private void LoadGenericPreview(string fileName, long fileSize)
    {
        _previewTitle!.Text = $"📄 {fileName}";
        _btnAction!.Text = GetString(Resource.String.preview_open_system);
        if (_genericFileName != null) _genericFileName.Text = fileName;
        if (_genericFileInfo != null) _genericFileInfo.Text = string.Format(GetString(Resource.String.preview_generic_info), FileSizeConverter.FormatSize(fileSize));
        _genericLayout!.Visibility = ViewStates.Visible;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        // 图片浏览：左右切换
        if (_previewImage?.Visibility == ViewStates.Visible && _imageFiles != null)
        {
            if (keyCode == Keycode.DpadLeft)
            {
                if (_currentImageIndex > 0)
                    _ = ShowImageAtIndex(_currentImageIndex - 1);
                return true;
            }
            if (keyCode == Keycode.DpadRight)
            {
                if (_currentImageIndex < _imageFiles.Count - 1)
                    _ = ShowImageAtIndex(_currentImageIndex + 1);
                return true;
            }
        }

        // 返回键
        if (keyCode == Keycode.Back)
        {
            Finish();
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }
}
