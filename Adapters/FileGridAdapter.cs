using Android.Views;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using TvFileExplorer.Converters;
using TvFileExplorer.Helpers;
using TvFileExplorer.Models;

namespace TvFileExplorer.Adapters;

/// <summary>
/// 文件网格/列表适配器
/// 支持 TV D-pad 焦点导航
/// </summary>
public class FileGridAdapter : RecyclerView.Adapter
{
    private List<FileItem> _files;
    private readonly bool _isGridView;
    private readonly bool _showDetailedMeta;
    private readonly Action<FileItem>? _onItemClick;
    private readonly Action<FileItem>? _onItemLongClick;
    private bool _isMultiSelectMode;
    private readonly HashSet<FileItem> _selectedFiles;

    public FileGridAdapter(
        List<FileItem> files,
        bool isGridView = true,
        Action<FileItem>? onItemClick = null,
        Action<FileItem>? onItemLongClick = null,
        bool showDetailedMeta = false)
    {
        _files = files ?? new List<FileItem>();
        _isGridView = isGridView;
        _showDetailedMeta = showDetailedMeta;
        _onItemClick = onItemClick;
        _onItemLongClick = onItemLongClick;
        _selectedFiles = new HashSet<FileItem>();
    }

    public bool IsMultiSelectMode
    {
        get => _isMultiSelectMode;
        set
        {
            _isMultiSelectMode = value;
            if (!value) _selectedFiles.Clear();
            NotifyDataSetChanged();
        }
    }

    public HashSet<FileItem> SelectedFiles => _selectedFiles;

    public override int ItemCount => _files.Count;

    public void UpdateFiles(List<FileItem> files)
    {
        _files = files ?? new List<FileItem>();
        _selectedFiles.RemoveWhere(f => !_files.Contains(f));
        NotifyDataSetChanged();
    }

    public override int GetItemViewType(int position)
    {
        return _isGridView ? 0 : 1;
    }

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
    {
        if (viewType == 0) // Grid
        {
            var view = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.item_file_grid, parent, false)!;
            return new GridViewHolder(view, _onItemClick, _onItemLongClick);
        }
        else // List
        {
            var view = LayoutInflater.From(parent.Context)!
                .Inflate(Resource.Layout.item_file_list, parent, false)!;
            return new ListViewHolder(view, _onItemClick, _onItemLongClick);
        }
    }

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        var file = _files[position];
        bool isSelected = _selectedFiles.Contains(file);

        if (holder is GridViewHolder gridHolder)
            gridHolder.Bind(file, isSelected, _isMultiSelectMode);
        else if (holder is ListViewHolder listHolder)
            listHolder.Bind(file, isSelected, _isMultiSelectMode, _showDetailedMeta);
    }

    public void ToggleSelection(int position)
    {
        if (position < 0 || position >= _files.Count) return;
        var file = _files[position];

        if (_selectedFiles.Contains(file))
            _selectedFiles.Remove(file);
        else
            _selectedFiles.Add(file);

        NotifyItemChanged(position);
    }

    public void SelectAll()
    {
        _selectedFiles.Clear();
        foreach (var file in _files)
            _selectedFiles.Add(file);
        NotifyDataSetChanged();
    }
}

/// <summary>
/// 网格视图 ViewHolder（TV 优化）
/// </summary>
public class GridViewHolder : RecyclerView.ViewHolder
{
    private readonly TextView _iconView;
    private readonly TextView _nameView;
    private readonly CheckBox _checkBox;
    private readonly Action<FileItem>? _onClick;
    private readonly Action<FileItem>? _onLongClick;
    private FileItem? _currentFile;

    public GridViewHolder(View itemView, Action<FileItem>? onClick, Action<FileItem>? onLongClick)
        : base(itemView)
    {
        _iconView = itemView.FindViewById<TextView>(Resource.Id.itemIcon)!;
        _nameView = itemView.FindViewById<TextView>(Resource.Id.itemName)!;
        _checkBox = itemView.FindViewById<CheckBox>(Resource.Id.itemCheckbox)!;
        _onClick = onClick;
        _onLongClick = onLongClick;

        // 设置 TV 焦点支持
        TvFocusHelper.SetupFocusAnimation(itemView);

        // 焦点变化时启动/停止跑马灯滚动
        itemView.FocusChange += (sender, e) =>
        {
            if (e.HasFocus)
            {
                _nameView.Selected = true;   // 启动 marquee
                _nameView.Ellipsize = Android.Text.TextUtils.TruncateAt.Marquee;
            }
            else
            {
                _nameView.Selected = false;  // 停止 marquee
                _nameView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            }
        };

        itemView.Click += (s, e) =>
        {
            if (_currentFile != null)
                _onClick?.Invoke(_currentFile);
        };

        itemView.LongClick += (s, e) =>
        {
            if (_currentFile != null)
                _onLongClick?.Invoke(_currentFile);
        };
    }

    public void Bind(FileItem file, bool isSelected, bool isMultiSelect)
    {
        _currentFile = file;

        // 设置图标
        _iconView.Text = FileIconMapper.GetIcon(file.FileType);

        // 文件夹不显示扩展名标签，文件显示
        if (file.IsDirectory)
        {
            _nameView.Text = file.Name;
        }
        else
        {
            _nameView.Text = Path.GetFileNameWithoutExtension(file.Name);
        }

        // 多选模式
        _checkBox.Visibility = isMultiSelect ? ViewStates.Visible : ViewStates.Gone;
        _checkBox.Checked = isSelected;
    }
}

/// <summary>
/// 列表视图 ViewHolder（TV 优化）
/// </summary>
public class ListViewHolder : RecyclerView.ViewHolder
{
    private readonly TextView _iconView;
    private readonly TextView _nameView;
    private readonly TextView _metaView;
    private readonly TextView _sizeView;
    private readonly CheckBox _checkBox;
    private readonly Action<FileItem>? _onClick;
    private readonly Action<FileItem>? _onLongClick;
    private FileItem? _currentFile;

    public ListViewHolder(View itemView, Action<FileItem>? onClick, Action<FileItem>? onLongClick)
        : base(itemView)
    {
        _iconView = itemView.FindViewById<TextView>(Resource.Id.itemIcon)!;
        _nameView = itemView.FindViewById<TextView>(Resource.Id.itemName)!;
        _metaView = itemView.FindViewById<TextView>(Resource.Id.itemMeta)!;
        _sizeView = itemView.FindViewById<TextView>(Resource.Id.itemSize)!;
        _checkBox = itemView.FindViewById<CheckBox>(Resource.Id.itemCheckbox)!;
        _onClick = onClick;
        _onLongClick = onLongClick;

        // 设置 TV 焦点支持
        TvFocusHelper.SetupFocusAnimation(itemView);

        // 焦点变化时启动/停止跑马灯滚动
        itemView.FocusChange += (sender, e) =>
        {
            if (e.HasFocus)
            {
                _nameView.Selected = true;   // 启动 marquee
                _nameView.Ellipsize = Android.Text.TextUtils.TruncateAt.Marquee;
            }
            else
            {
                _nameView.Selected = false;  // 停止 marquee
                _nameView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            }
        };

        itemView.Click += (s, e) =>
        {
            if (_currentFile != null)
                _onClick?.Invoke(_currentFile);
        };

        itemView.LongClick += (s, e) =>
        {
            if (_currentFile != null)
                _onLongClick?.Invoke(_currentFile);
        };
    }

    public void Bind(FileItem file, bool isSelected, bool isMultiSelect, bool showDetailedMeta = false)
    {
        _currentFile = file;

        // 设置图标
        if (file.IsNetworkShareEntry)
        {
            _iconView.Text = file.NetworkProtocol == NetworkProtocol.Ftp ? "📡" : "🌐";
        }
        else
        {
            _iconView.Text = FileIconMapper.GetIcon(file.FileType);
        }

        // 设置文件名
        _nameView.Text = file.Name;

        // 设置元数据
        if (!string.IsNullOrEmpty(file.Subtitle))
        {
            _metaView.Text = file.Subtitle;
            _sizeView.Text = "";
        }
        else if (showDetailedMeta)
        {
            var metaParts = new List<string>(2);
            if (file.LastModified != DateTime.MinValue)
                metaParts.Add(LocaleHelper.GetString(Resource.String.meta_modified, file.LastModified.ToString("yyyy-MM-dd HH:mm")));
            if (file.CreatedTime != DateTime.MinValue)
                metaParts.Add(LocaleHelper.GetString(Resource.String.meta_created, file.CreatedTime.ToString("yyyy-MM-dd HH:mm")));

            var folderLabel = LocaleHelper.GetString(Resource.String.folder);
            _metaView.Text = metaParts.Count > 0
                ? string.Join("  ·  ", metaParts)
                : (file.IsDirectory ? folderLabel : "");
            _sizeView.Text = file.IsDirectory ? folderLabel : file.FormattedSize;
        }
        else if (file.IsDirectory)
        {
            _metaView.Text = LocaleHelper.GetString(Resource.String.folder);
            _sizeView.Text = "";
        }
        else
        {
            _metaView.Text = file.LastModified != DateTime.MinValue
                ? file.LastModified.ToString("yyyy-MM-dd HH:mm")
                : "";
            _sizeView.Text = file.FormattedSize;
        }

        // 多选模式
        _checkBox.Visibility = isMultiSelect ? ViewStates.Visible : ViewStates.Gone;
        _checkBox.Checked = isSelected;
    }
}
