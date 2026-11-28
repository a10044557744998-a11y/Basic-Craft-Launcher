using System.Windows;

namespace BclLauncher_Core;

/// <summary>进程优先级。</summary>
public enum LaunchPriority
{
    Idle, BelowNormal, Normal, AboveNormal, High, Realtime
}

/// <summary>游戏窗口尺寸策略。</summary>
public enum WindowSizePolicy
{
    Default, Fullscreen, Maximized, MatchLauncher, Custom
}

/// <summary>启动后宿主窗口策略。</summary>
public enum LauncherVisibility
{
    Keep, Minimize, HideThenClose, HideThenReopen, CloseNow
}

/// <summary>
/// 自研核心的启动参数。与启动器设置页一一对应。
/// </summary>
public sealed class LaunchOptions
{
    // ---- 必填 ----
    public string Version { get; set; }
    public LauncherAccount Account { get; set; }

    // ---- 账户 ----
    /// <summary>accounts.lg 路径；登录刷新后写回。</summary>
    public string AccountFilePath { get; set; }

    // ---- 目录 ----
    public string GameRoot { get; set; } = ".minecraft";

    // ---- Java ----
    public string JavaPath { get; set; }
    public bool AutoSelectJava { get; set; } = true;
    public string FallbackJavaPath { get; set; }
    public List<string> JavaCandidates { get; } = new();

    // ---- 内存 ----
    public int MinMemoryMB { get; set; } = 512;
    public int MaxMemoryMB { get; set; } = 2048;

    // ---- 游戏核心 ----
    public bool VersionIsolation { get; set; } = true;
    public string Nide8AuthPath { get; set; } = "";

    /// <summary>启动前完整补全核心文件（版本 json / jar / libraries / assets），默认开。</summary>
    public bool EnsureCoreFiles { get; set; } = true;

    // ---- 启动后处理 ----
    public LaunchPriority Priority { get; set; } = LaunchPriority.Normal;
    public WindowSizePolicy Window { get; set; } = WindowSizePolicy.Default;
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public LauncherVisibility Visibility { get; set; } = LauncherVisibility.Keep;
    public Window HostWindow { get; set; }

    // ---- 窗口标题 / 自定义信息 ----
    /// <summary>游戏窗口标题（非空时启动后 SetWindowText 改写；空 = 保留游戏默认）。</summary>
    public string WindowTitle { get; set; } = "";

    /// <summary>
    /// 自定义信息：注入 ${version_type} 占位符 → 游戏主界面右下角显示的版本标识
    /// （空 = 回落 "release"）。
    /// </summary>
    public string CustomInfo { get; set; } = "";

    // ---- 游戏语言 ----
    /// <summary>
    /// 游戏内语言（options.txt 的 lang 值，如 zh_cn / en_us；空 = 不改动）。
    /// 由启动器 UI 语言映射：en-US → en_us，其余 → zh_cn（默认中文）。
    /// </summary>
    public string GameLanguage { get; set; } = "";

    // ---- 游戏进程日志 ----
    /// <summary>游戏 stdout/stderr 输出（用于写 launcher_log.txt）。</summary>
    public event Action<string, string>? GameOutput;

    // ---- 进度 ----
    public event Action<string, double, string>? ProgressChanged;

    internal void Report(string stage, double pct, string text)
    {
        try { ProgressChanged?.Invoke(stage, pct, text); } catch { }
    }

    internal void LogLine(string stream, string line)
    {
        try { GameOutput?.Invoke(stream, line); } catch { }
    }
}

/// <summary>启动结果。</summary>
public sealed class LaunchResult
{
    public bool Success { get; set; }
    public string Error { get; set; }
    /// <summary>"自研核心"。</summary>
    public string Mode { get; set; } = "BclCore";
    public System.Diagnostics.Process Process { get; set; }

    internal static LaunchResult Fail(string error) =>
        new() { Success = false, Error = error };
}

/// <summary>Java 运行时信息。</summary>
public sealed class JavaInfo
{
    public string Path { get; set; }
    public string Version { get; set; }
    public int Major { get; set; }
}
