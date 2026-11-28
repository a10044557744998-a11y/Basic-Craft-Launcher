using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace BclLauncher_Core;

/// <summary>下载任务状态。</summary>
public enum DownloadStatus
{
    Waiting,
    Running,
    Completed,
    Failed
}

/// <summary>单个下载任务（INotifyPropertyChanged 供 UI 绑定）。</summary>
public class DownloadTask : INotifyPropertyChanged
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    public string Title { get; set; } = "";
    public string SubTitle { get; set; } = "";
    public string SavePath { get; set; } = "";
    public string IconUrl { get; set; } = "";
    /// <summary>没有图标时显示的 emoji。</summary>
    public string Emoji { get; set; } = "📦";

    private long _totalBytes = -1;
    private long _receivedBytes;
    private double _speedBps;
    private DownloadStatus _status = DownloadStatus.Waiting;
    private string _error = "";

    public long TotalBytes { get => _totalBytes; set { _totalBytes = value; Notify(nameof(TotalBytes)); Notify(nameof(Percent)); Notify(nameof(ProgressText)); } }
    public long ReceivedBytes { get => _receivedBytes; set { _receivedBytes = value; Notify(nameof(ReceivedBytes)); Notify(nameof(Percent)); Notify(nameof(ProgressText)); } }
    /// <summary>平滑下载速度（字节/秒），完成或失败时归零。</summary>
    public double SpeedBps { get => _speedBps; set { _speedBps = value; Notify(nameof(SpeedBps)); Notify(nameof(SpeedText)); } }
    public DownloadStatus Status { get => _status; set { _status = value; Notify(nameof(Status)); } }
    public string Error { get => _error; set { _error = value ?? ""; Notify(nameof(Error)); } }

    /// <summary>任意属性变化（UI 定时轮询刷新即可，不必每块都发）。</summary>
    /// <summary>下载完成后要执行的附加处理（如世界存档解压）；下载失败不执行。</summary>
    public Action<DownloadTask>? OnCompleted { get; set; }

    /// <summary>进度推送（下载管理列表刷新用）。</summary>
    public event Action<DownloadTask>? Changed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RaiseChanged() => Changed?.Invoke(this);

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public double Percent => TotalBytes > 0 ? Math.Min(100.0, ReceivedBytes * 100.0 / TotalBytes) : 0;

    public string ProgressText => TotalBytes > 0
        ? $"{FormatSize(ReceivedBytes)} / {FormatSize(TotalBytes)}"
        : FormatSize(ReceivedBytes);

    public string SpeedText => Status == DownloadStatus.Running && SpeedBps > 512
        ? $"{FormatSpeed(SpeedBps)}"
        : "";

    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024 / 1024:F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024.0 / 1024:F1} MB";
        if (bytes >= 1024L) return $"{bytes / 1024:F0} KB";
        return $"{bytes} B";
    }

    public static string FormatSpeed(double bps)
    {
        if (bps >= 1024 * 1024) return $"{bps / 1024 / 1024:F1} MB/s";
        if (bps >= 1024) return $"{bps / 1024:F0} KB/s";
        return $"{bps:F0} B/s";
    }
}

/// <summary>
/// 全局下载中心：所有下载（Modrinth 资源 / 原版游戏聚合 / 启动器更新）统一进队列，
/// 管理页展示图标、进度、速度。并发上限 2。
/// </summary>
public static class DownloadCenter
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim Concurrency = new(2);
    private static bool _initialized;

    /// <summary>任务列表（线程安全：仅 UI 线程 Add/Remove，后台线程只改任务内部属性）。</summary>
    public static ObservableCollection<DownloadTask> Tasks { get; } = new();

    /// <summary>任务列表增删时触发。</summary>
    public static event Action? TaskListChanged;

    /// <summary>
    /// 启动时调用一次：
    /// 订阅下载页的静态进度事件 → 原版游戏下载自动进管理；
    /// 订阅更新器进度 → 启动器更新下载进管理。
    /// </summary>
    public static void Init()
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            BCL.Page.DownloadPage.GameProgress -= OnGameProgress;
            BCL.Page.DownloadPage.GameProgress += OnGameProgress;
            BCL.Page.DownloadPage.GameDownloadFinished -= OnGameFinished;
            BCL.Page.DownloadPage.GameDownloadFinished += OnGameFinished;

            BCLUpdater.ProgressChanged -= OnUpdaterProgress;
            BCLUpdater.ProgressChanged += OnUpdaterProgress;
        }
        catch { }
    }

    // ---- 原版游戏：聚合为单任务（进度来自 DownloadPage 的静态事件） ----
    private static DownloadTask? _gameTask;

    private static void OnGameProgress(double pct, string text)
    {
        var task = _gameTask ??= new DownloadTask
        {
            Title = L("DmGameDownload", "游戏下载"),
            SubTitle = text,
            Emoji = "🧱"
        };
        if (task.Status == DownloadStatus.Waiting || task.Status == DownloadStatus.Running)
        {
            task.SubTitle = text ?? "";
            task.TotalBytes = 100;
            task.ReceivedBytes = (long)Math.Round(pct);
            task.Status = DownloadStatus.Running;
            task.RaiseChanged();
            EnsureListed(task);
        }
    }

    private static void OnGameFinished()
    {
        if (_gameTask == null) return;
        _gameTask.Status = _gameTask.Error.Length > 0 ? DownloadStatus.Failed : DownloadStatus.Completed;
        _gameTask.SpeedBps = 0;
        _gameTask.RaiseChanged();
        _gameTask = null;
    }

    // ---- 启动器更新 ----
    private static DownloadTask? _updateTask;

    private static void OnUpdaterProgress(double pct, string msg)
    {
        var task = _updateTask ??= new DownloadTask
        {
            Title = L("DmUpdaterTitle", "启动器更新"),
            SubTitle = msg ?? "",
            Emoji = "⬆"
        };
        if (pct <= 0 && task.Status == DownloadStatus.Running)
        {
            // BCLUpdater 的 pct<=0 表示"无百分比文本更新"
        }
        else
        {
            task.TotalBytes = 100;
            task.ReceivedBytes = (long)Math.Round(Math.Clamp(pct, 0, 100));
        }

        task.SubTitle = msg ?? "";
        bool done = msg != null && (msg.Contains("✓") || msg.Contains("完成"));
        task.Status = done ? DownloadStatus.Completed
            : (msg != null && (msg.Contains("失败") || msg.Contains("出错")) ? DownloadStatus.Failed : DownloadStatus.Running);
        if (done) task.SpeedBps = 0;
        task.RaiseChanged();
        EnsureListed(task);
    }

    /// <summary>切到 UI 线程执行（无 Application 环境时直接执行，便于单元测试）。</summary>
    private static void OnUIThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    private static void EnsureListed(DownloadTask task)
    {
        OnUIThread(() =>
        {
            if (!Tasks.Contains(task))
            {
                Tasks.Insert(0, task);
                TaskListChanged?.Invoke();
            }
        });
    }

    // ---- 通用下载入口（Modrinth 资源等单文件下载） ----

    /// <summary>加入下载队列并立即开始（并发上限 2，超出排队）。</summary>
    public static DownloadTask Enqueue(string title, string subTitle, string url, string savePath,
        string iconUrl = "", string emoji = "📦", Action<DownloadTask>? onCompleted = null)
    {
        var task = new DownloadTask
        {
            Title = title,
            SubTitle = subTitle,
            SavePath = savePath,
            IconUrl = iconUrl ?? "",
            Emoji = emoji,
            OnCompleted = onCompleted
        };

        OnUIThread(() =>
        {
            Tasks.Insert(0, task);
            TaskListChanged?.Invoke();
        });

        _ = RunAsync(task, url);
        return task;
    }

    private static async Task RunAsync(DownloadTask task, string url)
    {
        await Concurrency.WaitAsync();
        try
        {
            task.Status = DownloadStatus.Running;
            task.RaiseChanged();

            var dir = Path.GetDirectoryName(task.SavePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var candidates = BuildUrlCandidates(url);
            bool saved = false;
            Exception? lastError = null;

            // 每个候选源一次尝试；失败换下一个（Mojang 资源有 BMCLAPI 镜像兜底）
            foreach (var candidate in candidates)
            {
                try
                {
                    using var resp = await GetWithTimeoutAsync(candidate, TimeSpan.FromSeconds(45));
                    if (resp == null) continue;

                    using (resp)
                    {
                        task.TotalBytes = resp.Content.Headers.ContentLength ?? -1;

                        await using var src = await resp.Content.ReadAsStreamAsync();
                        await using var fs = new FileStream(task.SavePath, FileMode.Create, FileAccess.Write,
                            FileShare.None, 131072);

                        var buffer = new byte[131072];
                        int read;
                        var speedWindow = Stopwatch.StartNew();
                        long lastBytes = 0;
                        double speed = 0;
                        var lastNotify = Environment.TickCount64;

                        while ((read = await src.ReadAsync(buffer)) > 0)
                        {
                            await fs.WriteAsync(buffer.AsMemory(0, read));
                            task.ReceivedBytes += read;

                            var elapsed = speedWindow.Elapsed.TotalSeconds;
                            if (elapsed >= 0.3)
                            {
                                var instant = (task.ReceivedBytes - lastBytes) / elapsed;
                                speed = speed <= 0 ? instant : speed * 0.65 + instant * 0.35;
                                lastBytes = task.ReceivedBytes;
                                speedWindow.Restart();
                                task.SpeedBps = speed;
                            }

                            var now = Environment.TickCount64;
                            if (now - lastNotify > 250)
                            {
                                lastNotify = now;
                                task.RaiseChanged();
                            }
                        }
                    }

                    saved = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    task.ReceivedBytes = 0;
                    task.RaiseChanged();
                }
            }

            task.SpeedBps = 0;
            if (saved)
            {
                task.Status = DownloadStatus.Completed;
                task.RaiseChanged();
                BclLogger.Log($"下载中心：{task.Title} → {task.SavePath} ({DownloadTask.FormatSize(task.ReceivedBytes)})");

                // 世界存档等需要下载后处理（解压）的任务，在这里执行
                try { task.OnCompleted?.Invoke(task); }
                catch (Exception ex) { BclLogger.Error($"下载中心：{task.Title} 完成后处理失败 {ex.Message}"); }
            }
            else
            {
                task.Status = DownloadStatus.Failed;
                task.Error = lastError?.Message ?? "下载失败";
                task.RaiseChanged();
                BclLogger.Error($"下载中心：{task.Title} 失败 {task.Error}");
            }
        }
        finally
        {
            Concurrency.Release();
        }
    }

    /// <summary>带连接超时的响应头读取（拿到响应后下载流不限时）。</summary>
    private static async Task<HttpResponseMessage?> GetWithTimeoutAsync(string url, TimeSpan connectTimeout)
    {
        using var cts = new CancellationTokenSource(connectTimeout);
        var resp = await Http.SendAsync(new HttpRequestMessage(HttpMethod.Get, url),
            HttpCompletionOption.ResponseHeadersRead, cts.Token);
        return resp.IsSuccessStatusCode ? resp : null;
    }

    /// <summary>
    /// 候选源：官方 URL 优先；Mojang 资源附 BMCLAPI 镜像。
    /// （Modrinth CDN 目前没有镜像，网络慢时只能等原站，失败即失败）
    /// </summary>
    private static string[] BuildUrlCandidates(string originalUrl)
    {
        try
        {
            string? mirrorUrl = null;
            if (originalUrl.Contains("libraries.minecraft.net"))
                mirrorUrl = originalUrl.Replace("https://libraries.minecraft.net",
                    "https://bmclapi2.bangbang93.com/libraries");
            else if (originalUrl.Contains("launcher.mojang.com") || originalUrl.Contains("piston-data.mojang.com"))
                mirrorUrl = "https://bmclapi2.bangbang93.com" + new Uri(originalUrl).AbsolutePath;

            return mirrorUrl != null ? new[] { originalUrl, mirrorUrl } : new[] { originalUrl };
        }
        catch
        {
            return new[] { originalUrl };
        }
    }

    /// <summary>从列表移除（进行中会先取消）。</summary>
    public static void Remove(DownloadTask task)
    {
        OnUIThread(() =>
        {
            Tasks.Remove(task);
            TaskListChanged?.Invoke();
        });
    }

    private static string L(string key, string fallback)
        => System.Windows.Application.Current?.TryFindResource(key) as string ?? fallback;
}
