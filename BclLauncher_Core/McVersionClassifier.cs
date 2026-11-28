using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;

namespace BclLauncher_Core
{
    /// <summary>
    /// 原版 Minecraft 版本分类（与 PCL2 的 McVersionClassifier 同款逻辑）：
    /// Release 正式版 / Snapshot 预览版（快照）/ BeforeRelease 远古版 / AprilFools 愚人节版。
    /// </summary>
    public enum McVersionCategory
    {
        Release,
        Snapshot,
        BeforeRelease,
        AprilFools
    }

    /// <summary>
    /// 版本分类器：输入 version_manifest.json 中的单个版本对象，
    /// 输出该版本所属的分类。分类规则移植自 PCL-CE（PCL2）：
    ///  - type = "release"                  → 正式版
    ///  - type = "special"                  → 愚人节版
    ///  - type = "snapshot" / "pending"     → 命中愚人节名单为愚人节版；
    ///        以 "1." 开头且不含 combat/rc/experimental/pre、不是 "1.2" 的旧快照归入正式版，
    ///        其余为预览版
    ///  - 其他（old_alpha / old_beta 等）   → 远古版
    /// 另外：发布于 4 月 1 日的版本（如 15w14a 之外的其他日期版本）也归入愚人节版。
    /// </summary>
    public static class McVersionClassifier
    {
        public static string GetCategoryDisplayName(McVersionCategory cat) => cat switch
        {
            McVersionCategory.Release => "正式版",
            McVersionCategory.Snapshot => "预览版",
            McVersionCategory.BeforeRelease => "远古版",
            McVersionCategory.AprilFools => "愚人节版",
            _ => "未知分类"
        };

        /// <summary>分类对应的资源图标（pack URI 由调用方拼装）。</summary>
        public static string GetCategoryIcon(McVersionCategory cat) => cat switch
        {
            McVersionCategory.Release => "Resources/Versions/Grass_Block.png",
            McVersionCategory.Snapshot => "Resources/Versions/Impulse_Command_Block.png",
            McVersionCategory.BeforeRelease => "Resources/Versions/Cobblestone.png",
            McVersionCategory.AprilFools => "Resources/Versions/Block_of_Gold.png",
            _ => "Resources/Versions/Grass_Block.png"
        };

        public static McVersionCategory Classify(JObject version)
        {
            var type = GetString(version, "type");
            var idLower = GetString(version, "id").ToLowerInvariant();

            return type switch
            {
                "release" => McVersionCategory.Release,
                "special" => McVersionCategory.AprilFools,
                "snapshot" or "pending" => ClassifySnapshotOrPending(version, idLower),
                _ => McVersionCategory.BeforeRelease
            };
        }

        /// <summary>
        /// 按版本 ID 推断分类（用于本地已安装版本：无 manifest 数据，只靠版本号）。
        /// 规则与 PCL2 一致：命中愚人节名单 → 愚人节版；Classic/Indev/Infdev/Alpha/Beta → 远古版；
        /// 快照编号（如 26w14a）、含 snapshot/pre/rc/experimental/combat → 预览版；其余为正式版。
        /// </summary>
        public static McVersionCategory ClassifyById(string versionId)
        {
            if (string.IsNullOrWhiteSpace(versionId)) return McVersionCategory.Release;
            string low = versionId.Trim().ToLowerInvariant();

            // 愚人节名单
            switch (low)
            {
                case "2.0":
                case "2.0_blue": case "2.0_red": case "2.0_purple":
                case "20w14∞": case "20w14infinite":
                case "3d shareware v1.34": case "1.rv-pre1": case "15w14a":
                case "22w13oneblockatatime": case "23w13a_or_b": case "24w14potato":
                case "25w14craftmine": case "26w14a":
                    return McVersionCategory.AprilFools;
            }

            // 远古版：Classic / Indev / Infdev / Alpha / Beta / rd 系列
            if (low.StartsWith("rd-") || low.StartsWith("c0.") || low.StartsWith("inf-") ||
                low.StartsWith("a1.") || low.StartsWith("b1.") ||
                low.StartsWith("classic") || low.StartsWith("indev") || low.StartsWith("infdev") ||
                low.StartsWith("beta ") || low.StartsWith("alpha "))
                return McVersionCategory.BeforeRelease;

            // 预览版：快照编号 / snapshot / pre / rc / experimental / combat
            if (Regex.IsMatch(low, @"^\d{2}w\d{2}") || low.Contains("snapshot") ||
                low.Contains("-pre") || low.Contains("-rc") || low.Contains("-experimental") ||
                low.Contains("combat") || low == "1.2")
                return McVersionCategory.Snapshot;

            // 其余为正式版
            return McVersionCategory.Release;
        }

        private static McVersionCategory ClassifySnapshotOrPending(JObject version, string idLower)
        {
            var category = McVersionCategory.Snapshot;

            // 旧版“snapshot”实际是正式版：1.x 系列、非战斗测试/RC/实验/预发布、且不是 1.2（远古快照）
            if (idLower.StartsWith("1.") &&
                !idLower.Contains("combat") &&
                !idLower.Contains("rc") &&
                !idLower.Contains("experimental") &&
                idLower != "1.2" &&
                !idLower.Contains("pre"))
            {
                category = McVersionCategory.Release;
                version["type"] = "release";
            }

            return TryMarkAprilFoolsVersion(version, idLower)
                ? McVersionCategory.AprilFools
                : category;
        }

        /// <summary>
        /// 愚人节名单判断（与 PCL2 一致）：
        /// 命中已知愚人节版本 ID，或发布于 4 月 1 日（UTC+2 口径）的版本。
        /// </summary>
        private static bool TryMarkAprilFoolsVersion(JObject version, string idLower)
        {
            switch (idLower)
            {
                case "2point0_blue":
                case "2point0_red":
                case "2point0_purple":
                case "2.0_blue":
                case "2.0_red":
                case "2.0_purple":
                case "2.0":
                    version["id"] = GetString(version, "id").Replace("point", ".");
                    version["type"] = "special";
                    return true;

                case "20w14infinite":
                case "20w14∞":
                    version["id"] = "20w14∞";
                    version["type"] = "special";
                    return true;

                case "3d shareware v1.34":
                case "1.rv-pre1":
                case "15w14a":
                case "22w13oneblockatatime":
                case "23w13a_or_b":
                case "24w14potato":
                case "25w14craftmine":
                case "26w14a":
                    version["type"] = "special";
                    return true;

                default:
                    var releaseDate = GetReleaseTime(version).ToUniversalTime().AddHours(2d);
                    if (releaseDate is not { Month: 4, Day: 1 }) return false;
                    version["type"] = "special";
                    return true;
            }
        }

        public static DateTime GetReleaseTime(JObject version)
        {
            var timeStr = GetString(version, "releaseTime");
            return DateTime.TryParse(timeStr, out var dt) ? dt : DateTime.MinValue;
        }

        private static string GetString(JObject obj, string key)
        {
            var node = obj[key];
            if (node == null) return "";
            return node.Type == JTokenType.String ? node.ToString() : node.ToString();
        }
    }
}
