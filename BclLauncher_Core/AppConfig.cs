using Newtonsoft.Json;
using System.IO;

namespace BclLauncher_Core
{
    public static class AppConfig
    {
        /// <summary>
        /// 当前版本号 —— 全局唯一来源。
        /// （原先硬编码在 MorePage.CURRENT_VERSION，启动提示也要用，故上移到这里）
        /// </summary>
        public const string AppVersion = "1.0.1";

        /// <summary>更新策略（只有两档，默认 1）：1=发现新版本时提醒  2=自动更新（保持最新）。
        /// 旧版的 0（曾叫「关闭自动更新」）已废弃：读配置时一律归到 1，避免出现第三种语义。</summary>
        public const int UpdateNotify = 1;
        public const int UpdateAuto = 2;

        private static readonly string ConfigPath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bcl_config.json");

        private static AppConfigData? _data;

        private static AppConfigData Data
        {
            get
            {
                if (_data == null) Load();
                return _data!;
            }
        }

        public static bool AutoOpenConsole
        {
            get => Data.AutoOpenConsole;
            set
            {
                if (Data.AutoOpenConsole == value) return;
                Data.AutoOpenConsole = value;
                Save();
            }
        }

        /// <summary>更新策略，默认「有新版本时提醒」—— 既不擅自改用户文件，也不会漏掉更新。</summary>
        public static int UpdateMode
        {
            get => Data.UpdateMode == UpdateAuto ? UpdateAuto : UpdateNotify;
            set
            {
                if (Data.UpdateMode == value) return;
                Data.UpdateMode = value;
                Save();
            }
        }

        /// <summary>
        /// 上次启动时的版本号。启动时若与 <see cref="AppVersion"/> 不同，
        /// 说明启动器刚被更新过 → 弹「已更新到 vX.Y.Z」提示。
        /// </summary>
        public static string LastRunVersion
        {
            get => Data.LastRunVersion ?? "";
            set
            {
                string v = value ?? "";
                if (Data.LastRunVersion == v) return;
                Data.LastRunVersion = v;
                Save();
            }
        }

        // ================= 桌面悬浮球 =================

        /// <summary>是否启用悬浮球（默认关闭，用户在「个性化」里手动开）。</summary>
        public static bool FloatingEnabled
        {
            get => Data.FloatingEnabled;
            set
            {
                if (Data.FloatingEnabled == value) return;
                Data.FloatingEnabled = value;
                Save();
            }
        }

        /// <summary>悬浮球上次位置 X。-1 = 从未记录（合法位置从 0 开始，用 -1 做哨兵）。</summary>
        public static double FloatingLeft
        {
            get => Data.FloatingLeft;
            set
            {
                if (Math.Abs(Data.FloatingLeft - value) < 0.5) return;
                Data.FloatingLeft = value;
                Save();
            }
        }

        /// <summary>悬浮球上次位置 Y。-1 = 从未记录。</summary>
        public static double FloatingTop
        {
            get => Data.FloatingTop;
            set
            {
                if (Math.Abs(Data.FloatingTop - value) < 0.5) return;
                Data.FloatingTop = value;
                Save();
            }
        }

        // ================= 微软登录 client_id =================

        /// <summary>
        /// 自定义微软登录 Azure client_id（留空 = 使用内置默认值）。
        /// ★ 遇到 403 "Invalid app registration" 时：按官方入口
        ///   https://aka.ms/AppRegInfo 为自有 Azure 应用提交 Minecraft 登录服务授权申请，
        ///   通过后把 client_id 填进本字段（启动目录\bcl_config.json → MsaClientId），
        ///   无需改代码重新编译即可登录。
        /// </summary>
        public static string MsaClientId
        {
            get => Data.MsaClientId ?? "";
            set
            {
                string v = value?.Trim() ?? "";
                if ((Data.MsaClientId ?? "") == v) return;
                Data.MsaClientId = v;
                Save();
            }
        }

        /// <summary>生效的微软登录 client_id：自定义优先，未配置时用内置默认。</summary>
        public static string EffectiveMsaClientId =>
            string.IsNullOrWhiteSpace(MsaClientId)
                ? BclLauncher_Core.MicrosoftAuth.DefaultClientId
                : MsaClientId!;

        private static void Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    _data = JsonConvert.DeserializeObject<AppConfigData>(
                        File.ReadAllText(ConfigPath)) ?? new AppConfigData();
                }
                else
                {
                    _data = new AppConfigData();
                }
            }
            catch
            {
                _data = new AppConfigData();
            }
        }

        private static void Save()
        {
            try
            {
                File.WriteAllText(ConfigPath,
                    JsonConvert.SerializeObject(Data, Formatting.Indented));
            }
            catch { }
        }
    }

    public class AppConfigData
    {
        public bool AutoOpenConsole { get; set; } = false;
        public int UpdateMode { get; set; } = 1;          // 默认：有新版本时提醒
        public string LastRunVersion { get; set; } = "";   // 空 = 首次运行，不弹更新提示
        public bool FloatingEnabled { get; set; } = false; // 悬浮球默认关闭
        public double FloatingLeft { get; set; } = -1;     // -1 = 未记录位置
        public double FloatingTop { get; set; } = -1;
        public string? MsaClientId { get; set; }           // 空 = 用内置默认微软 client_id
    }
}