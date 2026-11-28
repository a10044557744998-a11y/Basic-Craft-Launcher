using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace BclLauncher_Core;

/// <summary>
/// Java 自动下载：本机没有够格的 Java 时，从 Adoptium 拉对应主版本的 JRE zip，
/// 解压到启动器私有目录并返回 javaw.exe 路径。
///
/// ★ 为什么必须"下载对的 Java"而不是"让低版本 Java 也能玩"：
///   UnsupportedClassVersionError 是 JVM 字节码层面的硬限制 —— Java 21 的虚拟机
///   根本无法加载 class file 69.0 的类，启动器无论如何配置都绕不过去。
///   官方启动器 / PCL / HMCL 的做法都是自动下载游戏声明的 Java 运行时，用户无感；
///   这里同样处理：缺什么下什么，下载过一次即永久缓存。
/// </summary>
public static class JavaDownloader
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>启动器私有 Java 根目录（跟随配置目录，便于随启动器迁移/清理）。</summary>
    public static string JavaRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BasicCraftLauncher", "java");

    /// <summary>
    /// 确保指定主版本 Java 可用：缓存命中直接返回；否则下载 Adoptium JRE zip 并解压。
    /// 失败返回 null（调用方保留原始错误提示）。
    /// </summary>
    /// <param name="major">所需 Java 主版本（25 → Temurin 25 JRE）。</param>
    /// <param name="progress">下载进度 0~100（约 250ms 报一次）。</param>
    public static async Task<string?> EnsureAsync(int major, IProgress<double>? progress = null)
    {
        try
        {
            string root = Path.Combine(JavaRoot, $"temurin-{major}");
            string cachedExe = Path.Combine(root, "bin", "javaw.exe");
            if (File.Exists(cachedExe)) return cachedExe;

            Directory.CreateDirectory(JavaRoot);

            // Adoptium 官方二进制入口：302 到 GitHub Releases（HttpClient 自动跟随）
            string url = $"https://api.adoptium.net/v3/binary/latest/{major}/ga/windows/x64/jre/hotspot/normal/eclipse";
            string zipPath = Path.Combine(JavaRoot, $"temurin-{major}-{Guid.NewGuid():N}.zip");

            using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long? total = resp.Content.Headers.ContentLength;

                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072);

                var buf = new byte[131072];
                long received = 0;
                int read;
                long lastReport = Environment.TickCount64;

                while ((read = await src.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read));
                    received += read;

                    if (total > 0 && Environment.TickCount64 - lastReport > 250)
                    {
                        lastReport = Environment.TickCount64;
                        progress?.Report(received * 100.0 / total.Value);
                    }
                }
            }

            // 解压到临时目录（zip 根通常是 jdk-25.0.4.1-jre/ 一层文件夹）
            string extractTmp = Path.Combine(JavaRoot, $"temurin-{major}-{Guid.NewGuid():N}.tmp");
            await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, extractTmp));
            try { File.Delete(zipPath); } catch { }

            string? found = FindJavaw(extractTmp);
            if (found == null)
            {
                try { Directory.Delete(extractTmp, true); } catch { }
                return null;
            }

            // 归一到固定目录：found = <root>/bin/javaw.exe → <root> 上移两层
            string extractedHome = Path.GetDirectoryName(Path.GetDirectoryName(found))!;
            string finalExe = Path.Combine(root, "bin", "javaw.exe");

            if (Directory.Exists(root))
            {
                // 旧缓存不完整才走到这：删掉重移
                try { Directory.Delete(root, true); } catch { }
            }

            try
            {
                Directory.Move(extractedHome, root);
                // 若 extractedHome 就是 extractTmp，移动后临时目录已消失；否则清残留
                if (Directory.Exists(extractTmp)) { try { Directory.Delete(extractTmp, true); } catch { } }
            }
            catch
            {
                // 移动失败（占用等）→ 直接用解压原地路径，一样可用
                finalExe = found;
            }

            bool ok = File.Exists(finalExe);
            if (ok)
            {
                try { BclLogger.Log($"Java 下载完成：{major} → {finalExe}"); } catch { }
                progress?.Report(100);
                return finalExe;
            }
            return null;
        }
        catch (Exception ex)
        {
            try { BclLogger.Error($"Java {major} 自动下载失败：{ex.Message}"); } catch { }
            return null;
        }
    }

    /// <summary>在解压目录里找 bin/javaw.exe（根下或下沉一/两层，兼容不同 zip 打包结构）。</summary>
    private static string? FindJavaw(string dir)
    {
        string direct = Path.Combine(dir, "bin", "javaw.exe");
        if (File.Exists(direct)) return direct;

        try
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                string p = Path.Combine(sub, "bin", "javaw.exe");
                if (File.Exists(p)) return p;

                foreach (var sub2 in Directory.GetDirectories(sub))
                {
                    string p2 = Path.Combine(sub2, "bin", "javaw.exe");
                    if (File.Exists(p2)) return p2;
                }
            }
        }
        catch { }

        return null;
    }
}
