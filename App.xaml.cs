using BCL.Page;
using Microsoft.Win32;
using Newtonsoft.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BCL
{
    public partial class App : Application
    {
        public static readonly string AccountCacheFile =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "account_cache.json");

        public static readonly string DefaultConfigPath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "accounts.lg");

        private static string L(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        /// <summary>
        /// 崩溃落盘：BclLogger 只存内存，进程一死日志就没了（本启动器历史上多次"无痕自退"）。
        /// 这里把未处理异常追加写到文件，方便事后定位。
        /// </summary>
        private static void DumpCrash(string tag, string message, string? stack)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "crash.log");
                string text =
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] pid={Environment.ProcessId} {tag}\r\n" +
                    $"{message}\r\n{stack}\r\n{new string('-', 72)}\r\n";
                File.AppendAllText(file, text, System.Text.Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>
        /// 单实例锁：两个启动器同时跑会互相覆盖 bcl_config.json / account_cache.json，
        /// 用户只看到"改完设置、重启又变回去"，完全查不出原因。
        /// </summary>
        private static Mutex? _singleInstanceMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            bool isFirstInstance = true;
            _singleInstanceMutex = new Mutex(true, @"Local\BCL_Launcher_SingleInstance", out isFirstInstance);
            if (!isFirstInstance)
            {
                BclLogger.Warn("启动器已在运行：本次启动被拒（防止两个进程互相覆盖配置）");
                MessageBox.Show(
                    L("AppAlreadyRunningBody",
                      "BCL 已经在运行了。\n\n同时开两个会互相覆盖配置和账号文件，请先关掉另一个窗口再开。"),
                    L("AppAlreadyRunningTitle", "已经在运行"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (s, args) =>
            {
                BclLogger.Error($"UI线程未处理异常：{args.Exception.Message}");
                DumpCrash("UI-thread", args.Exception.ToString(), null);
                BCL.Controls.AppDialog.Show(
                    string.Format(L("AppUiErrorBody", "UI线程未处理异常：{0}\n\n{1}"),
                        args.Exception.Message, args.Exception.StackTrace),
                    L("AppUiErrorTitle", "程序异常"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    BclLogger.Error($"全局严重异常：{ex.Message}");
                    DumpCrash("fatal", ex.ToString(), null);
                    BCL.Controls.AppDialog.Show(
                        string.Format(L("AppFatalBody", "全局严重异常：{0}\n\n{1}"),
                            ex.Message, ex.StackTrace),
                        L("AppFatalTitle", "致命异常"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                DumpCrash("task", args.Exception.ToString(), null);
                args.SetObserved();
            };

            base.OnStartup(e);

            // ★ 语言必须先初始化再打启动横幅：否则 banner / 版本 / 系统 / 工作目录
            //   这几行在任何语言生效之前就落盘，切英文后它们仍留在中文（日志英文化的死角）。
            LanguageManager.InitFromConfig();

            BclLogger.Log("========== BCL 启动器启动 ==========");
            // （种子地图/市场相关初始化已移除）
            BclLogger.Log($"版本：v{AppConfig.AppVersion}");
            BclLogger.Log($"系统：{Environment.OSVersion}");
            BclLogger.Log($"工作目录：{AppContext.BaseDirectory}");

            // ★ 初始化个性化字体（读配置 + 应用；必须在主窗口创建前，好让所有窗口继承）
            try
            {
                SettingsPage.InitFont();
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"字体初始化失败：{ex.Message}");
            }

            // ★ 字体守卫：Popup（下拉项/右键菜单）/ ToolTip 不在 Window 继承链上，
            //   以及模板里写死系统字体的 ComboBox，靠它统一回方圆体。
            FontFixer.Install();

            // ★ 初始化全局下载中心：原版游戏下载 / 启动器更新自动进「下载管理」
            try
            {
                BclLauncher_Core.DownloadCenter.Init();
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"下载中心初始化失败：{ex.Message}");
            }

            var splash = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                Topmost = true,
                Width = 100,
                Height = 100
            };
            var image = new Image
            {
                Source = new BitmapImage(new Uri("pack://application:,,,/Resources/launcher_icon.png", UriKind.Absolute)),
                Width = 64,
                Height = 64
            };
            var grid = new Grid();
            grid.Children.Add(image);
            splash.Content = grid;
            splash.Show();

            RegisterLgFileAssociation();

            if (e.Args.Length > 0)
            {
                string arg = e.Args[0];
                if (File.Exists(arg) && Path.GetExtension(arg).Equals(".lg", StringComparison.OrdinalIgnoreCase))
                {
                    BclLogger.Log($"检测到 .lg 文件参数：{arg}");
                    ImportAndSaveAccountFile(arg);
                }
            }

            // ★ 闪屏停留从 2.5s 缩到 1s：实测启动大头之一就是这段固定等待
            //   （窗口出现 3.8~4.2s ≈ 闪屏前初始化 ~1.5s + 本计时 2.5s）。
            //   1s 足够露出品牌图，主窗口在到点后构造并接管。
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
            timer.Tick += (s, args) =>
            {
                timer.Stop();
                BclLogger.Log("关闭闪屏，打开主窗口");
                MainWindow main = new MainWindow();
                MainWindow = main;
                main.Show();
                splash.Close();

                // ★ 主窗口整棵树（导航栏 / 标题栏 / 侧边栏）同样要统一字体：
                //   HandyControl 的隐式样式把 Button 等的 FontFamily 写死成 "Microsoft YaHei UI"，
                //   只靠 Window 的继承到不了这些控件（实测主页就有 4 处按钮/加载遮罩是中文字体）。
                Dispatcher.BeginInvoke(new Action(() => FontFixer.Apply(main, "main")),
                    System.Windows.Threading.DispatcherPriority.Loaded);

                // ★ 更新提示：版本号变了说明刚被更新过（自动更新或手动覆盖都算）
                ShowUpdateNotice(main);

                // ★ 启动时的更新动作：按「更新方式」两档分流（自动更新 / 提醒我）
                _ = TryAutoUpdateAsync();

                // ★ 桌面悬浮球（个性化里开启）：按配置恢复
                if (AppConfig.FloatingEnabled)
                    Controls.FloatingBallWindow.ShowBall();

                if (AppConfig.AutoOpenConsole)
                {
                    try
                    {
                        BclLogger.Log("启动器配置：自动打开终端窗口");
                        var consoleWin = new ConsoleWindow();
                        consoleWin.Show();
                    }
                    catch (Exception ex)
                    {
                        BclLogger.Error($"无法打开终端窗口：{ex.Message}");
                    }
                }
            };
            timer.Start();
        }

        // =====================================================
        // ================== 更新提示 =========================
        // =====================================================
        /// <summary>
        /// 启动时提示「Basic Craft Launcher 已更新到 vX.Y.Z」。
        /// 用 LastRunVersion（上次启动时的版本）对比当前版本 —— 无论自动更新还是手动覆盖安装都能识别。
        /// 首次运行（记录为空）只写入版本、不弹窗，避免新用户一进来就被打断。
        /// </summary>
        private void ShowUpdateNotice(Window owner)
        {
            try
            {
                string last = AppConfig.LastRunVersion;
                string current = AppConfig.AppVersion;

                if (string.IsNullOrEmpty(last))
                {
                    // 首次运行：建立基线，不提示
                    AppConfig.LastRunVersion = current;
                    return;
                }

                if (UpdateChecker.CompareVersion(current, last) > 0)
                {
                    string body = string.Format(
                        L("AppUpdatedBody", "Basic Craft Launcher 已更新到 {0}"),
                        "v" + current);

                    string detail = string.Format(
                        L("AppUpdatedFrom", "\n\n更新自 v{0}"), last);

                    BCL.Controls.AppDialog.Show(owner, body + detail,
                        L("AppUpdatedTitle", "更新完成"),
                        MessageBoxButton.OK, MessageBoxImage.Information);

                    BclLogger.Log($"启动器已从 v{last} 更新到 v{current}");
                }

                // 不管有没有更新，都记录本次启动版本（下次启动才能正确识别）
                AppConfig.LastRunVersion = current;
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"更新提示失败：{ex.Message}");
                try { AppConfig.LastRunVersion = AppConfig.AppVersion; } catch { }
            }
        }

        // =====================================================
        // ================== 自动更新 =========================
        // =====================================================
        /// <summary>
        /// 启动后的更新动作，只有两档，互不重叠：
        ///   Auto   = 静默下载 + 安装重启，全程不弹框；
        ///   Notify = 启动检查一次，发现新版本弹框问「是否现在更新」，绝不静默安装。
        /// 两档都会检查更新，区别只在「发现了以后装不装」。
        /// </summary>
        private async Task TryAutoUpdateAsync()
        {
            bool autoInstall = AppConfig.UpdateMode == AppConfig.UpdateAuto;

            try
            {
                // 让启动流程先跑完（渲染、读配置、订阅日志），别和首屏抢资源
                await Task.Delay(TimeSpan.FromSeconds(8));

                BclLogger.Log(autoInstall
                    ? "自动更新：后台检查新版本..."
                    : "更新提醒：后台检查新版本...");
                var info = await UpdateChecker.CheckAsync(AppConfig.AppVersion);

                if (info == null)
                {
                    BclLogger.Log("更新检查：已是最新版本");
                    return;
                }

                if (string.IsNullOrEmpty(info.ZipUrl))
                {
                    BclLogger.Warn($"更新检查：{info.Tag} 未提供 zip 更新包，跳过（可手动下载）");
                    return;
                }

                if (autoInstall)
                {
                    BclLogger.Log($"自动更新：发现 {info.Tag}，开始静默下载...");
                    await BCLUpdater.UpdateAsync(info.ZipUrl, silent: true, expectedSha256: info.ZipSha256);
                    // UpdateAsync 成功时会关闭本进程并由 bat 覆盖重启；
                    return;
                }

                // Notify：只提醒，装不装由用户当场决定
                BclLogger.Log($"更新提醒：发现 {info.Tag}，询问是否现在更新");
                var answer = BCL.Controls.AppDialog.Show(
                    string.Format("发现新版本 {0}（当前 v{1}）。\n\n是否现在下载并安装更新？\n\n更新期间启动器会自动关闭，装完自动重启。",
                                  info.Tag, AppConfig.AppVersion),
                    "发现新版本",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (answer != MessageBoxResult.Yes)
                {
                    BclLogger.Log("更新提醒：用户选择稍后再说");
                    return;
                }

                BclLogger.Log($"更新提醒：用户确认，开始更新 {info.Tag}");
                await BCLUpdater.UpdateAsync(info.ZipUrl, expectedSha256: info.ZipSha256);
            }
            catch (Exception ex)
            {
                // 网络失败等一律静默：下次启动再试，不打扰用户
                BclLogger.Warn($"更新检查：本次跳过（{ex.Message}）");
            }
        }

        /// <summary>应用退出：确保悬浮球一起关掉，避免残留一个无主窗口。</summary>
        protected override void OnExit(ExitEventArgs e)
        {
            try { Controls.FloatingBallWindow.CloseBall(); }
            catch { }

            // ★ 退出收尾陶瓦联机进程：旧实现只关悬浮球，启动器关掉后 terracotta 仍留在后台
            //   （占端口；下次启动会被当成「外部实例」，状态判断和创建房间都受影响）。
            //   Stop() 只在「游戏退出后自动关闭陶瓦进程」开启时才 Kill 进程，
            //   其余情况只发收尾请求 —— 这里沿用该设置，不擅自改用户选择。
            try { BCL.Multiplayer.TerracottaService.GetInstance().Stop(); }
            catch { }

            base.OnExit(e);
        }

        private void ImportAndSaveAccountFile(string filePath)
        {
            try
            {
                var accounts = AccountFile.LoadFromFile(filePath);
                if (accounts == null || accounts.Count == 0)
                {
                    BclLogger.Warn("导入失败：文件内容为空");
                    BCL.Controls.AppDialog.Show(L("AppImportEmpty", "导入失败：文件内容为空"));
                    return;
                }
                AccountFile.SaveToDefaultConfig(accounts);
                AccountManager.CurrentAccount = accounts[0];
                SaveLastUUID(accounts[0].UUID);
                if (Application.Current.MainWindow is MainWindow mw)
                    mw.Dispatcher.Invoke(mw.RefreshUserUI);
                if (Application.Current.Properties["HomePage"] is HomePage hp)
                    hp.Dispatcher.Invoke(() => hp.AutoSelectAccount());
                BclLogger.Log($"成功导入 {accounts.Count} 个账户");
                BCL.Controls.AppDialog.Show(
                    string.Format(L("AppImportOkBody", "成功导入 {0} 个账户！"), accounts.Count),
                    L("AppImportOkTitle", "导入成功"));
            }
            catch (Exception ex)
            {
                BclLogger.Error($"导入失败：{ex.Message}");
                BCL.Controls.AppDialog.Show(string.Format(L("AppImportFailBody", "导入失败：{0}"), ex.Message));
            }
        }

        public static void SaveLastUUID(string uuid)
        {
            try
            {
                var cache = new AccountCache { LastUUID = uuid };
                File.WriteAllText(AccountCacheFile, JsonConvert.SerializeObject(cache));
            }
            catch { }
        }

        private void RegisterLgFileAssociation()
        {
            string progId = "BCL.LauncherAccount";
            string extension = ".lg";
            string appPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey($"Software\\Classes\\{extension}"))
                {
                    if (key?.GetValue(null)?.ToString() == progId) return;
                }
                using (var progKey = Registry.CurrentUser.CreateSubKey($"Software\\Classes\\{progId}"))
                {
                    progKey.SetValue(null, L("AppLgFileDesc", "BCL 启动器账户配置文件"));
                    using (var cmdKey = progKey.CreateSubKey("shell\\open\\command"))
                    {
                        cmdKey.SetValue(null, $"\"{appPath}\" \"%1\"");
                    }
                }
                using (var extKey = Registry.CurrentUser.CreateSubKey($"Software\\Classes\\{extension}"))
                {
                    extKey.SetValue(null, progId);
                }
                SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);
    }

    public class AccountCache
    {
        public string LastUUID { get; set; }
    }
}