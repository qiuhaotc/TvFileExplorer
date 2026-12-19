using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;
using TvFileExplorer.Services;

namespace TvFileExplorer.ViewModels;

/// <summary>
/// 预览 ViewModel
/// </summary>
public partial class PreviewViewModel : ObservableObject
{
    private readonly IFilePreviewService _previewService;
    private readonly IFileSystemService _fileSystemService;

    public PreviewViewModel(IFilePreviewService previewService, IFileSystemService fileSystemService)
    {
        _previewService = previewService;
        _fileSystemService = fileSystemService;
    }

    [ObservableProperty]
    private string _currentFilePath = string.Empty;

    [ObservableProperty]
    private FileItem? _currentFile;

    [ObservableProperty]
    private bool _isImage;

    [ObservableProperty]
    private bool _isVideo;

    [ObservableProperty]
    private bool _isApk;

    [ObservableProperty]
    private bool _isText;

    [ObservableProperty]
    private ApkInfo? _apkInfo;

    [ObservableProperty]
    private string _textContent = string.Empty;

    [ObservableProperty]
    private List<string> _imageFiles = new();

    [ObservableProperty]
    private int _currentImageIndex = -1;

    [ObservableProperty]
    private string _title = LocaleHelper.GetString(Resource.String.preview_title);

    /// <summary>加载预览</summary>
    public async Task LoadPreviewAsync(string filePath)
    {
        CurrentFilePath = filePath;

        if (!_previewService.CanPreview(filePath))
        {
            // 尝试用外部应用打开
            await _previewService.OpenFileAsync(filePath);
            return;
        }

        var file = new Java.IO.File(filePath);
        CurrentFile = new FileItem
        {
            Name = file.Name ?? "Unknown",
            FullPath = filePath,
            IsDirectory = file.IsDirectory,
            Size = file.Length(),
        };

        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        // 重置标志
        IsImage = IsVideo = IsApk = IsText = false;

        switch (extension)
        {
            case ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp":
                IsImage = true;
                Title = $"🖼️ {CurrentFile.Name}";
                await LoadImagePreviewAsync(filePath);
                break;

            case ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv":
                IsVideo = true;
                Title = $"🎬 {CurrentFile.Name}";
                break;

            case ".apk":
                IsApk = true;
                Title = $"📦 {CurrentFile.Name}";
                await LoadApkInfoAsync(filePath);
                break;

            case ".txt":
                IsText = true;
                Title = $"📄 {CurrentFile.Name}";
                await LoadTextContentAsync(filePath);
                break;
        }
    }

    private async Task LoadImagePreviewAsync(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath) ?? string.Empty;
        ImageFiles = await _previewService.GetImageListAsync(dir, filePath);
        CurrentImageIndex = ImageFiles.IndexOf(filePath);
    }

    [RelayCommand]
    private void NextImage()
    {
        if (!IsImage || ImageFiles.Count == 0) return;
        if (CurrentImageIndex < ImageFiles.Count - 1)
        {
            CurrentImageIndex++;
            CurrentFilePath = ImageFiles[CurrentImageIndex];
        }
    }

    [RelayCommand]
    private void PreviousImage()
    {
        if (!IsImage || ImageFiles.Count == 0) return;
        if (CurrentImageIndex > 0)
        {
            CurrentImageIndex--;
            CurrentFilePath = ImageFiles[CurrentImageIndex];
        }
    }

    private async Task LoadApkInfoAsync(string apkPath)
    {
        ApkInfo = await _previewService.GetApkInfoAsync(apkPath);
    }

    private async Task LoadTextContentAsync(string filePath)
    {
        try
        {
            var content = await _previewService.ReadTextContentAsync(filePath);
            TextContent = content ?? LocaleHelper.GetString(Resource.String.preview_text_error);
        }
        catch
        {
            TextContent = LocaleHelper.GetString(Resource.String.preview_text_error);
        }
    }
}
