using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace BclLauncher_Core;

/// <summary>某个 MC 版本下可用的一个 Forge 版本。</summary>
public sealed class ForgeBuild
{
    public string McVersion { get; init; } = "";
    /// <summary>Forge 版本号（不含 MC 前缀），如 47.4.26。</summary>
    public string ForgeVersion { get; init; } = "";
    /// <summary>
    /// maven 分支。老版本 Forge（1.7.10 / 1.8.9 / 1.9.4 …）在 maven 里的坐标是
    /// {mc}-{forge}-{branch}（如 1.7.10-10.13.4.1614-1.7.10），不带它必然 404；
    /// 1.10.2 起多为 null，走 {mc}-{forge}。源站条目里的 branch 字段即此值。
    /// </summary>
    public string Branch { get; init; } = "";
    public long Build { get; init; }
    /// <summary>官方标记的推荐版（promotions 的 -recommended）。</summary>
    public bool IsRecommended { get; init; }
    /// <summary>官方标记的最新版（promotions 的 -latest）。</summary>
    public bool IsLatest { get; init; }
    /// <summary>源站条目里是否带 installer 文件；false 表示装不了。</summary>
    public bool HasInstaller { get; init; } = true;

    public string DisplayName =>
        IsRecommended ? $"{ForgeVersion}（推荐）" :
        IsLatest ? $"{ForgeVersion}（最新）" :
        ForgeVersion;

    public override string ToString() => DisplayName;
}

/// <summary>Forge 安装阶段。</summary>
public enum ForgeStage
{
    /// <summary>查询可用版本。</summary>
    Resolving,
    /// <summary>下载安装器。</summary>
    DownloadingInstaller,
    /// <summary>预置依赖库（安装器 jar 内清单，走镜像）。</summary>
    PreparingLibraries,
    /// <summary>运行安装器（无界面，全自动）。</summary>
    Installing,
    /// <summary>定位安装产物。</summary>
    LocatingOutput,
    Completed,
    Failed
}

/// <summary>安装进度：阶段 + 文本 + 0~100 百分比。</summary>
public readonly struct ForgeProgress
{
    public ForgeStage Stage { get; }
    public string Message { get; }
    /// <summary>0~100。</summary>
    public double Percent { get; }

    public ForgeProgress(ForgeStage stage, string message, double percent)
    {
        Stage = stage;
        Message = message;
        Percent = percent < 0 ? 0 : percent > 100 ? 100 : percent;
    }

    public override string ToString() => $"[{Stage}] {Percent:0.#}% {Message}";
}

/// <summary>安装入参。</summary>
public sealed class ForgeInstallOptions
{
    /// <summary>游戏根目录（其下应有 versions；安装器直接工作在此目录）。</summary>
    public required string GameRoot { get; init; }

    /// <summary>Minecraft 版本，如 1.20.1。</summary>
    public required string McVersion { get; init; }

    /// <summary>要装的 Forge 版本；留空则自动挑：推荐版 → 最新版 → 最新可用。</summary>
    public string ForgeVersion { get; init; } = "";

    /// <summary>安装用的 java.exe；留空则自动选择。</summary>
    public string? JavaPath { get; init; }

    /// <summary>安装器超时。</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>下载安装器超时（安装器本身要联网拉依赖，不计入此项）。</summary>
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>安装结果反馈。</summary>
public sealed class ForgeInstallResult
{
    public bool Success { get; init; }
    /// <summary>实际安装的 Forge 版本。</summary>
    public string ForgeVersion { get; init; } = "";
    /// <summary>安装器新生成的版本目录绝对路径（versions/&lt;id&gt;）。</summary>
    public string VersionDir { get; init; } = "";
    /// <summary>安装器日志绝对路径（安装器写在工作目录的 &lt;安装器名&gt;.log）。</summary>
    public string InstallerLog { get; init; } = "";
    /// <summary>失败原因；成功时为空。</summary>
    public string Error { get; init; } = "";
    /// <summary>安装器输出尾部，失败时便于排障。</summary>
    public string OutputTail { get; init; } = "";

    internal static ForgeInstallResult Fail(string error, string forgeVersion = "", string log = "", string tail = "") =>
        new() { Success = false, Error = error, ForgeVersion = forgeVersion, InstallerLog = log, OutputTail = tail };
}

/// <summary>
/// Forge 加载器安装（2026-10 重写）。
///
/// 数据源（均于 2026-10-05 实测可用）：
///   · 版本列表  GET https://bmclapi2.bangbang93.com/forge/minecraft/{mc}
///               —— BMCLAPI 文档「根据版本获取forge列表」，返回【无序】数组，必须自己按版本排序
///   · 官方标记  GET https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json
///               —— {promos:{"1.20.1-recommended":"47.4.10","1.20.1-latest":"47.4.26"}}
///   · 安装器    maven 直链双源（BMCLAPI 文档 /maven 映射 + 官方 maven）
///
/// 注意：BMCLAPI 的 /forge/download 接口要求 format 必填（文档 optional:false），
/// 漏传会 302 到 "...installer.undefined" → 404，因此本类【不使用】该接口，直接拼 maven 直链。
///
/// 安装方式：java -Djava.awt.headless=true -jar xxx-installer.jar --installClient {root}
/// —— 实测无 GUI、无需用户操作，结束输出 "Successfully installed client into launcher."。
/// </summary>
public static class ForgeInstaller
{
    private const string OfficialMaven = "https://maven.minecraftforge.net";
    private const string MirrorBase = "https://bmclapi2.bangbang93.com";
    private const string PromotionsUrl = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    private const string MirrorPromosUrl = MirrorBase + "/forge/promos";

    /// <summary>小体积 API 用（60s 超时）。</summary>
    private static readonly HttpClient Http = CreateHttp(TimeSpan.FromSeconds(60));

    /// <summary>下载用（不限时，由调用方 CTS 控制）。</summary>
    private static readonly HttpClient DownloadHttp = CreateHttp(Timeout.InfiniteTimeSpan);

    private static HttpClient CreateHttp(TimeSpan timeout)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };
        var c = new HttpClient(handler) { Timeout = timeout };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "curl/8.0");
        return c;
    }

    // ==================== ① 按游戏版本取可用 Forge 版本（静态方法） ====================

    /// <summary>
    /// 取某 MC 版本可用的 Forge 版本列表，按版本从新到旧排序，并标注官方推荐版 / 最新版。
    /// 任何一步失败都会退化返回（只含 promotions 或空列表），不抛异常。
    /// </summary>
    public static async Task<IReadOnlyList<ForgeBuild>> GetAvailableVersionsAsync(
        string mcVersion, CancellationToken ct = default)
    {
        string clean = CleanMcVersion(mcVersion);
        if (string.IsNullOrEmpty(clean)) return Array.Empty<ForgeBuild>();

        // 官方标记（可失败，失败了照样返回列表，只是不带推荐标记）
        var (recommended, latest) = await TryGetPromosAsync(clean, ct);

        List<(string Version, long Build, bool HasInstaller, string Branch)> raw =
            await TryGetForgeListAsync(clean, ct);

        if (raw.Count == 0)
        {
            // 退化：只有 promotions 可用
            var fallback = new List<ForgeBuild>();
            if (!string.IsNullOrEmpty(recommended))
                fallback.Add(new ForgeBuild
                {
                    McVersion = clean, ForgeVersion = recommended,
                    IsRecommended = true, IsLatest = recommended == latest
                });
            if (!string.IsNullOrEmpty(latest) && latest != recommended)
                fallback.Add(new ForgeBuild
                {
                    McVersion = clean, ForgeVersion = latest, IsLatest = true
                });
            return fallback;
        }

        string newestWithInstaller = raw.FirstOrDefault(x => x.HasInstaller).Version;

        return raw.Select(x => new ForgeBuild
        {
            McVersion = clean,
            ForgeVersion = x.Version,
            Build = x.Build,
            Branch = x.Branch ?? "",
            HasInstaller = x.HasInstaller,
            IsRecommended = !string.IsNullOrEmpty(recommended) && x.Version == recommended,
            IsLatest = !string.IsNullOrEmpty(latest)
                ? x.Version == latest
                : x.Version == newestWithInstaller
        }).ToList();
    }

    /// <summary>
    /// 挑一个可安装的 Forge 条目：推荐 → 最新 → 最新可用；都没有返回 null。
    /// 需要连 maven 分支一起拿时用这个（<see cref="ResolveVersionAsync"/> 只返回版本号）。
    /// </summary>
    public static async Task<ForgeBuild?> ResolveBuildAsync(string mcVersion, CancellationToken ct = default)
    {
        var builds = await GetAvailableVersionsAsync(mcVersion, ct);
        return builds.FirstOrDefault(b => b.HasInstaller && b.IsRecommended)
            ?? builds.FirstOrDefault(b => b.HasInstaller && b.IsLatest)
            ?? builds.FirstOrDefault(b => b.HasInstaller);
    }

    /// <summary>挑一个可安装的 Forge 版本号：推荐 → 最新 → 最新可用；都没有返回空串。</summary>
    public static async Task<string> ResolveVersionAsync(string mcVersion, CancellationToken ct = default) =>
        (await ResolveBuildAsync(mcVersion, ct))?.ForgeVersion ?? "";

    // ==================== ② 安装器下载地址（静态方法，BMCLAPI 优先 / 官方 maven 兜底） ====================

    /// <summary>取某个已知条目的安装器直链候选。</summary>
    public static IReadOnlyList<string> GetInstallerUrls(ForgeBuild? build) =>
        build is null
            ? Array.Empty<string>()
            : GetInstallerUrls(build.McVersion, build.ForgeVersion, build.Branch);

    /// <summary>
    /// 构造安装器直链候选（按顺序重试）。
    /// maven 坐标规则（PCL 同款：FileVersion = version + (branch is null ? "" : "-" + branch)）：
    ///   net/minecraftforge/forge/{mc}-{forge}[-{branch}]/forge-{mc}-{forge}[-{branch}]-installer.jar
    /// 官方 maven 去掉 BMCLAPI 的 /maven 前缀即为同一路径。
    ///
    /// 实测（2026-10-05，两源均 200）：
    ///   1.20.1-47.4.26、1.12.2-14.23.5.2859 …… 无分支
    ///   1.7.10-10.13.4.1614-1.7.10、1.8.9-11.15.1.2318-1.8.9、1.9.4-12.17.0.1909-1.9.4 …… 带分支
    /// 所以除了已知 branch，还会附带一条「{mc} 当 branch」的老版本猜测作为兜底。
    /// </summary>
    public static IReadOnlyList<string> GetInstallerUrls(string mcVersion, string forgeVersion, string? branch = null)
    {
        string clean = CleanMcVersion(mcVersion);
        forgeVersion = (forgeVersion ?? "").Trim();
        if (string.IsNullOrEmpty(clean) || string.IsNullOrEmpty(forgeVersion))
            return Array.Empty<string>();

        // 目录（= maven 版本坐标）候选，按命中概率排序
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(branch)) dirs.Add($"{clean}-{forgeVersion}-{branch!.Trim()}");
        dirs.Add($"{clean}-{forgeVersion}");
        dirs.Add($"{clean}-{forgeVersion}-{clean}");
        dirs = dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var urls = new List<string>(dirs.Count * 2);
        foreach (string dir in dirs)
        {
            string path = $"net/minecraftforge/forge/{dir}/forge-{dir}-installer.jar";
            urls.Add($"{MirrorBase}/maven/{path}");
            urls.Add($"{OfficialMaven}/{path}");
        }
        return urls;
    }

    // ==================== ③ 自动安装 + 进度回调 + 结果反馈 ====================

    /// <summary>
    /// 全自动安装 Forge：解析版本 → 下载安装器 → headless 运行 → 定位新版本目录。
    /// 全程不需要用户操作；失败通过 <see cref="ForgeInstallResult.Error"/> 反馈，不抛异常。
    /// </summary>
    public static async Task<ForgeInstallResult> InstallAsync(
        ForgeInstallOptions options,
        IProgress<ForgeProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (options is null) return ForgeInstallResult.Fail("安装参数为空。");

        string root = options.GameRoot ?? "";
        string mc = CleanMcVersion(options.McVersion);
        if (string.IsNullOrWhiteSpace(root))
            return ForgeInstallResult.Fail("未指定游戏目录。");
        if (string.IsNullOrEmpty(mc))
            return ForgeInstallResult.Fail("未指定 Minecraft 版本。");

        try { Directory.CreateDirectory(root); }
        catch (Exception ex) { return ForgeInstallResult.Fail($"无法创建游戏目录：{ex.Message}"); }

        // ---- 1. 解析 Forge 版本 ----
        Report(progress, ForgeStage.Resolving, $"正在查询 {mc} 可用的 Forge 版本...", 2);
        ForgeBuild? build = null;
        string forgeVer = (options.ForgeVersion ?? "").Trim();
        if (string.IsNullOrEmpty(forgeVer))
        {
            build = await ResolveBuildAsync(mc, ct);
            if (build is null)
                return ForgeInstallResult.Fail($"该 Minecraft 版本（{mc}）没有可用的 Forge 版本。");
            forgeVer = build.ForgeVersion;
        }
        else
        {
            // 已指定版本也要回列表捞一次 branch：
            // 1.7.10 / 1.8.9 这类老版本的 maven 坐标带分支后缀，缺了直接 404。
            // 捞不到不算致命，GetInstallerUrls 会附带一条兜底猜测。
            try
            {
                build = (await GetAvailableVersionsAsync(mc, ct))
                    .FirstOrDefault(b => string.Equals(b.ForgeVersion, forgeVer, StringComparison.OrdinalIgnoreCase));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { BclLogger.Warn($"Forge 安装：查询分支信息失败 {ex.Message}"); }
        }

        BclLogger.Log($"Forge 安装：{mc} → Forge {forgeVer}" +
                      (string.IsNullOrEmpty(build?.Branch) ? "" : $" (branch {build!.Branch})"));
        Report(progress, ForgeStage.Resolving, $"已选定 Forge {forgeVer}", 8);

        // ---- 2. 下载地址 ----
        var urls = GetInstallerUrls(mc, forgeVer, build?.Branch);
        if (urls.Count == 0)
            return ForgeInstallResult.Fail($"无法构造 Forge {forgeVer} 的安装器地址。", forgeVer);

        // ---- 3. 安装前的版本目录快照（用于定位安装产物）----
        string versionsDir = Path.Combine(root, "versions");
        var before = SnapshotVersions(versionsDir);

        // ---- 4. 下载安装器 ----
        string installerPath = Path.Combine(Path.GetTempPath(), $"forge-installer-{Guid.NewGuid():N}.jar");
        string installerLog = Path.Combine(root, Path.GetFileName(installerPath) + ".log");

        (bool ok, string err) = await DownloadInstallerAsync(urls, installerPath, progress, ct, options.DownloadTimeout);
        if (!ok)
        {
            TryDelete(installerPath);
            return ForgeInstallResult.Fail(err, forgeVer);
        }

        try
        {
            // ---- 5. 预置依赖库（关键：绕开安装器自带的慢速源）----
            //    安装器 jar 内的 install_profile.json + version.json 就是完整依赖清单
            //    （1.20.1 实测 36+29=65 个、带 path/sha1/url）。安装器自己去拉这些库时，
            //    大量条目指向 maven.creeperhost.net，实测反复
            //    java.net.SocketTimeoutException: Read timed out，150s 只下完 38/65 个，
            //    最终装不完。这里先按 sha1 从 BMCLAPI / 官方 maven 预置好，安装器发现文件
            //    已存在且校验通过就会跳过。单个失败不致命（安装器还会自己补拉）。
            int libTotal = await PreseedLibrariesAsync(installerPath, root, progress, ct);

            // ---- 6. Forge/NeoForge 安装器硬性要求 launcher_profiles.json 存在 ----
            EnsureLauncherProfiles(root);

            // ---- 7. Java ----
            string java = options.JavaPath ?? "";
            if (string.IsNullOrEmpty(java)) java = ResolveJava(mc);
            if (string.IsNullOrEmpty(java))
                return ForgeInstallResult.Fail("未找到 Java，无法自动安装 Forge。", forgeVer);
            BclLogger.Log($"Forge 安装：使用 Java {java}");

            // ---- 8. 无界面运行安装器 ----
            var run = await RunInstallerAsync(java, installerPath, root, progress, ct, options.Timeout);
            if (!run.Ok)
            {
                string log = File.Exists(installerLog) ? installerLog : "";
                return ForgeInstallResult.Fail(run.Error, forgeVer, log, run.Tail);
            }

            // ---- 9. 定位安装产物 ----
            Report(progress, ForgeStage.LocatingOutput, "正在定位 Forge 版本目录...", 95);
            string? dir = LocateVersionDir(versionsDir, before, mc, "forge");
            if (dir is null)
                return ForgeInstallResult.Fail(
                    $"Forge 安装完成但未找到新生成的版本目录。\n请检查：{versionsDir}",
                    forgeVer, File.Exists(installerLog) ? installerLog : "", run.Tail);

            string versionDir = dir;
            Report(progress, ForgeStage.Completed, $"Forge {forgeVer} 安装完成：{Path.GetFileName(versionDir)}", 100);
            BclLogger.Log($"Forge 安装完成：{versionDir}");

            return new ForgeInstallResult
            {
                Success = true,
                ForgeVersion = forgeVer,
                VersionDir = versionDir,
                InstallerLog = File.Exists(installerLog) ? installerLog : ""
            };
        }
        catch (OperationCanceledException)
        {
            Report(progress, ForgeStage.Failed, "已取消 Forge 安装", 0);
            return ForgeInstallResult.Fail("已取消 Forge 安装。", forgeVer,
                File.Exists(installerLog) ? installerLog : "");
        }
        catch (Exception ex)
        {
            BclLogger.Error($"Forge 安装异常：{ex.Message}");
            return ForgeInstallResult.Fail($"安装异常：{ex.Message}", forgeVer,
                File.Exists(installerLog) ? installerLog : "");
        }
        finally
        {
            TryDelete(installerPath);
        }
    }

    // ==================== 版本列表 ====================

    /// <summary>BMCLAPI 版本列表。返回按版本从新到旧排序的原始条目；失败返回空列表。</summary>
    private static async Task<List<(string Version, long Build, bool HasInstaller, string Branch)>> TryGetForgeListAsync(
        string mcVersion, CancellationToken ct)
    {
        var raw = new List<(string Version, long Build, bool HasInstaller, string Branch)>();
        try
        {
            string json = await Http.GetStringAsync($"{MirrorBase}/forge/minecraft/{mcVersion}", ct);
            if (string.IsNullOrWhiteSpace(json)) return new();

            JArray arr = JArray.Parse(json);
            foreach (var item in arr)
            {
                string ver = item["version"]?.ToString().Trim() ?? "";
                if (string.IsNullOrEmpty(ver)) continue;

                // 有的老条目没有 files 信息 → 视为可能有 installer，不要直接丢
                bool hasInfo = item["files"] is JArray { Count: > 0 };
                bool hasInstaller = !hasInfo || ((JArray)item["files"]!).Any(f =>
                    string.Equals(f["category"]?.ToString(), "installer", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(f["format"]?.ToString(), "jar", StringComparison.OrdinalIgnoreCase));

                long build = 0;
                long.TryParse(item["build"]?.ToString(), out build);

                raw.Add((ver, build, hasInstaller, item["branch"]?.ToString().Trim() ?? ""));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            BclLogger.Warn($"Forge 版本列表获取失败（{mcVersion}）：{ex.Message}");
            return new();
        }

        // ★ 关键：源站返回【无序】（实测 1.20.1 首条是 47.0.1、末条是 47.4.24，
        //   而最新 47.4.26 在倒数第 3 位），必须自己排序，绝不能用 Last()。
        return raw
            .DistinctBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => ParseForgeVersion(x.Item1))
            .ThenBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>官方 promotions → (recommended, latest)；都失败返回空串对。</summary>
    private static async Task<(string Recommended, string Latest)> TryGetPromosAsync(
        string mcVersion, CancellationToken ct)
    {
        try
        {
            string json = await Http.GetStringAsync(PromotionsUrl, ct);
            JObject root = JObject.Parse(json);
            string rec = root["promos"]?[$"{mcVersion}-recommended"]?.ToString() ?? "";
            string lat = root["promos"]?[$"{mcVersion}-latest"]?.ToString() ?? "";
            if (!string.IsNullOrEmpty(rec) || !string.IsNullOrEmpty(lat)) return (rec, lat);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { BclLogger.Warn($"Forge promotions 获取失败：{ex.Message}"); }

        // 兜底：BMCLAPI /forge/promos（数组，name = "{mc}-recommended" / "{mc}-latest"）
        try
        {
            string json = await Http.GetStringAsync(MirrorPromosUrl, ct);
            JArray arr = JArray.Parse(json);
            string Find(string suffix)
            {
                var hit = arr.FirstOrDefault(x =>
                    string.Equals(x["name"]?.ToString(), $"{mcVersion}-{suffix}", StringComparison.OrdinalIgnoreCase));
                return hit?["build"]?["version"]?.ToString() ?? "";
            }
            return (Find("recommended"), Find("latest"));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { BclLogger.Warn($"BMCLAPI promos 获取失败：{ex.Message}"); }

        return ("", "");
    }

    // ==================== 下载 ====================

    private static async Task<(bool Ok, string Err)> DownloadInstallerAsync(
        IReadOnlyList<string> urls, string dest, IProgress<ForgeProgress>? progress,
        CancellationToken ct, TimeSpan timeout)
    {
        var failures = new StringBuilder();

        foreach (string url in urls)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                Report(progress, ForgeStage.DownloadingInstaller, "正在下载 Forge 安装器...", 6);

                using var resp = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (!resp.IsSuccessStatusCode)
                {
                    failures.AppendLine($"{url} → HTTP {(int)resp.StatusCode}");
                    continue;
                }

                long total = resp.Content.Headers.ContentLength ?? -1;
                await using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
                await using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None,
                                 131072, useAsync: true))
                {
                    var buf = new byte[131072];
                    long read = 0;
                    int lastPct = -1;
                    int n;
                    while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                    {
                        await fs.WriteAsync(buf.AsMemory(0, n), cts.Token);
                        read += n;
                        if (total <= 0) continue;

                        // 自动解压时 ContentLength 是压缩后的大小，可能算出 >100，故夹紧
                        int pct = (int)Math.Clamp(6 + 18.0 * read / total, 6, 22);
                        if (pct == lastPct) continue;
                        lastPct = pct;
                        Report(progress, ForgeStage.DownloadingInstaller,
                            $"正在下载 Forge 安装器 {read / 1048576.0:F1}/{total / 1048576.0:F1} MB", pct);
                    }
                }

                // jar 是 zip：校验魔数，避免把 404 页面 / JSON 错误体当安装器
                if (!LooksLikeZip(dest))
                {
                    failures.AppendLine($"{url} → 返回的不是有效的 jar 文件");
                    TryDelete(dest);
                    continue;
                }

                Report(progress, ForgeStage.DownloadingInstaller, "Forge 安装器下载完成", 24);
                return (true, "");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDelete(dest);
                throw;
            }
            catch (Exception ex)
            {
                failures.AppendLine($"{url} → {ex.Message}");
                TryDelete(dest);
            }
        }

        return (false, "无法下载 Forge 安装器，请检查网络。\n" + failures.ToString().Trim());
    }

    private static bool LooksLikeZip(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 1024) return false;
            Span<byte> head = stackalloc byte[4];
            return fs.Read(head) >= 2 && head[0] == 0x50 && head[1] == 0x4B; // 'P''K'
        }
        catch { return false; }
    }

    // ==================== 预置依赖库 ====================

    /// <summary>安装器 jar 内清单里的一个可下载文件。</summary>
    private sealed record ManifestFile(string Path, string Sha1, string Url);

    /// <summary>
    /// 从安装器 jar 内的 install_profile.json + version.json 读出完整依赖清单，
    /// 缺的按 sha1 从快速源（BMCLAPI 镜像 / 官方 maven）预置到 {gameRoot}/libraries。
    ///
    /// 为什么必须这么做（2026-10-05 实测）：安装器自己去拉这些库时，大量条目指向
    /// maven.creeperhost.net，反复抛 java.net.SocketTimeoutException: Read timed out，
    /// 150 秒只下完 38/65 个，15 分钟超时都装不完；而官方 maven 实测 2.34 MB/s。
    /// 预置后安装器发现文件已存在且 sha1 校验通过就会跳过。
    /// 单个失败不致命——安装器仍会自己补齐，只记日志。
    /// </summary>
    /// <returns>清单里的文件总数（供安装阶段估算进度用）。</returns>
    private static async Task<int> PreseedLibrariesAsync(
        string installerJar, string gameRoot,
        IProgress<ForgeProgress>? progress, CancellationToken ct)
    {
        List<ManifestFile> files;
        try { files = ReadManifestFiles(installerJar); }
        catch (Exception ex)
        {
            BclLogger.Warn($"Forge 预置依赖：读取安装器清单失败 {ex.Message}");
            return 0;
        }
        if (files.Count == 0) return 0;

        string libRoot = Path.Combine(gameRoot, "libraries");

        var todo = new List<ManifestFile>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            string dest = Path.Combine(libRoot, f.Path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(dest) && await Sha1MatchesAsync(dest, f.Sha1, ct))
                continue;
            todo.Add(f);
        }

        if (todo.Count == 0)
        {
            Report(progress, ForgeStage.PreparingLibraries, $"依赖库已就绪（{files.Count} 个）", 55);
            BclLogger.Log($"Forge 预置依赖：{files.Count} 个均已存在，跳过下载");
            return files.Count;
        }

        BclLogger.Log($"Forge 预置依赖：清单 {files.Count} 个，缺 {todo.Count} 个，开始从镜像下载");

        int done = 0, failed = 0;
        int total = todo.Count;
        using var gate = new SemaphoreSlim(8);

        async Task One(ManifestFile f)
        {
            await gate.WaitAsync(ct);
            try
            {
                string dest = Path.Combine(libRoot, f.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!await DownloadFileAnySourceAsync(BuildLibSources(f), dest, f.Sha1, ct))
                {
                    Interlocked.Increment(ref failed);
                    BclLogger.Warn($"Forge 预置依赖：所有源都失败 {f.Path}");
                }

                int cur = Interlocked.Increment(ref done);
                if (cur % 3 == 0 || cur == total)
                    Report(progress, ForgeStage.PreparingLibraries,
                        $"正在预置依赖库 {cur}/{total}", 25 + 30.0 * cur / total);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref failed);
                BclLogger.Warn($"Forge 预置依赖：{f.Path} 异常 {ex.Message}");
            }
            finally { gate.Release(); }
        }

        await Task.WhenAll(todo.Select(One));

        Report(progress, ForgeStage.PreparingLibraries,
            failed == 0
                ? $"依赖库预置完成（{total} 个）"
                : $"依赖库预置完成（{total - failed}/{total}，其余交给安装器）",
            55);

        if (failed > 0)
            BclLogger.Warn($"Forge 预置依赖：{failed}/{total} 个失败，将由安装器自行下载");

        return files.Count;
    }

    /// <summary>读安装器 jar 内 install_profile.json / version.json 的文件清单（去重）。</summary>
    private static List<ManifestFile> ReadManifestFiles(string installerJar)
    {
        var result = new List<ManifestFile>();
        using var zip = ZipFile.OpenRead(installerJar);

        foreach (string name in new[] { "install_profile.json", "version.json" })
        {
            var entry = zip.GetEntry(name);
            if (entry is null) continue;

            using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
            string text = sr.ReadToEnd();
            if (string.IsNullOrWhiteSpace(text)) continue;

            var root = JObject.Parse(text);
            CollectManifestFiles(root["libraries"] as JArray, result);
        }

        return result
            .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static void CollectManifestFiles(JArray? libs, List<ManifestFile> into)
    {
        if (libs is null) return;

        foreach (var lib in libs)
        {
            var art = lib["downloads"]?["artifact"];
            if (art?["path"] is not null)
                into.Add(new ManifestFile(
                    art["path"]!.ToString(),
                    art["sha1"]?.ToString() ?? "",
                    art["url"]?.ToString() ?? ""));

            // natives 等 classifier 文件
            if (lib["downloads"]?["classifiers"] is JObject cls)
            {
                foreach (var prop in cls.Properties())
                {
                    if (prop.Value?["path"] is null) continue;
                    into.Add(new ManifestFile(
                        prop.Value["path"]!.ToString(),
                        prop.Value["sha1"]?.ToString() ?? "",
                        prop.Value["url"]?.ToString() ?? ""));
                }
            }
        }
    }

    /// <summary>
    /// 依赖库下载源，按速度优先排序（2026-10-05 实测均可用）：
    ///   1) 已知慢源先换掉 —— maven.creeperhost.net 上的文件官方 maven 同样有
    ///   2) BMCLAPI 镜像 —— 文档 /maven、/libraries 映射
    ///   3) 清单里的原始 url
    ///   4) 官方 / BMCLAPI maven 兜底
    /// </summary>
    private static IReadOnlyList<string> BuildLibSources(ManifestFile f)
    {
        var list = new List<string>(4);
        void Add(string? u)
        {
            if (string.IsNullOrWhiteSpace(u)) return;
            string s = u!.Trim();
            if (!list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
        }

        string url = f.Url;
        string rest = "";
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            try { rest = new Uri(url).AbsolutePath.TrimStart('/'); }
            catch { rest = ""; }
        }

        bool http = !string.IsNullOrEmpty(rest);
        if (http && url.Contains("maven.creeperhost.net", StringComparison.OrdinalIgnoreCase))
            Add($"{OfficialMaven}/{rest}");
        if (http && url.Contains("libraries.minecraft.net", StringComparison.OrdinalIgnoreCase))
            Add($"{MirrorBase}/libraries/{rest}");
        if (http && url.Contains("maven.minecraftforge.net", StringComparison.OrdinalIgnoreCase))
            Add($"{MirrorBase}/maven/{rest}");

        Add(url);
        Add($"{OfficialMaven}/{f.Path}");
        Add($"{MirrorBase}/maven/{f.Path}");

        return list;
    }

    /// <summary>按候选源顺序下载并用 sha1 校验；全部失败返回 false（不抛异常）。</summary>
    private static async Task<bool> DownloadFileAnySourceAsync(
        IReadOnlyList<string> sources, string dest, string sha1, CancellationToken ct)
    {
        string? dir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        foreach (string url in sources)
        {
            ct.ThrowIfCancellationRequested();

            // 单源 60 秒上限：creeperhost 这类源会 Read timed out 挂住
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(60));

            string tmp = $"{dest}.{Guid.NewGuid():N}.tmp";
            try
            {
                using var resp = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (!resp.IsSuccessStatusCode) continue;

                await using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
                await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
                                 131072, useAsync: true))
                {
                    var buf = new byte[131072];
                    int n;
                    while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
                        await fs.WriteAsync(buf.AsMemory(0, n), cts.Token);
                }

                if (!await Sha1MatchesAsync(tmp, sha1, ct))
                {
                    BclLogger.Warn($"Forge 预置依赖：sha1 不符，换下一个源 {url}");
                    TryDelete(tmp);
                    continue;
                }

                File.Move(tmp, dest, overwrite: true);
                return true;
            }
            catch (OperationCanceledException)
            {
                TryDelete(tmp);
                if (ct.IsCancellationRequested) throw;      // 外层取消
                // 否则是本源超时 → 继续试下一个源
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                BclLogger.Warn($"Forge 预置依赖：{url} 失败 {ex.Message}");
            }
        }

        return false;
    }

    private static async Task<bool> Sha1MatchesAsync(string path, string expected, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expected)) return true;   // 清单没给 sha1 → 无法校验，按通过处理
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var sha = SHA1.Create();
            byte[] hash = await sha.ComputeHashAsync(fs, ct);
            return Convert.ToHexString(hash)
                .Equals(expected!.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    // ==================== 运行安装器 ====================

    private readonly record struct RunOutcome(bool Ok, string Error, string Tail);

    private static async Task<RunOutcome> RunInstallerAsync(
        string java, string installerPath, string gameRoot,
        IProgress<ForgeProgress>? progress, CancellationToken ct, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = java,
            WorkingDirectory = gameRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        psi.ArgumentList.Add("-Djava.awt.headless=true");
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installerPath);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(gameRoot);

        // 旧版安装器（1.12 及更早）在未显式传路径时会回落到 %APPDATA%\.minecraft，
        // 与下载页保持一致地把它们指向 BCL 的游戏根目录，避免装到别人家去。
        if (OperatingSystem.IsWindows())
        {
            try
            {
                string parent = Directory.GetParent(gameRoot)?.FullName ?? gameRoot;
                psi.Environment["APPDATA"] = parent;
                psi.Environment["USERPROFILE"] = parent;
                psi.Environment["HOME"] = parent;
            }
            catch { }
        }

        Report(progress, ForgeStage.Installing,
            "正在安装 Forge...（首次安装需下载依赖，请耐心等待）", 50);
        BclLogger.Log($"Forge 安装命令：{psi.FileName} {string.Join(" ", psi.ArgumentList)}");

        Process? proc;
        try { proc = Process.Start(psi); }
        catch (Exception ex) { return new RunOutcome(false, $"安装器启动失败：{ex.Message}", ""); }
        if (proc is null) return new RunOutcome(false, "安装器启动失败。", "");

        using (proc)
        {
            var tail = new Queue<string>();
            void Push(string? line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                lock (tail)
                {
                    tail.Enqueue(line.Trim());
                    while (tail.Count > 40) tail.Dequeue();
                }
            }

            proc.OutputDataReceived += (_, e) => Push(e.Data);
            proc.ErrorDataReceived += (_, e) => Push(e.Data);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout);

            try
            {
                await proc.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }

                string killedTail = JoinTail(tail);
                if (ct.IsCancellationRequested)
                    return new RunOutcome(false, "已取消 Forge 安装。", killedTail);
                return new RunOutcome(false,
                    $"Forge 安装超时（{(int)timeout.TotalMinutes} 分钟），已强制结束。\n" +
                    "可能原因：网络慢，或安装器需要下载大量依赖。", killedTail);
            }

            // 让异步输出读到 EOF 再收尾
            try { proc.WaitForExit(); } catch { }

            string tailText = JoinTail(tail);

            if (proc.ExitCode != 0)
            {
                // 安装器输出前段是 JVM/Host 诊断，真正的报错在末尾 → 截尾部
                BclLogger.Error($"Forge 安装器退出码 {proc.ExitCode}\n{tailText}");
                return new RunOutcome(false, $"Forge 安装器返回错误代码 {proc.ExitCode}", tailText);
            }

            return new RunOutcome(true, "", tailText);
        }
    }

    private static string JoinTail(Queue<string> tail)
    {
        lock (tail)
        {
            if (tail.Count == 0) return "";
            string text = string.Join(Environment.NewLine, tail);
            return text.Length > 800 ? "...\n" + text[^800..] : text;
        }
    }

    // ==================== 产物定位 ====================

    private static HashSet<string> SnapshotVersions(string versionsDir)
    {
        try
        {
            return Directory.Exists(versionsDir)
                ? new HashSet<string>(Directory.GetDirectories(versionsDir), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 定位安装器新生成的版本目录：优先「安装前不存在 + 名字含 mc 版本 + 含 forge」，
    /// 再退到只含 forge 的新增目录（安装器新建了原版目录时不至于挑错），
    /// 最后退到已存在的同名目录（重复安装的场景）。
    /// </summary>
    private static string? LocateVersionDir(string versionsDir, HashSet<string> before,
        string mcVersion, string keyword)
    {
        if (!Directory.Exists(versionsDir)) return null;

        string[] dirs;
        try { dirs = Directory.GetDirectories(versionsDir); }
        catch { return null; }

        string vanillaDir = Path.Combine(versionsDir, mcVersion);

        string? Pick(Func<string, bool> predicate) => dirs.FirstOrDefault(d =>
            !string.Equals(d, vanillaDir, StringComparison.OrdinalIgnoreCase) && predicate(d));

        bool Has(string d, string part) =>
            Path.GetFileName(d).Contains(part, StringComparison.OrdinalIgnoreCase);

        var added = dirs.Where(d => !before.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();

        string? pick =
            added.FirstOrDefault(d => Has(d, keyword) && Has(d, mcVersion))
            ?? added.FirstOrDefault(d => Has(d, keyword))
            ?? added.FirstOrDefault(d => Has(d, mcVersion) && !string.Equals(d, vanillaDir, StringComparison.OrdinalIgnoreCase))
            ?? Pick(d => Has(d, keyword) && Has(d, mcVersion));

        if (pick != null) BclLogger.Log($"Forge 安装产物：{pick}");
        return pick;
    }

    // ==================== 辅助 ====================

    /// <summary>
    /// 确保目标目录里存在 launcher_profiles.json。
    /// Forge 安装器缺该文件时直接报
    /// "There is no minecraft launcher profile ... you need to run the launcher first!"
    /// 并以退出码 1 结束（BCL 自研启动器从不生成该文件）。
    /// 实测该最小结构可被安装器接受并成功 "Injecting profile"。
    /// </summary>
    private static void EnsureLauncherProfiles(string gameRoot)
    {
        try
        {
            string path = Path.Combine(gameRoot, "launcher_profiles.json");
            if (File.Exists(path)) return;

            File.WriteAllText(path,
                "{\n" +
                "  \"profiles\": {},\n" +
                "  \"settings\": {},\n" +
                "  \"version\": 3\n" +
                "}");
            BclLogger.Log($"Forge 安装：已补建 {path}");
        }
        catch (Exception ex)
        {
            BclLogger.Warn($"Forge 安装：补建 launcher_profiles.json 失败 {ex.Message}");
        }
    }

    /// <summary>去掉实例后缀，只留 MC 版本："1.20.1-forge-47.4.10" → "1.20.1"。</summary>
    private static string CleanMcVersion(string? versionId)
    {
        if (string.IsNullOrWhiteSpace(versionId)) return "";
        string v = versionId.Trim();

        foreach (string tag in new[] { "-forge", "-neoforge", "-fabric", "-quilt", "-optifine" })
        {
            int i = v.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
            if (i > 0) return v[..i];
        }
        return v;
    }

    /// <summary>解析 Forge 版本号用于排序（容忍 "47.4.26-beta"、"47" 等写法）。</summary>
    private static Version ParseForgeVersion(string? text)
    {
        var m = Regex.Match(text ?? "", @"\d+(?:\.\d+)*");
        if (!m.Success) return new Version(0, 0);
        string s = m.Value;
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out var v) ? v : new Version(0, 0);
    }

    private static void Report(IProgress<ForgeProgress>? progress, ForgeStage stage, string message, double percent)
        => progress?.Report(new ForgeProgress(stage, message, percent));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    /// <summary>PATH / JAVA_HOME / 常见安装目录里挑一个符合该 MC 版本要求的 Java。</summary>
    private static string ResolveJava(string mcVersion)
    {
        var candidates = new List<string>();

        string? javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome))
        {
            string exe = Path.Combine(javaHome, "bin", "java.exe");
            if (File.Exists(exe)) candidates.Add(exe);
            else candidates.Add(javaHome);
        }

        foreach (string p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                string full = Path.Combine(p.Trim(), "java.exe");
                if (File.Exists(full) && !candidates.Contains(full, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(full);
            }
            catch { }
        }

        candidates.AddRange(JavaScanner.Scan(JavaScanner.DetectCommonCandidates()).Select(i => i.Path));

        JavaInfo? best = JavaSelector.SelectBest(mcVersion,
            candidates.Select(JavaScanner.Probe).Where(i => i != null).ToList());

        return best?.Path ?? candidates.FirstOrDefault(File.Exists) ?? "";
    }
}
