using System.Net.Http;
using System.Text.Json;

namespace BclLauncher_Core
{
    /// <summary>
    /// GitHub Release 更新检查（纯逻辑，不含任何 UI）。
    ///
    /// 原先只有 MorePage 的「检查更新」按钮会走这段逻辑，现在启动时的自动更新也要用它，
    /// 所以抽出来共用 —— 否则两份解析代码迟早会漂移（比如换 release 源时只改了一处）。
    /// </summary>
    public static class UpdateChecker
    {
        // ★ 用改名后的正式仓库名。之前写的旧名 -BCL- 能工作全靠 GitHub 的改名重定向，
        //   一旦重定向失效（仓库再改名/转移/新建同名仓库），更新检查与下载会全线断掉。
        public const string Repo = "a10044557744998-a11y/Basic-Craft-Launcher";

        private static readonly HttpClient Http = CreateHttp();

        private static HttpClient CreateHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("BCL-Launcher");
            return c;
        }

        /// <summary>一次远程版本检查的结果。</summary>
        public sealed class UpdateInfo
        {
            /// <summary>原始 tag，如 "v1.1.0"。</summary>
            public string Tag { get; set; } = "";
            /// <summary>去掉前缀的版本号，如 "1.1.0"。</summary>
            public string Version { get; set; } = "";
            /// <summary>自动更新用的 zip 下载地址（可能为空 = 该版本只提供手动下载）。</summary>
            public string? ZipUrl { get; set; }
            /// <summary>
            /// GitHub 给该资产算好的 SHA256（形如 "sha256:abc…" 去掉前缀后的值）。
            /// 接口没返回时为空 —— 此时更新包无法校验，只能在下载后做体积/结构检查。
            /// </summary>
            public string? ZipSha256 { get; set; }
            /// <summary>发布页地址。</summary>
            public string PageUrl { get; set; } = "";

            public bool IsNewerThan(string current) => CompareVersion(Version, current) > 0;
        }

        /// <summary>
        /// 检查是否有新版本。
        /// 返回 null = 当前已是最新；网络/解析失败会**抛异常**，由调用方决定怎么提示。
        ///
        /// ★ 自建国内节点已于 2026-11 彻底下线（相关设置与地址已移除），
        ///   更新检查统一走 GitHub Releases（下载侧仍有 gh-proxy 加速前缀兜底）。
        /// </summary>
        public static async System.Threading.Tasks.Task<UpdateInfo?> CheckAsync(string currentVersion)
        {
            var info = await CheckGitHubAsync();
            return info.IsNewerThan(currentVersion) ? info : null;
        }

        /// <summary>GitHub 源：api.github.com 查最新 Release（原 CheckAsync 主体）。</summary>
        private static async System.Threading.Tasks.Task<UpdateInfo> CheckGitHubAsync()
        {
            string json = await Http.GetStringAsync(
                $"https://api.github.com/repos/{Repo}/releases/latest");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            string version = tag.TrimStart('v', 'V');

            string pageUrl = root.TryGetProperty("html_url", out var u)
                ? u.GetString() ?? ""
                : $"https://github.com/{Repo}/releases";

            string? zipUrl = null;
            string? zipSha256 = null;
            if (root.TryGetProperty("assets", out var assets) &&
                assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = asset.TryGetProperty("browser_download_url", out var bdu)
                            ? bdu.GetString()
                            : null;
                        // GitHub 从 2025 年起给每个资产算 SHA256，字段名 digest，值形如 "sha256:xxxx"
                        if (asset.TryGetProperty("digest", out var dg))
                        {
                            string raw = dg.GetString() ?? "";
                            if (raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                zipSha256 = raw["sha256:".Length..].Trim().ToLowerInvariant();
                        }
                        break;
                    }
                }
            }

            var info = new UpdateInfo
            {
                Tag = tag,
                Version = version,
                ZipUrl = zipUrl,
                ZipSha256 = zipSha256,
                PageUrl = pageUrl
            };

            // ★ 新旧版本比较统一在 CheckAsync 里做（双源都走同一处判断）
            return info;
        }

        /// <summary>逐段数值比较："1.2.10" > "1.2.9"（不是字符串比较）。</summary>
        public static int CompareVersion(string a, string b)
        {
            var va = (a ?? "").Split('.');
            var vb = (b ?? "").Split('.');
            int len = Math.Max(va.Length, vb.Length);

            for (int i = 0; i < len; i++)
            {
                int na = i < va.Length && int.TryParse(va[i], out int x) ? x : 0;
                int nb = i < vb.Length && int.TryParse(vb[i], out int y) ? y : 0;
                if (na != nb) return na.CompareTo(nb);
            }
            return 0;
        }
    }
}
