using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BCL.Controls
{
    /// <summary>
    /// 启动器专属弹窗：圆角主题卡片 + 图标包矢量图标 + 主题按钮，替代系统原生 MessageBox。
    ///
    /// 调用方式与 <c>MessageBox.Show</c> 完全一致 —— 同样的重载、同样的 MessageBoxButton /
    /// MessageBoxImage 枚举、同样返回 MessageBoxResult，所以调用点只需把
    /// <c>MessageBox.Show(</c> 换成 <c>BCL.Controls.AppDialog.Show(</c>，
    /// 其余参数（包括 owner 重载）原样保留。
    ///
    /// 关闭语义（与原生一致）：
    ///   OK              → 确定 / X / ESC 都返回 OK
    ///   OKCancel        → 取消 / X / ESC 返回 Cancel
    ///   YesNo           → 否 / X / ESC 返回 No
    ///   YesNoCancel     → 取消 / X / ESC 返回 Cancel
    /// Enter 触发默认按钮（确定 / 是）。
    /// </summary>
    public partial class AppDialog : Window
    {
        private MessageBoxResult _result = MessageBoxResult.None;
        private MessageBoxButton _buttons = MessageBoxButton.OK;
        private Button? _defaultButton;

        // 动画时长：弹出 220ms（缩放 0.94→1 + 窗口淡入），收起 150ms（缩到 0.96 + 淡出）。
        // 系统关掉「显示动画」时直接切终态，不上动画（尊重辅助功能设置）。
        private const double OpenMs = 220;
        private const double CloseMs = 150;

        private bool _closing;     // 收起动画已启动，避免重复触发
        private bool _forceClose;  // 动画播完后真正 Close 时置位，让 OnClosing 放行

        private AppDialog()
        {
            InitializeComponent();
            Opacity = 0;               // 起始全透明，Loaded 后动画拉起来
            Loaded += OnDialogLoaded;
        }

        #region 静态门面（签名与 MessageBox.Show 对齐）

        public static MessageBoxResult Show(string? text)
            => ShowCore(null, text, null, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(string? text, string? caption)
            => ShowCore(null, text, caption, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(string? text, string? caption, MessageBoxButton buttons)
            => ShowCore(null, text, caption, buttons, MessageBoxImage.None);

        public static MessageBoxResult Show(string? text, string? caption, MessageBoxButton buttons, MessageBoxImage image)
            => ShowCore(null, text, caption, buttons, image);

        public static MessageBoxResult Show(Window? owner, string? text)
            => ShowCore(owner, text, null, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(Window? owner, string? text, string? caption)
            => ShowCore(owner, text, caption, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(Window? owner, string? text, string? caption, MessageBoxButton buttons)
            => ShowCore(owner, text, caption, buttons, MessageBoxImage.None);

        public static MessageBoxResult Show(Window? owner, string? text, string? caption, MessageBoxButton buttons, MessageBoxImage image)
            => ShowCore(owner, text, caption, buttons, image);

        #endregion

        private static MessageBoxResult ShowCore(Window? owner, string? text, string? caption,
                                                 MessageBoxButton buttons, MessageBoxImage image)
        {
            var app = Application.Current;
            if (app == null) return DefaultResult(buttons);

            // 非 UI 线程调用（极少数后台回调）→ 切回 UI 线程，行为与原生一致
            if (!app.Dispatcher.CheckAccess())
            {
                try { return app.Dispatcher.Invoke(() => ShowCore(owner, text, caption, buttons, image)); }
                catch { return DefaultResult(buttons); }
            }

            var dlg = new AppDialog();
            dlg.Prepare(text, caption, buttons, image);

            Window? target = owner;
            if (target == null && app.MainWindow is Window mw && mw.IsVisible && mw != dlg)
                target = mw;

            if (target != null && target != dlg && target.IsLoaded)
            {
                dlg.Owner = target;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            try
            {
                dlg.ShowDialog();
            }
            catch
            {
                // 窗口正在销毁等极端场景：退回到默认结果，绝不让「弹窗」本身把调用方搞崩
                try { dlg.Close(); } catch { }
                return DefaultResult(buttons);
            }

            return dlg._result;
        }

        private void OnDialogLoaded(object? sender, RoutedEventArgs e)
        {
            if (AnimationsEnabled())
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(OpenMs);

                // 窗口整体淡入（AllowsTransparency=True，逐像素透明可动画）
                BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, dur) { EasingFunction = ease });

                // 卡片从 0.94 放大到 1，产生「弹出」的手感
                var grow = new DoubleAnimation(0.94, 1, dur) { EasingFunction = ease };
                RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
            else
            {
                // 无动画时必须直接给终值，否则会停在全透明不可见的状态
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
                RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                RootScale.ScaleX = 1;
                RootScale.ScaleY = 1;
            }

            try { _defaultButton?.Focus(); } catch { }
        }

        private void Prepare(string? text, string? caption, MessageBoxButton buttons, MessageBoxImage image)
        {
            _buttons = buttons;
            TbMessage.Text = text ?? "";

            string title = (caption ?? "").Trim();
            // 历史调用里有把 caption 传成 "!" 的，统一按「无标题」处理
            if (title.Length == 0 || title == "!") title = L("DlgTitle", "提示");
            TbTitle.Text = title;

            ApplyIcon(image);
            ApplyButtons(buttons);
        }

        private void ApplyIcon(MessageBoxImage image)
        {
            string kind;
            string brush;
            string bg;

            switch (image)
            {
                case MessageBoxImage.Question:      // 32
                    kind = "circlequestion"; brush = "#1976D2"; bg = "#E8F2FB"; break;
                case MessageBoxImage.Warning:       // 48（Warning 与 Exclamation 同值）
                    kind = "triangleexclamation"; brush = "#E8891B"; bg = "#FFF4E5"; break;
                case MessageBoxImage.Information:   // 64（Information 与 Asterisk 同值）
                    kind = "circleinfo"; brush = "#1976D2"; bg = "#E8F2FB"; break;
                case MessageBoxImage.Error:         // 16（Error / Hand / Stop 同值）
                    kind = "circlexmark"; brush = "#D32F2F"; bg = "#FDECEC"; break;
                default:                            // None：不要图标，标题直接左对齐
                    IconBox.Visibility = Visibility.Collapsed;
                    return;
            }

            IconBox.Visibility = Visibility.Visible;
            IconBox.Background = Hex(bg);
            DlgIcon.Kind = kind;
            DlgIcon.IconBrush = Hex(brush);
        }

        private void ApplyButtons(MessageBoxButton buttons)
        {
            BtnOk.Content = L("DlgOk", "确定");
            BtnCancel.Content = L("DlgCancel", "取消");
            BtnYes.Content = L("DlgYes", "是");
            BtnNo.Content = L("DlgNo", "否");

            BtnOk.Visibility = Visibility.Collapsed;
            BtnCancel.Visibility = Visibility.Collapsed;
            BtnYes.Visibility = Visibility.Collapsed;
            BtnNo.Visibility = Visibility.Collapsed;

            switch (buttons)
            {
                case MessageBoxButton.OKCancel:
                    BtnCancel.Visibility = Visibility.Visible;
                    BtnOk.Visibility = Visibility.Visible;
                    _defaultButton = BtnOk;
                    break;
                case MessageBoxButton.YesNo:
                    BtnNo.Visibility = Visibility.Visible;
                    BtnYes.Visibility = Visibility.Visible;
                    _defaultButton = BtnYes;
                    break;
                case MessageBoxButton.YesNoCancel:
                    BtnCancel.Visibility = Visibility.Visible;
                    BtnNo.Visibility = Visibility.Visible;
                    BtnYes.Visibility = Visibility.Visible;
                    _defaultButton = BtnYes;
                    break;
                default:
                    BtnOk.Visibility = Visibility.Visible;
                    _defaultButton = BtnOk;
                    break;
            }

            if (_defaultButton != null) _defaultButton.IsDefault = true;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e) => Finish(MessageBoxResult.OK);
        private void BtnYes_Click(object sender, RoutedEventArgs e) => Finish(MessageBoxResult.Yes);
        private void BtnNo_Click(object sender, RoutedEventArgs e) => Finish(MessageBoxResult.No);
        private void BtnCancel_Click(object sender, RoutedEventArgs e) => Finish(MessageBoxResult.Cancel);
        private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseByEscape();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseByEscape();
        }

        private void CloseByEscape()
        {
            switch (_buttons)
            {
                case MessageBoxButton.OK:
                    Finish(MessageBoxResult.OK);
                    break;
                case MessageBoxButton.YesNo:
                    Finish(MessageBoxResult.No);
                    break;
                default:
                    Finish(MessageBoxResult.Cancel);
                    break;
            }
        }

        private void Finish(MessageBoxResult result)
        {
            _result = result;
            CloseAnimated();
        }

        /// <summary>
        /// 带收起动画地关闭：先淡出 + 缩到 0.96，动画播完再真正 Close。
        /// 重复调用无副作用；窗口还没 Loaded 或系统禁用动画时直接关。
        /// </summary>
        private void CloseAnimated()
        {
            if (_closing) return;

            if (_forceClose || !IsLoaded || !AnimationsEnabled())
            {
                _forceClose = true;
                try { Close(); } catch { }
                return;
            }

            _closing = true;

            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            TimeSpan dur = TimeSpan.FromMilliseconds(CloseMs);

            var fade = new DoubleAnimation(1, 0, dur) { EasingFunction = ease };
            fade.Completed += (s, e) =>
            {
                _forceClose = true;
                try { Close(); } catch { }
            };
            BeginAnimation(OpacityProperty, fade);

            var shrink = new DoubleAnimation(1, 0.96, dur) { EasingFunction = ease };
            RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        }

        /// <summary>Alt+F4 / 系统关闭也走收起动画，而不是瞬间消失。</summary>
        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_forceClose && AnimationsEnabled())
            {
                e.Cancel = true;
                CloseAnimated();
                return;
            }
            base.OnClosing(e);
        }

        private static bool AnimationsEnabled()
        {
            try { return SystemParameters.ClientAreaAnimation; }
            catch { return true; }
        }

        /// <summary>点在按钮上时不要拖动窗口（否则按一下就跟着鼠标跑）。</summary>
        private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (IsInteractive(e.OriginalSource as DependencyObject)) return;
            try { DragMove(); } catch { }
        }

        private static bool IsInteractive(DependencyObject? d)
        {
            while (d != null)
            {
                if (d is ButtonBase || d is ScrollBar) return true;
                d = ParentOf(d);
            }
            return false;
        }

        private static DependencyObject? ParentOf(DependencyObject d)
        {
            try
            {
                if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
                    return VisualTreeHelper.GetParent(d);
                return LogicalTreeHelper.GetParent(d);
            }
            catch
            {
                return null;
            }
        }

        private static MessageBoxResult DefaultResult(MessageBoxButton buttons)
        {
            if (buttons == MessageBoxButton.YesNo) return MessageBoxResult.No;
            if (buttons == MessageBoxButton.OK) return MessageBoxResult.OK;
            return MessageBoxResult.Cancel;
        }

        private static Brush Hex(string hex)
        {
            try
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Freeze();
                return b;
            }
            catch
            {
                return Brushes.Gray;
            }
        }

        private static string L(string key, string fallback)
        {
            try
            {
                return Application.Current?.TryFindResource(key) as string ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }
    }
}
