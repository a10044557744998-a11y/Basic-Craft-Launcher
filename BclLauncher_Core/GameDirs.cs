using System;
using System.IO;

namespace BclLauncher_Core
{
    /// <summary>
    /// 游戏目录（.minecraft / versions）解析的唯一入口。
    ///
    /// ★ 默认游戏目录 = 启动器自己所在的目录（即 BCL 目录，H:\BCL）下的 .minecraft。
    ///   这样 .minecraft 跟启动器放在一起：拷走整个 BCL 文件夹就是一个完整的、能直接玩的包，
    ///   也不会因为从快捷方式 / 脚本 / IDE 启动导致 CurrentDirectory 变化而"找不到版本"。
    ///
    ///   Environment.CurrentDirectory 只作为启动器目录不可写（例如装在 C:\Program Files）时的兜底。
    ///
    ///   统一规则：
    ///     1. 「选择版本」页侧边栏里选中的那个 .minecraft 目录（GameFolderStore.Selected）优先；
    ///     2. 没选过 / 选中的目录已不存在 → 启动器目录下的 .minecraft；
    ///     3. 启动器目录建不出来（无写权限）→ CWD 下的 .minecraft。
    /// </summary>
    public static class GameDirs
    {
        /// <summary>默认游戏目录：启动器目录（BCL 目录）下的 .minecraft。</summary>
        public static string DefaultMcDir()
            => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".minecraft");

        /// <summary>解析 .minecraft 目录：选中目录 → 启动器目录 → CWD 兜底。</summary>
        public static string ResolveMcDir()
        {
            var selected = GameFolderStore.Selected;
            if (!string.IsNullOrWhiteSpace(selected) && Directory.Exists(selected))
                return selected;

            return LegacyMcDir();
        }

        /// <summary>没选过目录 / 选中目录失效时使用：启动器目录下的 .minecraft；那里建不出来才回退 CWD。</summary>
        public static string LegacyMcDir()
        {
            string baseMc = DefaultMcDir();
            try
            {
                Directory.CreateDirectory(baseMc);
                return baseMc;
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"启动器目录下的 .minecraft 不可用（{ex.Message}），回退到当前目录");
            }

            string cwdMc = Path.Combine(Environment.CurrentDirectory, ".minecraft");
            try { Directory.CreateDirectory(cwdMc); } catch { }
            return cwdMc;
        }

        /// <summary>解析 versions 目录。不存在时也返回路径本身，调用方自行处理空列表。</summary>
        public static string ResolveVersionsDir()
            => Path.Combine(ResolveMcDir(), "versions");
    }
}
