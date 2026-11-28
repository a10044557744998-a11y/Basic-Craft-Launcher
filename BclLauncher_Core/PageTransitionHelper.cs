using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BclLauncher_Core
{
    public static class PageTransitionHelper
    {
        /// <summary>递归向上查找父Frame</summary>
        public static Frame FindParentFrame(DependencyObject child)
        {
            DependencyObject parentObj = VisualTreeHelper.GetParent(child);
            if (parentObj == null) return null;

            Frame frame = parentObj as Frame;
            if (frame != null)
                return frame;

            return FindParentFrame(parentObj);
        }

        /// <summary>
        /// 从右侧滑入新页面。
        ///
        /// ★ 过渡动画现在统一由 <see cref="AnimatedFrame"/> 在 OnContentChanged 里处理，
        /// 这里不再手动移动页面 —— 否则会出现"旧页面滑出 + 新页面淡入缩放"两套动画叠加。
        /// 保留此方法是为了不改动十几处调用点。
        /// </summary>
        public static void NavigateSlideRight(Frame frame, System.Windows.Controls.Page newPage)
        {
            if (frame == null || newPage == null) return;
            if (ReferenceEquals(frame.Content, newPage)) return;
            frame.Navigate(newPage);
        }

    }
}