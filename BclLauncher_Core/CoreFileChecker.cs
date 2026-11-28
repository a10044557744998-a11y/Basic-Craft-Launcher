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
        if (!File.Exists(resolved.ClientJarPath) || new FileInfo(resolved.ClientJarPath).Length == 0)
        {
            progress?.Report($"下载 {version}.jar");
            await DownloadFileAsync(resolved.ClientJarUrl, resolved.ClientJarPath, ct);
        }

        // ---- libraries（jar + natives）----
        var libJobs = new List<(string Url, string Path)>();
        var nativesJobs = new List<(string Url, string ExtractTo)>();

        foreach (var lib in resolved.Libraries)
        {
            string? artifact = lib["downloads"]?["artifact"]?["path"]?.ToString();
            if (!string.IsNullOrEmpty(artifact))
            {
                string local = Path.Combine(gameRoot, "libraries", artifact.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(local))
                    libJobs.Add(($"https://libraries.minecraft.net/{artifact}", local));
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
                    string local = Path.Combine(gameRoot, "libraries", nPath.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(local))
                        libJobs.Add(($"https://libraries.minecraft.net/{nPath}", local));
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
            if (!File.Exists(indexPath))
            {
                progress?.Report("下载资产索引");
                await DownloadFileAsync(resolved.AssetIndexUrl, indexPath, ct);
            }

            var index = JObject.Parse(await File.ReadAllTextAsync(indexPath, ct));
            var objects = index["objects"] as JObject;
            if (objects != null)
            {
                var jobs = new List<(string Url, string Path)>();
                foreach (var kv in objects.Properties())
                {
                    string hash = kv.Value["hash"]?.ToString() ?? "";
                    long size = kv.Value["size"]?.ToObject<long?>() ?? 0;
                    if (string.IsNullOrEmpty(hash)) continue;

                    string sub = hash[..2];
                    string local = Path.Combine(assetsRoot, "objects", sub, hash);
                    if (!File.Exists(local))
                        jobs.Add(($"https://resources.download.minecraft.net/{sub}/{hash}", local));
                }

                await DownloadParallel(jobs, progress, $"assets ({jobs.Count})", ct);
            }
        }

        progress?.Report($"{version} 核心文件检查完成");
    }

    /// <summary>带镜像回退的并发下载。</summary>
    private static async Task DownloadParallel(List<(string Url, string Path)> jobs,
        IProgress<string>? progress, string label, CancellationToken ct)
    {
        if (jobs.Count == 0) return;

        int done = 0;
        var tasks = jobs.Select(async job =>
        {
            await Gate.WaitAsync(ct);
            try
            {
                await DownloadFileWithMirrorAsync(job.Url, job.Path, ct);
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
    private static async Task DownloadFileWithMirrorAsync(string url, string path, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await DownloadFileAsync(url, path, ct);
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
                await DownloadFileAsync(mirror, path, ct);
        }
    }

    private static async Task DownloadFileAsync(string url, string path, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw new Exception($"HTTP {(int)resp.StatusCode}: {url}");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 131072);
        await src.CopyToAsync(fs, 131072, ct);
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
