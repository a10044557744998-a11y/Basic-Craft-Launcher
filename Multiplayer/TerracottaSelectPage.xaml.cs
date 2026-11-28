using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Multiplayer
{
    public partial class TerracottaSelectPage : WpfPage
    {
        private const double ProgressBarWidth = 300.0;

        private DispatcherTimer? _uiTimer;
        private bool _isUnloaded;
        private bool _glassHookAttached;

        private static string L(string key, string fallback)
            => Application.Current.TryFindResource(key) as string ?? fallback;

        public TerracottaSelectPage()
        {
            InitializeComponent();
            Loaded += OnPageLoaded;
            Unloaded += OnPageUnloaded;
            SizeChanged += (s, e) => RefreshGlass();
            LayoutUpdated += OnLayoutUpdated;
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            _isUnloaded = false;
            BclLogger.Log("联机选择页：已加载");

            RefreshAvailability();

            // ★ 预热陶瓦：已安装就后台拉起 terracotta.exe（server mode，无窗口），
            //   这样点「创建房间 / 加入房间」时不用再等进程启动。
            //   未安装时上面已切到下载面板，此时不启动。
            if (TerracottaDownloader.IsInstalled)
                _ = WarmUpTerracottaAsync();

            _uiTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _uiTimer.Tick += OnUiTimerTick;
            _uiTimer.Start();

            UpdateFromDownloaderState();

            BCL.Page.SettingsPage.PersonalizeChanged += OnPersonalizeChanged;
            Dispatcher.BeginInvoke(new Action(RefreshGlass),
                DispatcherPriority.Loaded);
        }

        /// <summary>后台预热陶瓦；失败只记日志，不打断页面（进房间时会正常报错）。</summary>
        private async System.Threading.Tasks.Task WarmUpTerracottaAsync()
        {
            if (_isUnloaded) return;   // 已经切走了就别启进程

            try
            {
                var svc = TerracottaService.GetInstance(TerracottaDownloader.TerracottaExePath);
                if (await svc.WarmUpAsync().ConfigureAwait(false))
                    BclLogger.Log("联机选择页：陶瓦已在后台就绪");
                else
                    BclLogger.Warn("联机选择页：陶瓦预热失败（进房间时会再报具体原因）");
            }
            catch (System.Exception ex)
            {
                BclLogger.Warn($"联机选择页：预热失败 {ex.Message}");
            }
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            _isUnloaded = true;

            if (_uiTimer != null)
            {
                _uiTimer.Stop();
                _uiTimer.Tick -= OnUiTimerTick;
                _uiTimer = null;
            }

            BCL.Page.SettingsPage.PersonalizeChanged -= OnPersonalizeChanged;
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            if (!_glassHookAttached) return;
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

        private void RefreshGlass()
        {
            try
            {
                foreach (var border in FindVisualChildren<Border>(this))
                {
                    if (border.ActualWidth <= 20 || border.ActualHeight <= 20) continue;

                    if (border.Background is SolidColorBrush scb &&
                        scb.Color.A == 255 &&
                        scb.Color.R >= 240 &&
                        scb.Color.G >= 240 &&
                        scb.Color.B >= 240)
                    {
                        BCL.Page.SettingsPage.ApplyGlassToBorder(border);
                    }
                    // ★ 修复残留：玻璃已关闭但卡片仍带模糊背景（DrawingBrush）→ 强制恢复面板色
                    else if (border.Background is DrawingBrush && !BCL.Page.SettingsPage.IsGlassReady)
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

        // =====================================================
        // ================== 原有逻辑 =========================
        // =====================================================
        private void OnUiTimerTick(object? sender, EventArgs e)
        {
            UpdateFromDownloaderState();
        }

        private bool CanTouchUi()
        {
            if (_isUnloaded) return false;
            if (Dispatcher == null) return false;
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return false;
            try { if (Application.Current == null) return false; } catch { return false; }
            return true;
        }

        private void UpdateFromDownloaderState()
        {
            if (!CanTouchUi()) return;
            try
            {
                TbGithubTip.Visibility = TerracottaDownloader.IsDownloading
                    ? Visibility.Visible : Visibility.Collapsed;

                RefreshAvailability();

                if (TerracottaDownloader.IsDownloading)
                {
                    PbDownload.Visibility = Visibility.Visible;
                    ApplyProgress(TerracottaDownloader.LastPercent, TerracottaDownloader.LastMessage);
                }
                else if (TerracottaDownloader.LastSuccess)
                {
                    PbDownload.Visibility = Visibility.Collapsed;
                }
                else if (TerracottaDownloader.HasLastState)
                {
                    PbDownload.Visibility = Visibility.Visible;
                    ApplyProgress(TerracottaDownloader.LastPercent, TerracottaDownloader.LastMessage);
                }
            }
            catch (Exception ex) { Debug.WriteLine($"[ui] 异常: {ex.Message}"); }
        }

        private void ApplyProgress(double pct, string msg)
        {
            if (!CanTouchUi()) return;
            try
            {
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                PbFill.Width = ProgressBarWidth * pct / 100.0;
                TbDownloadTip.Text = msg;
                TbDownloadTip.Foreground = Brushes.Gray;

                if (TerracottaDownloader.IsDownloading)
                {
                    BtnDownload.IsEnabled = false;
                    BtnDownload.Content = L("TsDownloading", "下载中...");
                }
                else
                {
                    BtnDownload.IsEnabled = true;
                    // ★ 未安装时这里只有一个含义：去下载。
                    //   原实现 success ? "下载" : "重新下载" 里 success 全部传 false，
                    //   导致首次点击就变成"重新下载"——用户根本没下过，无从"重新"。
                    BtnDownload.Content = L("TsDownload", "下载陶瓦联机");
                }
            }
            catch { }
        }

        private void RefreshAvailability()
        {
            if (!CanTouchUi()) return;
            try
            {
                bool installed = TerracottaDownloader.IsInstalled;
                PanelRoomSelect.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
                PanelDownload.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;

                if (installed)
                {
                    _glassHookAttached = true;
                    Dispatcher.BeginInvoke(new Action(RefreshGlass), DispatcherPriority.Loaded);
                }
            }
            catch { }
        }

        private void BtnDownload_Click(object sender, RoutedEventArgs e)
        {
            if (TerracottaDownloader.IsDownloading) return;
            BclLogger.Log("联机：点击下载陶瓦联机");
            TerracottaDownloader.Start();
            if (CanTouchUi())
            {
                PbDownload.Visibility = Visibility.Visible;
                ApplyProgress(0, L("TsConnecting", "正在连接下载服务器..."));
            }
        }

        private bool EnsureInstalled()
        {
            if (TerracottaDownloader.IsInstalled) return true;
            BclLogger.Warn("联机：陶瓦联机核心未安装");
            if (CanTouchUi())
            {
                RefreshAvailability();
                BCL.Controls.AppDialog.Show(
                    L("TsNotInstalled", "未检测到陶瓦联机核心，请先点击下载。"),
                    L("TsNotInstalledTitle", "请先下载"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return false;
        }

        private void BtnCreateRoom_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureInstalled()) return;
            BclLogger.Log("联机：进入创建房间页");
            var frame = PageTransitionHelper.FindParentFrame(this);
            if (frame != null)
                PageTransitionHelper.NavigateSlideRight(frame, new TerracottaHostPage());
        }

        private void BtnJoinRoom_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureInstalled()) return;
            BclLogger.Log("联机：进入加入房间页");
            var frame = PageTransitionHelper.FindParentFrame(this);
            if (frame != null)
                PageTransitionHelper.NavigateSlideRight(frame, new TerracottaGuestPage());
        }
    }
}