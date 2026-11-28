using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace BCL
{
    public partial class MainWindow : Window
    {
        private bool _isClosingAnimRunning;

        // ★ 右下角浮动下载面板：250ms 轮询下载中心（与 DownloadManagerPage 同节奏）
        private DispatcherTimer? _dlFloatTimer;
        private bool _dlFloatShown;

        private readonly Dictionary<string, System.Windows.Controls.Page> _pageCache
            = new(System.StringComparer.OrdinalIgnoreCase);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern IntPtr LoadIcon(IntPtr hInstance, ushort lpIconName);

        // ★ SetClassLongPtr 只在 64 位 user32.dll 有裸导出；32 位下它是 win32 宏、
        //   映射到 SetClassLong —— x86 单文件发布时 DllImport 找不到入口点，
        //   窗口一 Loaded 就崩（"Unable to find an entry point named 'SetClassLongPtr'"）。
        //   HICON 是句柄（值域在 32 位内），SetClassLong 的 LONG 参数无截断风险，
        //   且 SetClassLongA/W 在 32/64 位 user32 都导出 —— 统一用它，双架构通吃。
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern int SetClassLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private const uint WM_SETICON = 0x0080;
        private const int GCLP_HICON = -14;
        private const int ICON_SMALL = 0;
        private const ushort IDI_APP_ICON = 32512;

        public MainWindow()
        {
            InitializeComponent();

            // ★ 窗口大小限制：最小 700x480（XAML MinWidth/MinHeight），最大不超过屏幕工作区
            //   （按当前屏幕动态计算，高分屏/小屏都自适应；极端小屏下保底不小于最小值）。
            var wa = SystemParameters.WorkArea;
            MaxWidth = Math.Max(wa.Width, MinWidth);
            MaxHeight = Math.Max(wa.Height, MinHeight);

            BclLogger.Log("主窗口已加载");

            UpdateUserUI();

            LanguageManager.Changed += OnLanguageChanged;

            DialogBtnOk.Click += (s, e) =>
            {
                DialogOverlay.Visibility = Visibility.Collapsed;
            };

            BtnMin.Click += BtnMin_Click;
            BtnClose.Click += BtnClose_Click;

            BCL.Page.SettingsPage.PersonalizeChanged += OnPersonalizeChanged;

            this.Loaded += (s, e) =>
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                IntPtr hwnd = helper.Handle;
                IntPtr hInstance = GetModuleHandle(null);
                IntPtr iconHandle = LoadIcon(hInstance, IDI_APP_ICON);

                if (iconHandle != IntPtr.Zero)
                {
                    SetClassLong(hwnd, GCLP_HICON, (int)iconHandle);
                    SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, iconHandle);
                }

                if (Resources["WindowOpenAnim"] is Storyboard openSb)
                    openSb.Begin();

                BCL.Page.SettingsPage.ApplyBackground(RootGrid);

                if (ContentFrame != null && ContentFrame.Content == null)
                {
                    MainTab_Checked(TabHome, new RoutedEventArgs());
                }

                // ★ 首帧渲染完成后，趁空闲预热其余标签页（逐个排队，建完一个让回空闲队列）：
                //   页面缓存机制不变，只是把"第一次点过去才现建"的成本提前摊掉，
                //   避免首次切换设置/下载/更多时的明显卡顿。
                Dispatcher.BeginInvoke(new Action(WarmNextPage), DispatcherPriority.ApplicationIdle);
            };

            // ★ 浮动下载面板 + 任务栏进度轮询
            _dlFloatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _dlFloatTimer.Tick += (_, _) => UpdateDownloadFloat();
            _dlFloatTimer.Start();
        }

        // =====================================================
        // ★ 空闲预热页面队列（与 MainTab_Checked 共用 _pageCache，键重复直接跳过）
        // =====================================================
        private readonly Queue<string> _warmupQueue = new(new[]
        {
            "page/SettingsPage.xaml",
            "page/DownloadPage.xaml",
            "page/MorePage.xaml",
            "page/TerracottaSelectPage.xaml"
        });

        private void WarmNextPage()
        {
            try
            {
                while (_warmupQueue.Count > 0)
                {
                    string src = _warmupQueue.Dequeue();
                    if (_pageCache.ContainsKey(src)) continue;

                    var page = CreatePage(src);
                    if (page == null) continue;

                    _pageCache[src] = page;
                    BclLogger.Log($"主窗口：空闲预热页面 {src}");

                    // 建完一个就让回空闲队列，用户输入优先，避免连续构建的长卡顿
                    Dispatcher.BeginInvoke(new Action(WarmNextPage), DispatcherPriority.ApplicationIdle);
                    return;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"预热页面失败：{ex.Message}");
            }
        }

        // =====================================================
        // ★ 右下角浮动下载面板：有任务滑入 / 全部结束滑出（点击打开下载管理页）
        //   ★ 进度只留在「下载管理」页：任务栏进度、进度环、角标已全部去掉，
        //     这里只保留 ⬇ 入口，不再在别处显示任何进度。
        // =====================================================
        /// <summary>
        /// 每 250ms 轮询下载中心：有任务时滑入 ⬇ 入口，全部结束后滑出；
        /// 面板显隐只在「有任务 ↔ 无任务」跳变时播动画。
        /// 同时驱动：右下角进度环 + 角标 + 任务栏图标进度条。
        /// </summary>
        private void UpdateDownloadFloat()
        {
            try
            {
                var active = BclLauncher_Core.DownloadCenter.Tasks
                    .Where(t => t.Status is BclLauncher_Core.DownloadStatus.Waiting or BclLauncher_Core.DownloadStatus.Running)
                    .ToList();
                bool any = active.Count > 0;

                // ---- 面板显隐（仅状态跳变时动画） ----
                if (any && !_dlFloatShown) ShowDownloadFloat();
                else if (!any && _dlFloatShown) HideDownloadFloat();

                // ---- 进度：右下角进度环 + 角标 + 任务栏图标进度条 ----
                if (any)
                {
                    double sum = 0;
                    foreach (var t in active) sum += t.Percent;
                    double avg = Math.Min(100, sum / active.Count);

                    if (DownloadFloatRing != null)
                        DownloadFloatRing.StrokeDashArray = new System.Windows.Media.DoubleCollection
                        {
                            avg / 100.0 * 1000, 1000
                        };

                    if (DownloadFloatBadge != null)
                    {
                        DownloadFloatBadge.Visibility = Visibility.Visible;
                        DownloadFloatCount.Text = active.Count == 1
                            ? ((int)Math.Round(avg)) + "%"
                            : active.Count.ToString();
                    }

                    var tbi = TaskbarItemInfo;
                    if (tbi != null)
                    {
                        tbi.ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal;
                        tbi.ProgressValue = avg / 100.0;
                    }
                }
                else
                {
                    if (DownloadFloatRing != null)
                        DownloadFloatRing.StrokeDashArray = new System.Windows.Media.DoubleCollection { 0, 1000 };
                    if (DownloadFloatBadge != null)
                        DownloadFloatBadge.Visibility = Visibility.Collapsed;

                    var tbi = TaskbarItemInfo;
                    if (tbi != null)
                    {
                        tbi.ProgressState = System.Windows.Shell.TaskbarItemProgressState.None;
                        tbi.ProgressValue = 0;
                    }
                }
            }
            catch { }
        }

        private void ShowDownloadFloat()
        {
            _dlFloatShown = true;
            if (DownloadFloatPanel == null || DownloadFloatShift == null) return;

            DownloadFloatPanel.Visibility = Visibility.Visible;

            // ★ 直连 BeginAnimation（不要用 Storyboard.SetTarget：对 Transform 这类
            //   非 FrameworkElement 目标不可靠，实测滑入位移从未生效，圆形按钮沉出窗口）。
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
            {
                FillBehavior = FillBehavior.HoldEnd
            };
            DownloadFloatPanel.BeginAnimation(OpacityProperty, fade);

            var slide = new DoubleAnimation(64, 0, TimeSpan.FromMilliseconds(240))
            {
                FillBehavior = FillBehavior.HoldEnd
            };
            DownloadFloatShift.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private void HideDownloadFloat()
        {
            _dlFloatShown = false;
            if (DownloadFloatPanel == null || DownloadFloatShift == null) return;

            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(240))
            {
                FillBehavior = FillBehavior.HoldEnd
            };
            DownloadFloatPanel.BeginAnimation(OpacityProperty, fade);

            var slide = new DoubleAnimation(0, 64, TimeSpan.FromMilliseconds(240))
            {
                FillBehavior = FillBehavior.HoldEnd
            };
            slide.Completed += (_, _) =>
            {
                // 动画期间又来新任务则保持显示，不强行收起
                if (!_dlFloatShown) DownloadFloatPanel.Visibility = Visibility.Collapsed;
            };
            DownloadFloatShift.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        /// <summary>点击右下角圆形下载按钮 → 打开下载管理页。</summary>
        private void DownloadFloatPanel_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                // 先确保下载 Tab 是当前页，再把内容框导航到下载管理页
                if (TabDownload != null && TabDownload.IsChecked != true)
                    MainTab_Checked(TabDownload, new RoutedEventArgs());

                ContentFrame?.Navigate(new DownloadManagerPage());
            }
            catch (System.Exception ex)
            {
                BclLogger.Warn($"打开下载管理失败：{ex.Message}");
            }
        }

        // =====================================================
        // ★ 标签切换：走缓存 + 页面过渡动画
        // =====================================================
        private void MainTab_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is not RadioButton rb) return;
            if (rb.Tag is not string src) return;
            if (ContentFrame == null) return;

            try
            {
                // ★ 联机切页就断的根因修复：切回联机标签时，若房间页（房主/房客）
                //   还登记着（会话进行中 / 用户只是切去看别的页），优先恢复房间页，
                //   而不是缓存的选择页 —— 旧实现会把房间页顶掉（Unloaded 清订阅、
                //   页面实例丢弃），用户以为掉线后重新点「创建房间」会触发
                //   /state/ide 把进行中的房间直接复位，这才是真正的断线。
                if (string.Equals(src, "page/TerracottaSelectPage.xaml",
                        System.StringComparison.OrdinalIgnoreCase)
                    && BCL.Multiplayer.TerracottaService.ActiveRoomPage is { } roomPage)
                {
                    if (!ReferenceEquals(ContentFrame.Content, roomPage))
                    {
                        ContentFrame.Content = roomPage;   // Loaded 里重挂订阅+恢复状态
                        Dispatcher.BeginInvoke(new Action(BCL.Page.SettingsPage.RefreshGlassAll),
                            DispatcherPriority.Loaded);
                    }
                    return;
                }

                if (!_pageCache.TryGetValue(src, out var page))
                {
                    page = CreatePage(src);
                    if (page == null) return;
                    _pageCache[src] = page;
                    BclLogger.Log($"主窗口：缓存新页面 {src}");
                }

                if (ReferenceEquals(ContentFrame.Content, page)) return;

                // 过渡动画由 AnimatedFrame.OnContentChanged 统一接管
                // （原来这里手动调 PlayPageTransition，与其它切换路径风格不一致）
                ContentFrame.Content = page;

                // ★ 页面切换后刷新全窗口毛玻璃（下载页/更多页/联机页等卡片也用 UseGlass 标记）
                Dispatcher.BeginInvoke(new Action(BCL.Page.SettingsPage.RefreshGlassAll),
                    DispatcherPriority.Loaded);

                // ★ 页面渲染完成后做一次字体统一：页面里 HandyControl 的 ComboBox 等
                //   模板内部写死了系统字体，不在 Window 的继承链上，会露成微软雅黑。
                var pageRoot = page as DependencyObject;
                Dispatcher.BeginInvoke(new Action(() => BclLauncher_Core.FontFixer.Apply(pageRoot, src)),
                    DispatcherPriority.Loaded);
            }
            catch (System.Exception ex)
            {
                BclLogger.Warn($"切换页面失败：{src} - {ex.Message}");
            }
        }

        // =====================================================
        // ★ 桌面悬浮球快捷入口：先切回主页，再转给主页执行
        // =====================================================
        /// <summary>
        /// 由 FloatingBallWindow 调用。
        ///
        /// 悬浮球的「选择版本」「版本设置」已经改走独立小窗（<c>QuickPageWindow</c>），
        /// 不再经过这里 —— 这条路径现在只剩「启动游戏」一个动作。
        /// 目标方法在 HomePage 内部是私有的，这里统一走主页的公开转发方法。
        /// </summary>
        public void QuickAction(string action)
        {
            try
            {
                if (ContentFrame == null) return;

                // 1. 确保主页是当前页（复用标签切换：走 _pageCache + 过渡动画）
                if (TabHome != null && TabHome.IsChecked != true)
                    MainTab_Checked(TabHome, new RoutedEventArgs());

                // 2. 转发给主页
                if (ContentFrame.Content is BCL.Page.HomePage hp)
                {
                    switch (action)
                    {
                        case "launch": hp.QuickLaunchGame(); break;
                        default: BclLogger.Warn($"悬浮球：未知动作 {action}"); break;
                    }
                }
                else
                {
                    BclLogger.Warn(
                        $"悬浮球：当前页 {ContentFrame.Content?.GetType().Name ?? "(null)"} 不是主页，忽略动作 {action}");
                }
            }
            catch (System.Exception ex)
            {
                BclLogger.Error($"悬浮球快捷操作失败：{ex.Message}");
            }
        }

        private System.Windows.Controls.Page? CreatePage(string src)
        {
            string? typeName = src.ToLowerInvariant() switch
            {
                "page/homepage.xaml" => "HomePage",
                "page/downloadpage.xaml" => "DownloadPage",
                "page/terracottaselectpage.xaml" => "TerracottaSelectPage",
                "page/settingspage.xaml" => "SettingsPage",
                "page/morepage.xaml" => "MorePage",
                _ => null
            };

            if (typeName == null)
            {
                BclLogger.Warn($"主窗口：未知页面路径 {src}");
                return null;
            }

            var asm = typeof(MainWindow).Assembly;

            System.Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).Cast<System.Type>().ToArray();
            }

            var type = types.FirstOrDefault(t =>
                t.Name == typeName
                && typeof(System.Windows.Controls.Page).IsAssignableFrom(t)
                && !t.IsAbstract);

            if (type == null)
            {
                BclLogger.Warn($"主窗口：找不到页面类型 {typeName}");
                return null;
            }

            try
            {
                return (System.Windows.Controls.Page?)System.Activator.CreateInstance(type);
            }
            catch (System.Exception ex)
            {
                // Activator 包的异常只有外层（"target of an invocation"），真凶在 InnerException —— 必须记全
                var inner = ex.InnerException ?? ex;
                BclLogger.Warn($"主窗口：创建 {typeName} 失败 - {inner.GetType().Name}: {inner.Message}\n{inner.StackTrace}");
                return null;
            }
        }

        private void OnLanguageChanged()
        {
            Dispatcher.Invoke(UpdateUserUI);
        }

        private void OnPersonalizeChanged()
        {
            Dispatcher.Invoke(() =>
            {
                BCL.Page.SettingsPage.ApplyBackground(RootGrid);
            });
        }

        protected override void OnClosed(System.EventArgs e)
        {
            BCL.Page.SettingsPage.PersonalizeChanged -= OnPersonalizeChanged;
            LanguageManager.Changed -= OnLanguageChanged;
            _pageCache.Clear();
            base.OnClosed(e);
        }

        private void BtnMin_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            if (_isClosingAnimRunning) return;
            _isClosingAnimRunning = true;

            BclLogger.Log("关闭启动器");

            if (Resources["WindowCloseAnim"] is Storyboard closeSb)
            {
                closeSb.Completed += (o, args) => Close();
                closeSb.Begin();
            }
            else
            {
                Close();
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isClosingAnimRunning)
            {
                e.Cancel = true;
                BtnClose_Click(null, null);
            }
        }

        public void ShowDialog(string title, string msg)
        {
            DialogTitle.Text = title;
            DialogMessage.Text = msg;

            if (DialogPanel.RenderTransform is ScaleTransform st)
            {
                st.ScaleX = 0.92;
                st.ScaleY = 0.92;
            }
            DialogPanel.Opacity = 0;
            DialogOverlay.Visibility = Visibility.Visible;

            var dur = System.TimeSpan.FromMilliseconds(250);
            DialogPanel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur));
            if (DialogPanel.RenderTransform is ScaleTransform scaleT)
            {
                scaleT.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1.0, dur));
                scaleT.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, dur));
            }
        }

        private void TitleBarDrag_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;

            if (e.OriginalSource is DependencyObject depObj)
            {
                var element = depObj;
                while (element != null)
                {
                    if (element is Button
                        || element is RadioButton
                        || element is TextBox
                        || element is PasswordBox
                        || element is ComboBox
                        || element is CheckBox
                        || element is Slider)
                    {
                        return;
                    }

                    element = NextParent(element);
                }
            }

            DragMove();
        }

        /// <summary>
        /// 向上找父元素。标题栏里的文字是 TextBlock 内的 Run（TextElement），
        /// 它不在 Visual 树里，直接 VisualTreeHelper.GetParent 会抛
        /// "System.Windows.Documents.Run 不是 Visual 或 Visual3D"（实测踩到）。
        /// </summary>
        private static DependencyObject? NextParent(DependencyObject d)
        {
            if (d is System.Windows.Media.Visual || d is System.Windows.Media.Media3D.Visual3D)
                return System.Windows.Media.VisualTreeHelper.GetParent(d);

            if (d is System.Windows.ContentElement ce)
            {
                var p = System.Windows.ContentOperations.GetParent(ce);
                if (p != null) return p;
            }

            return System.Windows.LogicalTreeHelper.GetParent(d);
        }

        /// <summary>公开入口：刷新右上角账户名/头像（.lg 导入等外部流程用）。</summary>
        public void RefreshUserUI() => UpdateUserUI();

        private void UpdateUserUI()
        {
            var acc = AccountManager.CurrentAccount;
            if (acc != null)
            {
                UserNameText.Text = acc.Name;

                // ★ 头像必须经 AvatarHelper：Authenticator 登录成功后往 AvatarUrl 写的是
                //   **整张皮肤 URL**，直接贴上 = 右上角一张皮肤大图（用户实测反馈两次）。
                //   先用 7 天内的本地裁头缓存秒出图，再后台解析兜底（无缓存/过期时）。
                string? cached = BclLauncher_Core.AvatarHelper.TryGetCachedAvatar(acc);
                if (!string.IsNullOrEmpty(cached))
                    SetUserAvatar(cached);

                ApplyResolvedAvatarAsync(acc);
            }
            else
            {
                UserNameText.Text = Application.Current.TryFindResource("UserNotLoggedIn") as string ?? "未登录";
                UserAvatar.Source = null;
            }
        }

        /// <summary>后台解析头像并刷新右上角；解析期间账户被切走则丢弃（避免串头像）。</summary>
        private async void ApplyResolvedAvatarAsync(AccountData acc)
        {
            try
            {
                string resolved = await BclLauncher_Core.AvatarHelper.ResolveAvatarUrlAsync(acc);
                if (string.IsNullOrEmpty(resolved)) return;

                var cur = AccountManager.CurrentAccount;
                if (cur == null || !string.Equals(cur.UUID, acc.UUID, StringComparison.Ordinal)) return;

                SetUserAvatar(resolved);
            }
            catch { }
        }

        /// <summary>按本地路径或 URL 加载右上角头像（解码失败置空，不让旧图残留）。</summary>
        private void SetUserAvatar(string pathOrUrl)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new System.Uri(pathOrUrl, System.UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                UserAvatar.Source = bmp;
            }
            catch { UserAvatar.Source = null; }
        }

        private void UserButton_Click(object sender, RoutedEventArgs e)
        {
            ShowUserMenu();
        }

        // =====================================================
        // ★ 右上角账户菜单（点击「未登录」/账户名弹出）
        //   · 没有账户：直接列出四个账户类型 → 点击进入对应创建流程
        //   · 已有账户：列出全部账户（点击即切换，✓ 为当前）+ 分隔线
        //     +「新建账户」（子菜单展开四类型）+「账户管理」（删除/导入等完整功能）
        // =====================================================
        private static readonly (string Type, string Key)[] AccountTypeChoices =
        {
            ("offline",   "AccountTypeOffline"),
            ("microsoft", "AccountTypeMicrosoft"),
            ("nide8",     "AccountTypeNide8"),
            ("yggdrasil", "AccountTypeYggdrasil"),
        };

        private static string L(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        private static string AccountTypeLabel(string? type) => type switch
        {
            "offline"   => L("AccountTypeOffline",   "离线账户"),
            "microsoft" => L("AccountTypeMicrosoft", "微软账户"),
            "nide8"     => L("AccountTypeNide8",     "统一通行证"),
            "yggdrasil" => L("AccountTypeYggdrasil", "外置登录"),
            _           => type ?? ""
        };

        /// <summary>菜单项头像后台解析：完成后原地刷新该 AvatarImage（菜单已关则控件未加载，赋值无副作用）。</summary>
        private void StartMenuAvatarResolve(BCL.Controls.AvatarImage img, AccountData acc)
        {
            var dispatcher = Dispatcher;
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    string resolved = await BclLauncher_Core.AvatarHelper.ResolveAvatarUrlAsync(acc);
                    if (string.IsNullOrEmpty(resolved)) return;
                    dispatcher.Invoke(() => img.Source = resolved);
                }
                catch { }
            });
        }

        private void ShowUserMenu()
        {
            try
            {
                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                string? currentUuid = AccountManager.CurrentAccount?.UUID;

                // ★ 菜单是独立弹层（不在 Window 可视树里），不会继承窗口字体，
                //   必须显式挂 AppFont，否则整个账户菜单掉回系统默认字体（"有的地方没引用字体"）。
                var menu = new ContextMenu { MinWidth = 230 };
                menu.SetResourceReference(Control.FontFamilyProperty, "AppFont");

                if (accounts.Count > 0)
                {
                    foreach (var acc in accounts)
                    {
                        bool isCurrent = acc.UUID == currentUuid;

                        // ★ 头像：先用本地裁头缓存（7 天内秒出），没有则后台解析完成后原地刷新。
                        //   旧代码 Source = acc.AvatarUrl —— Authenticator 写的是整张皮肤 URL，
                        //   菜单里每项都被贴成一张皮肤大图（用户实测："选择账户的头像获取还是错的"）。
                        var avatarCtrl = new AvatarImage
                        {
                            Size = 20,
                            Square = true,   // 方形像素头像：圆形裁剪会把 Minecraft 头部四角切掉
                            Margin = new Thickness(0, 0, 8, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        string? cachedAvatar = BclLauncher_Core.AvatarHelper.TryGetCachedAvatar(acc);
                        if (!string.IsNullOrEmpty(cachedAvatar))
                            avatarCtrl.Source = cachedAvatar;
                        else
                            StartMenuAvatarResolve(avatarCtrl, acc);

                        // 头像 + 名称 + 类型（+ 当前账户打 ✓）
                        var header = new StackPanel { Orientation = Orientation.Horizontal };
                        header.Children.Add(avatarCtrl);
                        header.Children.Add(new TextBlock
                        {
                            Text = acc.Name,
                            FontSize = 13,
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        header.Children.Add(new TextBlock
                        {
                            Text = $"  ·  {AccountTypeLabel(acc.Type)}",
                            FontSize = 12,
                            Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        if (isCurrent)
                        {
                            header.Children.Add(new TextBlock
                            {
                                Text = "  ✓",
                                FontSize = 13,
                                FontWeight = FontWeights.Bold,
                                Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2)),
                                VerticalAlignment = VerticalAlignment.Center
                            });
                        }

                        var mi = new MenuItem { Header = header, MinWidth = 210 };
                        if (!string.IsNullOrWhiteSpace(acc.Email))
                            mi.ToolTip = acc.Email;
                        var captured = acc;
                        mi.Click += (_, _) => SelectAccountFromMenu(captured);
                        menu.Items.Add(mi);
                    }

                    menu.Items.Add(new Separator());

                    var newMenu = new MenuItem { Header = L("AccNewAccount", "新建账户") };
                    AddAccountTypeItems(newMenu);
                    menu.Items.Add(newMenu);

                    // ★ 删除账户：主体语义 = 删除"当前选择的账户"（用户反馈：
                    //   "删除账户的意思是当前选择的账户删除"）。
                    //   当前账户给一步直达的确认删除；其余账户收进"删除其他账户"子菜单，
                    //   不再像旧版那样把所有账户平铺在"删除账户"子菜单里让人分不清删的是谁。
                    var curAcc = accounts.FirstOrDefault(a => a.UUID == currentUuid);
                    if (curAcc != null)
                    {
                        var delCur = new MenuItem
                        {
                            // ★ 防御：账户名为空时显示占位；下划线 _ 在 WPF 菜单里是助记符标记会被吞，
                            //   必须双写 __ 才能在菜单里显示单个 _（如 MC_Qingqing）
                            Header = string.Format(
                                L("AccMenuDeleteCurrent", "删除当前账户（{0}）"),
                                string.IsNullOrWhiteSpace(curAcc.Name)
                                    ? L("AccUnnamed", "未命名账户")
                                    : curAcc.Name).Replace("_", "__")
                        };
                        var capturedCur = curAcc;
                        delCur.Click += (_, _) => DeleteAccountFromMenu(capturedCur);
                        menu.Items.Add(delCur);
                    }

                    var otherAccs = accounts.Where(a => a.UUID != currentUuid).ToList();
                    if (otherAccs.Count > 0)
                    {
                        var delMenu = new MenuItem { Header = L("AccMenuDeleteOthers", "删除其他账户") };
                        foreach (var acc in otherAccs)
                        {
                            var dmi = new MenuItem
                            {
                                // ★ 同上：下划线双写转义，避免账户名里的 _ 被 WPF 菜单吞掉
                                Header = (string.IsNullOrWhiteSpace(acc.Name)
                                    ? L("AccUnnamed", "未命名账户")
                                    : acc.Name).Replace("_", "__")
                            };
                            var captured = acc;
                            dmi.Click += (_, _) => DeleteAccountFromMenu(captured);
                            delMenu.Items.Add(dmi);
                        }
                        menu.Items.Add(delMenu);
                    }

                    menu.Items.Add(new Separator());

                    var importItem = new MenuItem { Header = L("AccMenuImport", "导入账户") };
                    importItem.Click += (_, _) => ImportAccountsFromMenu();
                    menu.Items.Add(importItem);

                    var exportItem = new MenuItem { Header = L("AccMenuExport", "导出账户") };
                    exportItem.Click += (_, _) => ExportAccountsFromMenu();
                    menu.Items.Add(exportItem);
                }
                else
                {
                    // 没有任何账户：第一层就是四个账户类型
                    AddAccountTypeItems(menu: null, target: menu);

                    // 没账户也能从文件导入
                    menu.Items.Add(new Separator());
                    var importOnly = new MenuItem { Header = L("AccMenuImport", "导入账户") };
                    importOnly.Click += (_, _) => ImportAccountsFromMenu();
                    menu.Items.Add(importOnly);
                }

                menu.PlacementTarget = UserButtonBorder;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：打开失败 {ex.Message}");
            }
        }

        /// <summary>把四个账户类型加为菜单项（menu 为空时加到 target 顶层，否则加为子菜单）。</summary>
        private void AddAccountTypeItems(MenuItem? menu, ContextMenu? target = null)
        {
            foreach (var (type, key) in AccountTypeChoices)
            {
                var mi = new MenuItem { Header = L(key, type) };
                var captured = type;
                mi.Click += async (_, _) => await OpenAccountCreatorAsync(captured);

                if (menu != null) menu.Items.Add(mi);
                else target?.Items.Add(mi);
            }
        }

        /// <summary>切换当前账户：写入 LastUUID → 主页与顶栏同步刷新。</summary>
        private void SelectAccountFromMenu(AccountData acc)
        {
            try
            {
                AccountManager.CurrentAccount = acc;
                App.SaveLastUUID(acc.UUID);

                if (Application.Current.Properties["HomePage"] is HomePage hp)
                    hp.Dispatcher.Invoke(() => hp.AutoSelectAccount());

                UpdateUserUI();
                BclLogger.Log($"账户菜单：切换到 {acc.Name}（{AccountTypeLabel(acc.Type)}）");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：切换失败 {ex.Message}");
            }
        }

        /// <summary>删除账户：确认 → 从 accounts.lg 移除；删的是当前账户则自动切到剩余第一个。</summary>
        private void DeleteAccountFromMenu(AccountData acc)
        {
            try
            {
                var result = BCL.Controls.AppDialog.Show(
                    string.Format(L("AccDeleteConfirm", "确定删除账户 {0} 吗？\n删除后无法恢复。"), acc.Name),
                    L("AccMenuDelete", "删除账户"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (result != MessageBoxResult.OK) return;

                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                accounts.RemoveAll(a => a.UUID == acc.UUID);
                AccountFile.SaveToDefaultConfig(accounts);

                if (AccountManager.CurrentAccount?.UUID == acc.UUID)
                {
                    var next = accounts.FirstOrDefault();
                    if (next != null)
                    {
                        SelectAccountFromMenu(next);
                    }
                    else
                    {
                        // 一个不剩 → 回到未登录
                        AccountManager.CurrentAccount = null;
                        App.SaveLastUUID("");
                        if (Application.Current.Properties["HomePage"] is HomePage hp)
                            hp.Dispatcher.Invoke(() => hp.AutoSelectAccount());
                        UpdateUserUI();
                    }
                }

                BclLogger.Log($"账户菜单：删除账户 {acc.Name}（剩余 {accounts.Count} 个）");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：删除账户失败 {ex.Message}");
            }
        }

        /// <summary>导入账户（.lg）：合并进现有账户（UUID / 类型+名称 去重），不覆盖已有。</summary>
        private void ImportAccountsFromMenu()
        {
            try
            {
                var dlg = new OpenFileDialog
                {
                    Title = L("AccMenuImport", "导入账户"),
                    Filter = L("AccountMgrFileFilter", "启动器账户文件 (*.lg)|*.lg"),
                    DefaultExt = ".lg"
                };
                if (dlg.ShowDialog() != true) return;

                // LoadFromFile 自动兼容：旧版明文 .lg / 新版加密账户文件
                var imported = AccountFile.LoadFromFile(dlg.FileName);
                if (imported.Count == 0)
                {
                    BCL.Controls.AppDialog.Show(
                        L("AccImportEmpty", "账户文件为空或无法解析。"),
                        L("AccMenuImport", "导入账户"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var merged = AccountFile.LoadFromFile(App.DefaultConfigPath);
                int added = 0;
                foreach (var acc in imported)
                {
                    bool dup = merged.Any(a => a.UUID == acc.UUID)
                            || merged.Any(a => a.Type == acc.Type && a.Name == acc.Name);
                    if (dup) continue;
                    merged.Add(acc);
                    added++;
                }

                if (added == 0)
                {
                    BCL.Controls.AppDialog.Show(
                        L("AccImportNone", "没有新账户：文件中的账户都已存在。"),
                        L("AccMenuImport", "导入账户"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                AccountFile.SaveToDefaultConfig(merged);

                if (AccountManager.CurrentAccount == null)
                {
                    var first = merged.FirstOrDefault();
                    if (first != null) SelectAccountFromMenu(first);
                }
                else
                {
                    UpdateUserUI();
                    if (Application.Current.Properties["HomePage"] is HomePage hp)
                        hp.Dispatcher.Invoke(() => hp.AutoSelectAccount());
                }

                BclLogger.Log($"账户菜单：导入 +{added} 个（文件 {imported.Count} 个，现有 {merged.Count} 个）");
                BCL.Controls.AppDialog.Show(
                    L("AccountMgrImportOk", "导入成功！"),
                    L("AccMenuImport", "导入账户"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：导入账户失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(
                    string.Format(L("AccountMgrImportFail", "导入失败：{0}"), ex.Message),
                    L("AccMenuImport", "导入账户"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>导出账户为 .lg（明文外壳 + 字段级密文；密文绑定本机本用户）。</summary>
        private void ExportAccountsFromMenu()
        {
            try
            {
                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                if (accounts.Count == 0)
                {
                    BCL.Controls.AppDialog.Show(
                        L("AccExportEmpty", "没有可导出的账户。"),
                        L("AccMenuExport", "导出账户"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var dlg = new SaveFileDialog
                {
                    Title = L("AccMenuExport", "导出账户"),
                    Filter = L("AccountMgrFileFilter", "启动器账户文件 (*.lg)|*.lg"),
                    DefaultExt = ".lg",
                    FileName = "accounts.lg"
                };
                if (dlg.ShowDialog() != true) return;

                AccountFile.ExportToFile(accounts, dlg.FileName);
                BclLogger.Log($"账户菜单：导出 {accounts.Count} 个账户到 {dlg.FileName}");
                BCL.Controls.AppDialog.Show(
                    L("AccountMgrExportOk", "导出成功！"),
                    L("AccMenuExport", "导出账户"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：导出账户失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(
                    string.Format(L("AccountMgrExportFail", "导出失败：{0}"), ex.Message),
                    L("AccMenuExport", "导出账户"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 新建账户：直达对应创建对话框（不再经过账户管理窗口）。
        /// 窗口关闭后：若期间新建了账户、且用户没有手动选别的，自动切换到新账户。
        /// </summary>
        private async Task OpenAccountCreatorAsync(string type)
        {
            try
            {
                var beforeUuids = new HashSet<string>(
                    AccountFile.LoadFromFile(App.DefaultConfigPath).Select(a => a.UUID));
                string? beforeCurrent = AccountManager.CurrentAccount?.UUID;

                switch (type)
                {
                    case "microsoft": await AccountCreator.CreateMicrosoftAsync(this); break;
                    case "nide8":     await AccountCreator.CreateNide8Async(this); break;
                    case "yggdrasil": await AccountCreator.CreateYggdrasilAsync(this); break;
                    default:          await AccountCreator.CreateOfflineAsync(this); break;
                }

                // 新建了账户且当前账户没被用户手动换过 → 自动选中它
                var after = AccountFile.LoadFromFile(App.DefaultConfigPath);
                var newAcc = after.FirstOrDefault(a => !beforeUuids.Contains(a.UUID));
                if (newAcc != null && AccountManager.CurrentAccount?.UUID == beforeCurrent)
                    SelectAccountFromMenu(newAcc);
                else
                    UpdateUserUI();
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户菜单：打开创建流程失败 {ex.Message}");
            }
        }
    }

    public static class AccountManager
    {
        public static AccountData CurrentAccount { get; set; }
    }

    // =====================================================
    // ★ AccountData 实现 INotifyPropertyChanged
    //   让 AvatarUrl 异步更新后 UI 自动刷新
    // =====================================================
    public class AccountData : INotifyPropertyChanged
    {
        public string Type { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string UUID { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }

        private string _avatarUrl = "";
        public string AvatarUrl
        {
            get => _avatarUrl;
            set
            {
                if (_avatarUrl != value)
                {
                    _avatarUrl = value ?? "";
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarUrl)));
                }
            }
        }

        public string SkinModel { get; set; }

        /// <summary>玩家皮肤（整张）地址。头像由 AvatarHelper 从这里裁出头部，AvatarUrl 只作兼容保留。</summary>
        public string SkinUrl { get; set; }

        public string ClientToken { get; set; }
        public string UserServerId { get; set; }
        public string AuthUrl { get; set; }
        public string Password { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}