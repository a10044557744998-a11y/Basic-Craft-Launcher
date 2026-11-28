using System.IO;
using System.IO.Compression;
using System.Net.Http;
using Newtonsoft.Json.Linq;

namespace BclLauncher_Core;

/// <summary>
/// 核心文件补全：版本 json → 客户端 jar → libraries → assets（对象逐个下载）。
/// 下载源：官方 + BMCLAPI 镜像（libraries/assets 走镜像优先，国内快）。
/// </summary>
public static class CoreFileChecker
{
    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private static readonly HttpClient Http = CreateHttp();
    private static readonly SemaphoreSlim Gate = new(24);

    private static HttpClient CreateHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "curl/8.0");
        return c;
    }

    /// <summary>
    /// 补全 version 的全部依赖：version.json / jar / libraries（含 natives 解压）/ assets。
    /// </summary>
    public static async Task EnsureAllAsync(string gameRoot, string version,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        string versionDir = Path.Combine(gameRoot, "versions", version);
        Directory.CreateDirectory(versionDir);
        string jsonPath = Path.Combine(versionDir, $"{version}.json");

        if (!File.Exists(jsonPath))
        {
            progress?.Report($"下载 {version}.json");
            await DownloadVanillaJsonAsync(version, jsonPath, ct);
        }

        var resolved = VersionChain.Resolve(gameRoot, version);

        // ---- 客户端 jar ----
        // ★ 只判"文件在不在"会把断网留下的半截 jar 当成已下载，那个版本从此永远起不来。
        //   这里用"大小对不上就重下"，新下载的文件再对 SHA1 —— 低成本，（几乎）零误杀。
        if (!IsFileIntact(resolved.ClientJarPath, resolved.ClientJarSize))
        {
            progress?.Report($"下载 {version}.jar");
            await DownloadFileAsync(resolved.ClientJarUrl, resolved.ClientJarPath, ct, resolved.ClientJarSha1);
        }

        // ---- libraries（jar + natives）----
        var libJobs = new List<(string Url, string Path, string Sha1, long Size)>();
        var nativesJobs = new List<(string Url, string ExtractTo)>();

        foreach (var lib in resolved.Libraries)
        {
            string? artifact = lib["downloads"]?["artifact"]?["path"]?.ToString();
            if (!string.IsNullOrEmpty(artifact))
            {
                long size = lib["downloads"]?["artifact"]?["size"]?.ToObject<long?>() ?? 0;
                string local = Path.Combine(gameRoot, "libraries", artifact.Replace('/', Path.DirectorySeparatorChar));
                if (!IsFileIntact(local, size))
                    libJobs.Add(($"https://libraries.minecraft.net/{artifact}", local,
                        lib["downloads"]?["artifact"]?["sha1"]?.ToString() ?? "", size));
            }

            // natives：按当前 OS 的 classifier 下载并解压到版本 natives 目录
            string osKey = OperatingSystem.IsWindows() ? "natives-windows"
                : OperatingSystem.IsMacOS() ? "natives-macos" : "natives-linux";
            var natives = lib["downloads"]?["classifiers"]?[osKey];
            if (natives != null)
            {
                string? nPath = natives["path"]?.ToString();
                if (!string.IsNullOrEmpty(nPath))
                {
                    long nSize = natives["size"]?.ToObject<long?>() ?? 0;
                    string local = Path.Combine(gameRoot, "libraries", nPath.Replace('/', Path.DirectorySeparatorChar));
                    if (!IsFileIntact(local, nSize))
                        libJobs.Add(($"https://libraries.minecraft.net/{nPath}", local,
                            natives["sha1"]?.ToString() ?? "", nSize));
                    nativesJobs.Add((nPath, Path.Combine(versionDir, $"{version}-natives")));
                }
            }
        }

        await DownloadParallel(libJobs, progress, $"libraries ({libJobs.Count})", ct);

        // ---- natives 解压 ----
        foreach (var (nPath, extractTo) in nativesJobs)
        {
            try
            {
                string zipPath = Path.Combine(gameRoot, "libraries", nPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(zipPath)) continue;

                Directory.CreateDirectory(extractTo);
                var extractRules = FindExtractRules(resolved.Libraries, nPath);
                using var zip = ZipFile.OpenRead(zipPath);
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (extractRules != null && !MatchesExtractRule(entry.FullName, extractRules)) continue;
                    string dest = Path.Combine(extractTo, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }
            catch { }
        }

        // ---- assets ----
        string assetsRoot = Path.Combine(gameRoot, "assets");
        if (!string.IsNullOrEmpty(resolved.AssetIndexUrl))
        {
            string indexPath = Path.Combine(assetsRoot, "indexes", $"{resolved.AssetIndexId}.json");
            if (!IsFileIntact(indexPath, resolved.AssetIndexSize))
            {
                progress?.Report("下载资产索引");
                await DownloadFileAsync(resolved.AssetIndexUrl, indexPath, ct, resolved.AssetIndexSha1);
            }

            var index = JObject.Parse(await File.ReadAllTextAsync(indexPath, ct));
            var objects = index["objects"] as JObject;
            if (objects != null)
            {
                var jobs = new List<(string Url, string Path, string Sha1, long Size)>();
                foreach (var kv in objects.Properties())
                {
                    string hash = kv.Value["hash"]?.ToString() ?? "";
                    long size = kv.Value["size"]?.ToObject<long?>() ?? 0;
                    if (string.IsNullOrEmpty(hash)) continue;

                    string sub = hash[..2];
                    string local = Path.Combine(assetsRoot, "objects", sub, hash);
                    // 资产路径本身就是哈希，所以"大小不符"就能判定残缺（不必每次全量算 SHA1）
                    if (!IsFileIntact(local, size))
                        jobs.Add(($"https://resources.download.minecraft.net/{sub}/{hash}", local, hash, size));
                }

                await DownloadParallel(jobs, progress, $"assets ({jobs.Count})", ct);
            }
        }

        progress?.Report($"{version} 核心文件检查完成");
    }

    /// <summary>带镜像回退的并发下载。</summary>
    private static async Task DownloadParallel(List<(string Url, string Path, string Sha1, long Size)> jobs,
        IProgress<string>? progress, string label, CancellationToken ct)
    {
        if (jobs.Count == 0) return;

        int done = 0;
        var tasks = jobs.Select(async job =>
        {
            await Gate.WaitAsync(ct);
            try
            {
                await DownloadFileWithMirrorAsync(job.Url, job.Path, ct, job.Sha1, job.Size);
                int d = Interlocked.Increment(ref done);
                if (d % 10 == 0 || d == jobs.Count)
                    progress?.Report($"{label}: {d}/{jobs.Count}");
            }
            finally
            {
                Gate.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    /// <summary>官方源优先，失败自动换 BMCLAPI 镜像（libraries / assets 均支持）。</summary>
    private static async Task DownloadFileWithMirrorAsync(string url, string path,
        CancellationToken ct, string? expectedSha1 = null, long expectedSize = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await DownloadFileAsync(url, path, ct, expectedSha1, expectedSize);
            return;
        }
        catch
        {
            string mirror = null;
            if (url.Contains("libraries.minecraft.net"))
                mirror = url.Replace("https://libraries.minecraft.net", "https://bmclapi2.bangbang93.com/libraries");
            else if (url.Contains("resources.download.minecraft.net"))
                mirror = url.Replace("https://resources.download.minecraft.net", "https://bmclapi2.bangbang93.com/assets");

            if (mirror != null)
                await DownloadFileAsync(mirror, path, ct, expectedSha1, expectedSize);
        }
    }

    /// <summary>
    /// 下载到 <c>*.part</c>，校验通过后再改名落盘。
    /// ★ 直接往目标文件写，断网就会留下半截文件；下次启动只看"存在"直接跳过 —— 那个版本从此永远坏。
    /// </summary>
    private static async Task DownloadFileAsync(string url, string path, CancellationToken ct,
        string? expectedSha1 = null, long expectedSize = 0)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw new Exception($"HTTP {(int)resp.StatusCode}: {url}");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        string partPath = path + ".part";
        try
        {
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
            {
                await src.CopyToAsync(fs, 131072, ct);
            }

            long actualSize = new FileInfo(partPath).Length;
            if (expectedSize > 0 && actualSize != expectedSize)
                throw new Exception($"大小不符（期望 {expectedSize}，实际 {actualSize}）：{url}");

            if (!string.IsNullOrEmpty(expectedSha1))
            {
                string actual = ComputeSha1(partPath);
                if (!string.Equals(actual, expectedSha1, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"SHA1 不符（期望 {expectedSha1}，实际 {actual}）：{url}");
            }

            File.Move(partPath, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            throw;
        }
    }

    /// <summary>文件是否完整：存在、非空、且（已知大小时）大小一致。</summary>
    private static bool IsFileIntact(string path, long expectedSize)
    {
        if (!File.Exists(path)) return false;
        long actual = new FileInfo(path).Length;
        if (actual == 0) return false;
        return expectedSize <= 0 || actual == expectedSize;
    }

    private static string ComputeSha1(string path)
    {
        using var fs = File.OpenRead(path);
        using var sha = System.Security.Cryptography.SHA1.Create();
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    private static JArray? FindExtractRules(List<JObject> libraries, string nativesPath)
    {
        foreach (var lib in libraries)
        {
            string? classifier = lib["downloads"]?["classifiers"]?["natives-windows"]?["path"]?.ToString();
            if (classifier == nativesPath.Replace('\\', '/'))
                return lib["extract"]?["exclude"] as JArray;
        }
        return null;
    }

    private static bool MatchesExtractRule(string entryPath, JArray extractRules)
    {
        foreach (var r in extractRules)
        {
            string prefix = r.ToString().Replace("*", "").Replace('\\', '/');
            if (entryPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>下载官方版本 json（manifest 查 url）。</summary>
    public static async Task DownloadVanillaJsonAsync(string version, string jsonPath, CancellationToken ct = default)
    {
        string manifestJson = await Http.GetStringAsync(ManifestUrl, ct);
        var manifest = JObject.Parse(manifestJson);

        var target = (manifest["versions"] as JArray)?
            .FirstOrDefault(v => v["id"]?.ToString() == version) as JObject;
        if (target == null)
            throw new Exception($"未找到游戏版本 {version}");

        string url = target["url"]?.ToString();
        if (string.IsNullOrEmpty(url))
            throw new Exception("无法获取版本信息 URL");

        string jsonText = await Http.GetStringAsync(url, ct);
        await File.WriteAllTextAsync(jsonPath, jsonText, ct);
    }
}
