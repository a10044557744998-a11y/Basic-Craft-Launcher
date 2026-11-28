using System.IO;

namespace BclLauncher_Core
{
    /// <summary>Mod 文件名格式</summary>
    public enum ModFileNameFormat
    {
        ChineseBracket2Space = 0,   // 【机械动力】create-1.21.1-6.0.4
        ChineseBracket1Space = 1,   // [机械动力] create-1.21.1-6.0.4
        ChineseDashEnglish = 2,   // 机械动力-create-1.21.1-6.0.4
        EnglishDashChinese = 3,   // create-1.21.1-6.0.4-机械动力
        EnglishOnly = 4    // create-1.21.1-6.0.4
    }

    /// <summary>Mod 管理样式（列表里的显示名）</summary>
    public enum ModManageStyle
    {
        TitleChineseDetailFileName = 0, // 标题显示译名，详情显示文件名
        TitleFileNameDetailChinese = 1, // 标题显示文件名，详情显示译名
        ChineseOnly = 2, // 只显示译名
        EnglishOnly = 3  // 只显示英文名
    }

    public static class ModFileNameHelper
    {
        /// <summary>按格式拼接 Mod 文件名（不含扩展名）</summary>
        public static string BuildFileName(
            string chineseName,
            string englishName,
            string version,
            ModFileNameFormat format)
        {
            chineseName = (chineseName ?? "").Trim();
            englishName = (englishName ?? "").Trim();
            version = (version ?? "").Trim();

            string enVer = string.IsNullOrEmpty(version)
                ? englishName
                : $"{englishName}-{version}";

            return format switch
            {
                ModFileNameFormat.ChineseBracket2Space =>
                    string.IsNullOrEmpty(chineseName) ? enVer : $"【{chineseName}】{enVer}",

                ModFileNameFormat.ChineseBracket1Space =>
                    string.IsNullOrEmpty(chineseName) ? enVer : $"[{chineseName}] {enVer}",

                ModFileNameFormat.ChineseDashEnglish =>
                    string.IsNullOrEmpty(chineseName) ? enVer : $"{chineseName}-{enVer}",

                ModFileNameFormat.EnglishDashChinese =>
                    string.IsNullOrEmpty(chineseName) ? enVer : $"{enVer}-{chineseName}",

                ModFileNameFormat.EnglishOnly =>
                    enVer,

                _ => enVer
            };
        }

        /// <summary>按格式拼接 Mod 文件名（含扩展名）</summary>
        public static string BuildFileName(
            string chineseName,
            string englishName,
            string version,
            ModFileNameFormat format,
            string extension)
        {
            string baseName = BuildFileName(chineseName, englishName, version, format);
            if (string.IsNullOrWhiteSpace(extension)) return baseName;
            if (!extension.StartsWith(".")) extension = "." + extension;
            return baseName + extension;
        }

        /// <summary>按管理样式计算标题显示名</summary>
        public static string GetDisplayName(
            string chineseName,
            string englishName,
            ModManageStyle style)
        {
            chineseName = (chineseName ?? "").Trim();
            englishName = (englishName ?? "").Trim();

            if (string.IsNullOrEmpty(chineseName)) return englishName;
            if (string.IsNullOrEmpty(englishName)) return chineseName;

            return style switch
            {
                ModManageStyle.TitleChineseDetailFileName => chineseName,
                ModManageStyle.TitleFileNameDetailChinese => englishName,
                ModManageStyle.ChineseOnly => chineseName,
                ModManageStyle.EnglishOnly => englishName,
                _ => chineseName
            };
        }


    }
}