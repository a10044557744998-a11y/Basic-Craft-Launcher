using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using Newtonsoft.Json.Linq;

namespace BclLauncher_Core;

/// <summary>
/// 自研游戏启动引擎（替代 StarLight_Core）：
/// 版本链解析 → 参数构建（JVM/游戏参数、占位符替换）→ 进程启动 → 启动后处理。
/// Forge 1.17+（bootstraplauncher）同样走通用逻辑：其 jvm/game 参数都在 json 里。
/// </summary>
public static class MinecraftLauncher
{
    /// <summary>完整启动流程：登录 → Java → 核心文件 → 参数构建 → 启动 → 后处理。</summary>
    public static async Task<LaunchResult> LaunchAsync(LaunchOptions options)
    {
        if (options == null) return LaunchResult.Fail("启动参数为空");
        if (string.IsNullOrWhiteSpace(options.Version))
            return LaunchResult.Fail("请先选择游戏版本");

        // ★ GameRoot 归一化为绝对路径。
        //   java 进程的 WorkingDirectory = 游戏根，若 classpath/natives/assets 仍是
        //   相对启动器 CWD 的路径，java 会把它们解析成 游戏根\.minecraft\...
        //   （前缀翻倍）→ client.jar 不在 classpath → ClassNotFoundException 秒退。
        try
        {
            if (!string.IsNullOrWhiteSpace(options.GameRoot))
                options.GameRoot = Path.GetFullPath(options.GameRoot);
        }
        catch (Exception ex)
        {
            return LaunchResult.Fail($"游戏目录路径无效：{ex.Message}");
        }

        try
        {
            // 1. 账户
            options.Report("account", 35, "正在加载账户");
            var auth = await Authenticator.LoginAsync(options.Account, options.AccountFilePath);
            if (!auth.Success)
                return LaunchResult.Fail(auth.Error);

            // 1.5 外置登录认证 agent
            //   Nide8 / Yggdrasil 拿到的 token 必须由 agent 注入 JVM，游戏内才能向认证服务器校验。
            //   缺这一步 = 账户能进启动器、游戏却联机/正版验证失败。
            //   离线/微软账户返回空串，不产生任何开销。
            options.Report("account", 42, "准备认证组件");
            string agentArg = await AuthAgent.BuildAsync(options,
                new Progress<string>(s => options.Report("account", 45, s)));

            // 2. Java
            options.Report("java", 20, "正在选择 Java");
            string javaPath = ResolveJavaPath(options, out string javaError);
            if (string.IsNullOrEmpty(javaPath))
            {
                // ★ 本机 Java 不够格 → 自动下载游戏所需主版本的 JRE（缓存过一次就秒开）。
                //   低版本 Java 无法在字节码层跑高版本游戏（JVM 硬限制），
                //   官方/PCL/HMCL 的通行做法就是把对的 Java 自动备好、用户无感。
                int need = JavaSelector.GetRequiredJavaMajor(options.Version);
                options.Report("java", 22, $"本机缺少 Java {need}，正在自动下载…");

                var javaProgress = new Progress<double>(p =>
                    options.Report("java", 22 + (int)(p * 0.06), $"下载 Java {need}… {p:F0}%"));

                string? downloaded = await JavaDownloader.EnsureAsync(need, javaProgress);
                if (string.IsNullOrEmpty(downloaded))
                {
                    // 下载失败 → 保留原始诊断（含"请安装 Java N"指引）
                    return LaunchResult.Fail(
                        (string.IsNullOrEmpty(javaError) ? $"未找到可用的 Java 环境。" : javaError) +
                        $"\n自动下载 Java {need} 也失败了（网络问题？），可手动安装后重试。");
                }

                javaPath = downloaded;
                options.Report("java", 30, $"Java(自动下载): {javaPath}");
            }
            else
            {
                options.Report("java", 30, $"Java: {javaPath}");
            }

            // 3. 核心文件
            if (options.EnsureCoreFiles)
            {
                options.Report("core", 60, "正在检查核心文件");
                var progress = new Progress<string>(s => options.Report("core", 75, s));
                await CoreFileChecker.EnsureAllAsync(options.GameRoot, options.Version, progress);
            }

            // 4. 版本解析 + 参数构建
            options.Report("build", 85, "正在构建启动参数");
            var resolved = VersionChain.Resolve(options.GameRoot, options.Version);
            var (jvmArgs, gameArgs) = BuildArguments(resolved, options, auth, agentArg);

            // 4.5 启动前写游戏侧配置：语言跟随启动器语言 / 窗口策略 → options.txt
            GameOptionsFile.Apply(options);

            // 5. 启动
            options.Report("launch", 90, "进程启动中...");
            var proc = StartProcess(options, resolved, javaPath, jvmArgs, gameArgs);

            // 6. 启动后处理
            ProcessCustomizer.ApplyPriority(proc, options.Priority);
            ProcessCustomizer.ApplyWindowSize(proc, options);
            ProcessCustomizer.AttachVisibility(proc, options);

            options.Report("done", 100, "游戏已启动");
            return new LaunchResult { Success = true, Process = proc };
        }
        catch (Exception ex)
        {
            return LaunchResult.Fail($"启动流程异常：{ex.Message}");
        }
    }

    // =====================================================
    // ================== Java 解析 =========================
    // =====================================================
    private static string ResolveJavaPath(LaunchOptions options, out string error)
    {
        error = null;
        int required = JavaSelector.GetRequiredJavaMajor(options.Version);

        // 手动指定的 Java：只在版本够用时直接采用，否则继续走自动匹配，
        // 避免拿 Java 17 去跑 1.20.6 → UnsupportedClassVersionError(class file 65.0)。
        if (!string.IsNullOrWhiteSpace(options.JavaPath) && File.Exists(options.JavaPath))
        {
            var manual = JavaScanner.Probe(options.JavaPath) ?? JavaScanner.FromFileVersionInfo(options.JavaPath);
            if (manual == null || manual.Major >= required)
                return options.JavaPath;

            BclLogger.Log($"核心启动：指定的 Java 需要 {required}，实际 {manual.Major}，改用自动匹配");
        }

        if (options.AutoSelectJava)
        {
            var candidates = new List<JavaInfo>();

            foreach (var c in options.JavaCandidates)
            {
                try
                {
                    if (File.Exists(c))
                    {
                        var i = JavaScanner.Probe(c) ?? JavaScanner.FromFileVersionInfo(c);
                        if (i != null) candidates.Add(i);
                    }
                    else if (Directory.Exists(c)) candidates.AddRange(JavaScanner.Scan(new[] { c }));
                }
                catch { }
            }

            if (candidates.Count == 0)
                candidates.AddRange(JavaScanner.Scan(JavaScanner.DetectCommonCandidates()));

            // 优先在够格（>= required）的候选里挑，避免 SelectBest 兜底选到太旧的版本
            var eligible = candidates.Where(j => j.Major >= required).ToList();
            var best = JavaSelector.SelectBest(options.Version, eligible.Count > 0 ? eligible : candidates,
                options.FallbackJavaPath);

            if (best != null && !string.IsNullOrWhiteSpace(best.Path))
            {
                if (best.Major < required)
                {
                    error = $"游戏 {options.Version} 需要 Java {required}，" +
                            $"但本机只找到最高 Java {best.Major}。请安装 Java {required} 后重试。";
                    return null;
                }
                return best.Path;
            }

            error = candidates.Count == 0 ? "未找到可用的 Java 环境。" : "没有适配当前版本的 Java。";
            return null;
        }

        if (!string.IsNullOrWhiteSpace(options.FallbackJavaPath))
            return options.FallbackJavaPath;

        error = "未配置 Java 路径。";
        return null;
    }

    // =====================================================
    // ================== 参数构建 =========================
    // =====================================================
    private static (List<string> JvmArgs, List<string> GameArgs) BuildArguments(
        ResolvedVersion resolved, LaunchOptions options, AuthResult auth, string agentArg = "")
    {
        string gameRoot = options.GameRoot;
        string version = options.Version;
        string libraryDir = Path.Combine(gameRoot, "libraries");
        string nativesDir = Path.Combine(gameRoot, "versions", version, $"{version}-natives");
        string classpathSep = OperatingSystem.IsWindows() ? ";" : ":";

        // ---- classpath ----
        var classpath = new List<string>();
        string clientJar = resolved.ClientJarPath;
        if (File.Exists(clientJar)) classpath.Add(clientJar);

        foreach (var lib in resolved.Libraries)
        {
            string? artifact = lib["downloads"]?["artifact"]?["path"]?.ToString()
                               ?? DeriveLibPath(lib["name"]?.ToString());
            if (string.IsNullOrEmpty(artifact)) continue;

            string local = Path.Combine(libraryDir, artifact.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(local)) classpath.Add(local);
        }

        string cp = string.Join(classpathSep, classpath.Distinct());

        // ---- 账户值 ----
        string userName = options.Account?.Name ?? auth.Account?.Name ?? "Player";
        string uuid = auth.Uuid ?? options.Account?.UUID ?? Guid.NewGuid().ToString("N");
        string accessToken = auth.AccessToken ?? options.Account?.AccessToken ?? "0";
        string userType = (options.Account?.Type ?? "offline") == "microsoft" ? "msa" : "legacy";

        // ---- JVM 参数 ----
        var jvmArgs = new List<string>
        {
            $"-Xmx{Math.Max(512, options.MaxMemoryMB)}M",
            $"-Xms{Math.Max(256, options.MinMemoryMB)}M"
        };

        // ★ 外置登录认证 agent（Nide8 / Yggdrasil）：必须在 main class 之前注入 JVM，
        //   否则游戏进程不会带着认证 agent 启动，联机/正版验证会失败。
        if (!string.IsNullOrEmpty(agentArg))
            jvmArgs.Add(agentArg);

        var seenJvm = new HashSet<string>();
        foreach (var token in resolved.JvmArgsAll)
        {
            if (token.Type != JTokenType.String) continue;   // 条件对象（os 规则）暂跳过
            string s = token.ToString();

            // 去重（父层可能重复子层）
            if (!seenJvm.Add(s)) continue;

            // 跳过占位参数（-cp 由我们统一注入）
            if (s == "-cp" || s == "${classpath}") continue;

            s = s
                .Replace("${natives_directory}", nativesDir)
                .Replace("${library_directory}", libraryDir)
                .Replace("${classpath_separator}", classpathSep)
                .Replace("${version_name}", version)
                .Replace("${launcher_name}", "BCL")
                .Replace("${launcher_version}", "1.0.0")
                .Replace("${classpath_name}", cp);

            if (s.Contains("${")) continue;   // 仍有未知占位 → 丢弃

            jvmArgs.Add(s);
        }

        // 带 -Djava.library.path 的兜底（部分老版本 json 没写）
        if (!jvmArgs.Any(a => a.StartsWith("-Djava.library.path")))
            jvmArgs.Add($"-Djava.library.path={nativesDir}");

        // ★ Log4Shell（CVE-2021-44228）缓解：
        //   Mojang 的版本 json 自身不带任何缓解参数（实测 1.12.2 → log4j-core 2.8.1、
        //   1.17.1 → 2.14.1，均 < 2.16 受影响；1.20-pre1 → 2.19.0 免疫），
        //   官方启动器会给受影响版本注入该开关，防止恶意服务器通过 MOTD/聊天
        //   触发 JNDI 远程代码执行。json 里查不到 log4j-core 的超老版本
        //   （log4j 被打进 client.jar 的年代）按需要保护处理；该属性对新版 log4j 无害。
        bool log4jVulnerable = true;
        foreach (var lib in resolved.Libraries)
        {
            var parts = (lib["name"]?.ToString() ?? "").Split(':');
            if (parts.Length >= 3
                && parts[0] == "org.apache.logging.log4j"
                && parts[1] == "log4j-core")
            {
                log4jVulnerable = !Version.TryParse(parts[2], out var log4jVer)
                                  || log4jVer < new Version(2, 16);
                break;
            }
        }
        if (log4jVulnerable)
        {
            jvmArgs.Add("-Dlog4j2.formatMsgNoLookups=true");
            BclLogger.Log("核心启动：检测到受影响的 log4j，已注入 Log4Shell 缓解参数");
        }

        jvmArgs.Add("-cp");
        jvmArgs.Add(cp);

        // ---- 游戏参数 ----
        var gameArgs = new List<string>();

        void ExpandPlaceholders(List<string> target, IEnumerable<string> items)
        {
            foreach (var raw in items)
            {
                string s = raw
                    .Replace("${auth_player_name}", userName)
                    .Replace("${version_name}", version)
                    .Replace("${game_directory}", Path.GetFullPath(gameRoot))
                    .Replace("${assets_root}", Path.Combine(gameRoot, "assets"))
                    .Replace("${assets_index_name}", resolved.AssetIndexId)
                    .Replace("${auth_uuid}", uuid)
                    .Replace("${auth_access_token}", accessToken)
                    .Replace("${auth_session}", $"token:{accessToken}:{uuid}")
                    .Replace("${clientid}", "")
                    .Replace("${auth_xuid}", "")
                    .Replace("${user_type}", userType)
                    .Replace("${version_type}", string.IsNullOrWhiteSpace(options.CustomInfo) ? "release" : options.CustomInfo!)
                    .Replace("${resolution_width}", "854")
                    .Replace("${resolution_height}", "480")
                    .Replace("${user_properties}", "{}")
                    .Replace("${quickPlayPath}", "")
                    .Replace("${quickPlaySingleplayer}", "")
                    .Replace("${quickPlayMultiplayer}", "")
                    .Replace("${quickPlayRealms}", "");

                if (!string.IsNullOrWhiteSpace(s) && !s.Contains("${"))
                    target.Add(s);
            }
        }

        var gameRaw = resolved.GameArgsAll
            .Where(t => t.Type == JTokenType.String)
            .Select(t => t.ToString());

        ExpandPlaceholders(gameArgs, gameRaw);

        // 1.12- 老格式：minecraftArguments 整串
        if (gameArgs.Count == 0 && !string.IsNullOrEmpty(resolved.MinecraftArguments))
            ExpandPlaceholders(gameArgs, resolved.MinecraftArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        // ---- 分辨率参数：自定义 / 随启动器尺寸直接进启动参数（游戏创建窗口前生效，无闪动）。
        //      ApplyWindowSize 的后置 MoveWindow 仍保留，负责兜底与居中。
        //      （版本 json 里的同名条件项因 rules 规则被跳过，这里显式补上）----
        var (resW, resH) = ResolveResolution(options);
        if (resW > 0 && resH > 0)
        {
            gameArgs.Add("--width");
            gameArgs.Add(resW.ToString());
            gameArgs.Add("--height");
            gameArgs.Add(resH.ToString());
        }

        return (jvmArgs, gameArgs);
    }

    /// <summary>按窗口策略解析要传给游戏的分辨率；不需要时返回 (0,0)。</summary>
    private static (int W, int H) ResolveResolution(LaunchOptions options)
    {
        if (options.Window == WindowSizePolicy.Custom)
            return (Math.Max(320, options.WindowWidth), Math.Max(240, options.WindowHeight));

        if (options.Window == WindowSizePolicy.MatchLauncher)
        {
            try
            {
                var host = options.HostWindow;
                if (host != null)
                {
                    int w = 0, h = 0;
                    void Read()
                    {
                        w = (int)host.ActualWidth;
                        h = (int)host.ActualHeight;
                    }

                    if (host.Dispatcher.CheckAccess()) Read();
                    else host.Dispatcher.Invoke(Read);

                    if (w > 320 && h > 240) return (w, h);
                }
            }
            catch { /* 读不到尺寸 → 不加参数，交给后置 MoveWindow */ }
        }

        return (0, 0);
    }

    private static string DeriveLibPath(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var parts = name.Split(':');
        if (parts.Length < 3) return null;

        string grp = parts[0].Replace('.', '/');
        string art = parts[1];
        string ver = parts[2];
        string cls = parts.Length >= 4 ? "-" + parts[3] : "";
        return $"{grp}/{art}/{ver}/{art}-{ver}{cls}.jar";
    }

    // =====================================================
    // ================== 进程启动 =========================
    // =====================================================
    private static Process StartProcess(LaunchOptions options, ResolvedVersion resolved,
        string javaPath, List<string> jvmArgs, List<string> gameArgs)
    {
        string mainClass = string.IsNullOrWhiteSpace(resolved.MainClass)
            ? "net.minecraft.client.main.Main"
            : resolved.MainClass;

        var psi = new ProcessStartInfo
        {
            FileName = javaPath,
            WorkingDirectory = Path.GetFullPath(options.GameRoot),
            UseShellExecute = false,
            CreateNoWindow = true,        // ★ 不弹控制台窗口
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var a in jvmArgs) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(mainClass);
        foreach (var a in gameArgs) psi.ArgumentList.Add(a);

        BclLogger.Log($"核心启动：{javaPath} 主类={mainClass} JVM参数={jvmArgs.Count} 游戏参数={gameArgs.Count}");

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) options.LogLine("out", e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) options.LogLine("err", e.Data); };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        BclLogger.Log($"核心启动：已启动 PID={proc.Id}");
        return proc;
    }

    /// <summary>核心日志（BclLogger 引用保持在包内解耦：无则跳过）。</summary>
    private static class BclLogger
    {
        public static void Log(string message)
        {
            try
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    BclLauncher_Core.BclLogger.Log(message));
            }
            catch { }
        }
    }
}

/// <summary>进程后处理：优先级 / 窗口尺寸 / 可见性。</summary>
public static class ProcessCustomizer
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

    private const int SW_MAXIMIZE = 3;

    public static void ApplyPriority(Process proc, LaunchPriority priority)
    {
        if (proc == null) return;
        try
        {
            proc.PriorityClass = priority switch
            {
                LaunchPriority.Idle => ProcessPriorityClass.Idle,
                LaunchPriority.BelowNormal => ProcessPriorityClass.BelowNormal,
                LaunchPriority.Normal => ProcessPriorityClass.Normal,
                LaunchPriority.AboveNormal => ProcessPriorityClass.AboveNormal,
                LaunchPriority.High => ProcessPriorityClass.High,
                LaunchPriority.Realtime => ProcessPriorityClass.RealTime,
                _ => ProcessPriorityClass.Normal
            };
        }
        catch { }
    }

    public static void ApplyWindowSize(Process proc, LaunchOptions options,
        double? hostWidth = null, double? hostHeight = null)
    {
        if (proc == null || options == null) return;

        // 需要后置处理的两类事：① 自定义窗口标题（任意模式，游戏建窗时写死默认标题，出现后改写）
        //                      ② 尺寸（最大化 / 自定义 / 随启动器）
        // 默认与全屏的尺寸分别交给游戏自身 / options.txt 的 fullscreen:true。
        bool wantTitle = !string.IsNullOrWhiteSpace(options.WindowTitle);
        bool maximize = options.Window == WindowSizePolicy.Maximized;
        bool wantSize = options.Window is WindowSizePolicy.Maximized
            or WindowSizePolicy.Custom or WindowSizePolicy.MatchLauncher;

        if (!wantTitle && !wantSize) return;

        int targetW = 1280, targetH = 720;
        if (wantSize && !maximize)
        {
            switch (options.Window)
            {
                case WindowSizePolicy.MatchLauncher:
                    double hw = hostWidth ?? options.HostWindow?.ActualWidth ?? 0;
                    double hh = hostHeight ?? options.HostWindow?.ActualHeight ?? 0;
                    if (hw > 320) targetW = (int)hw;
                    if (hh > 240) targetH = (int)hh;
                    break;
                case WindowSizePolicy.Custom:
                    targetW = Math.Max(320, options.WindowWidth);
                    targetH = Math.Max(240, options.WindowHeight);
                    break;
            }
        }

        string title = wantTitle ? options.WindowTitle! : null;

        _ = Task.Run(async () =>
        {
            IntPtr hwnd = IntPtr.Zero;
            for (int i = 0; i < 60; i++)
            {
                try
                {
                    await Task.Delay(500);
                    proc.Refresh();
                    if (proc.HasExited) return;

                    hwnd = proc.MainWindowHandle;
                    if (hwnd != IntPtr.Zero)
                    {
                        await Task.Delay(1500);
                        proc.Refresh();
                        hwnd = proc.MainWindowHandle;
                        break;
                    }
                }
                catch { return; }
            }

            if (hwnd == IntPtr.Zero) return;

            // ① 改写窗口标题
            if (title != null)
            {
                try { SetWindowTextW(hwnd, title); }
                catch { }
            }

            if (!wantSize) return;

            try
            {
                if (maximize)
                {
                    ShowWindow(hwnd, SW_MAXIMIZE);
                    return;
                }

                int screenW = (int)SystemParameters.PrimaryScreenWidth;
                int screenH = (int)SystemParameters.PrimaryScreenHeight;
                int x = Math.Max(0, (screenW - targetW) / 2);
                int y = Math.Max(0, (screenH - targetH) / 2);
                MoveWindow(hwnd, x, y, targetW, targetH, true);
            }
            catch { }
        });
    }

    public static LauncherVisibilityScope AttachVisibility(Process proc, LaunchOptions options)
    {
        var scope = new LauncherVisibilityScope();
        if (proc == null || options == null) return scope;

        var policy = options.Visibility;
        var host = options.HostWindow;

        try
        {
            if (policy == LauncherVisibility.CloseNow)
            {
                System.Windows.Application.Current?.Shutdown();
                return scope;
            }

            if (host == null) return scope;

            var dispatcher = System.Windows.Application.Current?.Dispatcher ?? host.Dispatcher;

            switch (policy)
            {
                case LauncherVisibility.Minimize:
                    dispatcher.Invoke(() => host.WindowState = WindowState.Minimized);
                    break;
                case LauncherVisibility.HideThenClose:
                case LauncherVisibility.HideThenReopen:
                    dispatcher.Invoke(() => host.Hide());
                    break;
            }

            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) =>
            {
                try
                {
                    dispatcher.Invoke(() =>
                    {
                        switch (policy)
                        {
                            case LauncherVisibility.HideThenClose:
                                System.Windows.Application.Current?.Shutdown();
                                break;
                            case LauncherVisibility.HideThenReopen:
                            case LauncherVisibility.Minimize:
                                host.Show();
                                host.WindowState = WindowState.Normal;
                                break;
                        }
                    });
                }
                catch { }
            };
        }
        catch { }

        return scope;
    }
}

/// <summary>可见性作用域（句柄保留便于扩展）。</summary>
public sealed class LauncherVisibilityScope
{
}
