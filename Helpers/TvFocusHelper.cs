using Android.Content;
using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace TvFileExplorer.Helpers;

/// <summary>
/// TV 焦点导航辅助类
/// 处理 RecyclerView 中的 D-pad 焦点导航，避免越界乱跳与隐形容器抢焦
/// </summary>
public static class TvFocusHelper
{
    /// <summary>
    /// 为 RecyclerView 配置 TV 焦点导航
    /// 注意：RecyclerView 容器自身绝不可 Focusable=true，否则方向键会先落到容器本身造成"无元素被选中"
    /// </summary>
    public static void SetupForTv(RecyclerView recyclerView)
    {
        recyclerView.Focusable = false;
        recyclerView.FocusableInTouchMode = false;
        recyclerView.DescendantFocusability = DescendantFocusability.AfterDescendants;

        // TV 上禁用条目动画以避免刷新/滚动期间焦点丢失
        recyclerView.SetItemAnimator(null);

        // 提高视口外缓存，减少快速按方向键时下一个 Item 尚未绑定的概率
        recyclerView.SetItemViewCacheSize(8);
    }

    /// <summary>
    /// 从 RecyclerView 中查找最佳可聚焦子项（优先可见项）
    /// </summary>
    public static View? FindBestFocusTarget(RecyclerView? recyclerView, bool preferLast = false)
    {
        if (recyclerView == null || recyclerView.Visibility != ViewStates.Visible)
            return null;

        var adapter = recyclerView.GetAdapter();
        if (adapter == null || adapter.ItemCount == 0)
            return null;

        var lm = recyclerView.GetLayoutManager();
        if (lm is LinearLayoutManager linear)
        {
            int pos = preferLast
                ? linear.FindLastVisibleItemPosition()
                : linear.FindFirstVisibleItemPosition();

            if (pos == RecyclerView.NoPosition)
                pos = preferLast ? adapter.ItemCount - 1 : 0;

            var target = linear.FindViewByPosition(pos);
            if (target != null && target.Focusable)
                return target;
        }

        if (recyclerView.ChildCount > 0)
        {
            return preferLast
                ? recyclerView.GetChildAt(recyclerView.ChildCount - 1)
                : recyclerView.GetChildAt(0);
        }

        return null;
    }

    /// <summary>
    /// 为 View 设置焦点动画
    /// </summary>
    public static void SetupFocusAnimation(View view)
    {
        view.Focusable = true;
        view.FocusableInTouchMode = true;

        view.FocusChange += (sender, e) =>
        {
            if (e.HasFocus)
            {
                view.Animate()
                    ?.ScaleX(1.03f)
                    ?.ScaleY(1.03f)
                    ?.SetDuration(120)
                    ?.Start();
            }
            else
            {
                ClearFocusAnimation(view);
            }
        };
    }

    /// <summary>
    /// 清除焦点动画
    /// </summary>
    public static void ClearFocusAnimation(View view)
    {
        view.Animate()
            ?.ScaleX(1.0f)
            ?.ScaleY(1.0f)
            ?.SetDuration(120)
            ?.Start();
    }
}

/// <summary>
/// TV 专用 LinearLayoutManager：
/// 严格控制上下左右边界，防止未滚完就提前跳到顶部按钮，或在边缘斜跳到错误区域
/// </summary>
public class TvLinearLayoutManager : LinearLayoutManager
{
    private readonly RecyclerView _recyclerView;

    public Func<View?>? OnFocusUpBoundary { get; set; }
    public Func<View?>? OnFocusDownBoundary { get; set; }
    public Func<View?>? OnFocusLeftBoundary { get; set; }
    public Func<View?>? OnFocusRightBoundary { get; set; }

    public TvLinearLayoutManager(Context context, RecyclerView recyclerView)
        : base(context)
    {
        _recyclerView = recyclerView;
    }

    public override View? OnInterceptFocusSearch(View focused, int direction)
    {
        var itemView = FindContainingItemView(focused);
        if (itemView == null)
            return base.OnInterceptFocusSearch(focused, direction);

        int pos = GetPosition(itemView);
        int count = ItemCount;
        if (pos == RecyclerView.NoPosition || count <= 0)
            return itemView;

        var dir = (FocusSearchDirection)direction;

        if (dir == FocusSearchDirection.Down)
        {
            if (pos < count - 1)
                return FocusPosition(pos + 1, itemView);

            // 已经到达最后一项
            return OnFocusDownBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Up)
        {
            if (pos > 0)
                return FocusPosition(pos - 1, itemView);

            // 已经到达第一项
            return OnFocusUpBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Left)
        {
            return OnFocusLeftBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Right)
        {
            return OnFocusRightBoundary?.Invoke() ?? itemView;
        }

        return base.OnInterceptFocusSearch(focused, direction);
    }

    private View FocusPosition(int targetPos, View fallbackView)
    {
        var target = FindViewByPosition(targetPos);
        if (target != null)
        {
            return target;
        }

        // 目标项尚未在视口中绑定：先滚动到位，下一帧聚焦，同时返回 fallbackView 彻底阻断系统焦点逃逸
        ScrollToPosition(targetPos);
        _recyclerView.Post(() =>
        {
            FindViewByPosition(targetPos)?.RequestFocus();
        });
        return fallbackView;
    }
}

/// <summary>
/// TV 专用 GridLayoutManager：
/// 防止最后一行（尤其是左下角）按“下”键时焦点斜跳到侧边子目录列表，
/// 同时确保行首/行尾/首行/末行方向键行为完全确定
/// </summary>
public class TvGridLayoutManager : GridLayoutManager
{
    private readonly RecyclerView _recyclerView;

    public Func<View?>? OnFocusUpBoundary { get; set; }
    public Func<View?>? OnFocusDownBoundary { get; set; }
    public Func<View?>? OnFocusLeftBoundary { get; set; }
    public Func<View?>? OnFocusRightBoundary { get; set; }

    public TvGridLayoutManager(Context context, int spanCount, RecyclerView recyclerView)
        : base(context, spanCount)
    {
        _recyclerView = recyclerView;
    }

    public override View? OnInterceptFocusSearch(View focused, int direction)
    {
        var itemView = FindContainingItemView(focused);
        if (itemView == null)
            return base.OnInterceptFocusSearch(focused, direction);

        int pos = GetPosition(itemView);
        int count = ItemCount;
        int span = SpanCount;
        if (pos == RecyclerView.NoPosition || count <= 0 || span <= 0)
            return itemView;

        int row = pos / span;
        int col = pos % span;
        int lastRow = (count - 1) / span;
        var dir = (FocusSearchDirection)direction;

        if (dir == FocusSearchDirection.Down)
        {
            if (row < lastRow)
            {
                int targetPos = Math.Min(pos + span, count - 1);
                return FocusPosition(targetPos, itemView);
            }

            // 已经在最后一行（包括左下角）：原地锁定，绝不斜跳到侧边子目录
            return OnFocusDownBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Up)
        {
            if (row > 0)
            {
                return FocusPosition(pos - span, itemView);
            }

            // 已经在第一行：跳到顶栏按钮
            return OnFocusUpBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Left)
        {
            if (col > 0)
            {
                return FocusPosition(pos - 1, itemView);
            }

            // 已经在最左列：跳到左侧栏
            return OnFocusLeftBoundary?.Invoke() ?? itemView;
        }

        if (dir == FocusSearchDirection.Right)
        {
            if (col < span - 1 && pos + 1 < count)
            {
                return FocusPosition(pos + 1, itemView);
            }

            // 行尾或最后一项：原地锁定，不折行乱跑
            return OnFocusRightBoundary?.Invoke() ?? itemView;
        }

        return base.OnInterceptFocusSearch(focused, direction);
    }

    private View FocusPosition(int targetPos, View fallbackView)
    {
        var target = FindViewByPosition(targetPos);
        if (target != null)
        {
            return target;
        }

        ScrollToPosition(targetPos);
        _recyclerView.Post(() =>
        {
            FindViewByPosition(targetPos)?.RequestFocus();
        });
        return fallbackView;
    }
}
