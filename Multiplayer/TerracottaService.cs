using BCL.Page;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace BCL.Multiplayer
{
    public class TerracottaService
    {
        private static TerracottaService? _instance;
        private static readonly object _lock = new object();

        public static TerracottaService GetInstance()
        {
            lock (_lock)
            {
                if (_instance == null)
                    _instance = new TerracottaService();
                return _instance;
            }
        }

        public static TerracottaService GetInstance(string exePath)
        {
            return GetInstance();
        }

        // terracotta 打印端口时的正则（形如 127.0.0.1:52341 或 localhost:52341）
        private static readonly Regex PortRegex = new(
            @"(?:127\.0\.0\.1|localhost|0\.0\.0\.0|\[::1\]|\[::\])\s*[:：]\s*(\d{2,5})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private int _port;
        private Process? _process;
        private bool _isExternalInstance;
        private string? _portFile;
        private volatile bool _hmcl2Rejected;

        private readonly HttpClient _http;
        private readonly HttpClient _probeHttp;
        private CancellationTokenSource? _pollCts;

        private readonly List<string> _logBuffer = new();
        private readonly object _logLock = new object();

        public event Action<string>? Status;
        public event Action<string>? RoomCode;
        public event Action<string>? Error;
        public event Action<string>? DebugLog;

        /// <summary>已加入玩家列表发生变化（随轮询触发）。</summary>
        public event Action? PlayersChanged;

        private readonly List<string> _joinedPlayers = new();
        private readonly object _playersLock = new object();

        /// <summary>已加入玩家（线程安全快照）。</summary>
        public IReadOnlyList<string> JoinedPlayers
        {
            get { lock (_playersLock) return _joinedPlayers.ToArray(); }
        }

        public string CurrentState { get; private set; } = "waiting";
        public string? CurrentRoom { get; private set; }
        public int Port => _port;
        public bool IsRunning => _port > 0;

        /// <summary>
        /// 是否有进行中的联机会话（房主/房客任一侧）。
        /// 供切页恢复房间页、预热防抖复用。
        /// </summary>
        public bool HasActiveSession => CurrentState is
            "host-scanning" or "host-starting" or "host-ok"
            or "guest-connecting" or "guest-starting" or "guest-ok";

        /// <summary>当前会话是否房主侧（决定切回联机标签恢复房主页还是房客页）。</summary>
        public bool IsHostSide => CurrentState.StartsWith("host", StringComparison.Ordinal);

        /// <summary>
        /// 当前房间页（房主/房客）静态引用。
        /// ★ 联机切页就断的根因修复之一：切主标签时 ContentFrame.Content 被顶掉，
        ///   旧实现切回联机标签只能恢复缓存的选择页，房间页丢失（Unloaded 还清了订阅），
        ///   用户以为掉线 → 再点「创建房间」触发 /state/ide 把进行中的房间复位 → 真断线。
        ///   现在切回联机标签时由 MainWindow 优先恢复这个页面实例。
        /// 由房间页构造时登记；用户点「返回」主动离开时清空（回到选择页是其本意）。
        /// </summary>
        public static System.Windows.Controls.Page? ActiveRoomPage;

        /// <summary>房间页登记/注销（配合 <see cref="ActiveRoomPage"/>）。</summary>
        public static void SetActiveRoomPage(System.Windows.Controls.Page? page)
            => ActiveRoomPage = page;

        public IReadOnlyList<string> GetRecentLogs()
        {
            lock (_logLock) { return _logBuffer.ToArray(); }
        }

        private TerracottaService()
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            _probeHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            Log("服务初始化");   // 前缀由 Log() 统一补 "陶瓦："，这里不重复（曾出现双前缀）
        }

        public void ClearSubscribers()
        {
            Status = null;
            RoomCode = null;
            Error = null;
            DebugLog = null;
            PlayersChanged = null;
        }

        private static string GetExePath()
        {
            string p = SettingsPage.MpTerracottaPath;
            if (string.IsNullOrWhiteSpace(p))
            {
                p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "libs", "terracotta", "terracotta.exe");
            }
            return p;
        }

        private static bool ShouldAutoDetect() => SettingsPage.MpAutoDetect;
        private static int GetProbeTimeoutSec() => Math.Clamp(SettingsPage.MpTimeoutSeconds, 3, 120);

        // =====================================================
        // ================== 本地化辅助 ========================
        // =====================================================
        private static string L(string key, string fallback = "")
        {
            try
            {
                if (Application.Current != null)
                {
                    var v = Application.Current.TryFindResource(key);
                    if (v is string s && !string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return fallback;
        }

        private static string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }

        private void Log(string msg)
        {
            lock (_logLock) { _logBuffer.Add(msg); }
            BclLogger.Log($"陶瓦：{msg}");
            DebugLog?.Invoke(msg);
        }

        // =====================================================
        // ================== 生命周期 ==========================
        // =====================================================
        private async Task EnsureStartedAsync()
        {
            if (_port > 0 && await IsHttpAliveAsync(_port).ConfigureAwait(false))
                return;

            // ★ 根因修复（联机切页就断）：会话进行中**绝不**启动新实例。
            //   HTTP 探活失败可能只是瞬时抖动（2s 超时 / UI 卡顿），此时再拉一个
            //   terracotta.exe 会与现有实例抢 HTTP/easytier 端口，直接把进行中的
            //   房间打断；且旧 _process 引用被覆盖后 MpCloseOnGameExit 也失效。
            //   端口真变了时，StartPolling 的端口重发现逻辑会自动切过去。
            if (HasActiveSession)
            {
                Log($"[warn] 会话进行中（{CurrentState}），探活失败也不重启实例，" +
                    "交由状态轮询的端口重发现");
                return;
            }

            if (ShouldAutoDetect())
            {
                var existingPorts = FindAllTerracottaPorts();
                if (existingPorts.Count > 0)
                {
                    Log($"检测到 terracotta 进程，候选端口: {string.Join(", ", existingPorts)}");
                    int p = await FindHttpPortAsync(existingPorts).ConfigureAwait(false);
                    if (p > 0)
                    {
                        _port = p;
                        _isExternalInstance = true;
                        Log($"复用已有实例，HTTP 端口: {_port}");
                        return;
                    }
                    Log("已有实例中未找到 HTTP 端口，将启动新实例");
                }
            }
            else
            {
                Log("自动检测已关闭，跳过复用已有实例");
            }

            _isExternalInstance = false;
            await StartNewProcessAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 预热：只把 terracotta 拉起来并探测到 HTTP 端口，**不创建/加入房间**。
        /// 打开联机页时后台调用 —— 这样点「创建房间」「加入房间」时不用再等进程启动。
        ///
        /// 幂等：EnsureStartedAsync 内部先检查端口存活、再尝试复用已有实例，重复调用安全。
        /// 失败只写日志并返回 false（不抛、不触发 Error 事件）——
        /// 真正进房间时 CreateRoom/JoinRoom 会正常报错，避免打开联机页就被弹窗打断。
        /// </summary>
        public async Task<bool> WarmUpAsync()
        {
            try
            {
                await EnsureStartedAsync().ConfigureAwait(false);
                Log($"预热完成，HTTP 端口 {_port}{(_isExternalInstance ? "（复用已有实例）" : "")}");
                return true;
            }
            catch (Exception ex)
            {
                Log($"[预热] 陶瓦未就绪：{ex.Message}");
                return false;
            }
        }

        private async Task ResetToIdleAsync()
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var resp = await _http
                    .GetAsync($"http://127.0.0.1:{_port}/state/ide", cts.Token)
                    .ConfigureAwait(false);
                Log($"已发送复位请求 (ide): HTTP {(int)resp.StatusCode}");
                await Task.Delay(600).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log($"[Reset] {ex.Message}");
            }
        }

        private async Task<bool> IsHttpAliveAsync(int port)
        {
            try
            {
                using var resp = await _probeHttp
                    .GetAsync($"http://127.0.0.1:{port}/state")
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return false;

                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.ValueKind == JsonValueKind.Object;
            }
            catch { return false; }
        }

        private async Task<int> FindHttpPortAsync(IEnumerable<int> ports)
        {
            foreach (var port in ports)
            {
                if (await IsHttpAliveAsync(port).ConfigureAwait(false))
                    return port;
            }
            return -1;
        }

        // =====================================================
        // ================== 启动进程 ==========================
        // =====================================================

        /// <summary>
        /// 启动 terracotta 并探测 HTTP 端口。
        ///
        /// ★ 根因修复（对照陶瓦源码 burningtnt/Terracotta src/main.rs）：
        ///   无参数启动 = <c>Mode::General</c>，HTTP 端口就绪后源码会执行
        ///   <c>open::that("http://127.0.0.1:{port}/")</c> ——
        ///   **强制打开默认浏览器加载陶瓦自带 Web UI**，这正是"玩联机弹出自带 UI"的根因。
        ///
        ///   官方给启动器的接入方式是 <c>--hmcl2 &lt;端口文件&gt;</c>（HMCL 同款）：
        ///   <c>Mode::HMCL</c> 不调 open::that，只把 <c>{"port":N}</c> 原子写入该文件；
        ///   已有实例在跑（secondary 模式）时同样写文件、不开浏览器，天然支持实例复用。
        ///
        ///   注意：--hmcl2 **必须带文件参数**（2 个参数才进 HMCL 分支）。
        ///   单独传 --hmcl2 会落到 1 参数分支报 "Unknown arguments" 直接退出 ——
        ///   这就是旧注释里"exe 不认 --hmcl2"的真相：不是不支持，是少传了参数。
        ///
        ///   兜底：若 exe 版本过老不认 --hmcl2 &lt;file&gt;（输出 Unknown arguments 且进程退出），
        ///   自动回退一次无参数模式（可能开自带网页，但至少联机能用）。
        /// </summary>
        private async Task StartNewProcessAsync(bool useHmcl2 = true, bool allowGeneralFallback = true)
        {
            string exePath = GetExePath();

            if (!File.Exists(exePath))
            {
                Log($"[错误] 未找到 terracotta.exe: {exePath}");
                Error?.Invoke(L("TcCoreNotFound",
                    "陶瓦联机核心未找到，请到设置页修改「联机核心路径」"));
                throw new FileNotFoundException(exePath);
            }

            _hmcl2Rejected = false;
            // 每次启动用独立端口文件，启动前删干净，避免读到上次的残留端口
            _portFile = useHmcl2
                ? Path.Combine(Path.GetTempPath(),
                    $"bcl-terracotta-{Environment.ProcessId}-{Guid.NewGuid():N}.json")
                : null;
            if (_portFile != null)
            {
                try { File.Delete(_portFile); } catch { }
            }

            string args = useHmcl2 ? $"--hmcl2 \"{_portFile}\"" : "";

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(exePath)!
            };
            if (!string.IsNullOrEmpty(args)) psi.Arguments = args;

            _process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            // === 修复 1：先挂事件，再 Start ===
            _process.OutputDataReceived += OnProcessOutput;
            _process.ErrorDataReceived += OnProcessError;
            _process.Exited += (s, e) =>
            {
                Log($"[proc] terracotta 进程已退出 (ExitCode={(s as Process)?.ExitCode})");
            };

            _process.Start();
            int pid = _process.Id;

            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            Log(useHmcl2
                ? $"已启动 terracotta.exe (PID: {pid}) 参数: {args}，等待端口文件写入..."
                : $"已启动 terracotta.exe (PID: {pid})（回退模式），等待探测端口...");

            int totalMs = GetProbeTimeoutSec() * 1000;
            const int stepMs = 200;
            int steps = totalMs / stepMs;

            for (int i = 0; i < steps; i++)
            {
                await Task.Delay(stepMs).ConfigureAwait(false);

                // === 首选：--hmcl2 写的端口文件（官方通道，secondary 模式也走这里） ===
                int filePort = ReadPortFile();
                if (filePort > 0 && await IsHttpAliveAsync(filePort).ConfigureAwait(false))
                {
                    _port = filePort;
                    _isExternalInstance = _process.HasExited;
                    Log($"已从端口文件读取到 HTTP 端口: {_port}" +
                        (_isExternalInstance ? "（复用已有实例）" : ""));
                    return;
                }

                // 备选：stdout 正则解析到的端口
                if (_port > 0 && await IsHttpAliveAsync(_port).ConfigureAwait(false))
                {
                    _isExternalInstance = _process.HasExited;
                    Log($"已从 stdout 解析到 HTTP 端口: {_port}");
                    return;
                }

                // 备选：扫 TCP 表
                var ports = FindAllTerracottaPorts();
                int p = await FindHttpPortAsync(ports).ConfigureAwait(false);
                if (p > 0)
                {
                    _port = p;
                    _isExternalInstance = _process.HasExited;
                    Log($"已探测到 HTTP 端口: {_port}");
                    return;
                }

                // === 进程已退出则立即失败，不要干等 ===
                if (_process.HasExited && _port <= 0)
                {
                    // secondary 模式可能"写完端口文件就退出"，退出后再读一次兜底
                    int last = ReadPortFile();
                    if (last > 0 && await IsHttpAliveAsync(last).ConfigureAwait(false))
                    {
                        _port = last;
                        _isExternalInstance = true;
                        Log($"进程已退出，但从端口文件读到存活实例端口: {_port}");
                        return;
                    }

                    // exe 不认 --hmcl2 <file>（过老版本）→ 回退无参数模式重试一次
                    if (_hmcl2Rejected && allowGeneralFallback && useHmcl2)
                    {
                        Log("[warn] terracotta 不支持 --hmcl2 <端口文件>（版本过老），" +
                            "回退无参数模式 —— 该模式可能打开陶瓦自带网页");
                        try { File.Delete(_portFile!); } catch { }
                        _portFile = null;
                        await StartNewProcessAsync(useHmcl2: false, allowGeneralFallback: false)
                            .ConfigureAwait(false);
                        return;
                    }

                    string msg = L("TcErrProcessExitedNoArg",
                        "terracotta 进程已退出，请检查 exe 是否完整、版本是否兼容");
                    Log($"[错误] {msg}");
                    Error?.Invoke(msg);
                    throw new Exception(msg);
                }
            }

            Log($"探测 terracotta HTTP 端口超时（{GetProbeTimeoutSec()} 秒）");
            throw new Exception(
                LF("TcErrProbeTimeout",
                   "未能探测到 terracotta HTTP 端口（{0} 秒超时）",
                   GetProbeTimeoutSec()));
        }

        /// <summary>
        /// 读取 --hmcl2 端口文件（内容形如 {"port":51636}）。
        /// 陶瓦用 tmp+rename 原子写入，所以读到的内容总是完整的；
        /// 文件不存在或损坏返回 -1。
        /// </summary>
        private int ReadPortFile()
        {
            try
            {
                if (string.IsNullOrEmpty(_portFile) || !File.Exists(_portFile)) return -1;
                string json = File.ReadAllText(_portFile);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("port", out var p) &&
                    p.TryGetInt32(out int port) && port > 0 && port < 65536)
                {
                    return port;
                }
            }
            catch { /* 写入瞬间 / 文件损坏 → 下一轮再读 */ }
            return -1;
        }

        // === 修复 2（续）：从 stdout/stderr 里正则匹配端口 ===
        private void OnProcessOutput(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            MarkHmcl2Rejected(e.Data);
            Log($"[out] {e.Data}");
            TryParsePort(e.Data);
        }

        private void OnProcessError(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            MarkHmcl2Rejected(e.Data);
            Log($"[err] {e.Data}");
            TryParsePort(e.Data);
        }

        /// <summary>
        /// 陶瓦参数解析失败时打印 "Unknown arguments: ..."（main.rs 的 main_panic）。
        /// 出现即说明该 exe 不认 --hmcl2 &lt;file&gt;，供启动流程回退无参数模式。
        /// </summary>
        private void MarkHmcl2Rejected(string line)
        {
            if (line.Contains("Unknown arguments", StringComparison.OrdinalIgnoreCase))
            {
                _hmcl2Rejected = true;
                Log("[warn] terracotta 拒绝了 --hmcl2 参数，稍后将回退无参数模式");
            }
        }

        private void TryParsePort(string line)
        {
            try
            {
                var m = PortRegex.Match(line);
                if (m.Success && int.TryParse(m.Groups[1].Value, out int p) && p > 0 && p < 65536)
                {
                    if (_port != p)
                    {
                        _port = p;
                        Log($"[parse] 从输出解析到端口: {_port}");
                    }
                }
            }
            catch { /* 忽略 */ }
        }

        // =====================================================
        // ================== 状态轮询 ==========================
        // =====================================================
        private void StartPolling()
        {
            _pollCts?.Cancel();
            _pollCts = new CancellationTokenSource();
            var token = _pollCts.Token;

            _ = Task.Run(async () =>
            {
                int consecutiveErrors = 0;
                bool reconnectTried = false;

                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        var json = await _http
                            .GetStringAsync($"http://127.0.0.1:{_port}/state")
                            .ConfigureAwait(false);
                        HandleStateJson(json);
                        consecutiveErrors = 0;
                        reconnectTried = false;
                    }
                    catch (Exception ex)
                    {
                        consecutiveErrors++;

                        if (consecutiveErrors == 3)
                            Log($"[poll] 连续请求失败: {ex.Message}");

                        if (consecutiveErrors >= 5 && !reconnectTried)
                        {
                            reconnectTried = true;
                            Log($"[poll] 端口 {_port} 可能已失效，重新查找...");

                            var ports = FindAllTerracottaPorts();
                            int newPort = await FindHttpPortAsync(ports).ConfigureAwait(false);

                            if (newPort > 0 && newPort != _port)
                            {
                                Log($"[poll] 已切换到新端口: {newPort}");
                                _port = newPort;
                                consecutiveErrors = 0;
                                continue;
                            }

                            Log("[poll] 未找到新的 HTTP 端口，继续等待...");
                        }
                    }

                    try { await Task.Delay(700, token).ConfigureAwait(false); }
                    catch { break; }
                }
            }, token);
        }

        private void HandleStateJson(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string raw = root.TryGetProperty("state", out var st)
                    ? st.GetString() ?? "" : "";

                if (raw != CurrentState)
                {
                    Log($"状态 {CurrentState} → {raw}");
                    CurrentState = raw;
                }

                Status?.Invoke(StateToText(raw));

                if (root.TryGetProperty("room", out var room) &&
                    room.ValueKind == JsonValueKind.String)
                {
                    CurrentRoom = room.GetString();
                    if (!string.IsNullOrEmpty(CurrentRoom))
                    {
                        RoomCode?.Invoke(CurrentRoom!);
                        Log($"房间邀请码 {CurrentRoom}");
                    }
                }

                // ==== 已加入玩家：/state 里的 players/peers/members 数组（字段名按版本兼容） ====
                var players = ExtractPlayerNames(root);
                bool playersChanged;
                lock (_playersLock)
                {
                    playersChanged = !_joinedPlayers.SequenceEqual(players, StringComparer.OrdinalIgnoreCase);
                    if (playersChanged)
                    {
                        _joinedPlayers.Clear();
                        _joinedPlayers.AddRange(players);
                    }
                }

                if (playersChanged)
                {
                    Log($"已加入玩家：{(players.Count == 0 ? "(无)" : string.Join("、", players))}");
                    PlayersChanged?.Invoke();
                }

                if (raw == "exception" && root.TryGetProperty("type", out var t))
                {
                    int type = t.ValueKind == JsonValueKind.Number ? t.GetInt32() : -1;
                    string errMsg = ExceptionTypeToText(type);
                    Error?.Invoke(errMsg);
                    Log($"[错误] {errMsg}");
                }
            }
            catch (Exception ex)
            {
                Log($"[state] 解析失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 从 /state JSON 里提取已加入玩家名。
        /// 字段兼容：profiles / players / peers / members / joined。
        /// ★ profiles 是陶瓦 0.4.2 的真实字段（实证：反编译 terracotta.exe 的状态机调试串
        ///   AppState::HostOk { code, port, easytier, profiles } /
        ///   AppState::GuestOk { ..., profiles }；而 players/peers/members/joined
        ///   在整个二进制里出现 0 次 —— 旧字段全是凭空猜的，
        ///   这就是"已加入玩家永远是 0、但打开 /state URL 却能看到玩家"的原因）。
        /// 元素兼容：字符串 或 对象（name / nickname / player 等字段）。
        /// </summary>
        private static List<string> ExtractPlayerNames(JsonElement root)
        {
            var result = new List<string>();

            foreach (var field in new[] { "profiles", "players", "peers", "members", "joined" })
            {
                if (!root.TryGetProperty(field, out var arr) || arr.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var el in arr.EnumerateArray())
                {
                    string? name = null;
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        name = el.GetString();
                    }
                    else if (el.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var key in new[] { "name", "nickname", "player", "username", "player_name", "nick" })
                        {
                            if (el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                            {
                                name = v.GetString();
                                break;
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(name)
                        && !result.Contains(name!, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add(name!);
                    }
                }

                if (result.Count > 0) break;
            }

            return result;
        }

        private static string StateToText(string state) => state switch
        {
            "waiting" => L("TcStatusWaiting", "等待中"),
            "host-scanning" => L("TcStatusHostScanning", "主机扫描中"),
            "host-starting" => L("TcStatusHostStarting", "主机启动中"),
            "host-ok" => L("TcStatusHostOk", "主机就绪"),
            "guest-connecting" => L("TcStatusGuestConnecting", "房客连接中"),
            "guest-starting" => L("TcStatusGuestStarting", "房客启动中"),
            "guest-ok" => L("TcStatusGuestOk", "房客就绪"),
            "exception" => L("TcStatusException", "发生错误"),
            _ => state
        };

        private static string ExceptionTypeToText(int type) => type switch
        {
            0 => L("TcErrCannotConnectHost", "无法连接到主机"),
            1 => L("TcErrHostReset", "主机连接被重置"),
            2 => L("TcErrGuestEasytierCrash", "房客端 Easytier 崩溃"),
            3 => L("TcErrHostEasytierCrash", "房主端 Easytier 崩溃"),
            4 => L("TcErrCannotConnectMc", "三次均无法连接到 Minecraft"),
            5 => L("TcErrScaffoldInvalid", "脚手架返回无效响应"),
            _ => LF("TcErrUnknown", "未知错误 (type={0})", type)
        };

        // =====================================================
        // ================== 公开方法 ==========================
        // =====================================================

        /// <summary>
        /// 解析要传给陶瓦的玩家名：显式参数优先，缺省时取当前选中的账户名。
        /// 不传时陶瓦会显示 "Terracotta Anonymous Host(&lt;hash&gt;)" 这种占位名。
        /// </summary>
        private static string? ResolvePlayerName(string? explicitName)
        {
            if (!string.IsNullOrWhiteSpace(explicitName)) return explicitName!.Trim();

            try
            {
                var name = AccountManager.CurrentAccount?.Name;
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
            }
            catch { }

            return null;
        }

        public async Task CreateRoom(string? playerName = null)
        {
            Log("房主：开始创建房间");
            try
            {
                await EnsureStartedAsync().ConfigureAwait(false);
                await ResetToIdleAsync().ConfigureAwait(false);
                StartPolling();

                // ★ 进入 scanning 状态时带上玩家名（缺省 = 当前账户名），
                //   否则房主在 /state 里显示 "Terracotta Anonymous Host(<hash>)" 占位
                playerName = ResolvePlayerName(playerName);

                var url = $"http://127.0.0.1:{_port}/state/scanning";
                if (!string.IsNullOrWhiteSpace(playerName))
                    url += $"?player={Uri.EscapeDataString(playerName!)}";

                using var resp = await _http.GetAsync(url).ConfigureAwait(false);
                Log($"已发送房主扫描请求 (HTTP {(int)resp.StatusCode})" +
                    (string.IsNullOrWhiteSpace(playerName) ? "" : $"，玩家名={playerName}"));
            }
            catch (Exception ex)
            {
                Log($"[CreateRoom] {ex.Message}");
                Error?.Invoke(ex.Message);
            }
        }

        public async Task JoinRoom(string roomCode, string? playerName = null)
        {
            Log($"房客：尝试加入房间 {roomCode}");

            if (string.IsNullOrWhiteSpace(roomCode))
            {
                Log("房客：邀请码为空");
                Error?.Invoke(L("TcErrInviteCodeEmpty", "邀请码不能为空"));
                return;
            }

            string code = roomCode.Trim();

            // ★ 加入时同样带上玩家名（缺省 = 当前账户名），房客侧也避免匿名占位名
            playerName = ResolvePlayerName(playerName);

            try
            {
                await EnsureStartedAsync().ConfigureAwait(false);
                await ResetToIdleAsync().ConfigureAwait(false);
                StartPolling();

                string encoded = Uri.EscapeDataString(code);
                var url = $"http://127.0.0.1:{_port}/state/guesting?room={encoded}";
                if (!string.IsNullOrWhiteSpace(playerName))
                    url += $"&player={Uri.EscapeDataString(playerName!)}";

                using var resp = await _http.GetAsync(url).ConfigureAwait(false);
                Log($"已发送房客加入请求: {code} (HTTP {(int)resp.StatusCode})" +
                    (string.IsNullOrWhiteSpace(playerName) ? "" : $"，玩家名={playerName}"));
            }
            catch (Exception ex)
            {
                Log($"[JoinRoom] {ex.Message}");
                Error?.Invoke(ex.Message);
            }
        }

        public void Stop()
        {
            Log("停止联机");
            try
            {
                _pollCts?.Cancel();
                _pollCts?.Dispose();
                _pollCts = null;

                if (_port > 0)
                {
                    try
                    {
                        // ★ 卡顿修复：旧实现 GetAsync(...).GetAwaiter().GetResult() 在 UI 线程
                        //   同步等待最多 2 秒——用户点「停止联机」时界面会卡住不流畅。
                        //   这个请求只是通知本地陶瓦进程收尾，响应没人用：只发出、不等结果。
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        _ = _http.GetAsync($"http://127.0.0.1:{_port}/state/ide", cts.Token)
                                 .ContinueWith(t => { _ = t.Exception; },
                                     TaskContinuationOptions.OnlyOnFaulted);
                    }
                    catch { }
                }

                if (SettingsPage.MpCloseOnGameExit &&
                    !_isExternalInstance &&
                    _process != null &&
                    !_process.HasExited)
                {
                    try
                    {
                        if (!_process.WaitForExit(2000))
                            _process.Kill();
                    }
                    catch { }
                }
            }
            finally
            {
                try { _process?.Dispose(); } catch { }
                _process = null;
                _port = 0;
                _isExternalInstance = false;
                CurrentState = "waiting";
                CurrentRoom = null;
                // 清理 --hmcl2 端口文件（下次启动会重新生成，残留只会读到旧端口）
                if (!string.IsNullOrEmpty(_portFile))
                {
                    try { File.Delete(_portFile); } catch { }
                    _portFile = null;
                }
                Log("已停止");
            }
        }

        // =====================================================
        // ================== 端口扫描（IPv4+IPv6）==============
        // =====================================================
        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public uint owningPid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCP6ROW_OWNER_PID
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] localAddr;
            public uint localScopeId;
            public uint localPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] remoteAddr;
            public uint remoteScopeId;
            public uint remotePort;
            public uint state;
            public uint owningPid;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable, ref int pdwSize, bool bOrder,
            int ulAf, int tableClass, uint reserved);

        private const int AF_INET = 2;
        private const int AF_INET6 = 23;
        private const int TCP_TABLE_OWNER_PID_LISTENERS = 3;

        private static List<int> FindListeningPorts(int pid)
        {
            var result = new List<int>();
            CollectPortsV4(pid, result);
            CollectPortsV6(pid, result);
            return result;
        }

        private static void CollectPortsV4(int pid, List<int> result)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET,
                                TCP_TABLE_OWNER_PID_LISTENERS, 0);
            if (size <= 0) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, AF_INET,
                                        TCP_TABLE_OWNER_PID_LISTENERS, 0) != 0)
                    return;

                int rowCount = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = (IntPtr)((long)buffer + 4);
                int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

                for (int i = 0; i < rowCount; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(
                        (IntPtr)((long)rowPtr + i * rowSize));

                    if (row.owningPid == (uint)pid)
                    {
                        int port = ((int)(row.localPort & 0xFF) << 8)
                                 | (int)((row.localPort >> 8) & 0xFF);
                        if (port > 0 && !result.Contains(port))
                            result.Add(port);
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static void CollectPortsV6(int pid, List<int> result)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET6,
                                TCP_TABLE_OWNER_PID_LISTENERS, 0);
            if (size <= 0) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, AF_INET6,
                                        TCP_TABLE_OWNER_PID_LISTENERS, 0) != 0)
                    return;

                int rowCount = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = (IntPtr)((long)buffer + 4);
                int rowSize = Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>();

                for (int i = 0; i < rowCount; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(
                        (IntPtr)((long)rowPtr + i * rowSize));

                    if (row.owningPid == (uint)pid)
                    {
                        int port = ((int)(row.localPort & 0xFF) << 8)
                                 | (int)((row.localPort >> 8) & 0xFF);
                        if (port > 0 && !result.Contains(port))
                            result.Add(port);
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static List<int> FindAllTerracottaPorts()
        {
            var all = new List<int>();
            try
            {
                // 兼容常见改名情况：terracotta / terracotta-core / terracotta-cli
                string[] names = { "terracotta", "terracotta-core", "terracotta-cli" };
                foreach (var name in names)
                {
                    Process[] procs;
                    try { procs = Process.GetProcessesByName(name); }
                    catch { continue; }

                    foreach (var p in procs)
                    {
                        try
                        {
                            foreach (var port in FindListeningPorts(p.Id))
                                if (!all.Contains(port)) all.Add(port);
                        }
                        catch { }
                        finally { p.Dispose(); }
                    }
                }
            }
            catch { }
            return all;
        }
    }
}