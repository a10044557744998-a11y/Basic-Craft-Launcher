using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace BclLauncher_Core;

/// <summary>
/// 外置登录认证组件（-javaagent）。
///
/// 统一通行证（Nide8）与外置登录（Yggdrasil）拿到的 access_token 必须由
/// agent 注入到 JVM，游戏进程才能用它向认证服务器校验 —— 缺了它，
/// 账户能登录启动器但游戏内联机/正版验证会失败。
///
/// 依赖源（2026-10 实测可用）：
///   Nide8      https://login.mc-user.com:233/index/jar                 → 200 application/java-archive 183807 B
///   authlib    https://authlib-injector.yushi.moe/artifact/latest.json  → download_url + sha256
/// </summary>
public static class AuthAgent
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private const string Nide8JarUrl = "https://login.mc-user.com:233/index/jar";
    private const string AuthlibMetaUrl = "https://authlib-injector.yushi.moe/artifact/latest.json";

    /// <summary>agent 存放目录：%APPDATA%\BasicCraftLauncher\agent\</summary>
    private static string AgentDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BasicCraftLauncher", "agent");

    /// <summary>
    /// 构造 -javaagent 参数。
    /// 非 Nide8 / Yggdrasil 账户（或信息不全）返回空字符串，调用方直接忽略即可。
    /// </summary>
    public static async Task<string> BuildAsync(LaunchOptions options, IProgress<string>? progress = null)
    {
        var acc = options?.Account;
        if (acc == null) return "";

        string type = (acc.Type ?? "").ToLowerInvariant();

        if (type == "nide8")
        {
            if (string.IsNullOrWhiteSpace(acc.UserServerId))
                throw new InvalidOperationException("统一通行证账户缺少服务端 ID（UserServerId），无法启动。");

            string jar = await EnsureNide8JarAsync(options, progress);
            // 不手动加引号：ArgumentList 负责整体转义，自己包引号反而会被二次转义
            return $"-javaagent:{jar}={acc.UserServerId}";
        }

        if (type == "yggdrasil")
        {
            if (string.IsNullOrWhiteSpace(acc.AuthUrl))
                throw new InvalidOperationException("外置登录账户缺少认证服务器地址（AuthUrl），无法启动。");

            string jar = await EnsureAuthlibJarAsync(progress);
            return $"-javaagent:{jar}={acc.AuthUrl}";
        }

        return "";
    }

    // =====================================================
    // ================== Nide8 jar ========================
    // =====================================================
    private static async Task<string> EnsureNide8JarAsync(LaunchOptions options, IProgress<string>? progress)
    {
        // 用户在设置里手动指定了 jar 路径 → 直接用（StarLight 的 Nide8authPath 同款语义）
        string custom = options.Nide8AuthPath ?? "";
        if (!string.IsNullOrWhiteSpace(custom))
        {
            if (File.Exists(custom)) return custom;
            throw new FileNotFoundException($"配置的统一通行证认证 jar 不存在：{custom}");
        }

        string jar = Path.Combine(AgentDir, "nide8auth.jar");
        if (IsSane(jar)) return jar;

        progress?.Report("正在下载统一通行证认证组件...");
        await DownloadAsync(Nide8JarUrl, jar);
        return jar;
    }

    // =====================================================
    // ================== authlib-injector =================
    // =====================================================
    private static async Task<string> EnsureAuthlibJarAsync(IProgress<string>? progress)
    {
        string jar = Path.Combine(AgentDir, "authlib-injector.jar");
        if (IsSane(jar)) return jar;

        progress?.Report("正在下载 authlib-injector...");

        // 拿最新版本的下载地址（带 sha256，可校验）
        string metaJson = await Http.GetStringAsync(AuthlibMetaUrl);
        using var doc = JsonDocument.Parse(metaJson);

        string url = doc.RootElement.TryGetProperty("download_url", out var u) ? u.GetString() ?? "" : "";
        string sha = doc.RootElement.TryGetProperty("checksums", out var ck) &&
                     ck.TryGetProperty("sha256", out var sh)
            ? sh.GetString() ?? "" : "";

        if (string.IsNullOrEmpty(url))
            throw new InvalidOperationException("获取 authlib-injector 下载地址失败。");

        await DownloadAsync(url, jar, sha);
        return jar;
    }

    // =====================================================
    // ================== 工具 =============================
    // =====================================================

    /// <summary>文件存在且体积合理（挡住 0 字节 / 下载一半的残件）。</summary>
    private static bool IsSane(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length > 10 * 1024;
        }
        catch { return false; }
    }

    private static async Task DownloadAsync(string url, string dest, string? expectSha256 = null)
    {
        Directory.CreateDirectory(AgentDir);

        string tmp = dest + ".tmp";
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"下载认证组件失败：HTTP {(int)resp.StatusCode} ({url})");

            await using var src = await resp.Content.ReadAsStreamAsync();
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
                await src.CopyToAsync(fs, 131072);

            // 校验和（authlib-injector 提供 sha256，Nide8 不提供则跳过）
            if (!string.IsNullOrEmpty(expectSha256))
            {
                using var sha = System.Security.Cryptography.SHA256.Create();
                await using var fs = File.OpenRead(tmp);
                string actual = Convert.ToHexString(await sha.ComputeHashAsync(fs)).ToLowerInvariant();
                if (!string.Equals(actual, expectSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"认证组件校验失败（sha256 不匹配），已中止：{url}");
            }

            if (File.Exists(dest)) File.Delete(dest);
            File.Move(tmp, dest);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }
}
