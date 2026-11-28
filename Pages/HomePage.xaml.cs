using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BCL.Page
{
    public partial class HomePage : System.Windows.Controls.Page
    {
        private static readonly HttpClient _http = CreateHttp();
        private DispatcherTimer? _watchdog;
        private string _lastLoadedUrl = "";
        private bool _webViewInitialized = false;
        private bool _webLoadingShown = false;
        private DispatcherTimer? _urlDebounceTimer;
        private bool _webViewInitializing = false;

        /// <summary>
        /// web 模式右侧按钮列宽：必须 ≥ 版本区实际占宽（Width 253 + 右 Margin 15 = 268）+ 余量。
        /// 原值 230 差 38px，版本区左缘伸进网页列，被 WebView2 的 HwndHost 层
        /// （HWND 永远盖在 WPF 元素之上）压住「选择版本」按钮左侧 —— 网页挡按钮。
        /// </summary>
        private const double ButtonColumnWidth = 272;

        private Microsoft.Web.WebView2.Core.CoreWebView2Environment? _sharedWebViewEnv;

        private static HttpClient CreateHttp()
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 };
            var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            c.DefaultRequestHeaders.Add("User-Agent", "curl/8.0");
            return c;
        }

        private static string L(string key, string fallback)
            => Application.Current.TryFindResource(key) as string ?? fallback;

        public HomePage()
        {
            InitializeComponent();

            Loaded += (s, e) =>
            {
                AutoSelectAccount();
                UpdateCurrentVersionText();
                ApplyHomeMode();
                PlayEnterAnimation();
            };

            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    AutoSelectAccount();
                    UpdateCurrentVersionText();
                    ApplyHomeMode();
                    PlayEnterAnimation();
                }
            };

            // ★ 订阅只在这里做一次。原先放在 Loaded 里、Unloaded 里退订，
            //   而页面实例被主窗口缓存复用（MainWindow._pageCache）——
            //   第二次 Loaded 不会再执行，退订就再也补不回来：
            //   「切到别的页 → 再点主页」时主页变成哑页（改背景/换语言全无反应）。
            //   页面对象与 Application 同生命周期，构造时订阅即可，OnClosed 由窗口统一断。
            SettingsPage.PersonalizeChanged += OnPersonalizeChanged;
            LanguageManager.Changed += OnLanguageChanged;

            Unloaded += (s, e) =>
            {
                _urlDebounceTimer?.Stop();
            };

            Application.Current.Properties["HomePage"] = this;
        }

        private async System.Threading.Tasks.Task<Microsoft.Web.WebView2.Core.CoreWebView2Environment>
            GetSharedWebView2EnvAsync()
        {
            if (_sharedWebViewEnv != null) return _sharedWebViewEnv;

            string udf = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "BasicCraftLauncher",
                "webview2");
            Directory.CreateDirectory(udf);

            _sharedWebViewEnv = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, udf);
            return _sharedWebViewEnv;
        }

        // =====================================================
        // ================== 原有逻辑 ==========================
        // =====================================================
        private void OnLanguageChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnLanguageChanged);
                return;
            }

            SetStartButtonText(L("HomeLaunchGame", "启动游戏"));
            AutoSelectAccount();
        }

        private void OnPersonalizeChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnPersonalizeChanged);
                return;
            }

            _urlDebounceTimer?.Stop();
            _urlDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(600)
            };
            _urlDebounceTimer.Tick += (s, e) =>
            {
                _urlDebounceTimer.Stop();
                _urlDebounceTimer = null;
                ApplyHomeMode();
            };
            _urlDebounceTimer.Start();
        }

        private void ApplyHomeMode()
        {
            try
            {
                string mode = SettingsPage.HomeMode ?? "default";

                switch (mode)
                {
                    case "blank":
                        if (HomeWebView != null) HomeWebView.Visibility = Visibility.Collapsed;
                        if (WebCardBorder != null) WebCardBorder.Visibility = Visibility.Collapsed;
                        if (WebButtonColumn != null) WebButtonColumn.Width = new GridLength(0);
                        if (RootGrid != null)
                        {
                            Grid.SetColumn(RootGrid, 0);
                            Grid.SetColumnSpan(RootGrid, 2);
                            RootGrid.Visibility = Visibility.Visible;
                        }
                        Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xFA, 0xFC));
                        break;

                    case "web":
                        if (WebButtonColumn != null)
                            WebButtonColumn.Width = new GridLength(ButtonColumnWidth);

                        if (WebCardBorder != null) WebCardBorder.Visibility = Visibility.Visible;
                        if (RootGrid != null)
                        {
                            // ★ 网页模式：网页占左侧大板块（Column 0），版本区移到右侧列（Column 1），
                            //   避免网页全屏铺开、与版本区叠压（WebView2 HWND 永远盖在 WPF 元素上）。
                            Grid.SetColumn(RootGrid, 1);
                            Grid.SetColumnSpan(RootGrid, 1);
                            RootGrid.Visibility = Visibility.Visible;
                        }

                        if (HomeWebView != null)
                        {
                            HomeWebView.Visibility = Visibility.Visible;
                            string url = SettingsPage.HomeWebUrl ?? "";

                            if (!string.IsNullOrWhiteSpace(url))
                            {
                                if (!url.StartsWith("http://") && !url.StartsWith("https://"))
                                    url = "https://" + url;

                                if (url != _lastLoadedUrl)
                                {
                                    _lastLoadedUrl = url;
                                    _ = NavigateWebViewAsync(url);
                                }
                            }
                        }
                        Background = Brushes.Transparent;
                        break;

                    default:
                        if (HomeWebView != null) HomeWebView.Visibility = Visibility.Collapsed;
                        if (WebCardBorder != null) WebCardBorder.Visibility = Visibility.Collapsed;
                        if (WebButtonColumn != null) WebButtonColumn.Width = new GridLength(0);
                        if (RootGrid != null)
                        {
                            Grid.SetColumn(RootGrid, 0);
                            Grid.SetColumnSpan(RootGrid, 2);
                            RootGrid.Visibility = Visibility.Visible;
                        }
                        Background = Brushes.Transparent;
                        break;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"主页：应用显示模式失败 {ex.Message}");
            }
        }

        private async Task NavigateWebViewAsync(string url)
        {
            try
            {
                if (HomeWebView == null) return;

                if (!_webViewInitialized)
                {
                    if (_webViewInitializing) return;
                    _webViewInitializing = true;

                    try
                    {
                        string udf = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            "BasicCraftLauncher",
                            "webview2");
                        Directory.CreateDirectory(udf);

                        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, udf);
                        await HomeWebView.EnsureCoreWebView2Async(env);

                        HomeWebView.NavigationStarting += (s, e) =>
                        {
                            Dispatcher.Invoke(() =>
                            {
                                try
                                {
                                    _webLoadingShown = true;
                                    LoadingLayer?.Show(L("HomeStatusWebLoading", "正在加载网页"), 0);
                                }
                                catch { }
                            });
                        };

                        HomeWebView.NavigationCompleted += (s, e) =>
                        {
                            Dispatcher.Invoke(() =>
                            {
                                try
                                {
                                    if (!_webLoadingShown) return;
                                    _webLoadingShown = false;
                                    LoadingLayer?.SetProgress(100);
                                    LoadingLayer?.SetText(e.IsSuccess
                                        ? L("HomeStatusWebLoaded", "加载完成")
                                        : L("HomeStatusWebFailed", "加载失败"));

                                    var timer = new DispatcherTimer
                                    {
                                        Interval = TimeSpan.FromMilliseconds(250)
                                    };
                                    timer.Tick += (ts, te) =>
                                    {
                                        timer.Stop();
                                        LoadingLayer?.Hide();
                                    };
                                    timer.Start();
                                }
                                catch { }
                            });
                        };

                        _webViewInitialized = true;
                        BclLogger.Log("主页：WebView2 初始化完成");
                    }
                    finally
                    {
                        _webViewInitializing = false;
                    }
                }

                if (!_webLoadingShown)
                {
                    _webLoadingShown = true;
                    LoadingLayer?.Show(L("HomeStatusWebLoading", "正在加载网页"), 0);
                }

                if (HomeWebView.Source?.ToString() != url)
                {
                    HomeWebView.Source = new Uri(url);
                    BclLogger.Log($"主页：WebView2 已导航到 {url}");
                }
            }
            catch (Exception ex)
            {
                _webLoadingShown = false;
                LoadingLayer?.Hide();
                BclLogger.Warn($"主页：WebView2 导航失败 {ex.Message}");
            }
        }

        private void PlayEnterAnimation()
        {
            if (RootGrid == null) return;
            if (RootGrid.Visibility != Visibility.Visible) return;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(260);

            var sx = new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(1.08, 1, dur) { EasingFunction = ease };
            var op = new DoubleAnimation(0, 1, dur) { EasingFunction = ease };

            RootGrid.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            RootGrid.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            RootGrid.BeginAnimation(OpacityProperty, op);
        }

        private void UpdateCurrentVersionText()
        {
            try
            {
                if (FindName("CurrentVersionText") is TextBlock tb)
                {
                    var v = BCL.Page.VersionSelectPage.GetLastVersion();
                    string shown = string.IsNullOrEmpty(v) ? "" : VersionMetaStore.GetDisplayName(v);
                    tb.Text = string.IsNullOrEmpty(v)
                        ? L("HomeCurrentVersionNone", "当前版本：未选择")
                        : $"{L("HomeCurrentVersion", "当前版本")}：{shown}";
                }
            }
            catch { }
        }

        private void BtnSelectVersion_Click(object sender, RoutedEventArgs e)
        {
            NavigateToVersionSelect();
        }

        /// <summary>
        /// 打开当前所选版本的版本设置页（侧边栏：游戏 / 设置 / 模组 / 资源包 / 光影 / 存档）。
        /// </summary>
        private void BtnVersionSettings_Click(object sender, RoutedEventArgs e)
        {
            string? version = BCL.Page.VersionSelectPage.GetLastVersion();

            if (string.IsNullOrWhiteSpace(version))
            {
                BCL.Controls.AppDialog.Show(
                    L("VerSetNoVersion", "还没有选择游戏版本，请先点「选择版本」选一个。"),
                    L("VerSetTitle", "版本设置"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var frame = PageTransitionHelper.FindParentFrame(this);

                if (frame != null)
                {
                    frame.Navigate(new VersionSettingsPage(version!));
                }
                else if (NavigationService != null)
                {
                    NavigationService.Navigate(new VersionSettingsPage(version!));
                }
                else
                {
                    BCL.Controls.AppDialog.Show("找不到宿主 Frame，无法打开版本设置页。");
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"主页：打开版本设置失败 {ex.Message}");
                BCL.Controls.AppDialog.Show($"打开版本设置失败：{ex.Message}", "!", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void NavigateToVersionSelect()
        {
            try
            {
                var frame = PageTransitionHelper.FindParentFrame(this);
                if (frame != null)
                {
                    frame.Navigate(new BCL.Page.VersionSelectPage());
                }
                else if (NavigationService != null)
                {
                    NavigationService.Navigate(new BCL.Page.VersionSelectPage());
                }
                else
                {
                    BCL.Controls.AppDialog.Show("找不到宿主 Frame，无法打开版本选择页。");
                }
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show("打开版本选择页失败：" + ex.Message);
            }
        }

        /// <summary>上次已应用到 UI 的账户 UUID（null=未应用过/无账户）。
        /// 主页 Loaded 与 IsVisibleChanged 每次切页都会调 AutoSelectAccount，
        /// 而账户应用涉及"遍历所有窗口的整棵视觉树找 TextBlock/Image"，
        /// 账户没变就完全没必要重扫 —— 这是切页卡顿的一个来源。</summary>
        private string? _lastAppliedAccountUuid;

        public void AutoSelectAccount()
        {
            try
            {
                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);

                if (accounts == null || accounts.Count == 0)
                {
                    AccountManager.CurrentAccount = null;
                    if (_lastAppliedAccountUuid != null || !_appliedEmptyAccount)
                    {
                        UpdateTopRightUi(null);
                        _appliedEmptyAccount = true;
                        _lastAppliedAccountUuid = null;
                    }
                    return;
                }

                AccountData current = null;
                if (File.Exists(App.AccountCacheFile))
                {
                    var json = File.ReadAllText(App.AccountCacheFile);
                    var cache = JsonConvert.DeserializeObject<AccountCache>(json);
                    if (cache?.LastUUID != null)
                        current = accounts.FirstOrDefault(a => a.UUID == cache.LastUUID);
                }
                current ??= accounts[0];

                AccountManager.CurrentAccount = current;

                // ★ 账户没变就跳过整树扫描（文件 IO 很便宜，视觉树扫描不便宜）
                if (string.Equals(_lastAppliedAccountUuid, current.UUID, StringComparison.Ordinal))
                    return;

                FixAllAvatars(current);   // async：头像解析在后台完成，不阻塞切页
                UpdateTopRightUi(current);

                _lastAppliedAccountUuid = current.UUID;
                _appliedEmptyAccount = false;
            }
            catch (Exception ex)
            {
                BclLogger.Error($"主页：账户加载失败 {ex.Message}");
                AccountManager.CurrentAccount = null;
                UpdateTopRightUi(null);
                _lastAppliedAccountUuid = null;
                _appliedEmptyAccount = true;
            }
        }

        private bool _appliedEmptyAccount;

        private void UpdateTopRightUi(AccountData data)
        {
            Dispatcher.Invoke(() =>
            {
                string notLoggedIn = L("UserNotLoggedIn", "未登录");

                foreach (Window win in Application.Current.Windows.OfType<Window>().Distinct())
                {
                    var textBlocks = FindVisualChildren<TextBlock>(win).ToList();
                    foreach (var tb in textBlocks)
                    {
                        if (tb.Text == "未登录"
                            || tb.Text == "Not logged in"
                            || tb.Text == notLoggedIn)
                        {
                            tb.Text = data == null ? notLoggedIn : data.Name;
                            break;
                        }
                    }
                }
            });
        }

        /// <summary>
        /// 兜底填充「明确的账户头像位」（按控件名白名单）。
        ///
        /// ★ 原实现是全窗口扫描「任何 Source 为空的 Image」都塞账户头像 ——
        ///   实测 WebView2CompositionControl 内部有一个渲染面 Image（name=PART_image，
        ///   初始化前 Source=null，初始化后是 D3DImage 也过不了 IsImageLoaded 判断），
        ///   于是账户头像被灌进自定义小组件卡片，渲染成主页上"那坨巨大的像素头像"，
        ///   WebView 初始化后又被覆盖消失（就是视频里"头像闪现又变空卡片"的现象）。
        ///   旧的 LoadingIcon/BlockImage/PickaxeImage 排除名单正是这种打补丁式误伤的痕迹。
        ///   AvatarImage 控件自管理下载，UserAvatar/AccountAvatar 由各自逻辑兜底即可。
        /// </summary>
        private async void FixAllAvatars(AccountData acc)
        {
            if (acc == null) return;
            try
            {
                // ★ 经 AvatarHelper 解析：拉皮肤 → 裁出头部 → 缓存 7 天 → 返回本地文件路径。
                //   旧实现把 AccountData.AvatarUrl 原样贴到 Image 上，而 Authenticator
                //   登录成功后往 AvatarUrl 写的是**整张皮肤 URL**，
                //   于是右上角头像直接变成一张皮肤大图（用户实测反馈）。
                string resolved = await BclLauncher_Core.AvatarHelper.ResolveAvatarUrlAsync(acc);
                if (string.IsNullOrEmpty(resolved)) return;

                await Dispatcher.InvokeAsync(() =>
                {
                    foreach (Window win in Application.Current.Windows.OfType<Window>().Distinct())
                    {
                        var imgs = FindVisualChildren<Image>(win).ToList();
                        foreach (var img in imgs)
                        {
                            if (img.Name != "UserAvatar" && img.Name != "AccountAvatar") continue;

                            if (img.Source == null || !IsImageLoaded(img))
                                SetImageSource(img, resolved);
                        }
                    }
                });
            }
            catch { }
        }

        private bool IsImageLoaded(Image img) => img.Source is BitmapImage bmp && !bmp.IsDownloading;

        private void SetImageSource(Image img, string url)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(url, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.EndInit();
                img.Source = bitmap;
            }
            catch { }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }


        /// <summary>
        /// 设置「启动游戏」卡片上的文字。
        /// 卡片模板里的 TextBlock 不在可视树可寻址范围，用模板查找拿到。
        /// </summary>
        private void SetStartButtonText(string text)
        {
            try
            {
                BtnStartCard?.ApplyTemplate();
                if (BtnStartCard?.Template?.FindName("TxtStartCard", BtnStartCard) is TextBlock tb)
                    tb.Text = text;
            }
            catch { }
        }

        private void ResetButton()
        {
            _watchdog?.Stop();
            _watchdog = null;
            if (BtnStartCard != null) BtnStartCard.IsEnabled = true;
            SetStartButtonText(L("HomeLaunchGame", "启动游戏"));
        }

        // =====================================================
        // ★ 快捷入口：桌面悬浮球（FloatingBallWindow）调用
        //   只做转发，不改原有逻辑 —— 三个目标方法都是私有的，
        //   这里包一层公开入口，避免悬浮球为了调用而把它们改成 public。
        // =====================================================

        /// <summary>悬浮球：启动游戏（等同点击主页「启动游戏」按钮）。</summary>
        public void QuickLaunchGame()
        {
            try { Button_Click(this, new RoutedEventArgs()); }
            catch (Exception ex)
            {
                // 同步阶段就抛了 → 进不了 Button_Click 的 finally，必须在这里撤状态，
                // 否则悬浮球会一直转圈收不了工。
                BCL.Controls.BallLaunchStatus.End();
                BclLogger.Error($"悬浮球启动游戏失败：{ex.Message}");
            }
        }

        // =====================================================
        // ★ 启动进度桥：LoadingLayer（主窗口加载层）+ 悬浮球静默启动状态
        //   静默启动时主窗口根本不显示，LoadingLayer 是看不见的 ——
        //   BallLaunchStatus 把同一份进度抄出来给悬浮球画。
        // =====================================================
        private void LdShow(string text, double pct)
        {
            LoadingLayer?.Show(text, pct);
            BCL.Controls.BallLaunchStatus.Update(text, (int)pct);
        }

        private void LdText(string text)
        {
            LoadingLayer?.SetText(text);
            BCL.Controls.BallLaunchStatus.Update(text, null);
        }

        private void LdProg(double pct)
        {
            LoadingLayer?.SetProgress(pct);
            BCL.Controls.BallLaunchStatus.Update(null, (int)pct);
        }


        private async void Button_Click(object sender, RoutedEventArgs e)
        {
            var version = BCL.Page.VersionSelectPage.GetLastVersion();
            BclLogger.Log("主页：[START] 点击启动游戏，版本=" + (version ?? "(null)"));

            SetStartButtonText(L("HomeLaunching", "启动中..."));
            if (BtnStartCard != null) BtnStartCard.IsEnabled = false;

            LdShow(L("HomeStatusLaunching", "正在启动游戏"), 0);
            await Dispatcher.Yield(DispatcherPriority.Render);

            _watchdog?.Stop();
            _watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _watchdog.Tick += (s, args) =>
            {
                BclLogger.Error("主页：[WATCHDOG] 启动流程超过 30 秒未返回，强制恢复按钮");
                ResetButton();
            };
            _watchdog.Start();

            // ★ 自研核心 BclLauncher_Core（不依赖 StarLight_Core）
            BclLauncher_Core.LaunchOptions options = null;

            try
            {
                BclLogger.Log("主页：[1/6] 检查版本");
                LdText(L("HomeStatusCheckVersion", "正在检查版本"));
                LdProg(10);

                if (string.IsNullOrWhiteSpace(version))
                {
                    LoadingLayer?.Hide();
                    BCL.Controls.AppDialog.Show("请先在主页点击「选择版本」选一个游戏版本！");
                    return;
                }

                BclLogger.Log("主页：[2/6] 加载账户");
                LdText(L("HomeStatusLoadingAccount", "正在加载账户"));
                LdProg(35);

                AutoSelectAccount();
                AccountData accountData = AccountManager.CurrentAccount;
                if (accountData == null || string.IsNullOrWhiteSpace(accountData.Name))
                {
                    LoadingLayer?.Hide();
                    BCL.Controls.AppDialog.Show("请先创建/选择一个账户！", L("HomeNotLoggedIn", "未登录"), MessageBoxButton.OK, MessageBoxImage.Stop);
                    return;
                }

                BclLogger.Log("主页：[3/6] 登录账户 " + accountData.Name + " 类型=" + accountData.Type);
                LdText(L("HomeStatusLoginAccount", "正在登录账户"));
                LdProg(50);

                options = BuildLaunchOptions(version, accountData);
                options.ProgressChanged += OnLaunchProgress;
                options.GameOutput += OnGameOutput;

                // 与原版一致：整个流程 60 秒未返回按超时处理
                var launchTask = BclLauncher_Core.MinecraftLauncher.LaunchAsync(options);
                var finished = await Task.WhenAny(launchTask, Task.Delay(TimeSpan.FromSeconds(60)));
                if (finished != launchTask)
                {
                    LoadingLayer?.Hide();
                    BCL.Controls.AppDialog.Show("核心文件检查超时，请检查网络后重试。");
                    return;
                }

                var result = await launchTask;
                if (!result.Success)
                {
                    LoadingLayer?.Hide();
                    BclLogger.Error($"主页：启动失败 {result.Error}");
                    try { File.AppendAllText("launcher_log.txt", $"[Launch Failed] {result.Error}\n"); } catch { }
                    BCL.Controls.AppDialog.Show($"启动失败：{result.Error}");
                    return;
                }

                BclLogger.Log($"主页：已启动 路径={result.Mode} pid={(result.Process != null ? result.Process.Id.ToString() : "-")}");

                // ★ 游戏进程拉起后，加载层不急着消失：
                //   等游戏窗口真正出现，期间一直提示"请等待游戏窗口运行"
                string waitText = L("HomeWaitGameWindow", "请等待游戏窗口运行...");
                LdText(waitText);
                LdProg(100);

                var wait = await WaitForGameWindowAsync(result.Process, TimeSpan.FromSeconds(60));

                if (wait == WaitWindowResult.WindowShown)
                {
                    LdText(L("HomeStatusGameStarted", "游戏已启动"));
                    LdProg(100);
                    await Task.Delay(400);
                }
                else
                {
                    // 进程早退 / 超时 —— 绝不能当成"已启动"把加载层关掉
                    string tail = ReadGameErrorTail(result.Process);
                    string why = wait == WaitWindowResult.Timeout
                        ? L("HomeWaitGameWindowTimeout", "游戏窗口超时未出现，请检查游戏日志。")
                        : L("HomeGameExitedEarly", "游戏进程已退出，未能打开窗口。");

                    BclLogger.Error($"主页：{why}{(tail.Length > 0 ? " 尾部错误：" + tail : "")}");
                    try { File.AppendAllText("launcher_log.txt", $"[Launch Failed] {why}\n{tail}\n"); } catch { }

                    LoadingLayer?.Hide();
                    BCL.Controls.AppDialog.Show($"{why}\n\n{tail}",
                        L("HomeLaunchFailTitle", "启动失败"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"主页：启动流程异常 {ex.Message}");
                LoadingLayer?.Hide();
                BCL.Controls.AppDialog.Show($"启动流程异常：{ex.Message}");
            }
            finally
            {
                if (options != null)
                {
                    options.ProgressChanged -= OnLaunchProgress;
                    options.GameOutput -= OnGameOutput;
                }
                BclLogger.Log("主页：[END] 启动流程结束");
                LoadingLayer?.Hide();
                // 静默启动（悬浮球发起）到此收尾 —— 无论成败，球都要恢复正常。
                // 从主窗口正常启动时这是 no-op。
                BCL.Controls.BallLaunchStatus.End();
                ResetButton();
            }
        }

        /// <summary>游戏进程 stdout/stderr → launcher_log.txt（与原 Forge 自建路径一致）。</summary>
        private void OnGameOutput(string stream, string line)
        {
            try { File.AppendAllText("launcher_log.txt", $"[{(stream == "err" ? "MC-ERR" : "MC-OUT")}] {line}\n"); }
            catch { }
        }

        /// <summary>
        /// 进程早退时，从 launcher_log.txt 取最后一段游戏错误，给用户看真实原因
        /// （否则只会看到"启动失败"，查不出是 classpath / 主类 / 内存哪的问题）。
        /// </summary>
        private static string ReadGameErrorTail(System.Diagnostics.Process? proc)
        {
            try
            {
                if (!File.Exists("launcher_log.txt")) return "";

                var lines = File.ReadAllLines("launcher_log.txt");
                var errs = lines
                    .Where(l => l.StartsWith("[MC-ERR]") || l.StartsWith("[err]"))
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0)
                    .ToList();

                var pick = errs.Count > 0 ? errs : lines.Where(l => l.Trim().Length > 0).ToList();
                if (pick.Count == 0) return "";

                return string.Join("\n", pick.TakeLast(4));
            }
            catch { return ""; }
        }

        /// <summary>游戏窗口等待结果。</summary>
        private enum WaitWindowResult
        {
            /// <summary>窗口已出现。</summary>
            WindowShown,
            /// <summary>进程在窗口出现前就退出了（= 启动失败，例如 classpath 错误）。</summary>
            ProcessExited,
            /// <summary>超时仍未见窗口。</summary>
            Timeout
        }

        /// <summary>
        /// 等待游戏进程的主窗口出现（每 400ms 轮询）。
        /// ★ 必须区分「窗口出现」和「进程早退」——否则启动失败会被当成成功关掉加载层。
        /// </summary>
        private static async Task<WaitWindowResult> WaitForGameWindowAsync(
            System.Diagnostics.Process proc, TimeSpan timeout)
        {
            if (proc == null) return WaitWindowResult.ProcessExited;
            try
            {
                var deadline = DateTime.UtcNow + timeout;
                while (DateTime.UtcNow < deadline)
                {
                    proc.Refresh();
                    if (proc.HasExited) return WaitWindowResult.ProcessExited;
                    if (proc.MainWindowHandle != IntPtr.Zero) return WaitWindowResult.WindowShown;
                    await Task.Delay(400);
                }
                return WaitWindowResult.Timeout;
            }
            catch { return WaitWindowResult.ProcessExited; }
        }

        /// <summary>
        /// 用设置页当前配置组装自研核心 BclLauncher_Core 启动参数（相当于原来散落在主页的全部启动配置）。
        /// </summary>
        private BclLauncher_Core.LaunchOptions BuildLaunchOptions(string version, AccountData accountData)
        {
            var options = new BclLauncher_Core.LaunchOptions
            {
                Version = version,
                Account = ToKitAccount(accountData),
                AccountFilePath = App.DefaultConfigPath,
                // ★ 游戏根目录跟随「选择版本」侧边栏当前选中的 .minecraft（GameDirs 统一解析，未选中时回退 CWD）
                GameRoot = BclLauncher_Core.GameDirs.ResolveMcDir(),
                MinMemoryMB = 512,
                MaxMemoryMB = Math.Max(512, SettingsPage.MaxMemoryMB),
                // 与原版行为一致：恒为隔离（设置页的「关闭」选项历史上未生效）
                VersionIsolation = true,
                Nide8AuthPath = "",
                EnsureCoreFiles = true,
                HostWindow = Window.GetWindow(this),
                Priority = MapPriority(SettingsPage.GameProcessPriority),
                Window = MapWindowSize(SettingsPage.GameWindowSize),
                WindowWidth = SettingsPage.GameWindowWidth,
                WindowHeight = SettingsPage.GameWindowHeight,
                Visibility = MapVisibility(SettingsPage.GameLauncherVisibility),
                // ★ 游戏语言跟随启动器 UI 语言（写入 options.txt 的 lang）：
                //   英文界面 → en_us；其余（默认中文）→ zh_cn
                GameLanguage = LanguageManager.Current == "en-US" ? "en_us" : "zh_cn",
                // ★ 此前存了但从没用过的两项：窗口标题 → 启动后改写游戏窗口标题栏；
                //   自定义信息 → 注入 ${version_type}（游戏主界面右下角标识）
                WindowTitle = SettingsPage.GameWindowTitle ?? "",
                CustomInfo = SettingsPage.GameCustomInfo ?? ""
            };

            if (!SettingsPage.IsAutoJava && !string.IsNullOrEmpty(SettingsPage.JavaLibrary))
            {
                options.JavaPath = SettingsPage.JavaLibrary;
                options.AutoSelectJava = false;
            }
            else
            {
                options.AutoSelectJava = true;
                options.FallbackJavaPath = SettingsPage.JavaLibrary;

                // ★ Java 列表改成后台异步填充后（为消除设置页打开卡顿），存在竞态：
                //   用户打开设置页后立刻点启动，扫描可能还没跑完 → 候选为空会退化成
                //   "只扫常见目录"，可能漏掉已安装的 Java。这里同步补扫一次兜底。
                //   启动流程本来就要等网络/核心文件，多这不到 1 秒可接受。
                if (SettingsPage.JavaEntries.Count == 0)
                {
                    BclLogger.Log("主页：Java 列表尚未填充，启动前同步补扫");
                    SettingsPage.RefreshJavaEntries();
                }

                foreach (var je in SettingsPage.JavaEntries)
                    if (!string.IsNullOrEmpty(je?.JavaPath))
                        options.JavaCandidates.Add(je.JavaPath);
            }

            return options;
        }

        private static BclLauncher_Core.LauncherAccount ToKitAccount(AccountData src) => new()
        {
            Type = src.Type,
            Name = src.Name,
            Email = src.Email,
            UUID = src.UUID,
            AccessToken = src.AccessToken,
            RefreshToken = src.RefreshToken,
            AvatarUrl = src.AvatarUrl,
            SkinModel = src.SkinModel,
            ClientToken = src.ClientToken,
            AuthUrl = src.AuthUrl,
            Password = src.Password,
            UserServerId = src.UserServerId
        };

        private static BclLauncher_Core.LaunchPriority MapPriority(string s) => s switch
        {
            "低" => BclLauncher_Core.LaunchPriority.Idle,
            "低于正常" => BclLauncher_Core.LaunchPriority.BelowNormal,
            "高于正常" => BclLauncher_Core.LaunchPriority.AboveNormal,
            "高" => BclLauncher_Core.LaunchPriority.High,
            "实时" => BclLauncher_Core.LaunchPriority.Realtime,
            _ => BclLauncher_Core.LaunchPriority.Normal
        };

        private static BclLauncher_Core.WindowSizePolicy MapWindowSize(string s) => s switch
        {
            "全屏" => BclLauncher_Core.WindowSizePolicy.Fullscreen,
            "最大化" => BclLauncher_Core.WindowSizePolicy.Maximized,
            "与启动器尺寸一致" => BclLauncher_Core.WindowSizePolicy.MatchLauncher,
            "自定义尺寸" => BclLauncher_Core.WindowSizePolicy.Custom,
            _ => BclLauncher_Core.WindowSizePolicy.Default
        };

        private static BclLauncher_Core.LauncherVisibility MapVisibility(string s) => s switch
        {
            "游戏启动后最小化" => BclLauncher_Core.LauncherVisibility.Minimize,
            "游戏启动后隐藏，游戏退出后自动关闭" => BclLauncher_Core.LauncherVisibility.HideThenClose,
            "游戏启动后隐藏，游戏退出后重新打开" => BclLauncher_Core.LauncherVisibility.HideThenReopen,
            "游戏启动后立即关闭" => BclLauncher_Core.LauncherVisibility.CloseNow,
            _ => BclLauncher_Core.LauncherVisibility.Keep
        };

        /// <summary>启动进度：游戏输出写日志文件，其余刷到加载层。</summary>
        private void OnLaunchProgress(string stage, double pct, string text)
        {
            try
            {
                Dispatcher.Invoke(() =>
                {
                    if (stage == "game-out" || stage == "game-err")
                    {
                        try { File.AppendAllText("launcher_log.txt", $"[{stage}] {text}\n"); } catch { }
                        return;
                    }

                    LdProg(pct);
                    if (!string.IsNullOrEmpty(text)) LdText(text);
                });
            }
            catch { }
        }


    }

}
