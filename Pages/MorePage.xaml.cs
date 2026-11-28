using BCL;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Page
{
    public partial class MorePage : WpfPage
    {
        // 版本号唯一来源是 AppConfig.AppVersion —— 启动时的「已更新到 vX」提示也要用它，
        // 两处各写一个 const 迟早会漏改。
        // GitHub 仓库地址与版本比较已移至 UpdateChecker（与自动更新共用一份逻辑）。
        internal static readonly string CURRENT_VERSION = AppConfig.AppVersion;


        public MorePage()
        {
            InitializeComponent();
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;

            BCLUpdater.ProgressChanged += OnUpdateProgress;

            SizeChanged += (s, e) => RefreshGlass();

            // 按已保存的策略恢复单选状态（移入更新分区：页面未 Loaded 时事件会 return，只刷 UI 不落盘）。
            PanelUpdate.RestoreUpdateModeRadio();
            PanelHelp.Host = this;
            PanelUpdate.Host = this;

            // 订阅放构造函数，不随 Loaded/Unloaded 走：本页实例被主窗口缓存复用，
            // 在 Unloaded 退订后第二次 Loaded 不会重订，切回本页就收不到通知了。
            BCL.Page.SettingsPage.PersonalizeChanged += OnPersonalizeChanged;
            LanguageManager.Changed += OnLanguageChanged;
        }


        // =====================================================
        // ================== 本地化辅助 ========================
        // =====================================================
        private string L(string key, string fallback = "")
        {
            try
            {
                if (TryFindResource(key) is string s && !string.IsNullOrEmpty(s))
                    return s;
            }
            catch { }
            return fallback;
        }

        private string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            PanelUpdate.SetVersion(CURRENT_VERSION);
            PanelAbout.SetVersion(CURRENT_VERSION);

            // ★ 日志取串 + 2000 行文本布局会阻塞 UI（原注释）：填充推迟到 Background 优先级，
            //   由终端分区 OnPageOpened 内部分发 —— 先画页面再填日志。
            PanelConsole.OnPageOpened();

            Dispatcher.BeginInvoke(new Action(RefreshGlass),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }


        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            PanelConsole.OnPageClosed();
        }

        private void OnLanguageChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnLanguageChanged);
                return;
            }
            PanelAbout.SetVersion(CURRENT_VERSION);
        }


        // =====================================================
        // ================== 毛玻璃 ===========================
        // =====================================================
        private void OnPersonalizeChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnPersonalizeChanged);
                return;
            }
            RefreshGlass();
        }

        internal void RefreshGlass()
        {
            try
            {
                if (MenuBorder != null && MenuBorder.ActualWidth > 20)
                    BCL.Page.SettingsPage.ApplyGlassToBorder(MenuBorder);

                var helpBorder = PanelHelp?.HelpSearchBorder;
                if (helpBorder != null && helpBorder.ActualWidth > 20) BCL.Page.SettingsPage.ApplyGlassToBorder(helpBorder);

                var cardStyle = TryFindResource("CardBorder") as Style;
                var helpStyle = TryFindResource("HelpCard") as Style;

                foreach (var border in FindVisualChildren<Border>(this))
                {
                    if (border.ActualWidth <= 20 || border.ActualHeight <= 20) continue;

                    if (cardStyle != null && border.Style == cardStyle)
                    {
                        BCL.Page.SettingsPage.ApplyGlassToBorder(border);
                        continue;
                    }

                    var parent = VisualTreeHelper.GetParent(border);
                    while (parent != null && parent is not Expander)
                        parent = VisualTreeHelper.GetParent(parent);

                    if (parent is Expander exp && helpStyle != null && exp.Style == helpStyle)
                    {
                        BCL.Page.SettingsPage.ApplyGlassToBorder(border);
                        continue;
                    }

                    // ★ 补充：其他浅色实心卡片/按钮也上玻璃（修复"有些按钮不变毛玻璃"）
                    if (border.Background is SolidColorBrush scb &&
                        scb.Color.A == 255 && scb.Color.R >= 240 &&
                        scb.Color.G >= 240 && scb.Color.B >= 240)
                    {
                        BCL.Page.SettingsPage.ApplyGlassToBorder(border);
                        continue;
                    }

                    // ★ 修复残留：玻璃已关闭但卡片仍带模糊背景（DrawingBrush）→ 强制恢复面板色
                    if (border.Background is DrawingBrush && !BCL.Page.SettingsPage.IsGlassReady)
                    {
                        BCL.Page.SettingsPage.ClearGlassFromBorder(border);
                    }
                }
            }
            catch { }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var d in FindVisualChildren<T>(child))
                    yield return d;
            }
        }






        // CompareVersion 已移至 UpdateChecker.CompareVersion（自动更新与手动检查共用）

        // ============ 左栏 ============
        /// <summary>BCLUpdater 进度事件（宿主订阅）→ 转发给更新分区。</summary>
        private void OnUpdateProgress(double pct, string msg) => PanelUpdate.OnUpdateProgress(pct, msg);

        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PanelHelp == null) return;

            PanelHelp.Visibility = Visibility.Collapsed;
            PanelAbout.Visibility = Visibility.Collapsed;
            PanelFeedback.Visibility = Visibility.Collapsed;
            PanelUpdate.Visibility = Visibility.Collapsed;
            PanelConsole.Visibility = Visibility.Collapsed;

            switch (NavList.SelectedIndex)
            {
                case 0: PanelHelp.Visibility = Visibility.Visible; break;
                case 1: PanelAbout.Visibility = Visibility.Visible; break;
                case 2: PanelFeedback.Visibility = Visibility.Visible; break;
                case 3: PanelUpdate.Visibility = Visibility.Visible; break;
                case 4:
                    PanelConsole.Visibility = Visibility.Visible;
                    PanelConsole.ReloadLog();
                    break;
            }

            Dispatcher.BeginInvoke(new Action(RefreshGlass),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }



        internal static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch { }
        }
    }
}