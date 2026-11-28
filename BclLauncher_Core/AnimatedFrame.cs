using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BclLauncher_Core
{
    /// <summary>
    /// 自带页面过渡动画的 <see cref="Frame"/>。
    ///
    /// 项目里原本有 4 条切换路径，只有 2 处调了 PageTransitionHelper：
    ///   ① frame.Navigate(...)          ② NavigationService.Navigate(...)
    ///   ③ frame.Content = target       ④ PageTransitionHelper.NavigateSlideRight
    /// 它们最终都会走到 Frame.Content 变化，所以重写 OnContentChanged 一处即可全覆盖，
    /// 不必在十几处调用点各插一次动画。
    ///
    /// 动画参数与原 MainWindow.PlayPageTransition 保持一致（200ms / 淡入 / 0.98→1.0 缩放），
    /// 避免同屏出现两种不同风格的过渡。
    /// </summary>
    public class AnimatedFrame : Frame
    {
        /// <summary>过渡时长。设为 <see cref="Duration.Automatic"/> 或 0 可关闭动画。</summary>
        public static readonly DependencyProperty TransitionDurationProperty =
            DependencyProperty.Register(
                nameof(TransitionDuration),
                typeof(Duration),
                typeof(AnimatedFrame),
                new PropertyMetadata(new Duration(TimeSpan.FromMilliseconds(200))));

        public Duration TransitionDuration
        {
            get => (Duration)GetValue(TransitionDurationProperty);
            set => SetValue(TransitionDurationProperty, value);
        }

        /// <summary>总开关（个别场景需要瞬时切换时可关）。</summary>
        public static readonly DependencyProperty IsTransitionEnabledProperty =
            DependencyProperty.Register(
                nameof(IsTransitionEnabled),
                typeof(bool),
                typeof(AnimatedFrame),
                new PropertyMetadata(true));

        public bool IsTransitionEnabled
        {
            get => (bool)GetValue(IsTransitionEnabledProperty);
            set => SetValue(IsTransitionEnabledProperty, value);
        }

        protected override void OnContentChanged(object oldContent, object newContent)
        {
            base.OnContentChanged(oldContent, newContent);

            try
            {
                if (newContent is FrameworkElement el)
                    ResetStaleOpacity(el);   // 无论开没开动画都要复位，见方法注释

                if (!IsTransitionEnabled) return;
                if (ReferenceEquals(oldContent, newContent)) return;   // 同一内容重复赋值，别重放动画
                if (newContent is not FrameworkElement el2) return;
                if (TransitionDuration.HasTimeSpan && TransitionDuration.TimeSpan <= TimeSpan.Zero) return;

                AnimateIn(el2);
            }
            catch
            {
                // 动画是纯装饰，任何异常都不能影响页面显示
            }
        }

        /// <summary>
        /// 清掉「上一轮淡入没跑完」留下的 Opacity=0 / 缩放残留。
        ///
        /// AnimateIn 把 Opacity 从 0 动画到 1，复位逻辑挂在动画的 Completed 上。
        /// 页面实例是缓存复用的（MainWindow._pageCache），切走时元素被 Unloaded，
        /// 正在跑的动画随之被打断 —— Completed 不会再触发，Opacity 就永久停在 0：
        /// 页面还在 Frame 里、内容也在，但完全透明，用户看到的是「点了没反应」。
        ///
        /// 所以复位必须放在「重新显示」这个时机（OnContentChanged / Loaded），
        /// 而不能只依赖一次性回调。
        /// </summary>
        private static void ResetStaleOpacity(FrameworkElement el)
        {
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
            el.BeginAnimation(UIElement.RenderTransformProperty, null);
        }

        private void AnimateIn(FrameworkElement el)
        {
            var dur = TransitionDuration;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            // ---- 缩放（即使动画失败也只是 0.98，页面始终可见）----
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(0.98, 0.98);
            el.RenderTransform = scale;

            var sx = new DoubleAnimation(0.98, 1.0, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(0.98, 1.0, dur) { EasingFunction = ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);

            // ---- 淡入（带兜底，防动画被打断后卡在 Opacity=0 导致页面空白）----
            el.Opacity = 0;
            var fadeIn = new DoubleAnimation(0, 1, dur) { EasingFunction = ease };
            fadeIn.Completed += (_, _) =>
            {
                // 传 null timeline = 移除该属性上的动画，再把本地值钉成 1，
                // 确保哪怕动画链被打断，页面也不会停在 Opacity=0 而"消失"
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 1;
            };
            el.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        }
    }
}
