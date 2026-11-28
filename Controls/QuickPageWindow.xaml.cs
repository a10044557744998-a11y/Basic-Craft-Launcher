using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace BCL.Controls
{
    /// <summary>
    /// 悬浮球快捷操作用的独立小窗，只宿主一个 <see cref="Frame"/>。
    ///
    /// 为什么不再唤起启动器主窗口：
    ///   「选择版本」「版本设置」是纯导航页 —— 为了看一眼版本列表把整个启动器
    ///   （主页、页面缓存、后台任务）拉到前台既重又会抢走用户当前焦点。
    ///   小窗只装一个 Frame，够用且轻。
    ///
    /// 页内「返回主页」的语义在这里被重新定义为「关掉小窗」：
    ///   VersionSelectPage / VersionSettingsPage 在没有上一页时会
    ///   <c>NavigationService.Navigate(new HomePage())</c>，而 HomePage 依赖主窗口的
    ///   Frame 与页面缓存，塞进小窗会立刻出问题 —— 所以在 Navigating 里拦掉并改关窗。
    ///
    /// 单例：重复点快捷项复用同一个窗口（WPF 窗口 Close 后不能再 Show，故 OnClosed 必须清引用）。
    /// </summary>
    public partial class QuickPageWindow : Window
    {
        private static QuickPageWindow? _instance;

        private QuickPageWindow()
        {
            InitializeComponent();
        }

        /// <summary>打开「选择版本」小窗（幂等）。</summary>
        public static void ShowVersionSelect()
        {
            Open(w => w.NavigateTo(
                () => new BCL.Page.VersionSelectPage(),
                "FloatSelectVersion",
                force: false));
        }

        /// <summary>打开「版本设置」小窗（幂等）。version 已由调用方校验非空。</summary>
        public static void ShowVersionSettings(string version)
        {
            Open(w => w.NavigateTo(
                () => new BCL.Page.VersionSettingsPage(version),
                "VerSetTitle",
                force: true));   // 版本可能换了，每次都要重新建页
        }

        /// <summary>取窗口 → 导航 → 显示并激活。全程只碰自己，绝不触碰 MainWindow。</summary>
        private static void Open(Action<QuickPageWindow> prepare)
        {
            try
            {
                _instance ??= new QuickPageWindow();

                prepare(_instance);

                if (_instance.WindowState == WindowState.Minimized)
                    _instance.WindowState = WindowState.Normal;

                if (!_instance.IsVisible) _instance.Show();
                _instance.Activate();
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"快捷小窗：打开失败 {ex.Message}");
            }
        }

        /// <summary>
        /// 导航到目标页。
        /// <paramref name="force"/> 为 false 时，若已在显示同类型页面则直接复用，
        /// 避免用户反复点「选择版本」把历史记录刷爆。
        /// </summary>
        private void NavigateTo(Func<System.Windows.Controls.Page> factory, string titleKey, bool force)
        {
            var target = factory();

            if (!force && HostFrame.Content?.GetType() == target.GetType())
                return;

            ClearJournal();

            // Title 走 SetResourceReference：语言切换时标题跟着变，而不是存死字符串
            SetResourceReference(Window.TitleProperty, titleKey);

            HostFrame.Navigate(target);
        }

        /// <summary>清空 Frame 的后退历史，保证 CanGoBack 反映的是「本窗内刚走过的页」。</summary>
        private void ClearJournal()
        {
            try
            {
                var svc = HostFrame.NavigationService;
                if (svc == null) return;

                // RemoveBackEntry 每次只弹一条；设上限防止实现差异导致死循环
                for (int i = 0; i < 32 && HostFrame.CanGoBack; i++)
                    svc.RemoveBackEntry();
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"快捷小窗：清理导航历史失败 {ex.Message}");
            }
        }

        private void HostFrame_Navigating(object sender, NavigatingCancelEventArgs e)
        {
            try
            {
                // 我们只用 Navigate(实例) 导航，Content 一定拿得到（NavigatingCancelEventArgs 无 TargetPageType）
                bool toHome = e.Content is BCL.Page.HomePage;

                if (!toHome) return;

                // 拦掉「返回主页」——小窗接不住 HomePage。语义改成关窗。
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(Close));
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"快捷小窗：导航拦截失败 {ex.Message}");
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            // WPF 窗口 Close 之后不能再 Show —— 不清引用下次会拿到一个已死的窗口
            if (ReferenceEquals(_instance, this)) _instance = null;
            base.OnClosed(e);
        }
    }
}
