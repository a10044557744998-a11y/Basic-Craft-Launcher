using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BCL.Controls
{
    /// <summary>
    /// 桌面悬浮球（个性化设置里开启）。
    ///
    /// 状态机：
    ///   悬浮球  → 可拖动；松手后用非线性动画吸附到最近的屏幕边缘；悬停弹快捷菜单
    ///   贴边条  → 离开球闲置一段时间后自动收纳；鼠标悬停条上即唤回球
    ///
    /// 三条关键规则：
    ///   ① 松手一律吸附到最近边缘（哪怕原本在屏幕中间）
    ///   ② 鼠标不在球/菜单上并闲置片刻 → 自动收纳成条（含"唤回后鼠标又移开"的情况）
    ///   ③ 收纳前位置若在屏幕外，唤回时钳回屏幕内，避免球丢失
    /// </summary>
    public partial class FloatingBallWindow : Window
    {
        private const double BallSize = 56;
        private const double StripThickness = 10;      // 条厚（原 16，太粗）
        private const double StripLength = 110;        // 条长（原 150，太长）
        private const double SnapThreshold = 30;       // 距边缘多少算"贴边"
        private const int IdleToStripMs = 4000;        // 离开球 4 秒后收纳成条
        private const int SnapDurationMs = 380;        // 吸附动画时长
        private const int MorphDurationMs = 300;        // 收纳形变动画时长
        private const int MorphFadeDelayMs = 130;       // 条延迟到球淡出大半后再淡入

        private static FloatingBallWindow? _instance;

        private bool _tucked;
        private Rect _restoreRect;                    // 收纳前的位置+尺寸
        private bool _dragging;
        private DateTime _suppressMenuUntil = DateTime.MinValue;  // 唤回后短暂抑制菜单，避免误触
        private DispatcherTimer? _idleTimer;          // 闲置 → 收纳成条
        private DispatcherTimer? _menuWatch;          // 菜单打开时轮询鼠标位置（决定何时关闭）

        // ===== 静默启动 =====
        private bool _launching;                      // 启动中：禁止收纳、球面显示进度
        private DoubleAnimation? _ringAnim;           // 球面旋转环

        /// <summary>
        /// 为悬浮球静默创建的「隐身宿主」主窗口。
        ///
        /// HomePage 只在 MainWindow.Loaded 里创建，所以启动游戏必须有个 MainWindow 住着；
        /// 但用户点悬浮球就是不想看见启动器 —— 于是造一个最小化 + 不进任务栏 + 不抢焦点的窗口，
        /// 屏幕上完全看不见。用户后来主动「打开 BCL 窗口」时由 PromoteSilentHost 转正。
        /// </summary>
        private static BCL.MainWindow? _silentHost;

        // =====================================================
        // ================== 单例生命周期 ======================
        // =====================================================
        /// <summary>显示悬浮球（幂等：重复调用不会开第二个）。</summary>
        public static void ShowBall()
        {
            try
            {
                if (_instance == null)
                {
                    _instance = new FloatingBallWindow();
                    _instance.RestorePositionFromConfig();
                }

                if (!_instance.IsVisible) _instance.Show();

                // 显示即开始闲置倒计时：球出现后鼠标从未碰过它，
                // 同样要满足"长时间不用 → 自动收纳成条"（否则只有碰过一次才开始计时）
                _instance.ResumeIdleTimer();
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：显示失败 {ex.Message}");
            }
        }

        /// <summary>隐藏（保留下次显示时的位置与状态）。</summary>
        public static void HideBall()
        {
            try
            {
                if (_instance == null) return;
                _instance.StopIdleTimer();
                _instance.CloseMenu();
                _instance.Hide();
            }
            catch { }
        }

        /// <summary>彻底关闭（启动器退出时调用）。</summary>
        public static void CloseBall()
        {
            try
            {
                if (_instance == null) return;
                _instance.StopIdleTimer();
                _instance.SavePositionToConfig();
                _instance.Close();
            }
            catch { }
            finally { _instance = null; }
        }

        public FloatingBallWindow()
        {
            InitializeComponent();

            // 未配置位置时给个默认（右上区域，避开任务栏）
            var wa = SystemParameters.WorkArea;
            Left = Math.Min(1200, wa.Right - BallSize - 40);
            Top = Math.Min(320, wa.Bottom - BallSize - 40);

            LoadIcon();

            // 启动进度由 HomePage 报进 BallLaunchStatus，球负责显示
            BallLaunchStatus.Changed += OnBallLaunchStatusChanged;
        }

        protected override void OnClosed(EventArgs e)
        {
            // 静态事件持的是实例方法 —— 不退订会把这个窗口（和它的整个可视树）钉在内存里
            BallLaunchStatus.Changed -= OnBallLaunchStatusChanged;
            StopRing();
            base.OnClosed(e);
        }

        // =====================================================
        // ================== 静默启动反馈 ======================
        // =====================================================
        /// <summary>
        /// 刷新球面的启动状态：有进度就压暗图标 + 转圈 + 百分比，旁边挂个状态标签。
        /// 启动结束则全部复原，并恢复「闲置一会儿收纳成条」。
        /// </summary>
        private void OnBallLaunchStatusChanged()
        {
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.BeginInvoke(new Action(OnBallLaunchStatusChanged));
                    return;
                }

                bool active = BallLaunchStatus.Active;
                _launching = active;

                LaunchMask.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

                // ★ Popup 只认 IsOpen，不认 Visibility（实测：设成 Visible 也读回 Collapsed，
                //   且渲染完全跟着 IsOpen 走）。所以这里只切 IsOpen。
                LaunchPopup.IsOpen = active;

                LaunchPercent.Text = active ? $"{BallLaunchStatus.Percent}%" : "";
                LaunchText.Text = active ? BallLaunchStatus.Text : "";

                if (active)
                {
                    StopIdleTimer();   // 启动中别把球收成条，进度得看得见
                    StartRing();
                }
                else
                {
                    StopRing();
                    ResumeIdleTimer(); // 收工，交回闲置收纳逻辑
                }
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"悬浮球：刷新启动状态失败 {ex.Message}");
            }
        }

        /// <summary>启动球面旋转环（幂等）。RenderTransform 由代码建，避免依赖 x:Name 对 Freezable 的字段生成。</summary>
        private void StartRing()
        {
            try
            {
                if (_ringAnim != null) return;

                if (LaunchRing.RenderTransform is not RotateTransform rot)
                {
                    rot = new RotateTransform();
                    LaunchRing.RenderTransform = rot;
                }

                _ringAnim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                rot.BeginAnimation(RotateTransform.AngleProperty, _ringAnim);
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"悬浮球：启动转圈失败 {ex.Message}");
            }
        }

        /// <summary>停转并清掉动画 —— 不清的话属性会被动画值锁住，下次显示还是上一帧的角度。</summary>
        private void StopRing()
        {
            try
            {
                if (LaunchRing.RenderTransform is RotateTransform rot)
                    rot.BeginAnimation(RotateTransform.AngleProperty, null);
                _ringAnim = null;
            }
            catch { }
        }

        /// <summary>
        /// 加载启动器图标。
        ///
        /// 原先写在 XAML 里 <c>Source="/Resources/launcher_icon.png"</c>，加载失败时
        /// **不报错、静默 Source=null** —— 而球背景又是透明的，于是整颗球变透明，
        /// 透出后面窗口的内容（用户看到的"悬浮球变成账户头像"）。
        ///
        /// 改为代码加载：先走 pack URI（与 XAML 同路径），失败则直接从 .g.resources
        /// 取字节解码 —— 每一步都会记日志，再出问题能立刻定位。
        /// </summary>
        private void LoadIcon()
        {
            const string key = "resources/launcher_icon.png";

            // ① pack URI（WPF 标准路径）
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri("pack://application:,,,/Resources/launcher_icon.png", UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                BallIcon.Source = bmp;
                BclLauncher_Core.BclLogger.Log("悬浮球：图标已加载（pack URI）");
                return;
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"悬浮球：pack URI 加载图标失败（{ex.Message}），改用资源流兜底");
            }

            // ② 从 .g.resources 读原始字节（WPF 把 <Resource Include> 编译进这里）
            try
            {
                var asm = typeof(FloatingBallWindow).Assembly;
                string? resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase));

                if (string.IsNullOrEmpty(resName))
                {
                    BclLauncher_Core.BclLogger.Error("悬浮球：未找到 .g.resources，图标无法加载");
                    return;
                }

                using var s = asm.GetManifestResourceStream(resName);
                if (s == null)
                {
                    BclLauncher_Core.BclLogger.Error("悬浮球：.g.resources 流为空");
                    return;
                }

                using var rr = new System.Resources.ResourceReader(s);
                var it = rr.GetEnumerator();
                bool found = false;
                while (it.MoveNext())
                {
                    if (!string.Equals(it.Key as string, key, StringComparison.OrdinalIgnoreCase)) continue;

                    // ★ WPF 在 .g.resources 里存图片给的是 UnmanagedMemoryStream，不是 byte[]。
                    //   原先写 `is not byte[] ... break` 会把它当成"不匹配"直接跳过 ——
                    //   实测日志一边说"找到了 key"、一边报"找不到"，根因就是这个类型判断。
                    byte[]? bytes = it.Value switch
                    {
                        byte[] b => b,
                        Stream st => ReadStream(st),
                        _ => null
                    };

                    if (bytes == null || bytes.Length == 0) continue;

                    using var ms = new MemoryStream(bytes);
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();

                    BallIcon.Source = bmp;
                    found = true;
                    break;
                }

                if (found)
                    BclLauncher_Core.BclLogger.Log($"悬浮球：图标已加载（资源流，{key}）");
                else
                    BclLauncher_Core.BclLogger.Error($"悬浮球：.g.resources 中找不到可用的 {key}");
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：资源流加载图标失败 {ex.Message}");
            }
        }

        /// <summary>读流到字节（不关掉调用方的流生命周期之外的资源）。</summary>
        private static byte[] ReadStream(Stream st)
        {
            if (st is MemoryStream ms) return ms.ToArray();
            if (st.CanSeek) st.Position = 0;
            using var buf = new MemoryStream();
            st.CopyTo(buf);
            return buf.ToArray();
        }

        private void RestorePositionFromConfig()
        {
            try
            {
                double l = BclLauncher_Core.AppConfig.FloatingLeft;
                double t = BclLauncher_Core.AppConfig.FloatingTop;
                // -1 = 从未记录过位置（0 是合法坐标，所以不能用 0 判断）
                if (l >= 0 && t >= 0)
                {
                    Left = l;
                    Top = t;
                    ClampToScreen();
                }
            }
            catch { }
        }

        private void SavePositionToConfig()
        {
            try
            {
                if (_tucked) return;   // 收纳态下位置无意义，保留原球位置
                BclLauncher_Core.AppConfig.FloatingLeft = Left;
                BclLauncher_Core.AppConfig.FloatingTop = Top;
            }
            catch { }
        }

        // =====================================================
        // ================== 拖动 + 吸附 ======================
        // =====================================================
        // =====================================================
        // ================== 右键功能菜单 ======================
        // =====================================================

        /// <summary>
        /// 右键悬浮球 → 「打开 BCL 窗口 / 退出 BCL」。
        /// ContextMenu 由 WPF 自动弹出，这里只负责先把左键菜单和闲置计时清干净，
        /// 避免两个菜单叠在一起、或轮询计时在右键菜单期间把球收纳掉。
        /// </summary>
        private void Ball_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            CloseMenu();        // 关掉左键快捷菜单
            StopIdleTimer();    // 右键菜单期间不要自动收纳
        }

        private void BallContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            // 右键菜单是独立的弹出窗口，鼠标不在球上 → 轮询/闲置计时都会误判，先全停
            StopMenuWatch();
            StopIdleTimer();
        }


        /// <summary>
        /// 取主窗口；若已被用户关闭则**重新创建一个**。
        ///
        /// ★ 关键修复：Application 的 ShutdownMode 默认是 OnLastWindowClose ——
        /// 用户关掉启动器窗口后，只要悬浮球还开着，应用就不退出；
        /// 但 MainWindow 已经不在 Application.Windows 里，原实现
        /// `FirstOrDefault() == null` 就直接 return，于是**悬浮球所有功能失效**、
        /// 右键「打开 BCL 窗口」也毫无反应。
        ///
        /// 安全性：MainWindow.OnClosed 里已退订静态事件并清空页面缓存，重建不会累积订阅。
        /// 必须在 UI 线程调用（调用方已包在 Dispatcher.Invoke 里）。
        /// </summary>
        private static BCL.MainWindow? GetOrOpenMainWindow()
        {
            var app = Application.Current;
            if (app == null) return null;

            var main = app.Windows.OfType<BCL.MainWindow>().FirstOrDefault();
            if (main != null) return main;

            try
            {
                BclLauncher_Core.BclLogger.Log("悬浮球：主窗口已关闭，重新创建");
                main = new BCL.MainWindow();

                // 否则应用退出时仍指向已关闭的旧实例
                app.MainWindow = main;
                main.Show();
                return main;
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：创建主窗口失败 {ex.Message}");
                return null;
            }
        }

        /// <summary>打开主窗口（拉到前台、取消最小化）；已关闭则重新创建。</summary>
        private void MenuOpenWindow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;

                app.Dispatcher.Invoke(() =>
                {
                    var main = GetOrOpenMainWindow();
                    if (main == null)
                    {
                        BclLauncher_Core.BclLogger.Warn("悬浮球：无法获得主窗口");
                        return;
                    }

                    // 用户明确要打开启动器 → 把之前的隐身宿主转正（恢复任务栏/正常尺寸）。
                    // ★ 只用 Activate 唤回：原先 Activate 后再用 Topmost=true→false 抖一下，
                    //   实测有些系统上抖完窗口会顶着 WS_EX_TOPMOST 样式留在最前层，
                    //   表现为"启动器一直被置于顶层"，挡住所有其他程序 —— 已移除。
                    PromoteSilentHost(main);

                    main.Activate();
                    main.WindowState = WindowState.Normal;
                    BclLauncher_Core.BclLogger.Log("悬浮球：右键打开主窗口");
                });
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：打开主窗口失败 {ex.Message}");
            }
        }

        // =====================================================
        // ============ 静默宿主：启动游戏但不弹启动器 ==========
        // =====================================================
        /// <summary>
        /// 取承载 HomePage 的主窗口，**绝不把启动器窗口拉到前台**。
        ///
        /// HomePage 只在 <c>MainWindow.Loaded</c> 里创建，所以启动游戏必须有个 MainWindow；
        /// 用户自己开着就直接用（也不 Activate）；没开就造一个隐身宿主
        /// （最小化 + 不进任务栏 + 不抢焦点），屏幕上完全看不见。
        /// </summary>
        private static BCL.MainWindow? AcquireSilentHost()
        {
            var app = Application.Current;
            if (app == null) return null;

            // 用户自己开着窗口 → 用它，但不动它的状态、不抢焦点
            var existing = app.Windows.OfType<BCL.MainWindow>().FirstOrDefault();
            if (existing != null) return existing;

            // 上次造的隐身宿主还在 → 复用，确保仍是"最小化隐身"
            if (_silentHost != null)
            {
                try
                {
                    if (!_silentHost.IsVisible) _silentHost.Show();
                    if (_silentHost.WindowState != WindowState.Minimized)
                        _silentHost.WindowState = WindowState.Minimized;
                    _silentHost.ShowInTaskbar = false;
                    return _silentHost;
                }
                catch (Exception ex)
                {
                    BclLauncher_Core.BclLogger.Warn($"悬浮球：隐身宿主不可用，重建（{ex.Message}）");
                    _silentHost = null;
                }
            }

            try
            {
                BclLauncher_Core.BclLogger.Log("悬浮球：主窗口未开，创建隐身宿主（不显示给用户）");

                var main = new BCL.MainWindow();

                // Show() 之前先摆好隐身姿势，避免任何一帧出现在屏幕上或任务栏里
                main.ShowInTaskbar = false;
                main.ShowActivated = false;      // 不抢焦点
                main.WindowState = WindowState.Minimized;

                main.Show();                     // 触发 Loaded → 这一步才会创建 HomePage

                // 用户后来关掉它时清掉引用，免得下次拿到已 Close 的窗口（WPF 关掉就不能再 Show）
                main.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_silentHost, main)) _silentHost = null;
                };

                app.MainWindow = main;
                _silentHost = main;
                return main;
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：创建隐身宿主失败 {ex.Message}");
                return null;
            }
        }

        /// <summary>用户主动「打开 BCL 窗口」时，把隐身宿主转成正常窗口。</summary>
        private static void PromoteSilentHost(BCL.MainWindow main)
        {
            if (!ReferenceEquals(_silentHost, main)) return;
            _silentHost = null;

            main.ShowInTaskbar = true;
            if (main.WindowState == WindowState.Minimized)
                main.WindowState = WindowState.Normal;
        }

        /// <summary>退出 BCL（触发 App.OnExit → CloseBall，悬浮球一并销毁）。</summary>
        private void MenuExit_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                BclLauncher_Core.BclLogger.Log("悬浮球：右键退出启动器");
                Application.Current?.Shutdown();
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：退出失败 {ex.Message}");
            }
        }

        private async void Ball_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_tucked) return;
            if (e.LeftButton != MouseButtonState.Pressed) return;

            CloseMenu();
            StopIdleTimer();

            _dragging = true;
            try
            {
                // DragMove 会阻塞到鼠标抬起，返回时 Left/Top 已是最终位置
                DragMove();
            }
            catch { }
            finally
            {
                _dragging = false;
            }

            try
            {
                // ★ 松手一律吸附到最近边缘（哪怕原来停在屏幕中间）——
                //   用户要求"不是边缘就用非线性动画自己挪过去"。
                await SnapToNearestEdgeAsync();
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Warn($"悬浮球：吸附失败 {ex.Message}");
            }

            // 吸附期间若鼠标已离开球，WPF 会派发 MouseEnter/Leave 维护计时；
            // 这里无条件兜底一次，保证"闲置一会儿就变条"始终成立：
            //   ① 位置总是要存（原先鼠标移开时位置根本没保存）
            //   ② 计时总是要启（原先鼠标留在球上时不启动，之后一移开就再也没人启动）
            // 鼠标若还在球上，OnIdleTick 每轮会因 IsMouseOverBallOrMenu 跳过，不会误收纳。
            SavePositionToConfig();
            ResumeIdleTimer();
        }


        /// <summary>
        /// 用 EaseOut 动画把球吸到最近的屏幕边缘。
        /// 返回吸附到的边（供后续收纳判断用）。
        /// </summary>
        private async Task<Edge> SnapToNearestEdgeAsync()
        {
            var wa = SystemParameters.WorkArea;
            double l = Left, t = Top, r = Left + Width, b = Top + Height;

            var edges = new (Edge e, double d, double tl, double tt)[]
            {
                (Edge.Left,   l - wa.Left,     wa.Left,            t),
                (Edge.Right,  wa.Right - r,    wa.Right - Width,   t),
                (Edge.Top,    t - wa.Top,      l,                  wa.Top),
                (Edge.Bottom, wa.Bottom - b,   l,                  wa.Bottom - Height),
            };

            var best = edges.OrderBy(x => x.d).First();

            if (Math.Abs(best.tl - Left) < 0.5 && Math.Abs(best.tt - Top) < 0.5)
                return best.e;   // 本来就在边缘，不用动

            await Task.WhenAll(
                AnimateToAsync(LeftProperty, best.tl),
                AnimateToAsync(TopProperty, best.tt));

            return best.e;
        }

        /// <summary>
        /// 单属性 EaseOut 动画。
        /// 动画完成后必须清除动画并写入本地值 —— 否则属性被动画值锁住，
        /// 后续代码读写 Left/Top 会拿到旧值。
        /// </summary>
        private Task AnimateToAsync(DependencyProperty prop, double to)
        {
            var tcs = new TaskCompletionSource<bool>();

            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SnapDurationMs))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }  // 非线性
            };

            anim.Completed += (s, e) =>
            {
                try
                {
                    BeginAnimation(prop, null);   // 解除动画控制
                    SetValue(prop, to);           // 写入最终位置
                }
                catch { }
                tcs.TrySetResult(true);
            };

            BeginAnimation(prop, anim);
            return tcs.Task;
        }

        // =====================================================
        // ================== 收纳成条 ==========================
        // =====================================================
        private void StartIdleTimer()
        {
            if (_launching) return;   // 启动中不许收纳成条，否则进度就看不见了
            _idleTimer?.Stop();
            _idleTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(IdleToStripMs)
            };
            _idleTimer.Tick += OnIdleTick;
            _idleTimer.Start();
        }

        private void StopIdleTimer()
        {
            _idleTimer?.Stop();
            _idleTimer = null;
        }

        private void OnIdleTick(object? sender, EventArgs e)
        {
            // ★ 不要在这里一上来就 StopIdleTimer()：
            //   原实现在开头就停表，随后任何 return 都会让计时器永久失效 ——
            //   鼠标停在球上时返回一次，之后移开就再也不会自动收纳成条。
            //   正确做法：只在"真的收纳了"或"球已被收纳"时才停，其余情况留着下一轮再判。
            if (_tucked) { StopIdleTimer(); return; }
            if (_dragging) return;                              // 拖动中，等结束
            if (_launching) return;                             // 静默启动中，进度要一直看得见

            // 两个菜单（左键快捷菜单 / 右键功能菜单）任一打开 → 正在操作，不打断
            if (MenuPopup.IsOpen || BallContextMenu.IsOpen) return;

            if (IsMouseOverBallOrMenu()) return;                // 鼠标还停在球上

            StopIdleTimer();
            Tuck(NearestEdge());
        }

        private Edge NearestEdge()
        {
            var wa = SystemParameters.WorkArea;
            double l = Left, t = Top, r = Left + Width, b = Top + Height;

            var edges = new (Edge e, double d)[]
            {
                (Edge.Left,   l - wa.Left),
                (Edge.Right,  wa.Right - r),
                (Edge.Top,    t - wa.Top),
                (Edge.Bottom, wa.Bottom - b),
            };
            return edges.OrderBy(x => x.d).First().e;
        }

        private enum Edge { Left, Right, Top, Bottom }

        private void Tuck(Edge edge)
        {
            var wa = SystemParameters.WorkArea;

            // 记住球的原位置，供唤回时还原。
            // ★ 只在"还没是条"时记：重复收纳会把"球的家"记成贴边条的坐标。
            if (!_tucked) _restoreRect = new Rect(Left, Top, Width, Height);
            _tucked = true;

            CloseMenu();
            StopIdleTimer();

            // 条先放出来但全透明，等球淡掉一半再淡入，免得两者叠成一团
            StripPanel.Visibility = Visibility.Visible;
            StripPanel.Opacity = 0;

            // 箭头指向屏幕内侧（几何本身朝右，这里按贴边方向转）
            //   Left→►  Right→◄  Top→▼  Bottom→▲
            StripArrow.RenderTransform = new RotateTransform(edge switch
            {
                Edge.Left => 0,
                Edge.Right => 180,
                Edge.Top => 90,
                Edge.Bottom => 270,
                _ => 0
            });

            // 目标几何：WPF 改 Width/Height 时保持左上角不动，所以 Left/Top 必须一起给
            double tl = 0, tt = 0, tw = 0, th = 0;

            switch (edge)
            {
                case Edge.Left:
                    tw = StripThickness; th = StripLength;
                    tl = wa.Left;
                    tt = Clamp(_restoreRect.Y, wa.Top + 4, wa.Bottom - StripLength - 4);
                    break;

                case Edge.Right:
                    tw = StripThickness; th = StripLength;
                    tl = wa.Right - StripThickness;
                    tt = Clamp(_restoreRect.Y, wa.Top + 4, wa.Bottom - StripLength - 4);
                    break;

                case Edge.Top:
                    tw = StripLength; th = StripThickness;
                    tt = wa.Top;
                    tl = Clamp(_restoreRect.X, wa.Left + 4, wa.Right - StripLength - 4);
                    break;

                case Edge.Bottom:
                    tw = StripLength; th = StripThickness;
                    tt = wa.Bottom - StripThickness;
                    tl = Clamp(_restoreRect.X, wa.Left + 4, wa.Right - StripLength - 4);
                    break;
            }

            // 原来这里是直接赋值 = 一帧瞬移；改成带缓动的形变 + 交叉淡化
            MorphTo(tl, tt, tw, th, toBall: false);

            BclLauncher_Core.BclLogger.Log($"悬浮球：已贴{edge}边收纳成条");
        }

        /// <summary>形变动画代际：+1 即让上一轮作废（双向打断时用）。</summary>
        private int _tuckGen;

        /// <summary>
        /// 球 ⇄ 条 的形变动画（收纳 / 唤回抽屉共用一个实现）。
        ///
        /// 原实现直接改 Width/Height/Left/Top，一帧之内瞬移，非常生硬。
        /// 这里用 CubicEase EaseOut（非线性：起手快、结尾稳），跟吸附动画同一套手感；
        /// 几何形变的同时，退场方淡出、进场方等一拍再淡入。
        /// 结束后必须清掉动画再写本地值 —— 否则属性被动画值锁住，后续读写全是旧值。
        /// </summary>
        private void MorphTo(double tl, double tt, double tw, double th, bool toBall)
        {
            int gen = ++_tuckGen;
            int remaining = 4;

            // 交叉淡化：进场方先放出来但全透明，等退场方淡掉一半再淡入，免得叠成一团
            if (toBall)
            {
                // 条 → 球：球从全透明长出来，条淡掉收走
                BallPanel.Visibility = Visibility.Visible;
                BallPanel.Opacity = 0;

                Fade(StripPanel, 0.0, MorphDurationMs / 2, 0, EasingMode.EaseIn, gen);
                Fade(BallPanel, 1.0, MorphDurationMs / 2, MorphFadeDelayMs, EasingMode.EaseOut, gen);
            }
            else
            {
                // 球 → 条：球淡掉，条稍后浮出来
                StripPanel.Visibility = Visibility.Visible;
                StripPanel.Opacity = 0;

                Fade(BallPanel, 0.0, MorphDurationMs / 2, 0, EasingMode.EaseIn, gen);
                Fade(StripPanel, 1.0, MorphDurationMs / 2, MorphFadeDelayMs, EasingMode.EaseOut, gen);
            }

            void Step(DependencyProperty prop, double to)
            {
                var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(MorphDurationMs))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };

                anim.Completed += (_, _) =>
                {
                    // ★ 先判代际再动属性：作废的动画若还去 BeginAnimation(null)，
                    //   会把新一轮正在跑的动画误删掉。
                    if (gen != _tuckGen) return;

                    try
                    {
                        BeginAnimation(prop, null);
                        SetValue(prop, to);
                    }
                    catch { /* 窗口已关 / 属性已失效时忽略 */ }

                    if (--remaining == 0) FinishMorph(gen, toBall);
                };

                BeginAnimation(prop, anim);
            }

            Step(LeftProperty, tl);
            Step(TopProperty, tt);
            Step(WidthProperty, tw);
            Step(HeightProperty, th);
        }

        /// <summary>收纳收尾：把球彻底藏起来，并把透明度还原给下次用。</summary>
        private void FinishMorph(int gen, bool toBall)
        {
            if (gen != _tuckGen) return;

            if (toBall)
            {
                // 抽屉开完：条收起来，球还原成不透明
                StripPanel.Visibility = Visibility.Collapsed;
                StripPanel.Opacity = 1;
                BallPanel.Opacity = 1;

                // 此刻 Left/Top 才是真正的球位 —— 动画期间一直是条的坐标，
                // 早一步落盘会把球的"家"写成贴边条的位置。
                SavePositionToConfig();
            }
            else
            {
                // 收纳收尾：球彻底藏起来，透明度还原给下次用
                BallPanel.Visibility = Visibility.Collapsed;
                BallPanel.Opacity = 1;
                StripPanel.Opacity = 1;
            }
        }

        /// <summary>单元素透明度动画；同样受代际保护。</summary>
        private void Fade(UIElement el, double to, int durMs, int delayMs, EasingMode mode, int gen)
        {
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(durMs))
            {
                EasingFunction = new CubicEase { EasingMode = mode },
                BeginTime = TimeSpan.FromMilliseconds(delayMs)
            };

            anim.Completed += (_, _) =>
            {
                if (gen != _tuckGen) return;

                try
                {
                    el.BeginAnimation(UIElement.OpacityProperty, null);
                    el.SetValue(UIElement.OpacityProperty, to);
                }
                catch { }
            };

            el.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        /// <summary>打断正在跑的收纳动画（唤回时调用），把几何/透明度交还给本地值。</summary>
        private void CancelTuckAnimation()
        {
            _tuckGen++;   // 先失效，再拆动画

            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);
            BallPanel.BeginAnimation(UIElement.OpacityProperty, null);
            StripPanel.BeginAnimation(UIElement.OpacityProperty, null);

            BallPanel.Opacity = 1;
            StripPanel.Opacity = 1;
        }

        private void Strip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // 条上单击也直接唤回（悬停已能唤回，点击作为补充）
            RestoreFromStrip();
        }

        /// <summary>需求：鼠标悬停在贴边条上 → 召唤回悬浮球。</summary>
        private void Strip_MouseEnter(object sender, MouseEventArgs e)
        {
            RestoreFromStrip();
        }

        private void RestoreFromStrip()
        {
            if (!_tucked) return;
            _tucked = false;

            // 收纳动画还没跑完就被唤回 → 打断它，否则动画完成时会把几何写回条的位置
            CancelTuckAnimation();

            // 目标几何 = 收纳前球的位置（该位置已失效则推回屏幕内）
            var wa = SystemParameters.WorkArea;
            double tw = BallSize, th = BallSize;
            double tl = Clamp(_restoreRect.X, wa.Left, wa.Right - tw);
            double tt = Clamp(_restoreRect.Y, wa.Top, wa.Bottom - th);

            // 刚唤回时鼠标正压在球上，别立刻弹菜单（等移开再进）
            _suppressMenuUntil = DateTime.UtcNow.AddMilliseconds(500);

            // 抽屉打开：从"条"形变回"球"，带缓动 + 交叉淡化
            MorphTo(tl, tt, tw, th, toBall: true);

            // ★ 修复"鼠标挪开就不会变回条"：唤回后立刻启动闲置计时。
            //   若鼠标落进球区域会触发 MouseEnter 把计时停掉（继续用球）；
            //   若鼠标还留在条的位置（球与条不重合），计时到期 → 自动重新收纳成条。
            StartIdleTimer();

            BclLauncher_Core.BclLogger.Log("悬浮球：已从贴边条唤回");

            // 注意：SavePositionToConfig() 已挪到 MorphTo 收尾（FinishMorph）——
            // 这里 Left/Top 还是条的坐标，此刻落盘会把球的"家"写成贴边条的位置。
        }

        private void ClampToScreen()
        {
            var wa = SystemParameters.WorkArea;
            Left = Clamp(Left, wa.Left, wa.Right - Width);
            Top = Clamp(Top, wa.Top, wa.Bottom - Height);
        }

        private static double Clamp(double v, double min, double max)
            => v < min ? min : (v > max ? max : v);

        // =====================================================
        // ================== 悬停菜单 ==========================
        // =====================================================
        private void Panel_MouseEnter(object sender, MouseEventArgs e)
        {
            StopIdleTimer();          // 鼠标回来了，取消"闲置收纳"

            if (_tucked || _dragging) return;
            if (DateTime.UtcNow < _suppressMenuUntil) return;

            OpenMenu();
        }

        /// <summary>
        /// MouseLeave 处理器（XAML 仍绑定）。
        ///
        /// 关闭菜单的时机**不放这里**，仍由 <see cref="OnMenuWatchTick"/> 每 150ms 轮询判定：
        /// 球是圆的、菜单在旁边，两者之间有缝隙，鼠标穿过缝隙时若按 MouseLeave 关闭，
        /// 菜单会在鼠标到达前就消失 —— 这正是"悬停在菜单上根本选不了、会消失"的原因。
        ///
        /// 但"启动闲置计时"必须在这里做：本方法曾被整个清空，导致鼠标移开球后
        /// 再也没有任何路径启动收纳计时（拖完球移开、唤回后抑制期内移开等），
        /// 球就永远不会变回条了。
        /// </summary>
        private void Panel_MouseLeave(object sender, MouseEventArgs e) => ResumeIdleTimer();

        /// <summary>
        /// 恢复闲置计时（带状态守卫，可在任意"鼠标已不在球上/菜单已关"的时机安全调用）：
        /// 已收纳、拖动中、任一菜单仍打开时不启动，其余情况启动"闲置 4 秒 → 收纳成条"。
        /// </summary>
        private void ResumeIdleTimer()
        {
            if (_tucked || _dragging) return;
            if (MenuPopup.IsOpen || BallContextMenu.IsOpen) return;   // 菜单开着 → 交给轮询/菜单关闭逻辑
            StartIdleTimer();
        }

        private void CloseMenu()
        {
            StopMenuWatch();
            MenuPopup.IsOpen = false;
        }

        // =====================================================
        // ================== 菜单开关（轮询判定）==============
        // =====================================================
        private void OpenMenu()
        {
            if (MenuPopup.IsOpen) return;
            MenuPopup.IsOpen = true;
            StartMenuWatch();
        }

        private void StartMenuWatch()
        {
            if (_menuWatch == null)
                _menuWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };

            _menuWatch.Tick -= OnMenuWatchTick;
            _menuWatch.Tick += OnMenuWatchTick;
            _menuWatch.Start();
        }

        private void StopMenuWatch()
        {
            if (_menuWatch == null) return;
            _menuWatch.Stop();
            _menuWatch.Tick -= OnMenuWatchTick;
        }

        /// <summary>
        /// 每 150ms 查一次鼠标：还在球/菜单上就保持打开并取消闲置收纳；
        /// 已离开则关闭菜单并启动闲置倒计时（到期自动收纳成条）。
        /// 轮询比 MouseLeave 可靠 —— 不受缝隙、Popup 边界和事件顺序影响。
        /// </summary>
        private void OnMenuWatchTick(object? sender, EventArgs e)
        {
            if (!MenuPopup.IsOpen)
            {
                StopMenuWatch();
                return;
            }

            if (IsMouseOverBallOrMenu())
            {
                StopIdleTimer();   // 正在操作菜单，别收纳
                return;
            }

            StopMenuWatch();
            CloseMenu();

            if (!_tucked && !_dragging)
                StartIdleTimer();
        }

        private bool IsMouseOverBallOrMenu()
        {
            try
            {
                if (BallPanel.IsMouseOver) return true;
                if (!MenuPopup.IsOpen) return false;

                if (MenuPanel.IsMouseOver) return true;

                // Popup 可能尚未完成命中测试，兜底用坐标判断
                if (MenuPanel.ActualWidth > 0 && MenuPanel.ActualHeight > 0)
                {
                    var pt = Mouse.GetPosition(MenuPanel);
                    if (pt.X >= 0 && pt.Y >= 0 &&
                        pt.X <= MenuPanel.ActualWidth && pt.Y <= MenuPanel.ActualHeight)
                        return true;
                }
            }
            catch { }
            return false;
        }

        // =====================================================
        // ================== 快捷操作 ==========================
        // =====================================================
        private void BtnQuickLaunch_Click(object sender, RoutedEventArgs e)
        {
            CloseMenu();

            // 立刻亮起进度 —— 后面若没能真正接上主页，InvokeQuickAction 会把它撤掉
            BallLaunchStatus.Begin(LR("HomeStatusLaunching", "正在启动游戏"));

            // ★ 不再 ResumeIdleTimer()：启动期间由 OnBallLaunchStatusChanged 接管计时，
            //   收工时它会自己恢复「闲置一会儿收纳成条」。
            InvokeQuickAction("launch");
        }

        /// <summary>
        /// 选择版本 → 独立小窗，**不再唤起启动器主窗口**。
        ///
        /// 这是纯导航页，为它把整个启动器拉到前台既重又抢焦点；
        /// 小窗里 Frame 宿主 <see cref="BCL.Page.VersionSelectPage"/>，
        /// 页内的 PageTransitionHelper.FindParentFrame 照常能找到宿主 Frame。
        /// </summary>
        private void BtnQuickVersion_Click(object sender, RoutedEventArgs e)
        {
            CloseMenu();
            ResumeIdleTimer();
            QuickPageWindow.ShowVersionSelect();
        }

        /// <summary>版本设置 → 同样走独立小窗；没选版本时按原逻辑提示（不创建窗口）。</summary>
        private void BtnQuickSettings_Click(object sender, RoutedEventArgs e)
        {
            CloseMenu();
            ResumeIdleTimer();

            string? version = BCL.Page.VersionSelectPage.GetLastVersion();

            if (string.IsNullOrWhiteSpace(version))
            {
                BCL.Controls.AppDialog.Show(
                    LR("VerSetNoVersion", "还没有选择游戏版本，请先点「选择版本」选一个。"),
                    LR("VerSetTitle", "版本设置"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            QuickPageWindow.ShowVersionSettings(version);
        }

        /// <summary>取本地化文案：语言包在 Application 资源里，取不到就用回退值。</summary>
        private static string LR(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        /// <summary>
        /// 把动作转给主页执行 —— **全程不把启动器窗口拉到前台**。
        ///
        /// 原实现是 <c>GetOrOpenMainWindow() → Activate() → Topmost 抖一下 → WindowState=Normal</c>，
        /// 于是点一下悬浮球整个启动器就糊到脸上。用户要的是"在球里完成"。
        /// 现在宿主走 <see cref="AcquireSilentHost"/>（用户没开就造个隐身的），这里只负责转发。
        ///
        /// 接不上主页时必须把启动状态撤掉（<c>BallLaunchStatus.End</c>），否则球会一直转。
        /// </summary>
        private static void InvokeQuickAction(string action)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;

                app.Dispatcher.Invoke(() =>
                {
                    var main = AcquireSilentHost();
                    if (main == null)
                    {
                        BclLauncher_Core.BclLogger.Warn("悬浮球：拿不到宿主窗口，忽略快捷操作");
                        BallLaunchStatus.End();
                        return;
                    }

                    // HomePage 在 MainWindow.Loaded 里创建；隐身宿主 Show() 返回时通常已派发，
                    // 万一还没有就延后一帧再转。
                    if (main.ContentFrame?.Content == null)
                    {
                        main.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                        {
                            main.QuickAction(action);
                            EnsureHomePageReached(main);
                        }));
                    }
                    else
                    {
                        main.QuickAction(action);
                        EnsureHomePageReached(main);
                    }
                });
            }
            catch (Exception ex)
            {
                BclLauncher_Core.BclLogger.Error($"悬浮球：快捷操作失败 {ex.Message}");
                BallLaunchStatus.End();
            }
        }

        /// <summary>动作发出去了但主页没接住（ContentFrame 不是 HomePage）→ 撤掉启动状态，别让球空转。</summary>
        private static void EnsureHomePageReached(BCL.MainWindow main)
        {
            if (main.ContentFrame?.Content is BCL.Page.HomePage) return;
            BallLaunchStatus.End();
        }
    }
}
