using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace BclLauncher_Core
{
    /// <summary>
    /// 字体守卫：把「没有继承到 AppFont、实际回落成系统字体」的元素强制改回方圆体。
    ///
    /// 为什么需要它：FontFamily 是继承属性，正常只会从 Window 往下传，
    /// 但下面三类元素根本不在 Window 的继承链上：
    ///   1) ComboBox 等 HandyControl 控件，模板内部把 FontFamily 写成了系统字体
    ///      （实测：设置页下拉框里的「中文（简体）」是微软雅黑，旁边的「语言」是方圆体）；
    ///   2) Popup 里的内容（ComboBox 下拉项、ContextMenu）—— 独立的可视树（PopupRoot）；
    ///   3) ToolTip —— 同样活在独立的 Popup 里。
    ///
    /// 做法：页面切换时对页面整棵可视树扫一遍；另用 500ms 的轻量定时器扫
    /// PresentationSource.CurrentSources 里「不是 Window」的独立根（PopupRoot），
    /// 这样下拉框弹出、右键菜单弹出、ToolTip 出现时都会被覆盖。
    ///
    /// 明确排除（有意保留系统字体）：Consolas 等等宽字体（日志/控制台）、
    /// Segoe UI Symbol / Segoe MDL2 Assets 等图标字体。
    /// </summary>
    public static class FontFixer
    {
        private static bool _installed;
        private static DispatcherTimer? _timer;

        private static readonly List<WeakReference> _seenRoots = new();
        private static int _logBudget = 60;
        private static int _fixedTotal;

        // 有意保留的系统字体（等宽 + 图标）
        private static readonly string[] KeepFonts =
        {
            "Consolas", "Courier", "Segoe UI Symbol", "Segoe MDL2 Assets",
            "Wingdings", "Webdings", "Marlett", "Cascadia Mono", "Lucida Console"
        };

        public static void Install()
        {
            if (_installed) return;
            _installed = true;

            try
            {
                // ToolTip 是 FrameworkElement，Loaded 类处理器对它有效
                EventManager.RegisterClassHandler(typeof(ToolTip), FrameworkElement.LoadedEvent,
                    new RoutedEventHandler((s, _) =>
                    {
                        if (s is ToolTip t) Apply(t, "tooltip");
                    }));

                // Popup（下拉项 / 右键菜单）在 WPF 里没有可用的类级 Opened 事件，
                // 改为定时扫独立根（PopupRoot）：打开后 500ms 内必被覆盖。
                _timer = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(500)
                };
                _timer.Tick += (_, _) => SweepOverlays();
                _timer.Start();

                BclLogger.Log("字体守卫：已安装（Popup / ToolTip / 控件模板字体统一）");
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"字体守卫：安装失败 {ex.Message}");
            }
        }

        /// <summary>对指定根元素整棵可视树做一次字体统一。</summary>
        public static void Apply(DependencyObject root, string tag)
        {
            try
            {
                var target = AppFont();
                if (target == null || root == null) return;
                Walk(root, target);
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"字体守卫：遍历 {tag} 失败 {ex.Message}");
            }
        }

        /// <summary>扫所有「不是 Window」的独立可视根（PopupRoot / ToolTip 的宿主）。</summary>
        private static void SweepOverlays()
        {
            try
            {
                foreach (PresentationSource? src in PresentationSource.CurrentSources)
                {
                    if (src == null) continue;
                    var root = src.RootVisual;
                    if (root == null) continue;
                    if (root is Window) continue;      // 主窗口由页面切换时的 Apply 负责
                    ApplyIfNew(root, "overlay");
                }
            }
            catch { }
        }

        private static void ApplyIfNew(Visual root, string tag)
        {
            foreach (var wr in _seenRoots)
            {
                if (ReferenceEquals(wr.Target, root)) return;
            }

            if (_seenRoots.Count > 60)
                _seenRoots.RemoveAll(w => w.Target == null);

            _seenRoots.Add(new WeakReference(root));
            Apply(root, tag);
        }

        private static FontFamily? AppFont()
        {
            try
            {
                var app = Application.Current;
                if (app == null) return null;
                return app.TryFindResource("AppFont") as FontFamily;
            }
            catch { return null; }
        }

        private static void Walk(DependencyObject d, FontFamily target)
        {
            if (d == null) return;

            FixElement(d, target);

            // 注意：这里刻意不动 TextBlock 里的 Run/Span（TextElement）。
            // 实测给 Run 设本地 FontFamily 会让它进入命中测试，标题栏拖拽拿到
            // OriginalSource=Run 后崩（"Run 不是 Visual 或 Visual3D"）。
            // TextBlock 的 FontFamily 本来就会继承给 Run，无需逐段设置。

            int count;
            try { count = VisualTreeHelper.GetChildrenCount(d); }
            catch { return; }

            for (int i = 0; i < count; i++)
            {
                DependencyObject? child = null;
                try { child = VisualTreeHelper.GetChild(d, i); }
                catch { continue; }
                Walk(child, target);
            }
        }

        private static void FixElement(DependencyObject d, FontFamily target)
        {
            FontFamily? ff = null;

            if (d is Control c) ff = c.FontFamily;
            else if (d is TextBlock t) ff = t.FontFamily;

            if (ff == null || !NeedsFix(ff, target)) return;

            string before = ff.Source;

            if (d is Control c2) c2.FontFamily = target;
            else if (d is TextBlock t2) t2.FontFamily = target;

            LogFix($"字体修正：{d.GetType().Name}「{Peek(d)}」 {Short(before)} → AlimamaFangYuanTi");
        }

        private static void LogFix(string msg)
        {
            _fixedTotal++;
            if (_logBudget <= 0) return;

            _logBudget--;
            BclLogger.Log(msg);

            if (_logBudget == 0)
                BclLogger.Log($"字体守卫：累计修正 {_fixedTotal} 处，后续不再逐条记录");
        }

        private static bool NeedsFix(FontFamily ff, FontFamily target)
        {
            if (ff == null) return false;
            if (ReferenceEquals(ff, target)) return false;

            string s = ff.Source ?? "";
            if (s.Length == 0) return false;
            if (s.IndexOf("Alimama", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            foreach (var keep in KeepFonts)
            {
                if (s.IndexOf(keep, StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            return true;
        }

        private static string Peek(DependencyObject d)
        {
            string s = "";
            try
            {
                if (d is TextBlock t) s = t.Text ?? "";
                else if (d is ContentControl cc) s = cc.Content?.ToString() ?? "";
                else if (d is TextBox tb2) s = tb2.Text ?? "";
            }
            catch { }
            return Trim(s);
        }

        private static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 18 ? s.Substring(0, 18) + "…" : s;
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "(inherited)";
            s = s.Replace("pack://application:,,,/Resources/Fonts/", "");
            s = s.Replace("file:///", "");
            return s.Length > 46 ? s.Substring(0, 46) + "…" : s;
        }
    }
}
