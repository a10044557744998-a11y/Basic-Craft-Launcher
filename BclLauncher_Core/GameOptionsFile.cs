using System;
using System.Collections.Generic;
using System.IO;

namespace BclLauncher_Core;

/// <summary>
/// 启动前对游戏根目录 options.txt 的定向改写 —— 只动需要的键，其余行原样保留。
///
/// 用途：
///  · lang：游戏语言跟随启动器 UI 语言（LaunchOptions.GameLanguage，
///    en-US → en_us、其余 → zh_cn），不再依赖系统区域设置"碰运气"。
///  · fullscreen：窗口策略=全屏 → 写 true；最大化/自定义/随启动器 → 写 false
///    （显式尺寸策略说了算）；默认 → 不碰（保留玩家游戏内 F11 的选择）。
///
/// 文件不存在时按需创建（游戏会自行补全其余默认项）。
/// </summary>
public static class GameOptionsFile
{
    public static void Apply(LaunchOptions options)
    {
        if (options == null || string.IsNullOrWhiteSpace(options.GameRoot)) return;

        var desired = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(options.GameLanguage))
            desired["lang"] = options.GameLanguage.Trim();

        switch (options.Window)
        {
            case WindowSizePolicy.Fullscreen:
                desired["fullscreen"] = "true";
                break;
            case WindowSizePolicy.Maximized:
            case WindowSizePolicy.MatchLauncher:
            case WindowSizePolicy.Custom:
                desired["fullscreen"] = "false";
                break;
            // Default：不碰 fullscreen，尊重游戏内选择
        }

        if (desired.Count == 0) return;

        try
        {
            string path = Path.Combine(options.GameRoot, "options.txt");

            var lines = new List<string>();
            if (File.Exists(path))
                lines.AddRange(File.ReadAllLines(path));

            bool changed = false;
            foreach (var pair in desired)
            {
                string want = $"{pair.Key}:{pair.Value}";
                int idx = lines.FindIndex(l =>
                    l.StartsWith(pair.Key + ":", StringComparison.OrdinalIgnoreCase));

                if (idx >= 0)
                {
                    if (!string.Equals(lines[idx], want, StringComparison.Ordinal))
                    {
                        lines[idx] = want;
                        changed = true;
                    }
                }
                else
                {
                    lines.Add(want);
                    changed = true;
                }
            }

            if (changed || !File.Exists(path))
            {
                Directory.CreateDirectory(options.GameRoot);
                File.WriteAllLines(path, lines);
            }
        }
        catch
        {
            // 写失败不影响启动（语言/全屏属于增强项，游戏会用自身默认值）
        }
    }
}
