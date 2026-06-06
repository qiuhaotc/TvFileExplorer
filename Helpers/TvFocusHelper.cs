using Android.Views;
using AndroidX.RecyclerView.Widget;

namespace TvFileExplorer.Helpers;

/// <summary>
/// TV 焦点导航辅助类
/// 处理 RecyclerView 中的 D-pad 焦点导航
/// </summary>
public static class TvFocusHelper
{
    /// <summary>
    /// 为 RecyclerView 配置 TV 焦点导航
    /// </summary>
    public static void SetupForTv(RecyclerView recyclerView)
    {
        recyclerView.Focusable = true;
        recyclerView.FocusableInTouchMode = true;
        recyclerView.DescendantFocusability = DescendantFocusability.AfterDescendants;

        // 确保焦点在网格中正确移动
        recyclerView.SetItemAnimator(null); // TV 上禁用动画以避免焦点问题

        // 加速 D-pad 导航时的滚动
        recyclerView.HasFixedSize = true;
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
                    ?.ScaleX(1.05f)
                    ?.ScaleY(1.05f)
                    ?.SetDuration(150)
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
            ?.SetDuration(150)
            ?.Start();
    }
}
