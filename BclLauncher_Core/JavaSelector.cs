using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace BclLauncher_Core;

/// <summary>Java 自动选择（版本映射规则与启动器一致）。</summary>
public static class JavaSelector
{
    /// <summary>游戏版本 → 所需 Java 主版本。</summary>
    public static int GetRequiredJavaMajor(string gameVersion)
    {
        if (string.IsNullOrEmpty(gameVersion)) return 17;

        string v = gameVersion.Trim();

        // 周快照：20w03a / 21w19a ...（前两位是年份）
        if (Regex.IsMatch(v, @"^\d{2}w\d{2}[a-z]$", RegexOptions.IgnoreCase))
        {
            int year = 2000 + int.Parse(v.Substring(0, 2));
            return year switch
            {
                <= 2020 => 8,     // 18w/19w/20w → 1.13~1.16
                <= 2023 => 17,    // 21w/22w/23w → 1.17~1.20
                <= 2025 => 21,    // 24w/25w → 1.20.5+
                _ => 25           // 26w 起（2026+ 新版本线）→ Java 25（class file 69.0）
            };
        }

        // 快照/候选版描述词（snapshot、26w03a 等）
        if (v.Contains("snapshot", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = ParseVersionSuffix(v);
            if (suffix.HasValue) return suffix.Value;

            // "26.4-snapshot-2" 这类新版本线（2026 起 Moj ang 改用 主版本.次版本-snapshot 命名）
            // —— 主版本 >= 26 一律要 Java 25；否则维持旧默认。
            var lineMatch = Regex.Match(v, @"^(\d+)\.");
            if (lineMatch.Success && int.TryParse(lineMatch.Groups[1].Value, out int lineMajor))
                return lineMajor >= 26 ? 25 : 21;

            return 21;
        }

        // "1.20.5-pre" / "1.20.6-rc1" → 先取基准版本再判
        string baseVer = Regex.Match(v, @"^\d+\.\d+(\.\d+)?").Value;
        if (string.IsNullOrEmpty(baseVer)) baseVer = v;

        if (Version.TryParse(baseVer, out var ver))
        {
            if (ver.Major == 1)
            {
                if (ver.Minor <= 16) return 8;

                if (ver.Minor >= 21) return 21;

                if (ver.Minor == 20)
                {
                    // ★ 1.20.5 / 1.20.6 改用 Java 21（此前被并入 17，导致
                    //   UnsupportedClassVersionError: class file version 65.0）
                    //   1.20.0 ~ 1.20.4 仍是 Java 17。Build<0 表示只写到 "1.20"。
                    return ver.Build >= 5 ? 21 : 17;
                }

                return 17;   // 1.17 ~ 1.19
            }
            // 26.x 起（2026 新版本线）→ Java 25；21 ~ 25.x → Java 21
            if (ver.Major >= 26) return 25;
            if (ver.Major >= 21) return 21;
        }

        return ParseVersionSuffix(v) ?? 17;
    }

    /// <summary>从 "1.20.5-pre" 这类带后缀的文本推断需求版本；无法判断返回 null。</summary>
    private static int? ParseVersionSuffix(string v)
    {
        if (Regex.IsMatch(v, @"^(2[1-9]|[3-9]\d)[0-9]w")) return 21;
        if (Regex.IsMatch(v, @"^(1[89]|20)w")) return 8;
        return null;
    }

    /// <summary>版本文本 → 主版本："17"→17、"1.8.0_392"→8；失败 -1。</summary>
    public static int ParseMajor(string versionText)
    {
        if (string.IsNullOrWhiteSpace(versionText)) return -1;
        if (int.TryParse(versionText.Trim(), out var v)) return v;

        var m = Regex.Match(versionText, @"^1\.(\d+)");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var major1)) return major1;

        m = Regex.Match(versionText, @"^(\d+)");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var major)) return major;

        return -1;
    }

    /// <summary>挑最合适 Java：恰好匹配 → >= 所需最小 → 最大 → 兜底路径。</summary>
    public static JavaInfo SelectBest(string gameVersion, IReadOnlyList<JavaInfo> javas, string fallbackPath = null)
    {
        int required = GetRequiredJavaMajor(gameVersion);

        var list = javas?.Where(j => j != null && j.Major > 0).ToList();
        if (list == null || list.Count == 0)
            return string.IsNullOrEmpty(fallbackPath)
                ? null
                : new JavaInfo { Path = fallbackPath, Major = ParseMajor(fallbackPath) };

        var exact = list.FirstOrDefault(j => j.Major == required);
        if (exact != null) return exact;

        var higher = list.Where(j => j.Major >= required).OrderBy(j => j.Major).FirstOrDefault();
        if (higher != null) return higher;

        return list.OrderByDescending(j => j.Major).First();
    }
}

/// <summary>Java 磁盘扫描：候选路径执行 java -version 解析主版本。</summary>
public static class JavaScanner
{
    public static List<JavaInfo> Scan(IEnumerable<string> candidates)
    {
        var result = new List<JavaInfo>();
        if (candidates == null) return result;

        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                foreach (var exe in EnumerateJavaExes(raw))
                {
                    var info = Probe(exe);
                    if (info != null) result.Add(info);
                }
            }
            catch { }
        }

        return result;
    }

    /// <summary>展开候选（可执行文件 / JDK 目录 / JDK 父目录）为 java.exe 列表。</summary>
    public static IEnumerable<string> EnumerateJavaExes(string candidate)
    {
        if (File.Exists(candidate))
        {
            if (candidate.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase))
                yield return candidate;
            yield break;
        }

        if (!Directory.Exists(candidate)) yield break;

        string direct = Path.Combine(candidate, "bin", "java.exe");
        if (File.Exists(direct)) { yield return direct; yield break; }

        string[] subDirs;
        try { subDirs = Directory.GetDirectories(candidate); }
        catch { yield break; }

        foreach (var sub in subDirs)
        {
            string exe = Path.Combine(sub, "bin", "java.exe");
            if (File.Exists(exe)) yield return exe;
        }
    }

    /// <summary>常见安装位置候选。</summary>
    public static List<string> DetectCommonCandidates()
    {
        var list = new List<string>();
        void AddDir(string dir)
        {
            try { if (Directory.Exists(dir)) list.Add(dir); } catch { }
        }

        AddDir(Environment.GetEnvironmentVariable("JAVA_HOME"));
        AddDir(Environment.GetEnvironmentVariable("ProgramFiles") + @"\Java");
        AddDir(Environment.GetEnvironmentVariable("ProgramFiles(x86)") + @"\Java");
        AddDir(Environment.GetEnvironmentVariable("ProgramFiles") + @"\Eclipse Adoptium");
        AddDir(Environment.GetEnvironmentVariable("ProgramFiles") + @"\Microsoft\jdk");

        return list;
    }

    /// <summary>执行 java -version 解析。</summary>
    public static JavaInfo Probe(string javaExeOrHome)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = javaExeOrHome,
                Arguments = "-version",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            var stderr = proc.StandardError.ReadToEnd();
            var stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(8000)) { try { proc.Kill(); } catch { } return null; }

            var m = Regex.Match(stderr + stdout, @"version ""([^""]+)""");
            if (!m.Success) return null;

            var raw = m.Groups[1].Value;
            int major = JavaSelector.ParseMajor(raw);
            if (major <= 0) return null;

            return new JavaInfo { Path = javaExeOrHome, Version = raw, Major = major };
        }
        catch
        {
            return null;
        }
    }

    // =====================================================
    // ========= 已安装 Java 全盘扫描（设置页用） ==========
    // =====================================================
    /// <summary>
    /// 扫描本机已安装的 Java（PATH + 各盘根 + AppData + 程序目录）。
    /// 目录名白名单限制下钻深度，避免全盘遍历导致界面卡顿。
    /// 返回的 JavaInfo.Path 指向 javaw.exe（与历史设置项格式一致，启动时不弹控制台）。
    /// </summary>
    public static List<JavaInfo> GetInstalledJavas()
    {
        var roots = new List<string>();

        // ① PATH 里的 javaw.exe
        try
        {
            foreach (var raw in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var p = raw.Trim().Trim('"');
                if (string.IsNullOrEmpty(p)) continue;
                if (File.Exists(Path.Combine(p, "javaw.exe"))) roots.Add(p);
            }
        }
        catch { }

        // ② 各固定盘根 / AppData / 程序目录（白名单下钻）
        try
        {
            foreach (var d in DriveInfo.GetDrives())
                if (d.IsReady && d.DriveType == DriveType.Fixed)
                    SearchJavaFolder(new DirectoryInfo(d.RootDirectory.FullName), roots);
        }
        catch { }

        try { SearchJavaFolder(new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), roots); } catch { }
        try { SearchJavaFolder(new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory), roots); } catch { }

        // ③ 常见安装位置兜底
        roots.AddRange(DetectCommonCandidates());

        // ④ 注册表 + Microsoft Store（借鉴 PCL.Core 的多源扫描）
        //    这两处是目录遍历扫不到的：官方安装器写注册表、官方 MC 启动器(Store 版)下载的 runtime 在
        //    应用包私有目录里。注册表读取是毫秒级，不加重设置页卡顿。
        ScanRegistryJava(roots);
        ScanMicrosoftStoreJava(roots);

        // ⑤ 去重 + 解析版本
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<JavaInfo>();

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                foreach (var exe in EnumerateJavaWExes(root))
                {
                    string rootDir = GetJavaRoot(exe);
                    if (string.IsNullOrEmpty(rootDir) || !seen.Add(rootDir)) continue;

                    var info = FromFileVersionInfo(exe) ?? Probe(exe);
                    if (info == null) continue;

                    // 统一指向 javaw.exe（设置页历史格式，且不弹控制台）
                    info.Path = exe;
                    result.Add(info);
                }
            }
            catch { }
        }

        return result.OrderBy(j => j.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // =====================================================
    // ========= 多源扫描（借鉴 PCL.Core）==================
    // =====================================================

    /// <summary>
    /// 注册表扫描：官方安装器（JavaSoft JDK/JRE、含 WOW6432Node）与品牌 JDK（Azul Zulu、BellSoft Liberica）。
    /// 目录遍历扫不到注册表登记的安装位置，且注册表读取是毫秒级 —— 这是零成本的覆盖补充。
    /// </summary>
    private static void ScanRegistryJava(List<string> roots)
    {
        try
        {
            // 官方 Oracle / OpenJDK 安装器
            foreach (var sub in new[]
                     {
                         @"SOFTWARE\JavaSoft\Java Development Kit",
                         @"SOFTWARE\JavaSoft\Java Runtime Environment",
                         @"SOFTWARE\WOW6432Node\JavaSoft\Java Development Kit",
                         @"SOFTWARE\WOW6432Node\JavaSoft\Java Runtime Environment"
                     })
            {
                try
                {
                    using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(sub);
                    if (key == null) continue;

                    foreach (var name in key.GetSubKeyNames())
                    {
                        using var k = key.OpenSubKey(name);
                        if (k?.GetValue("JavaHome") is not string home) continue;
                        if (string.IsNullOrWhiteSpace(home)) continue;
                        if (home.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;

                        string exe = Path.Combine(home, "bin", "javaw.exe");
                        if (File.Exists(exe)) roots.Add(exe);
                    }
                }
                catch { }   // 单个键无权限/损坏，不影响其余
            }

            // 品牌 JDK：Azul Zulu / BellSoft Liberica（Minecraft 社区常用）
            foreach (var sub in new[]
                     {
                         @"SOFTWARE\Azul Systems\Zulu",
                         @"SOFTWARE\BellSoft\Liberica",
                         @"SOFTWARE\WOW6432Node\Azul Systems\Zulu",
                         @"SOFTWARE\WOW6432Node\BellSoft\Liberica"
                     })
            {
                try
                {
                    using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(sub);
                    if (key == null) continue;

                    foreach (var name in key.GetSubKeyNames())
                    {
                        using var k = key.OpenSubKey(name);
                        if (k?.GetValue("InstallationPath") is not string home) continue;
                        if (string.IsNullOrWhiteSpace(home)) continue;

                        string exe = Path.Combine(home, "bin", "javaw.exe");
                        if (File.Exists(exe)) roots.Add(exe);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Microsoft Store 版 Minecraft 启动器自带的 Java runtime。
    /// 它下载在应用包私有目录里（三级：runtime → 架构 → 版本），
    /// 盘符遍历和 PATH 都覆盖不到 —— 官方启动器用户的 Java 只能从这里找到。
    /// </summary>
    private static void ScanMicrosoftStoreJava(List<string> roots)
    {
        try
        {
            string baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages", "Microsoft.4297127D64EC6_8wekyb3d8bbwe",
                "LocalCache", "Local", "runtime");

            if (!Directory.Exists(baseDir)) return;

            foreach (var runtimeDir in Directory.EnumerateDirectories(baseDir))
            {
                // 第一级：java-runtime-delta / java-runtime-gamma 之类
                if (!Path.GetFileName(runtimeDir).StartsWith("java-runtime", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var archDir in Directory.EnumerateDirectories(runtimeDir))
                {
                    // 第二级：windows-x64 / windows-arm64
                    foreach (var verDir in Directory.EnumerateDirectories(archDir))
                    {
                        // 第三级：版本号
                        string exe = Path.Combine(verDir, "bin", "javaw.exe");
                        if (File.Exists(exe)) roots.Add(exe);
                    }
                }
            }
        }
        catch { }
    }

    /// <summary>优先 java.exe，其次 javaw.exe。</summary>
    private static IEnumerable<string> EnumerateJavaWExes(string candidate)    {
        if (File.Exists(candidate) &&
            (candidate.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase) ||
             candidate.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase)))
        {
            yield return ToJavaW(candidate);
            yield break;
        }

        if (!Directory.Exists(candidate)) yield break;

        string bin = Path.Combine(candidate, "bin");
        if (Directory.Exists(bin) && File.Exists(Path.Combine(bin, "javaw.exe")))
        {
            yield return Path.Combine(bin, "javaw.exe");
            yield break;
        }

        if (File.Exists(Path.Combine(candidate, "javaw.exe")))
        {
            yield return Path.Combine(candidate, "javaw.exe");
            yield break;
        }

        string[] subs;
        try { subs = Directory.GetDirectories(candidate); }
        catch { yield break; }

        foreach (var s in subs)
        {
            string exe = Path.Combine(s, "bin", "javaw.exe");
            if (File.Exists(exe)) yield return exe;
        }
    }

    private static string ToJavaW(string path)
        => path.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase)
            ? path
            : Path.Combine(Path.GetDirectoryName(path) ?? "", "javaw.exe");

    /// <summary>取 javaw.exe 所在的 JDK/JRE 根目录（用于去重）。</summary>
    private static string GetJavaRoot(string javawPath)
    {
        try
        {
            var bin = Path.GetDirectoryName(javawPath);
            return Path.GetDirectoryName(bin) ?? bin;
        }
        catch { return javawPath; }
    }

    /// <summary>
    /// 用文件版本信息解析 Java 版本（不启动进程，扫描快）。
    /// 注意 Oracle 8 的 ProductVersion 形如 1.8.0_401，需走 ParseMajor 兜底。
    /// </summary>
    public static JavaInfo FromFileVersionInfo(string javaExe)
    {
        try
        {
            if (!File.Exists(javaExe)) return null;

            var vi = FileVersionInfo.GetVersionInfo(javaExe);
            string raw = vi.ProductVersion ?? "";
            if (string.IsNullOrEmpty(raw)) return null;

            int major = JavaSelector.ParseMajor(raw);
            if (major <= 0 && vi.ProductMajorPart > 0) major = vi.ProductMajorPart;
            if (major <= 0) return null;

            return new JavaInfo { Path = javaExe, Version = raw, Major = major };
        }
        catch { return null; }
    }

    /// <summary>白名单目录名（与历史实现一致）——决定是否继续下钻。</summary>
    private static readonly string[] JavaDirKeywords =
    {
        "android", "bin", "cache", "client", "corretto", "craft", "data", "eclipse", "env", "file",
        "game", "lib", "idea", "tools", "runtime", "jdk", "jre", "starry", "ssml", "launch",
        "launcher", "pcl", "hmcl", "html", "users", "software", "server", "hotspot", "java", "jbr",
        "jvm", "mc", "minecraft", "microsoft", "mcl", "mclauncher", "mojang", "net",
        "oracle", "program", "roaming", "run", "services", "新建文件夹", "我的世界", "必备", "依赖", "官启",
        "客户", "服务", "应用", "整合", "游戏", "环境", "软件", "运行", "前置", "世界"
    };

    private static readonly string[] JavaDirExcludes =
    {
        "windows", "$recycle.bin", "temp", "programdata", "cache", "downloads", "appdata"
    };

    /// <summary>递归查找 javaw.exe（只下钻命中白名单的目录，控制耗时）。</summary>
    private static void SearchJavaFolder(DirectoryInfo dir, List<string> results)
    {
        try
        {
            if (!dir.Exists) return;
            if (JavaDirExcludes.Any(e => dir.FullName.Contains(e, StringComparison.OrdinalIgnoreCase))) return;

            if (File.Exists(Path.Combine(dir.FullName, "javaw.exe")))
                results.Add(dir.FullName);

            foreach (var sub in dir.EnumerateDirectories())
            {
                if (sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;

                string name = sub.Name.ToLowerInvariant();
                bool parentIsUsers = sub.Parent?.Name.Equals("users", StringComparison.OrdinalIgnoreCase) == true;

                if (parentIsUsers || JavaDirKeywords.Any(k => name.Contains(k, StringComparison.Ordinal)))
                    SearchJavaFolder(sub, results);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch { }
    }
}
