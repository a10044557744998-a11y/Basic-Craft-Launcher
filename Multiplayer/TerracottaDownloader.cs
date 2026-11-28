using System.Diagnostics;
using System.IO;
using System.Net.Http;
using BclLauncher_Core;

namespace BCL.Multiplayer
{
    /// <summary>
    /// 全局下载器 —— 独立线程跑，无法被外部取消
    /// </summary>
    public static class TerracottaDownloader
    {
        // ★ 仓库已改名为 Basic-Craft-Launcher，这里直接用正式名，不再依赖 GitHub 的改名重定向。
        private const string OriginalDownloadUrl =
            "https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/releases/download/%E9%99%B6%E7%93%A6/terracotta.exe";

        private const string ProxyPrefix = "https://hk.gh-proxy.com/";

        /// <summary>
        /// 陶瓦 0.4.2 官方 exe 的 SHA256（取自 GitHub Release 资产里 GitHub 自己算的值）。
        /// 下载完成后必须逐字节对上才允许落盘执行 —— 镜像站被投毒时这是唯一一道硬拦。
        /// 上游换了新版本就把这个值一起换掉（发布页 asset 的 digest 字段）。
        /// </summary>
        private const string ExpectedSha256 =
            "74c10568a7fea9c1d38cf8d2d4ca90baf1517f8e5a26c63d3349db70bc449796";

        public static readonly string TerracottaDir =
            Path.Combine(AppContext.BaseDirectory, @"libs\terracotta");

        public static readonly string TerracottaExePath =
            Path.Combine(TerracottaDir, "terracotta.exe");

        private static readonly object _lock = new object();
        private static volatile bool _isDownloading;
        private static volatile int _percentInt;
        private static volatile string _message = "";
        private static volatile bool _lastSuccess;
        private static volatile bool _hasState;

        public static bool IsDownloading => _isDownloading;
        public static bool IsInstalled => File.Exists(TerracottaExePath);
        public static double LastPercent => _percentInt / 100.0;
        public static string LastMessage => _message;
        public static bool LastSuccess => _lastSuccess;
        public static bool HasLastState => _hasState;

        public static void Start()
        {
            lock (_lock)
            {
                if (_isDownloading) return;
                if (IsInstalled) return;
                _isDownloading = true;
            }

            BclLogger.Log("下载器：启动陶瓦下载线程");
            Debug.WriteLine("[dl] 启动下载线程");

            var t = new Thread(WorkerProc)
            {
                IsBackground = true,
                Name = "TerracottaDownloader"
            };
            t.Start();
        }

        /// <summary>
        /// 候选队列：[GitHub 官方直连, gh-proxy 加速]。
        /// 官方排第一：镜像只是官方源连不上时的备胎，不能默认让第三方站决定用户机器上跑什么程序。
        /// （自建国内节点已于 2026-11 彻底下线，不再有第三级节点地址。）
        /// </summary>
        private static string[] BuildUrlChain()
        {
            return new[]
            {
                OriginalDownloadUrl,
                ProxyPrefix + OriginalDownloadUrl,
            };
        }

        private static void WorkerProc()
        {
            Debug.WriteLine("[dl] 线程开始");

            try
            {
                Directory.CreateDirectory(TerracottaDir);

                // 候选队列：[GitHub 官方直连, gh-proxy 加速] 两级
                SetState(0, "正在连接下载服务器...", false);

                string[] urls = BuildUrlChain();
                bool ok = TryDownloadSync(urls[0]);
                for (int i = 1; !ok && i < urls.Length; i++)
                {
                    BclLogger.Warn("下载器：当前下载源失败，切换下一源");
                    SetState(0, "当前下载源失败，自动切换源重试...", false);
                    ok = TryDownloadSync(urls[i]);
                }

                if (ok && File.Exists(TerracottaExePath))
                {
                    long size = new FileInfo(TerracottaExePath).Length;
                    if (size < 100 * 1024)
                    {
                        try { File.Delete(TerracottaExePath); } catch { }
                        SetState(0, $"下载文件异常（{size} 字节），请重试", false);
                        BclLogger.Error($"下载器：文件异常 {size} 字节");
                        ok = false;
                    }
                }

                if (ok)
                {
                    SetState(100, "✓ 下载完成", true);
                    BclLogger.Log("下载器：陶瓦下载完成");
                }
                else
                {
                    SetState(0, "下载失败，请检查网络后重试", false);
                    BclLogger.Error("下载器：陶瓦下载失败");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[dl] 异常: {ex}");
                SetState(0, "下载出错：" + ex.Message, false);
                BclLogger.Error($"下载器：异常 {ex.Message}");
            }
            finally
            {
                _isDownloading = false;
                Debug.WriteLine("[dl] 线程结束");
            }
        }

        private static bool TryDownloadSync(string url)
        {
            string tmpPath = TerracottaExePath + ".tmp";
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

                using var resp = http
                    .GetAsync(url, HttpCompletionOption.ResponseHeadersRead)
                    .GetAwaiter().GetResult();

                if (!resp.IsSuccessStatusCode)
                {
                    Debug.WriteLine($"[dl] HTTP {(int)resp.StatusCode} -> {url}");
                    BclLogger.Warn($"下载器：HTTP {(int)resp.StatusCode}");
                    return false;
                }

                long total = resp.Content.Headers.ContentLength ?? -1;
                long received = 0;

                using (var fs = new FileStream(tmpPath, FileMode.Create,
                    FileAccess.Write, FileShare.None, 81920))
                using (var stream = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        fs.Write(buffer, 0, read);
                        received += read;

                        if (total > 0)
                        {
                            double pct = (double)received / total * 100.0;
                            SetState(pct,
                                $"正在下载 {pct:F1}%（{FormatSize(received)} / {FormatSize(total)}）",
                                false);
                        }
                        else
                        {
                            SetState(0, $"正在下载 {FormatSize(received)}", false);
                        }
                    }
                }

                // ★ 落盘前校验：SHA256 对不上就丢掉这个源的文件，绝不执行
                string actual = ComputeSha256(tmpPath);
                if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    BclLogger.Error($"下载器：校验失败，丢弃该源文件（实际 {actual}）");
                    Debug.WriteLine($"[dl] hash mismatch {actual}");
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    SetState(0, "下载文件校验失败，自动换源重试...", false);
                    return false;
                }

                if (File.Exists(TerracottaExePath))
                    File.Delete(TerracottaExePath);
                File.Move(tmpPath, TerracottaExePath);

                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[dl] {ex.Message}");
                BclLogger.Error($"下载器：下载失败 {ex.Message}");
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                return false;
            }
        }

        private static string ComputeSha256(string path)
        {
            using var fs = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        }

        private static void SetState(double pct, string msg, bool success)
        {
            _percentInt = (int)(pct * 100);
            _message = msg;
            _lastSuccess = success;
            _hasState = true;
            Debug.WriteLine($"[dl] {pct:F1}% {msg}");
            // 下载进度不打日志（会刷屏），只在完成时打
            if (success || pct <= 0)
                BclLogger.Log($"[下载] {msg}");
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / 1024.0 / 1024.0:F1} MB";
        }
    }
}