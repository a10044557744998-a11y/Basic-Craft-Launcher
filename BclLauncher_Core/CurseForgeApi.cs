using System.Net.Http;
using System.Text;
using Newtonsoft.Json.Linq;

namespace BclLauncher_Core;

/// <summary>
/// CurseForge API 封装。
/// 走免费镜像 mod.mcimirror.top（与 PCL CE 同源），无需 x-api-key；
/// 路径结构与官方 https://api.curseforge.com/v1 完全一致。
/// 实测可用端点：
///   GET /mods/search?gameId=432&amp;classId=&amp;sortField=6&amp;sortOrder=desc&amp;searchFilter=&amp;gameVersion=&amp;modLoaderType=
///   GET /mods/{id}                    工程信息（summary/logo/latestFilesIndexes）
///   GET /mods/{id}/files?gameVersion=&amp;pageSize=   某游戏版本下的文件列表
/// </summary>
public static class CurseForgeApi
{
    /// <summary>镜像基础地址（官方地址必须带 API Key，镜像不需要）。</summary>
    public const string BaseUrl = "https://mod.mcimirror.top/curseforge/v1";

    /// <summary>Minecraft 在 CurseForge 的 gameId。</summary>
    private const int GameId = 432;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // 镜像/CDN 对无 UA 的请求可能拒绝，带上应用标识
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BasicCraftLauncher/1.0");
        return client;
    }

    #region URL 构造

    /// <summary>资源分类 → CurseForge classId。</summary>
    public static int ClassIdFor(string projectType) => projectType switch
    {
        "modpack" => 4471,
        "resourcepack" => 12,
        "datapack" => 6945,
        "shader" => 6552,
        "world" => 17,
        _ => 6, // mod
    };

    /// <summary>加载器名 → CurseForge modLoaderType（1=Forge 4=Fabric 5=Quilt 6=NeoForge）。</summary>
    public static int? LoaderIdFor(string loader) => loader.Trim().ToLowerInvariant() switch
    {
        "forge" => 1,
        "fabric" => 4,
        "quilt" => 5,
        "neoforge" => 6,
        _ => null
    };

    /// <summary>
    /// 构造搜索地址。空参数不附加对应筛选。
    /// 恒按下载量倒序（sortField=6）：热门列表语义正确，关键词搜索结果也比官方默认排序稳定。
    /// </summary>
    public static string BuildSearchUrl(string projectType, string keyword, string gameVersion, string loader, int pageSize = 50)
    {
        var sb = new StringBuilder();
        sb.Append(BaseUrl)
          .Append("/mods/search?gameId=").Append(GameId)
          .Append("&classId=").Append(ClassIdFor(projectType))
          .Append("&pageSize=").Append(pageSize)
          .Append("&sortField=6&sortOrder=desc");

        if (!string.IsNullOrWhiteSpace(keyword))
            sb.Append("&searchFilter=").Append(Uri.EscapeDataString(keyword));
        if (!string.IsNullOrWhiteSpace(gameVersion))
            sb.Append("&gameVersion=").Append(Uri.EscapeDataString(gameVersion));

        int? loaderId = string.IsNullOrWhiteSpace(loader) ? null : LoaderIdFor(loader);
        if (loaderId.HasValue)
            sb.Append("&modLoaderType=").Append(loaderId.Value);

        return sb.ToString();
    }

    /// <summary>工程信息地址。</summary>
    public static string ProjectUrl(string projectId) => $"{BaseUrl}/mods/{projectId}";

    /// <summary>某工程、某游戏版本的文件列表地址（按日期倒序）。</summary>
    public static string FilesUrl(string projectId, string gameVersion, int pageSize = 100)
    {
        var sb = new StringBuilder();
        sb.Append(BaseUrl).Append("/mods/").Append(projectId).Append("/files")
          .Append("?pageSize=").Append(pageSize)
          .Append("&sortField=1&sortOrder=desc");
        if (!string.IsNullOrWhiteSpace(gameVersion))
            sb.Append("&gameVersion=").Append(Uri.EscapeDataString(gameVersion));
        return sb.ToString();
    }

    /// <summary>
    /// 依赖关系列表地址。
    /// 官方与镜像同结构：data[] = { modId, relationType, fileId }。
    /// relationType：1=EmbeddedLibrary 2=OptionalDependency 3=RequiredDependency 4=Tool 5=Include
    ///               6=IncludeFile（其中 3 才是真正的「前置」）
    /// </summary>
    public static string RelationshipsUrl(string projectId) => $"{BaseUrl}/mods/{projectId}/relationships";

    #endregion

    #region 请求

    /// <summary>
    /// GET JSON：单次 20 秒快速失败 + 最多 3 次重试（与 DownloadPage.GetModrinthAsync 同策略）。
    ///
    /// ★ 20s 而非 12s：CF 热门响应体约 1.28MB（每个工程都内嵌 latestFiles 数组），
    ///   与 Modrinth（约 88KB）并行拉取时互相挤占带宽，实测并行总耗时可超 40 秒 ——
    ///   旧的 12s 会让两源双双超时，表现为"全部来源加载不出热门资源，单个来源却正常"。
    /// </summary>
    public static async Task<string> GetStringAsync(string url, int retries = 3)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                return await Http.GetStringAsync(url, cts.Token);
            }
            catch (Exception ex) when (i < retries - 1 && IsTransient(ex))
            {
                BclLogger.Log($"CurseForge：请求失败，{800 * (i + 1)}ms 后第 {i + 2}/{retries} 次重试（{ex.Message}）");
                await Task.Delay(800 * (i + 1));
            }
        }
    }

    /// <summary>是否为可重试的瞬时错误（超时/连接失败）。</summary>
    private static bool IsTransient(Exception ex) =>
        ex is TaskCanceledException or OperationCanceledException or HttpRequestException;

    #endregion

    #region 下载地址修正

    /// <summary>
    /// 修正 CurseForge 返回的异常下载地址（沿用 PCL 的 HandleCurseForgeDownloadUrls）：
    /// overwolf.wtf / media. / mediafilez. 域名统一改回 edge.forgecdn.net。
    /// edge 域名公开可访问（302 跳 mediafilez），无需 API Key。
    /// </summary>
    public static string FixDownloadUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        return url.Replace("-service.overwolf.wtf", ".forgecdn.net")
                  .Replace("://media.", "://edge.")
                  .Replace("://mediafilez.", "://edge.");
    }

    #endregion

    #region 解析辅助

    /// <summary>是否为 MC 版本号样式（排除 Client/Server/Forge/Fabric 等标签）。</summary>
    public static bool LooksLikeGameVersion(string value) =>
        !string.IsNullOrWhiteSpace(value) && char.IsDigit(value[0]);

    /// <summary>
    /// 游戏版本倒序比较：能解析成 Version 的排前面且按版本号降序，
    /// 解析不了的（24w14a 等快照）排后面按字符串降序。
    /// 比纯字符串排序正确（字符串会把 1.9 排在 1.21 前面）。
    /// </summary>
    public static IOrderedEnumerable<string> OrderGameVersionsDescending(IEnumerable<string> versions)
    {
        static Version? Parse(string v)
        {
            int cut = v.IndexOfAny(['-', '+', '_', ' ']);
            if (cut > 0) v = v[..cut];
            return Version.TryParse(v, out var ver) ? ver : null;
        }

        return versions
            .OrderByDescending(v => Parse(v) != null ? 1 : 0)
            .ThenByDescending(v => Parse(v) ?? new Version(0, 0))
            .ThenByDescending(v => v, StringComparer.Ordinal);
    }


    #endregion
}
