using System.IO;

namespace BclLauncher_Core
{
    /// <summary>
    /// 游戏目录（.minecraft / versions）解析的唯一入口。
    ///
    /// ★ 为什么必须有这个类：
    ///   启动器存在两个"基准目录"——
    ///     · Environment.CurrentDirectory（下载落盘、启动、实例目录都以它为根）
    ///     · AppDomain.CurrentDomain.BaseDirectory（exe 所在目录）
    ///   双击 exe 运行时两者相同；但从 IDE / 快捷方式 / 脚本启动时可能不同。
    ///   此前 VersionSelectPage 只查 CWD，VersionSettingsPage 先查 BaseDirectory
    ///   再回退 CWD —— 两页基准不一致就会出现
    ///   「选择版本里没版本、版本设置里有版本」的精神分裂。
    ///
    ///   统一规则：
    ///     1. 「选择版本」页侧边栏里选中的那个 .minecraft 目录（GameFolderStore.Selected）优先；
    ///     2. 没选过 / 选中的目录已不存在 → 按 [CWD, BaseDirectory] 顺序取第一个**已存在**的 .minecraft；
    ///     3. 都不存在时回退 CWD（与下载/启动行为一致，首次下载会落在那里）。
    /// </summary>
    public static class GameDirs
    {
        /// <summary>解析 .minecraft 目录：选中目录 → CWD → BaseDirectory → CWD 预期路径。</summary>
        public static string ResolveMcDir()
        {
            var selected = GameFolderStore.Selected;
            if (!string.IsNullOrWhiteSpace(selected) && Directory.Exists(selected))
                return selected;

            return LegacyMcDir();
        }

        /// <summary>老规则（没选过目录或选中目录已失效时使用）：CWD 优先、BaseDirectory 兜底，都不存在则返回 CWD 预期路径。</summary>
        public static string LegacyMcDir()
        {
            string cwdMc = Path.Combine(Environment.CurrentDirectory, ".minecraft");
            if (Directory.Exists(cwdMc)) return cwdMc;

            string baseMc = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".minecraft");
            if (Directory.Exists(baseMc)) return baseMc;

            return cwdMc;
        }

        /// <summary>解析 versions 目录。不存在时也返回路径本身，调用方自行处理空列表。</summary>
        public static string ResolveVersionsDir()
            => Path.Combine(ResolveMcDir(), "versions");
    }
}
