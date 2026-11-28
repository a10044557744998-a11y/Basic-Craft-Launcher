using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows;

namespace BclLauncher_Core
{
    /// <summary>
    /// 自动更新器：下载 zip → 解压 → 生成 bat → 关闭自己 → 覆盖 → 重启
    /// </summary>
    public static class BCLUpdater
    {
        public static event Action<double, string>? ProgressChanged;

        /// <summary>
        /// 执行更新：下载 zip → 解压 → 生成 bat → 关闭自己 → 覆盖 → 重启。
        /// </summary>
        /// <param name="silent">true = 静默模式（自动更新用）：失败只记日志，不弹对话框打断用户。</param>
        /// <param name="expectedSha256">
        /// GitHub Release 接口返回的该 zip 的 SHA256（可为空）。
        /// 非空时必须完全匹配才允许覆盖安装 —— 这是防止更新包被换掉的唯一硬校验。
        /// </param>
        public static async Task<bool> UpdateAsync(string zipUrl, bool silent = false, string? expectedSha256 = null)
        {
            try
            {
                string tempRoot = Path.Combine(Path.GetTempPath(), "BCL_Update");
                if (Directory.Exists(tempRoot))
                {
                    try { Directory.Delete(tempRoot, true); } catch { }
                }
                Directory.CreateDirectory(tempRoot);

                string zipPath = Path.Combine(tempRoot, "update.zip");
                string extractDir = Path.Combine(tempRoot, "extracted");

                // 1. 下载
                Report(0, LogTranslator.T("UpDownloading", "正在下载更新包..."));
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("BCL-Launcher");

                    using var resp = await http.GetAsync(zipUrl,
                        HttpCompletionOption.ResponseHeadersRead);
                    resp.EnsureSuccessStatusCode();

                    long total = resp.Content.Headers.ContentLength ?? -1;
                    long received = 0;

                    using var srcStream = await resp.Content.ReadAsStreamAsync();
                    using var dstStream = File.Create(zipPath);

                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = await srcStream.ReadAsync(buffer)) > 0)
                    {
                        await dstStream.WriteAsync(buffer.AsMemory(0, read));
                        received += read;

                        if (total > 0)
                        {
                            double pct = (double)received / total * 100.0;
                            Report(pct, string.Format(
                                LogTranslator.T("UpDownloadingPct",
                                    "正在下载 {0:F1}%  ({1} / {2})"),
                                pct, FormatSize(received), FormatSize(total)));
                        }
                        else
                        {
                            Report(0, string.Format(
                                LogTranslator.T("UpDownloadingSize", "正在下载 {0}"),
                                FormatSize(received)));
                        }
                    }
                }

                // ★ 校验：接口给了 SHA256 就必须逐字节对上；没给至少确认是完整的 zip，
                //   否则断网留下的半截文件会被当成更新包直接解压覆盖（旧版就是这么坏的）。
                Report(100, LogTranslator.T("UpVerifying", "正在校验更新包..."));
                if (!string.IsNullOrEmpty(expectedSha256))
                {
                    string actual = ComputeSha256(zipPath);
                    if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(zipPath); } catch { }
                        throw new Exception(string.Format(
                            LogTranslator.T("UpHashMismatch",
                                "更新包校验失败（SHA256 不匹配）：期望 {0}，实际 {1}。已丢弃该文件。"),
                            expectedSha256, actual));
                    }
                    BclLogger.Log("更新器：更新包 SHA256 校验通过");
                }
                using (var probe = ZipFile.OpenRead(zipPath))
                {
                    if (probe.Entries.Count == 0)
                        throw new Exception(LogTranslator.T("UpEmptyZip", "更新包是空的，已中止更新。"));
                }

                // 2. 解压
                Report(100, LogTranslator.T("UpExtracting", "正在解压..."));
                Directory.CreateDirectory(extractDir);
                await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, extractDir, true));

                // 3. 生成 bat 脚本
                Report(100, LogTranslator.T("UpPreparingScript", "正在准备更新脚本..."));
                string bclDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
                string bclExeName = Path.GetFileName(
                    Process.GetCurrentProcess().MainModule?.FileName ?? "Basic Craft Launcher 1.exe");
                string bclExeFull = Path.Combine(bclDir, bclExeName);
                string batPath = Path.Combine(tempRoot, "update.bat");

                string batContent = BuildBatContent(extractDir, bclDir, bclExeFull, bclExeName);
                File.WriteAllText(batPath, batContent, System.Text.Encoding.Default);

                // 4. 启动 bat
                Report(100, LogTranslator.T("UpLaunching", "正在启动更新程序..."));
                var psi = new ProcessStartInfo
                {
                    FileName = batPath,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                };
                Process.Start(psi);

                // 5. 关闭自己
                Report(100, LogTranslator.T("UpClosing", "正在关闭启动器..."));
                await Task.Delay(500);
                Application.Current.Shutdown();

                return true;
            }
            catch (Exception ex)
            {
                BclLogger.Error($"自动更新失败：{ex.Message}");

                // 静默模式（启动时后台自动更新）不打断用户；手动点「立即更新」才弹窗
                if (!silent)
                {
                    BCL.Controls.AppDialog.Show(
                        string.Format(LogTranslator.T("UpFailedBody",
                            "自动更新失败：{0}\n\n请手动下载更新包。"), ex.Message),
                        LogTranslator.T("UpFailedTitle", "更新失败"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return false;
            }
        }

        private static string BuildBatContent(string srcDir, string dstDir, string exeFull, string exeName)
        {
            return $@"@echo off
chcp 65001 >nul
title BCL Auto Update

rem Wait for BCL to fully exit
:waitloop
tasklist /fi ""imagename eq {exeName}"" 2>nul | find /i ""{exeName}"" >nul
if not errorlevel 1 (
    timeout /t 1 /nobreak >nul
    goto waitloop
)

timeout /t 1 /nobreak >nul

rem Backup the current exe: if the new build cannot start, rename the .bak back to roll back
if exist ""{exeFull}"" copy /y ""{exeFull}"" ""{exeFull}.bak"" >nul

rem Copy update files (overwrite)
xcopy /y /e /q /i ""{srcDir}\*"" ""{dstDir}\""

rem Restart BCL
start """" ""{exeFull}""

rem Delete temp files and self
timeout /t 2 /nobreak >nul
rmdir /s /q ""{srcDir}""
del ""%~f0""
";
        }

        private static string ComputeSha256(string path)
        {
            using var fs = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        }

        private static void Report(double pct, string msg)
        {
            try { ProgressChanged?.Invoke(pct, msg); } catch { }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / 1024.0 / 1024.0:F1} MB";
        }
    }
}