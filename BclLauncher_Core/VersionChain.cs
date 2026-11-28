using System.IO;
using Newtonsoft.Json.Linq;

namespace BclLauncher_Core;

/// <summary>解析后的版本信息（继承链合并完成）。</summary>
public sealed class ResolvedVersion
{
    public string Id { get; set; } = "";
    public string MainClass { get; set; } = "";
    /// <summary>资产索引 id（assets index）。</summary>
    public string AssetIndexId { get; set; } = "";
    /// <summary>资产索引下载地址（来自链底原版 json）。</summary>
    public string AssetIndexUrl { get; set; } = "";
    /// <summary>资产总大小（原版 json assetIndex.size）。</summary>
    public long AssetIndexSize { get; set; }
    /// <summary>客户端 jar 下载地址 + 大小。</summary>
    public string ClientJarUrl { get; set; } = "";
    public long ClientJarSize { get; set; }
    /// <summary>客户端 jar 的 SHA1（原版 json downloads.client.sha1），用于下载后校验。</summary>
    public string ClientJarSha1 { get; set; } = "";
    /// <summary>资产索引的 SHA1（原版 json assetIndex.sha1）。</summary>
    public string AssetIndexSha1 { get; set; } = "";
    public string ClientJarPath { get; set; } = "";
    /// <summary>libraries：链上合并、按 OS rules 过滤后保留的库（子优先）。</summary>
    public List<JObject> Libraries { get; } = new();
    /// <summary>顶层 json 的 jvm/game 参数。</summary>
    public JToken? ArgumentsJvm { get; set; }
    public JToken? ArgumentsGame { get; set; }
    /// <summary>链上所有层的 jvm 参数（顶层在前，父级在后）——现代格式合并用。</summary>
    public List<JToken> JvmArgsAll { get; } = new();
    /// <summary>链上所有层的 game 参数。</summary>
    public List<JToken> GameArgsAll { get; } = new();
    /// <summary>1.12- 老格式参数（minecraftArguments 整串），新格式为空。</summary>
    public string MinecraftArguments { get; set; } = "";
    /// <summary>原始顶层 json（Forge 用它读 --fml.mcpVersion 等）。</summary>
    public JObject TopJson { get; set; } = new();
}

/// <summary>
/// 版本继承链解析：从 versions/{v}/{v}.json 沿 inheritsFrom 向下到原版，
/// 合并 libraries（子优先、去重）、取顶层 mainClass、取链底的 assets/jar 信息。
/// </summary>
public static class VersionChain
{
    private static string OsName() =>
        OperatingSystem.IsWindows() ? "windows"
            : OperatingSystem.IsMacOS() ? "osx" : "linux";

    /// <summary>解析（要求 version.json 已存在；下载由 CoreFileChecker 负责）。</summary>
    public static ResolvedVersion Resolve(string gameRoot, string version)
    {
        var resolved = new ResolvedVersion { Id = version };

        var chain = new List<JObject>();
        string? current = version;
        var guard = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (!string.IsNullOrEmpty(current))
        {
            if (!guard.Add(current))
                throw new Exception($"检测到循环继承：{current}");

            string jsonPath = Path.Combine(gameRoot, "versions", current, $"{current}.json");
            if (!File.Exists(jsonPath))
                throw new Exception($"缺少版本文件：{jsonPath}");

            var json = JObject.Parse(File.ReadAllText(jsonPath));
            chain.Add(json);

            string? parent = json["inheritsFrom"]?.ToString();
            current = string.IsNullOrWhiteSpace(parent) ? null : parent;
        }

        string osName = OsName();
        var seenLibs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // libraries：先子后父，按 jar 路径去重
        foreach (var json in chain)
        {
            if (json["libraries"] is not JArray arr) continue;

            foreach (var lib in arr.OfType<JObject>())
            {
                if (!IsAllowed(lib, osName)) continue;

                string path = lib["downloads"]?["artifact"]?["path"]?.ToString()
                              ?? DerivePathFromName(lib["name"]?.ToString());
                if (string.IsNullOrEmpty(path) || !seenLibs.Add(path.ToLowerInvariant()))
                    continue;

                resolved.Libraries.Add(lib);
            }
        }

        // 顶层 = mainClass / arguments
        var top = chain[0];
        resolved.TopJson = top;
        resolved.MainClass = top["mainClass"]?.ToString() ?? "net.minecraft.client.main.Main";

        if (top["arguments"]?["jvm"] != null)
            resolved.ArgumentsJvm = top["arguments"]!["jvm"];
        if (top["arguments"]?["game"] != null)
            resolved.ArgumentsGame = top["arguments"]!["game"];
        // 1.12- 老格式：单字符串 minecraftArguments（构建参数时整段按空格拆）
        resolved.MinecraftArguments = top["minecraftArguments"]?.ToString() ?? "";

        // 链上所有层的 jvm/game 参数（顶层在前）：Forge 的 bootstraplauncher 参数也在顶层
        foreach (var json in chain)
        {
            if (json["arguments"]?["jvm"] is JArray jvmArr)
                resolved.JvmArgsAll.AddRange(jvmArr.OfType<JToken>());
            if (json["arguments"]?["game"] is JArray gameArr)
                resolved.GameArgsAll.AddRange(gameArr.OfType<JToken>());
        }

        // 链底原版 = assets / client jar
        var baseJson = chain[^1];
        resolved.AssetIndexId = baseJson["assetIndex"]?["id"]?.ToString() ?? version;
        resolved.AssetIndexUrl = baseJson["assetIndex"]?["url"]?.ToString() ?? "";
        resolved.AssetIndexSize = baseJson["assetIndex"]?["size"]?.ToObject<long?>() ?? 0;
        resolved.AssetIndexSha1 = baseJson["assetIndex"]?["sha1"]?.ToString() ?? "";
        resolved.ClientJarUrl = baseJson["downloads"]?["client"]?["url"]?.ToString() ?? "";
        resolved.ClientJarSize = baseJson["downloads"]?["client"]?["size"]?.ToObject<long?>() ?? 0;
        resolved.ClientJarSha1 = baseJson["downloads"]?["client"]?["sha1"]?.ToString() ?? "";
        resolved.ClientJarPath = Path.Combine(gameRoot, "versions", version, $"{version}.jar");

        return resolved;
    }

    private static bool IsAllowed(JObject lib, string osName)
    {
        // 没有 rules = 该库无条件启用（Mojang 语义）
        if (lib["rules"] is not JArray rules) return true;

        // ★ 有 rules 时默认不放行，且**最后一条命中的规则生效**（Mojang 原版就是按顺序覆盖）。
        //   旧版此处 allowed 默认 true 且首条命中就 break，实测在 Windows 上会多算进
        //   Mac/Linux 专用库（如 java-objc-bridge），既白下几十兆又可能撞整合包。
        //   与 DownloadPage 里的下载侧判定保持同一套语义（两边不一致时下载与启动会打架）。
        bool allowed = false;
        foreach (var rule in rules)
        {
            string action = rule["action"]?.ToString() ?? "";
            string? ruleOs = rule["os"]?["name"]?.ToString();
            if (ruleOs != null && ruleOs != osName) continue;
            allowed = action == "allow";
        }
        return allowed;
    }

    private static string DerivePathFromName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";

        var parts = name.Split(':');
        if (parts.Length < 3) return "";

        string grp = parts[0].Replace('.', '/');
        string art = parts[1];
        string ver = parts[2];
        string cls = parts.Length >= 4 ? "-" + parts[3] : "";

        return $"{grp}/{art}/{ver}/{art}-{ver}{cls}.jar";
    }
}
