using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace BclLauncher_Core
{
    /// <summary>
    /// 日志翻译层：把 BclLogger 写入的中文日志在 en-US 模式下翻译成英文。
    /// 采用「前缀替换 + 关键短语替换」方式，不需要改任何调用点。
    /// </summary>
    public static class LogTranslator
    {
        // =====================================================
        // ★ 整行模板翻译（335 条，覆盖日志的绝大多数固定句式）
        //   中文模板里的 «» 表示插值变量，英文模板用 {0}/{1}… 取值。
        //   命中即整行替换 —— 修复「英文模式下日志仍是中文」的根因：
        //   原来只有前缀表 + 120 条短语，前缀翻完后剩下的动作全是中文。
        // =====================================================
        private const string VarToken = "«»";

        private static readonly (string cn, string en)[] AllTemplates =
            LogTemplates1.All
                .Concat(LogTemplates2.All)
                .Concat(LogTemplates3.All)
                .OrderByDescending(t => t.cn.Length)
                .ToArray();

        private static readonly List<(Regex rx, string en)> TemplateRegexes = BuildTemplateRegexes();

        private static List<(Regex rx, string en)> BuildTemplateRegexes()
        {
            var list = new List<(Regex rx, string en)>();
            foreach (var (cn, en) in AllTemplates)
            {
                if (string.IsNullOrEmpty(cn)) continue;
                var parts = cn.Split(new[] { VarToken }, StringSplitOptions.None);
                var sb = new StringBuilder("^");
                for (int i = 0; i < parts.Length; i++)
                {
                    sb.Append(Regex.Escape(parts[i]));
                    if (i < parts.Length - 1) sb.Append("(.*?)");
                }
                sb.Append('$');
                try
                {
                    list.Add((new Regex(sb.ToString(),
                        RegexOptions.Compiled | RegexOptions.Singleline), en));
                }
                catch { }
            }
            return list;
        }

        private static string? TryTemplate(string msg)
        {
            foreach (var (rx, en) in TemplateRegexes)
            {
                var m = rx.Match(msg);
                if (!m.Success) continue;

                object[] args = new object[m.Groups.Count - 1];
                for (int i = 1; i < m.Groups.Count; i++)
                    args[i - 1] = m.Groups[i].Value.Trim();

                try { return string.Format(en, args); }
                catch { return en; }
            }
            return null;
        }

        // 从资源字典读取（供 BCLUpdater 等处使用）
        public static string T(string key, string fallback = "")
        {
            try
            {
                if (Application.Current != null)
                {
                    var v = Application.Current.TryFindResource(key);
                    if (v is string s && !string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return fallback;
        }

        // ---- 模块前缀 ----
        private static readonly (string cn, string en)[] PrefixRules = new[]
        {
            ("设置页：",   "Settings: "),
            ("更多页：",   "More: "),
            ("更多：",     "More: "),
            ("帮助：",     "Help: "),
            ("陶瓦：",     "Terracotta: "),
            ("语言：",     "Language: "),
            ("日志窗口：", "LogWindow: "),
            ("联机：",     "Online: "),
            ("主页：",     "Home: "),
            ("下载：",     "Download: "),
            ("下载页：",   "Download: "),
            ("下载中心：", "Download center: "),
            ("下载器：",   "Downloader: "),
            ("自动更新失败：", "Auto update failed: "),
            // ★ 全量补齐（此前缺的模块在 en 模式下整行保持中文）
            ("主窗口：",   "MainWindow: "),
            ("个性化：",   "Personalize: "),
            ("账户菜单：", "Account menu: "),
            ("账户创建：", "Account create: "),
            ("账户管理：", "Account manager: "),
            ("核心启动：", "Core launch: "),
            ("启动器配置：", "Launcher config: "),
            ("版本设置：", "Version settings: "),
            ("版本：",     "Version: "),
            ("系统：",     "System: "),
            ("工作目录：", "Working dir: "),
            ("详情页：",   "Detail page: "),
            ("悬浮球：",   "Floating ball: "),
            ("悬浮球快捷操作失败：", "Floating ball quick action failed: "),
            ("快捷小窗：", "Quick window: "),
            ("房主：",     "Host: "),
            ("房客：",     "Guest: "),
            ("房主页：",   "Host page: "),
            ("房客页：",   "Guest page: "),
            ("联机选择页：", "Online select: "),
            ("联机主页：", "Online page: "),
            ("离线账户对话框：", "Offline dialog: "),
            ("统一通行证对话框：", "Unified pass dialog: "),
            ("外置登录对话框：", "External login dialog: "),
            ("更新过程：", "Update process: "),
            ("启动器更新：", "Launcher update: "),
        };

        // ---- 短语替换（按长度降序排列，长词优先）----
        private static readonly (string cn, string en)[] PhraseRules = new[]
        {
            // ===== 设置页 =====
            ("配置目录",                     "config dir"),
            ("重新扫描 Java 列表",           "rescanning Java list"),
            ("手动选择 Java",                "manually selected Java"),
            ("Java 扫描完成，共",            "Java scan done, found"),
            ("扫描 Java 列表失败",           "Java scan failed"),
            ("读取游戏设置失败",             "Load game settings failed"),
            ("保存游戏设置失败",             "Save game settings failed"),
            ("陶瓦联机服务已绑定",           "Terracotta service bound"),
            ("绑定陶瓦失败",                 "Bind Terracotta failed"),
            ("已加载",                       "loaded"),

            // ===== 更多页 =====
            ("开始检查更新",                 "checking for updates"),
            ("最新版本",                     "latest version"),
            ("检查更新失败",                 "update check failed"),
            ("开始自动更新",                 "starting auto update"),
            ("打开下载页",                   "opening download page"),
            ("日志已导出到",                 "log exported to"),
            ("导出日志失败",                 "export log failed"),
            ("启动时自动打开日志",           "auto open console on start"),
            ("在新窗口打开日志",             "open log in new window"),

            // ===== 帮助链接 =====
            ("打开 Minecraft 教程",          "opening Minecraft tutorial"),
            ("打开 Minecraft 官网",          "opening Minecraft official site"),
            ("打开 Minecraft 中文官网",      "opening Minecraft China site"),
            ("打开 Minecraft Wiki",          "opening Minecraft Wiki"),
            ("打开陶瓦联机文档",             "opening Terracotta docs"),
            ("打开 Modrinth",                "opening Modrinth"),
            ("打开豆包",                     "opening Doubao"),
            ("打开 DeepSeek",                "opening DeepSeek"),
            ("打开 Visual Studio",           "opening Visual Studio"),
            ("打开 StarLight 文档",          "opening StarLight docs"),
            ("打开 GitHub Issues",           "opening GitHub Issues"),
            ("发送反馈邮件",                 "sending feedback email"),

            // ===== 陶瓦服务 =====
            ("服务初始化",                   "service initialized"),
            ("检测到 terracotta 进程，候选端口", "terracotta process detected, candidate ports"),
            ("复用已有实例，HTTP 端口",      "reusing existing instance, HTTP port"),
            ("已有实例中未找到 HTTP 端口，将启动新实例", "no HTTP port on existing instance, starting new one"),
            ("自动检测已关闭，跳过复用已有实例", "auto-detect off, skipping reuse"),
            ("已发送复位请求",               "sent reset request"),
            ("已启动 terracotta.exe",        "started terracotta.exe"),
            ("等待探测端口",                 "waiting for port probe"),
            ("已探测到 HTTP 端口",           "HTTP port detected"),
            ("探测 HTTP 端口超时",           "HTTP port probe timed out"),
            ("房间邀请码",                   "room code"),
            ("解析失败",                     "parse failed"),
            ("房主：开始创建房间",           "host: creating room"),
            ("已发送房主扫描请求",           "sent host scan request"),
            ("房客：尝试加入房间",           "guest: joining room"),
            ("房客：邀请码为空",             "guest: invite code empty"),
            ("已发送房客加入请求",           "sent guest join request"),
            ("停止联机",                     "stopping online"),
            ("连续请求失败",                 "consecutive request failed"),
            ("可能已失效，重新查找",         "may be dead, re-scanning"),
            ("已切换到新端口",               "switched to new port"),
            ("未找到新的 HTTP 端口，继续等待", "no new HTTP port found, keep waiting"),
            ("已停止",                       "stopped"),
            ("状态",                         "state"),
            ("参数",                         "args"),

            // ===== 语言 =====
            ("语言已切换到",                 "language switched to"),
            ("已切换到",                     "switched to"),
            ("语言切换失败",                 "language switch failed"),

            // ===== 启动器更新 =====
            ("自动更新失败",                 "auto update failed"),

            // ===== 启动 / 主窗口 / 预热（本轮新增日志） =====
            ("========== BCL 启动器启动 ==========", "========== BCL launcher starting =========="),
            ("关闭闪屏，打开主窗口",         "closing splash, opening main window"),
            ("主窗口已加载",                 "main window loaded"),
            ("语言已切换为",                 "language switched to"),
            ("初始化完成，总计",             "initialization finished, total"),
            ("XAML 构建",                    "XAML build"),
            ("缓存新页面",                   "cached page"),
            ("空闲预热页面",                 "idle warm-up page"),
            ("预热页面失败",                 "warm-up page failed"),
            ("切换页面失败",                 "page switch failed"),
            ("创建 SettingsPage 失败",       "failed to create SettingsPage"),
            ("创建 MorePage 失败",           "failed to create MorePage"),
            ("创建 DownloadPage 失败",       "failed to create DownloadPage"),
            ("创建 TerracottaSelectPage 失败", "failed to create TerracottaSelectPage"),
            ("创建 HomePage 失败",           "failed to create HomePage"),
            ("自动打开终端窗口",             "auto open console window"),
            ("字体 = ",                      "font = "),
            ("阿里妈妈方圆体",               "Alimama FangYuanTi"),
            ("Java 扫描耗时",                "Java scan took"),
            ("[耗时]",                       "[elapsed]"),
            ("（后台线程）",                 " (background thread)"),

            // ===== 账户菜单 / 创建（本轮新增日志） =====
            ("删除账户",                     "deleted account"),
            ("导入 +",                       "imported +"),
            ("个（文件",                     "entries (file"),
            ("现有所剩",                     "now"),
            ("正在等待微软验证",             "waiting for Microsoft verification"),
            ("微软用户码",                   "Microsoft user code"),
            ("玩家名=",                      "player="),
            ("email=",                       "email="),

            // ===== 陶瓦增强（本轮新增日志） =====
            ("已加入玩家",                   "joined players"),
            ("玩家名 ",                      "player "),
        };

        private static readonly Regex LevelPrefixRx =
            new Regex(@"^\[(?:INFO|WARN|ERROR|DEBUG)\]\s*", RegexOptions.Compiled);

        public static string Translate(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return msg;
            if (LanguageManager.Current != "en-US") return msg;

            // ★ 先剥掉 [INFO]/[WARN]/[ERROR]/[DEBUG] 再翻正文，翻完拼回 ——
            //   BclLogger.Warn/Error 会把级别前缀塞进正文，带前缀的行匹配不上模板，
            //   结果就是 "英文前缀 + 中文尾巴"（如 [ERROR] 下载页：… 仍在中文）。
            var lm = LevelPrefixRx.Match(msg);
            if (lm.Success)
                return lm.Value + TranslateCore(msg.Substring(lm.Length));

            return TranslateCore(msg);
        }

        private static string TranslateCore(string msg)
        {
            // ① 整行模板优先（含变量的固定句式，直接换成完整英文句子）
            //   模板翻完后仍要过一遍短语表：模板保留原样的是变量值，
            //   而有些变量值本身也是中文（如「XAML 构建」「阿里妈妈方圆体」）。
            string? templated = TryTemplate(msg);
            if (templated != null) return ApplyPhrases(templated);

            // ② 模板没命中 → 退回「前缀 + 短语」替换（覆盖没进模板的错误信息等）
            string result = msg;

            // 1. 前缀替换（循环：兼容日志源里出现双前缀，如 "陶瓦：陶瓦：xxx"）
            bool again = true;
            while (again)
            {
                again = false;
                foreach (var (cn, en) in PrefixRules)
                {
                    if (result.StartsWith(cn, StringComparison.Ordinal))
                    {
                        result = en + result.Substring(cn.Length);
                        again = true;
                        break;
                    }
                }
            }

            // 2. 短语替换 + 3. 清理多余空格
            return ApplyPhrases(result);
        }

        private static string ApplyPhrases(string result)
        {
            foreach (var (cn, en) in PhraseRules)
            {
                if (result.Contains(cn))
                    result = result.Replace(cn, en);
            }

            while (result.Contains("  ")) result = result.Replace("  ", " ");

            return result;
        }

        /// <summary>
        /// 翻译一整行日志（形如 `[HH:mm:ss] [LEVEL] 内容`），保留时间戳和级别前缀。
        /// </summary>
        public static string TranslateLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            if (LanguageManager.Current != "en-US") return line;

            // 匹配 [HH:mm:ss] 前缀
            if (line.Length > 10 && line[0] == '[')
            {
                int close = line.IndexOf(']');
                if (close > 0 && close <= 12)
                {
                    string stamp = line.Substring(0, close + 1);
                    string rest = line.Substring(close + 1).TrimStart();

                    // 匹配 [LEVEL] 前缀
                    string level = "";
                    if (rest.Length > 2 && rest[0] == '[')
                    {
                        int lc = rest.IndexOf(']');
                        if (lc > 0 && lc <= 10)
                        {
                            level = rest.Substring(0, lc + 1) + " ";
                            rest = rest.Substring(lc + 1).TrimStart();
                        }
                    }

                    return $"{stamp} {level}{Translate(rest)}";
                }
            }

            return Translate(line);
        }
    }
}