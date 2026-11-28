using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BCL.Page
{
    /// <summary>
    /// 版本自定义名 / 描述（用户自己取的，不改动版本文件夹名）。
    /// 存到 AppData，主页和版本列表都能读到。
    /// </summary>
    public static class VersionMetaStore
    {
        private static string PathFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BasicCraftLauncher", "bcl_version_meta.json");

        private static Dictionary<string, VersionMeta>? _cache;

        public sealed class VersionMeta
        {
            public string DisplayName { get; set; } = "";
            public string Description { get; set; } = "";
        }

        private static Dictionary<string, VersionMeta> All()
        {
            if (_cache != null) return _cache;

            try
            {
                if (File.Exists(PathFile))
                {
                    var dto = JsonSerializer.Deserialize<Dictionary<string, VersionMeta>>(
                        File.ReadAllText(PathFile));
                    if (dto != null)
                    {
                        _cache = new Dictionary<string, VersionMeta>(dto, StringComparer.OrdinalIgnoreCase);
                        return _cache;
                    }
                }
            }
            catch { }

            _cache = new Dictionary<string, VersionMeta>(StringComparer.OrdinalIgnoreCase);
            return _cache;
        }

        public static VersionMeta Get(string versionId)
        {
            if (string.IsNullOrEmpty(versionId)) return new VersionMeta();
            return All().TryGetValue(versionId, out var m) ? m : new VersionMeta();
        }

        public static void Set(string versionId, string displayName, string description)
        {
            if (string.IsNullOrEmpty(versionId)) return;

            var all = All();
            var meta = all.TryGetValue(versionId, out var m) ? m : new VersionMeta();

            meta.DisplayName = (displayName ?? "").Trim();
            meta.Description = (description ?? "").Trim();
            all[versionId] = meta;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathFile)!);
                File.WriteAllText(PathFile,
                    JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        /// <summary>列表里显示用的名字：用户取过就用用户的，否则用文件夹名。</summary>
        public static string GetDisplayName(string versionId)
        {
            var meta = Get(versionId);
            return string.IsNullOrWhiteSpace(meta.DisplayName) ? versionId : meta.DisplayName;
        }
    }

    /// <summary>
    /// 单个版本的设置窗口：左侧边栏（游戏 / 设置 / 模组 / 存档），风格与「更多」界面统一。
    /// </summary>
    public partial class VersionSettingsPage : System.Windows.Controls.Page
    {
        private readonly string _versionId;
        private string _gameDir = "";
        private string _versionDir = "";
        private string _versionJsonPath = "";
        private string _loaderName = "";

        private readonly List<ModEntry> _allMods = new();

        private static readonly HttpClient _http = CreateHttp();
        private static readonly ConcurrentDictionary<string, string> _iconCache = new();
        private static readonly SemaphoreSlim _iconGate = new(4);
        private static string _iconCachePath = "";

        private bool _suppressSave;

        // 模组加载批次：防止「刷新」连点造成两次加载同时改 _allMods
        private int _batchOwner;
        // 已下载好的图标位图，重建列表行时直接复用，不再重新下载
        private static readonly ConcurrentDictionary<string, BitmapSource> _iconBitmaps = new();

        // =====================================================
        // ================== 数据模型 =========================
        // =====================================================
        private sealed class ModEntry
        {
            public string FilePath { get; set; } = "";
            public string FileName { get; set; } = "";
            public string DisplayName { get; set; } = "";
            public string SearchName { get; set; } = "";
            public string VersionText { get; set; } = "";
            public long Size { get; set; }
        }

        private sealed class ModIconCacheDto
        {
            public Dictionary<string, string> Icons { get; set; } = new();
        }

        public VersionSettingsPage() : this(BCL.Page.VersionSelectPage.GetLastVersion() ?? string.Empty) { }

        public VersionSettingsPage(string versionId)
        {
            InitializeComponent();

            _versionId = versionId ?? "";
            _iconCachePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "BasicCraftLauncher", "bcl_mod_icons.json");

            LoadIconCache();

            if (TbPageTitle != null) TbPageTitle.Text = _versionId;
            ResolvePaths();
            LoadVersionMeta();

            // ★ 先填内容，再挂事件，避免填内容时触发保存 → 又回头刷新 → 死循环
            _suppressSave = true;
            Loaded += (s, e) =>
            {
                if (_inited) return;
                _inited = true;

                FillVersionHeader();
                InitializeLaunchSettings();

                if (TbRename != null) TbRename.TextChanged += VersionMeta_Changed;
                if (TbDescribe != null) TbDescribe.TextChanged += VersionMeta_Changed;

                _suppressSave = false;

                _ = LoadModsAsync();
                LoadSaves();
            };

            Unloaded += (s, e) =>
            {
                try
                {
                    _writeBackTimer?.Stop();
                    _writeBackTimer = null;
                    FlushWriteBack();
                }
                catch { }
            };
        }

        private bool _inited;

        private static HttpClient CreateHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            try { c.DefaultRequestHeaders.Add("User-Agent", "BasicCraftLauncher/1.0"); } catch { }
            return c;
        }

        private static string L(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        // =====================================================
        // ================== 路径解析 =========================
        // =====================================================
        private void ResolvePaths()
        {
            // ★ 统一走 GameDirs（与「选择版本」页同基准）：
            //   旧实现 BaseDirectory 优先、CWD 兜底，与选择版本页（只看 CWD）方向相反，
            //   两页各自成立但拼起来就是「选择版本没版本、版本设置有版本」。
            _gameDir = BclLauncher_Core.GameDirs.ResolveMcDir();

            _versionDir = Path.Combine(_gameDir, "versions", _versionId);
            _versionJsonPath = Path.Combine(_versionDir, $"{_versionId}.json");
        }

        private string ModsDir
        {
            get
            {
                try
                {
                    if (IsolationActive()) return Path.Combine(_versionDir, "mods");
                }
                catch { }
                return Path.Combine(_gameDir, "mods");
            }
        }

        private string SavesDir => Path.Combine(_gameDir, "saves");

        private string ResourcePacksDir => Path.Combine(_gameDir, "resourcepacks");

        private string ShaderPacksDir => Path.Combine(_gameDir, "shaderpacks");

        private bool IsolationActive()
        {
            JObject? info = null;
            try
            {
                if (File.Exists(_versionJsonPath))
                    info = JObject.Parse(File.ReadAllText(_versionJsonPath));
            }
            catch { }

            if (info?["bclVersionIsolation"] != null)
                return info["bclVersionIsolation"]!.Value<bool>();

            string mode = BCL.Page.SettingsPage.GameVersionIsolation ?? "隔离所有版本";
            bool releaseLike = IsReleaseLike(info?["type"]?.ToString());

            return mode switch
            {
                "关闭" => false,
                "隔离可安装Mod的版本" => !releaseLike,
                "隔离非正式版" => releaseLike,
                "隔离可安装Mod的版本和非正式版" => true,
                _ => true
            };
        }

        /// <summary>正式版（release）= 纯原版，不可装 Mod。</summary>
        private static bool IsReleaseLike(string? type)
            => string.IsNullOrWhiteSpace(type)
               || type.Equals("release", StringComparison.OrdinalIgnoreCase);

        // =====================================================
        // ================== 版本元数据 =======================
        // =====================================================
        private void LoadVersionMeta()
        {
            try
            {
                if (!File.Exists(_versionJsonPath)) return;

                var json = JObject.Parse(File.ReadAllText(_versionJsonPath));
                string mainClass = json["mainClass"]?.ToString() ?? "";
                string id = json["id"]?.ToString() ?? _versionId;
                string inherits = json["inheritsFrom"]?.ToString() ?? "";

                if (mainClass.Contains("fabricmc", StringComparison.OrdinalIgnoreCase))
                    _loaderName = "Fabric";
                else if (mainClass.Contains("quiltmc", StringComparison.OrdinalIgnoreCase))
                    _loaderName = "Quilt";
                else if (mainClass.Contains("neoforged", StringComparison.OrdinalIgnoreCase))
                    _loaderName = "NeoForge";
                else if (mainClass.Contains("forge", StringComparison.OrdinalIgnoreCase)
                         || mainClass.Contains("bootstraplauncher", StringComparison.OrdinalIgnoreCase))
                    _loaderName = "Forge";
                else
                    _loaderName = L("VerSetVanilla", "原版 / 未知加载器");

                LoaderInfo = string.IsNullOrEmpty(inherits)
                    ? $"MC {id} · {_loaderName}"
                    : $"MC {inherits} · {_loaderName} · {id}";
            }
            catch { }
        }

        private string LoaderInfo { get; set; } = "";

        private void FillVersionHeader()
        {
            var meta = VersionMetaStore.Get(_versionId);
            string shown = string.IsNullOrWhiteSpace(meta.DisplayName) ? _versionId : meta.DisplayName;

            if (TbSideVersion != null) TbSideVersion.Text = shown;
            if (TbSideLoader != null) TbSideLoader.Text = _loaderName;

            if (TbVersionName != null) TbVersionName.Text = shown;
            if (TbVersionLoader != null) TbVersionLoader.Text = LoaderInfo;
            if (TbVersionPath != null) TbVersionPath.Text = _versionDir;

            if (TbRename != null) TbRename.Text = meta.DisplayName;
            if (TbDescribe != null) TbDescribe.Text = meta.Description;

            // ★ 版本图标：与「选择版本」页共用同一套分类图标（草方块/命令方块/圆石/金块）
            try
            {
                var cat = BclLauncher_Core.McVersionClassifier.ClassifyById(_versionId);
                var iconUri = "pack://application:,,,/" + BclLauncher_Core.McVersionClassifier.GetCategoryIcon(cat);
                if (ImgVersionIcon != null)
                    ImgVersionIcon.Source = new BitmapImage(new Uri(iconUri));
            }
            catch { }
        }

        // =====================================================
        // ================== 版本名 / 描述 ====================
        // =====================================================
        private void VersionMeta_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressSave) return;
            SaveVersionMeta();
        }

        /// <summary>
        /// 保存版本名 / 描述。
        /// ★ 注意：这里绝对不能再回写 TbRename / TbDescribe，
        ///   否则就是「打字 → 保存 → 回写 → 又触发 TextChanged」的循环。
        ///   只更新左侧边栏那一行标签。
        /// </summary>
        private void SaveVersionMeta()
        {
            try
            {
                string name = TbRename?.Text ?? "";
                string desc = TbDescribe?.Text ?? "";

                VersionMetaStore.Set(_versionId, name, desc);

                string shown = string.IsNullOrWhiteSpace(name) ? _versionId : name.Trim();
                if (TbVersionName != null) TbVersionName.Text = shown;
                if (TbSideVersion != null) TbSideVersion.Text = shown;
            }
            catch { }
        }

        // =====================================================
        // ================== 侧边栏切换 =======================
        // =====================================================
        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PanelGame == null) return;

            int idx = NavList.SelectedIndex;
            PanelGame.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            PanelSettings.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelMods.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            PanelResourcePacks.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            PanelShaderPacks.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
            PanelSaves.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;

            if (idx == 3) LoadPackList(PackKind.ResourcePack);
            else if (idx == 4) LoadPackList(PackKind.ShaderPack);
            else if (idx == 5) LoadSaves();
        }

        // =====================================================
        // ================== 游戏：快捷方式 ===================
        // =====================================================
        private void BtnOpenVersionFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(_versionDir);

        private void BtnOpenModsFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(ModsDir, create: true);

        private void BtnOpenSavesFolder_Click(object sender, RoutedEventArgs e) => OpenFolder(SavesDir, create: true);

        private void OpenFolder(string path, bool create = false)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;

                if (!Directory.Exists(path))
                {
                    if (!create)
                    {
                        BCL.Controls.AppDialog.Show(Window.GetWindow(this)!,
                            L("VerSetFolderMissing", "文件夹不存在：") + "\n" + path,
                            "!", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                    Directory.CreateDirectory(path);
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                    Verb = "open"
                });
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // =====================================================
        // ================== 游戏：导出启动脚本 ===============
        // =====================================================
        private void BtnExportLaunchScript_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // ★ 让用户自己选导出位置（原来写死到版本目录，用户找不到也没法改）
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = L("VerSetExportScript", "导出启动脚本"),
                    Filter = L("VerSetExportScriptFilter",
                        "批处理文件 (*.bat)|*.bat|所有文件 (*.*)|*.*"),
                    DefaultExt = ".bat",
                    FileName = $"启动_{_versionId}.bat",
                    InitialDirectory = string.IsNullOrEmpty(_versionDir) || !Directory.Exists(_versionDir)
                        ? null
                        : _versionDir
                };

                if (dlg.ShowDialog() != true) return;

                string target = dlg.FileName;
                string javaPath = BCL.Page.SettingsPage.JavaLibrary;
                if (string.IsNullOrWhiteSpace(javaPath)) javaPath = "javaw";

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine($"rem {_versionId} 启动脚本（由 BCL 版本设置导出）");
                sb.AppendLine($"cd /d \"{_gameDir}\"");
                sb.AppendLine();
                sb.AppendLine("rem 用启动器启动时不需要这个脚本；下面是直接调用 Java 的示例。");
                sb.AppendLine($"\"{javaPath}\" ^");
                sb.AppendLine($"  -Xmx{BCL.Page.SettingsPage.MaxMemoryMB}M ^");
                sb.AppendLine("  -cp \"libraries\\*\" ^");
                sb.AppendLine("  ${MAIN_CLASS} ^");
                sb.AppendLine("  --username Player --version " + _versionId);
                sb.AppendLine();
                sb.AppendLine("pause");

                File.WriteAllText(target, sb.ToString(), System.Text.Encoding.UTF8);

                BclLogger.Log($"版本设置：启动脚本已导出到 {target}");
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!,
                    L("VerSetExportDone", "已导出到：") + "\n" + target,
                    "OK", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // =====================================================
        // ================== 游戏：补全核心文件 ===============
        // =====================================================
        private async void BtnRepairFiles_Click(object sender, RoutedEventArgs e)
        {
            BtnRepairFiles.IsEnabled = false;
            string old = BtnRepairFiles.Content?.ToString() ?? "";

            try
            {
                ModsLoading.Show(L("VerSetRepairing", "正在补全核心文件"), 10);
                BtnRepairFiles.Content = L("VerSetRepairing", "正在补全...");

                await EnsureCoreFilesAsync(_versionId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                ModsLoading.Hide();
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!,
                    L("VerSetRepairDone", "核心文件检查完成。"),
                    "OK", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ModsLoading.Hide();
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnRepairFiles.Content = old;
                BtnRepairFiles.IsEnabled = true;
            }
        }

        /// <summary>
        /// 与主页启动流程一致的检查：缺 json / jar 就补下来，父版本递归检查。
        /// </summary>
        private async System.Threading.Tasks.Task EnsureCoreFilesAsync(string version, HashSet<string> visited)
        {
            if (string.IsNullOrWhiteSpace(version)) throw new Exception("版本号为空");
            if (visited.Contains(version)) throw new Exception($"检测到循环继承：{version}");
            visited.Add(version);

            string versionDir = Path.Combine(_gameDir, "versions", version);
            string jsonPath = Path.Combine(versionDir, $"{version}.json");
            Directory.CreateDirectory(versionDir);

            if (!File.Exists(jsonPath))
                await DownloadVanillaJsonAsync(version, jsonPath);

            var info = JObject.Parse(File.ReadAllText(jsonPath));
            string? inheritsFrom = info["inheritsFrom"]?.ToString();

            if (!string.IsNullOrWhiteSpace(inheritsFrom) &&
                string.Equals(inheritsFrom, version, StringComparison.OrdinalIgnoreCase))
            {
                await DownloadVanillaJsonAsync(version, jsonPath);
                info = JObject.Parse(File.ReadAllText(jsonPath));
                inheritsFrom = info["inheritsFrom"]?.ToString();
            }

            if (!string.IsNullOrWhiteSpace(inheritsFrom) &&
                !string.Equals(inheritsFrom, version, StringComparison.OrdinalIgnoreCase))
            {
                await EnsureCoreFilesAsync(inheritsFrom, visited);
                return;
            }

            string jarPath = Path.Combine(versionDir, $"{version}.jar");
            if (!File.Exists(jarPath) || new FileInfo(jarPath).Length == 0)
            {
                string? clientUrl = info["downloads"]?["client"]?["url"]?.ToString();
                if (string.IsNullOrEmpty(clientUrl))
                {
                    await DownloadVanillaJsonAsync(version, jsonPath);
                    info = JObject.Parse(File.ReadAllText(jsonPath));
                    clientUrl = info["downloads"]?["client"]?["url"]?.ToString();
                    if (string.IsNullOrEmpty(clientUrl))
                        throw new Exception($"找不到客户端 jar（{version}）");
                }

                byte[] bytes = await _http.GetByteArrayAsync(clientUrl);
                await File.WriteAllBytesAsync(jarPath, bytes);
            }
        }

        private static async System.Threading.Tasks.Task DownloadVanillaJsonAsync(string version, string jsonPath)
        {
            const string manifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
            string manifestJson = await _http.GetStringAsync(manifestUrl);
            var manifest = JObject.Parse(manifestJson);

            var targetVer = (manifest["versions"] as JArray)?
                .FirstOrDefault(v => v["id"]?.ToString() == version) as JObject;

            if (targetVer == null) throw new Exception($"未找到游戏版本 {version}");

            string? url = targetVer["url"]?.ToString();
            if (string.IsNullOrEmpty(url)) throw new Exception("无法获取版本信息 URL");

            string jsonText = await _http.GetStringAsync(url);
            await File.WriteAllTextAsync(jsonPath, jsonText);
        }

        // =====================================================
        // ================== 游戏：删除版本 ===================
        // =====================================================
        private void BtnDeleteVersion_Click(object sender, RoutedEventArgs e)
        {
            string? current = BCL.Page.VersionSelectPage.GetLastVersion();
            bool isCurrent = string.Equals(current, _versionId, StringComparison.OrdinalIgnoreCase);

            // ★ 原实现把"当前版本"直接挡回去（"请先切换到别的版本再删除"）——
            //   但版本设置页只能打开"当前版本"，用户于是被推进死胡同：
            //   想删 A → A 是当前版本不让删 → 切到 B → 又进不了 A 的设置页 → 永远删不掉。
            //   现在允许删除当前版本：删除后自动把选择切到剩下的第一个版本（与删账户同思路）。
            string confirmMsg = isCurrent
                ? string.Format(L("VerSetDeleteConfirmCurrent",
                      "确定要删除版本「{0}」吗？\n\n这是当前选择的版本，删除后会自动切换到其他版本。\n此操作会删除整个版本文件夹，不可恢复。"),
                      _versionId)
                : string.Format(L("VerSetDeleteConfirm",
                      "确定要删除版本「{0}」吗？\n\n此操作会删除整个版本文件夹，不可恢复。"), _versionId);

            var confirm = BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, confirmMsg,
                L("VerSetDeleteVersion", "删除版本"),
                MessageBoxButton.OKCancel, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.OK) return;

            try
            {
                if (Directory.Exists(_versionDir))
                    Directory.Delete(_versionDir, true);

                // 删的是当前版本 → 自动切到剩下的第一个；一个不剩就清空"上次选择"
                if (isCurrent)
                {
                    try
                    {
                        var versionsDir = BclLauncher_Core.GameDirs.ResolveVersionsDir();
                        var remaining = Directory.Exists(versionsDir)
                            ? Directory.GetDirectories(versionsDir)
                                .Select(System.IO.Path.GetFileName)
                                .Where(n => !string.IsNullOrEmpty(n))
                                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                                .ToList()
                            : new List<string?>();
                        BCL.Page.VersionSelectPage.SaveLastVersion(remaining.Count > 0 ? remaining[0]! : "");
                        BclLogger.Log($"版本设置：删除当前版本 {_versionId}，当前版本切换为 {(remaining.Count > 0 ? remaining[0] : "（无）")}");
                    }
                    catch { }
                }

                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, L("VerSetDeleteDone", "版本已删除。"), "OK",
                    MessageBoxButton.OK, MessageBoxImage.Information);

                GoBack();
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // =====================================================
        // ================== 设置页 ===========================
        // =====================================================
        private void InitializeLaunchSettings()
        {
            _suppressSave = true;
            try
            {
                // 版本隔离（Content=本地化显示，Tag=规范值）
                var isoItems = new (string Key, string Fallback, string Value)[]
                {
                    ("SetVerIsoOff",            "关闭",                          "关闭"),
                    ("SetVerIsoMod",            "隔离可安装Mod的版本",           "隔离可安装Mod的版本"),
                    ("SetVerIsoNonRelease",     "隔离非正式版",                  "隔离非正式版"),
                    ("SetVerIsoModNonRelease",  "隔离可安装Mod的版本和非正式版", "隔离可安装Mod的版本和非正式版"),
                    ("SetVerIsoAll",            "隔离所有版本",                  "隔离所有版本")
                };

                CbIsolation.Items.Clear();
                foreach (var it in isoItems)
                    CbIsolation.Items.Add(new ComboBoxItem { Content = L(it.Key, it.Fallback), Tag = it.Value });

                CbIsolation.SelectedIndex = 4;

                string iso = BCL.Page.SettingsPage.GameVersionIsolation ?? "隔离所有版本";
                for (int i = 0; i < CbIsolation.Items.Count; i++)
                {
                    if ((CbIsolation.Items[i] as ComboBoxItem)?.Tag?.ToString() == iso)
                    {
                        CbIsolation.SelectedIndex = i;
                        break;
                    }
                }

                // 窗口标题
                TbWindowTitle.Text = BCL.Page.SettingsPage.GameWindowTitle ?? "";

                // 启动器可见性
                // ★ Content 放本地化显示文本，Tag 放规范值（设置页比较用的中文），
                //   否则切到英文后 "内容 == GameLauncherVisibility" 永远不成立。
                var visItems = new (string Key, string Fallback, string Value)[]
                {
                    ("SetVisKeep",        "游戏启动后仍保持不变",           "游戏启动后仍保持不变"),
                    ("SetVisMinimize",    "游戏启动后最小化",               "游戏启动后最小化"),
                    ("SetVisHideClose",   "游戏启动后隐藏，游戏退出后自动关闭", "游戏启动后隐藏，游戏退出后自动关闭"),
                    ("SetVisHideReopen",  "游戏启动后隐藏，游戏退出后重新打开", "游戏启动后隐藏，游戏退出后重新打开"),
                    ("SetVisClose",       "游戏启动后立即关闭",             "游戏启动后立即关闭")
                };

                CbVisibility.Items.Clear();
                foreach (var it in visItems)
                    CbVisibility.Items.Add(new ComboBoxItem { Content = L(it.Key, it.Fallback), Tag = it.Value });

                CbVisibility.SelectedIndex = 0;

                string vis = BCL.Page.SettingsPage.GameLauncherVisibility ?? "";
                for (int i = 0; i < CbVisibility.Items.Count; i++)
                {
                    if ((CbVisibility.Items[i] as ComboBoxItem)?.Tag?.ToString() == vis)
                    {
                        CbVisibility.SelectedIndex = i;
                        break;
                    }
                }

                // 进程优先级（Content=本地化显示，Tag=规范值）
                var prioItems = new (string Key, string Fallback, string Value)[]
                {
                    ("SetPrioLow",          "低",         "低"),
                    ("SetPrioBelowNormal",  "低于正常",   "低于正常"),
                    ("SetPrioNormal",       "中（平衡）", "中（平衡）"),
                    ("SetPrioAboveNormal",  "高于正常",   "高于正常"),
                    ("SetPrioHigh",         "高",         "高"),
                    ("SetPrioRealtime",     "实时",       "实时")
                };

                CbPriority.Items.Clear();
                foreach (var it in prioItems)
                    CbPriority.Items.Add(new ComboBoxItem { Content = L(it.Key, it.Fallback), Tag = it.Value });

                CbPriority.SelectedIndex = 2;

                string prio = BCL.Page.SettingsPage.GameProcessPriority ?? "";
                for (int i = 0; i < CbPriority.Items.Count; i++)
                {
                    if ((CbPriority.Items[i] as ComboBoxItem)?.Tag?.ToString() == prio)
                    {
                        CbPriority.SelectedIndex = i;
                        break;
                    }
                }

                // 窗口尺寸（同样用 Content=显示文本、Tag=规范值）
                var sizeItems = new (string Key, string Fallback, string Value)[]
                {
                    ("SetWinDefault",       "默认",             "默认"),
                    ("SetWinFullscreen",    "全屏",             "全屏"),
                    ("SetWinMaximized",     "最大化",           "最大化"),
                    ("SetWinMatchLauncher", "与启动器尺寸一致", "与启动器尺寸一致"),
                    ("SetWinCustom",        "自定义尺寸",       "自定义尺寸")
                };

                CbWindowSize.Items.Clear();
                foreach (var it in sizeItems)
                    CbWindowSize.Items.Add(new ComboBoxItem { Content = L(it.Key, it.Fallback), Tag = it.Value });

                CbWindowSize.SelectedIndex = 0;

                string size = BCL.Page.SettingsPage.GameWindowSize ?? "";
                for (int i = 0; i < CbWindowSize.Items.Count; i++)
                {
                    if ((CbWindowSize.Items[i] as ComboBoxItem)?.Tag?.ToString() == size)
                    {
                        CbWindowSize.SelectedIndex = i;
                        break;
                    }
                }

                // 内存
                int mem = Math.Clamp(BCL.Page.SettingsPage.MaxMemoryMB, (int)SldMemory.Minimum, (int)SldMemory.Maximum);
                SldMemory.Value = mem;
                TbMemoryValue.Text = $"{mem} MB";
            }
            finally
            {
                _suppressSave = false;
            }
        }

        private void LaunchSetting_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSave) return;
            QueueWriteBack();
        }

        private void WindowTitle_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressSave) return;
            QueueWriteBack();
        }

        private void Memory_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            int mb = (int)e.NewValue;
            if (TbMemoryValue != null) TbMemoryValue.Text = $"{mb} MB";

            if (_suppressSave) return;
            QueueWriteBack();
        }

        // =====================================================
        // ★ 防抖：拖动滑块 / 打字时不每次都写文件
        // =====================================================
        private DispatcherTimer? _writeBackTimer;

        private void QueueWriteBack()
        {
            _writeBackTimer?.Stop();
            _writeBackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _writeBackTimer.Tick += (s, e) =>
            {
                _writeBackTimer?.Stop();
                _writeBackTimer = null;
                FlushWriteBack();
            };
            _writeBackTimer.Start();
        }

        private void FlushWriteBack()
        {
            try
            {
                // ★ 取 Tag（规范值），不是 Content（本地化显示文本）
                if (CbIsolation?.SelectedItem is ComboBoxItem iso && iso.Tag is string isoText)
                    BCL.Page.SettingsPage.SetGameVersionIsolation(isoText);

                if (CbVisibility?.SelectedItem is ComboBoxItem vis && vis.Tag is string visText)
                    BCL.Page.SettingsPage.SetGameLauncherVisibility(visText);

                if (CbPriority?.SelectedItem is ComboBoxItem prio && prio.Tag is string prioText)
                    BCL.Page.SettingsPage.SetGameProcessPriority(prioText);

                if (CbWindowSize?.SelectedItem is ComboBoxItem size && size.Tag is string sizeText)
                    BCL.Page.SettingsPage.SetGameWindowSize(sizeText);

                if (TbWindowTitle != null)
                    BCL.Page.SettingsPage.SetGameWindowTitle(TbWindowTitle.Text ?? "");

                if (SldMemory != null)
                    BCL.Page.SettingsPage.SetMaxMemoryMB((int)SldMemory.Value);
            }
            catch { }
        }



        // =====================================================
        // ================== 模组 =============================
        // =====================================================
        private void BtnModsRefresh_Click(object sender, RoutedEventArgs e) => _ = LoadModsAsync();

        private void TbModSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TbModSearchPlaceholder != null)
                TbModSearchPlaceholder.Visibility = string.IsNullOrEmpty(TbModSearch.Text)
                    ? Visibility.Visible : Visibility.Collapsed;

            ApplyModFilter();
        }

        private async System.Threading.Tasks.Task LoadModsAsync()
        {
            int token = ++_batchOwner;

            _allMods.Clear();

            try
            {
                ModsLoading.Show(L("VerSetModScanning", "正在扫描模组..."), 10);

                string dir = ModsDir;
                if (Directory.Exists(dir))
                {
                    foreach (var file in Directory.GetFiles(dir, "*.jar", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            var fi = new FileInfo(file);
                            _allMods.Add(new ModEntry
                            {
                                FilePath = file,
                                FileName = fi.Name,
                                DisplayName = Path.GetFileNameWithoutExtension(fi.Name),
                                SearchName = ExtractSearchName(Path.GetFileNameWithoutExtension(fi.Name)),
                                VersionText = ExtractVersionText(Path.GetFileNameWithoutExtension(fi.Name)),
                                Size = fi.Length
                            });
                        }
                        catch { }
                    }

                    // 已禁用的模组（.jar.disabled）
                    foreach (var file in Directory.GetFiles(dir, "*.jar.disabled", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            var fi = new FileInfo(file);
                            string name = Path.GetFileNameWithoutExtension(fi.Name);
                            string baseName = Path.GetFileNameWithoutExtension(name);
                            _allMods.Add(new ModEntry
                            {
                                FilePath = file,
                                FileName = fi.Name,
                                DisplayName = baseName + "  (已禁用)",
                                SearchName = ExtractSearchName(baseName),
                                VersionText = ExtractVersionText(baseName),
                                Size = fi.Length
                            });
                        }
                        catch { }
                    }
                }

                if (token != _batchOwner) return;

                _allMods.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

                // 先用已有缓存把列表显示出来，避免等图标时白屏
                ApplyModFilter();
                ModsLoading.Hide();

                // 再后台解析缺图标的
                ModsLoading.Show(L("VerSetModIcons", "正在获取模组图标..."), 40);
                await ResolveIconsAsync(token);

                if (token != _batchOwner) return;

                ModsLoading.Hide();
                ApplyModFilter();
            }
            catch (Exception ex)
            {
                if (token == _batchOwner)
                {
                    ModsLoading.Hide();
                    BclLogger.Warn($"版本设置：加载模组失败 {ex.Message}");
                }
            }
        }

        private void ApplyModFilter()
        {
            if (ModListPanel == null) return;

            string query = (TbModSearch?.Text ?? "").Trim();
            var list = string.IsNullOrEmpty(query)
                ? _allMods
                : _allMods.Where(m =>
                    m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || m.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

            BuildModRows(list);
        }

        private void BuildModRows(IList<ModEntry> list)
        {
            ModListPanel.Children.Clear();

            if (TbModCount != null)
            {
                TbModCount.Text = string.Format(
                    L("VerSetModCount", "共 {0} 个模组"), list.Count);
            }

            if (TbModEmpty != null)
            {
                TbModEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                TbModEmpty.Text = _allMods.Count == 0
                    ? L("VerSetModEmpty", "这个版本的 mods 文件夹里还没有模组")
                    : L("VerSetModNoMatch", "没有匹配的模组");
            }

            foreach (var mod in list)
                ModListPanel.Children.Add(BuildModRow(mod));
        }

        private Border BuildModRow(ModEntry mod)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand,
                Tag = mod
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 图标
            var iconBorder = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7)),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };

            var iconGrid = new Grid();
            iconGrid.Children.Add(new TextBlock
            {
                Text = "📦",
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });

            var iconImg = new Image { Stretch = Stretch.UniformToFill };
            iconGrid.Children.Add(iconImg);
            iconBorder.Child = iconGrid;

            // 图标已下载好就直接用；没下载好就显示兜底 📦
            if (_iconBitmaps.TryGetValue(mod.FileName, out var iconBmp))
                iconImg.Source = iconBmp;

            Grid.SetColumn(iconBorder, 0);
            grid.Children.Add(iconBorder);

            // 文字
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = mod.DisplayName,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            string detail = string.IsNullOrEmpty(mod.VersionText)
                ? mod.FileName
                : $"{mod.VersionText} · {mod.FileName}";

            text.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            });

            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            // 大小
            var sizeText = new TextBlock
            {
                Text = FormatSize(mod.Size),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0)
            };
            Grid.SetColumn(sizeText, 2);
            grid.Children.Add(sizeText);

            // ★ 显式删除按钮（不只靠右键菜单）
            var delBtn = new Button
            {
                Content = L("VerSetModDelete", "删除"),
                FontSize = 12,
                Padding = new Thickness(12, 5, 12, 5),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                Foreground = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xFE, 0xCA, 0xCA)),
                BorderThickness = new Thickness(1),
                Tag = mod
            };
            delBtn.Click += ModDelete_Click;
            Grid.SetColumn(delBtn, 3);
            grid.Children.Add(delBtn);

            row.Child = grid;
            row.MouseLeftButtonUp += ModRow_MouseLeftButtonUp;

            return row;
        }

        private void ModDelete_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button b || b.Tag is not ModEntry mod) return;
            DeleteMod(mod);
        }

        private void DeleteMod(ModEntry mod)
        {
            var r = BCL.Controls.AppDialog.Show(Window.GetWindow(this)!,
                string.Format(L("VerSetModDeleteConfirm", "确定删除「{0}」吗？"), mod.FileName),
                L("VerSetModDelete", "删除模组"),
                MessageBoxButton.OKCancel, MessageBoxImage.Warning);

            if (r != MessageBoxResult.OK) return;

            try
            {
                File.Delete(mod.FilePath);
                _allMods.Remove(mod);
                ApplyModFilter();
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ModRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border row || row.Tag is not ModEntry mod) return;
            ShowModMenu(row, mod);
        }

        private void ShowModMenu(Border anchor, ModEntry mod)
        {
            var menu = new ContextMenu();
            menu.SetResourceReference(Control.FontFamilyProperty, "AppFont");

            var openItem = new MenuItem { Header = L("VerSetModOpenFolder", "打开所在文件夹") };
            openItem.Click += (s, e) =>
            {
                try
                {
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{mod.FilePath}\"");
                }
                catch { }
            };
            menu.Items.Add(openItem);

            var delItem = new MenuItem { Header = L("VerSetModDelete", "删除这个模组"), Foreground = Brushes.Red };
            delItem.Click += (s, e) => DeleteMod(mod);
            menu.Items.Add(delItem);

            menu.PlacementTarget = anchor;
            menu.IsOpen = true;
        }

        // =====================================================
        // ================== 资源包 / 光影 =====================
        // =====================================================
        private enum PackKind { ResourcePack, ShaderPack }

        private string PackDirOf(PackKind kind)
            => kind == PackKind.ResourcePack ? ResourcePacksDir : ShaderPacksDir;

        private void BtnResourcePacksRefresh_Click(object sender, RoutedEventArgs e) => LoadPackList(PackKind.ResourcePack);
        private void BtnShaderPacksRefresh_Click(object sender, RoutedEventArgs e) => LoadPackList(PackKind.ShaderPack);

        private void BtnOpenResourcePacksFolder_Click(object sender, RoutedEventArgs e)
            => OpenFolder(ResourcePacksDir, create: true);

        private void BtnOpenShaderPacksFolder_Click(object sender, RoutedEventArgs e)
            => OpenFolder(ShaderPacksDir, create: true);

        /// <summary>
        /// 列出资源包 / 光影。两者都可能是「文件夹」或「.zip 文件」，都要列。
        /// </summary>
        private void LoadPackList(PackKind kind)
        {
            var panel = kind == PackKind.ResourcePack ? ResourcePackListPanel : ShaderPackListPanel;
            var emptyTip = kind == PackKind.ResourcePack ? TbResourcePackEmpty : TbShaderPackEmpty;

            if (panel == null) return;

            panel.Children.Clear();

            string dir = PackDirOf(kind);
            var items = new List<PackEntry>();

            try
            {
                if (Directory.Exists(dir))
                {
                    var di = new DirectoryInfo(dir);

                    foreach (var d in di.GetDirectories())
                    {
                        items.Add(new PackEntry
                        {
                            Name = d.Name,
                            Path = d.FullName,
                            IsFolder = true,
                            Size = -1,
                            Modified = d.LastWriteTime
                        });
                    }

                    foreach (var f in di.GetFiles())
                    {
                        string ext = f.Extension.ToLowerInvariant();
                        if (ext != ".zip" && ext != ".jar") continue;

                        items.Add(new PackEntry
                        {
                            Name = Path.GetFileNameWithoutExtension(f.Name),
                            Path = f.FullName,
                            IsFolder = false,
                            Size = f.Length,
                            Modified = f.LastWriteTime
                        });
                    }
                }
            }
            catch { }

            items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            if (emptyTip != null)
                emptyTip.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var p in items)
                panel.Children.Add(BuildPackRow(p));
        }

        private sealed class PackEntry
        {
            public string Name { get; set; } = "";
            public string Path { get; set; } = "";
            public bool IsFolder { get; set; }
            public long Size { get; set; }
            public DateTime Modified { get; set; }
        }

        private Border BuildPackRow(PackEntry p)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 图标：能读到包里的 pack.png 就用它
            var iconBorder = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7)),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };

            var holder = new Grid();
            holder.Children.Add(new TextBlock
            {
                Text = p.IsFolder ? "🗀" : "🗜",
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
            });

            var packIcon = TryLoadPackIcon(p);
            if (packIcon != null)
                holder.Children.Add(new Image { Source = packIcon, Stretch = Stretch.UniformToFill });

            iconBorder.Child = holder;
            Grid.SetColumn(iconBorder, 0);
            grid.Children.Add(iconBorder);

            // 文字
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = p.Name,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            string kindText = p.IsFolder ? L("VerSetPackFolder", "文件夹") : FormatSize(p.Size);
            text.Children.Add(new TextBlock
            {
                Text = $"{kindText} · " + p.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                Margin = new Thickness(0, 3, 0, 0)
            });

            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            // 打开按钮
            var openBtn = new Button
            {
                Content = L("VerSetOpen", "打开"),
                FontSize = 12,
                Padding = new Thickness(12, 5, 12, 5),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.White,
                Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB)),
                BorderThickness = new Thickness(1)
            };
            openBtn.Click += (s, e) => OpenPath(p.Path, p.IsFolder);
            Grid.SetColumn(openBtn, 2);
            grid.Children.Add(openBtn);

            row.Child = grid;
            return row;
        }

        /// <summary>读包里的 pack.png（文件夹直接读文件，zip 从条目里读）。</summary>
        private static BitmapSource? TryLoadPackIcon(PackEntry p)
        {
            try
            {
                if (p.IsFolder)
                {
                    string icon = Path.Combine(p.Path, "pack.png");
                    if (File.Exists(icon)) return TryLoadBitmap(icon);
                    return null;
                }

                using var zip = System.IO.Compression.ZipFile.OpenRead(p.Path);
                var entry = zip.Entries.FirstOrDefault(en =>
                    en.FullName.Equals("pack.png", StringComparison.OrdinalIgnoreCase));

                if (entry == null) return null;

                using var s = entry.Open();
                var ms = new MemoryStream();
                s.CopyTo(ms);
                ms.Position = 0;
                return DecodeBitmap(ms);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>打开文件或文件夹（文件用 explorer /select 定位）。</summary>
        private void OpenPath(string path, bool isFolder)
        {
            try
            {
                if (isFolder)
                {
                    OpenFolder(path);
                    return;
                }

                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            catch (Exception ex)
            {
                BCL.Controls.AppDialog.Show(Window.GetWindow(this)!, ex.Message, "!",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static BitmapSource? TryLoadBitmap(string file)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(file, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static BitmapSource? DecodeBitmap(Stream s)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = s;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        // =====================================================
        // ================== 返回 =============================
        // =====================================================
        private void BtnBack_Click(object sender, RoutedEventArgs e) => GoBack();

        private void GoBack()
        {
            try
            {
                if (NavigationService?.CanGoBack == true)
                    NavigationService.GoBack();
                else
                    NavigationService?.Navigate(new BCL.Page.HomePage());
            }
            catch { }
        }

        // =====================================================
        // ================== 模组图标 =========================
        // =====================================================
        private async System.Threading.Tasks.Task ResolveIconsAsync(int token)
        {
            var pending = _allMods
                .Where(m => !string.IsNullOrWhiteSpace(m.SearchName))
                .Where(m => !_iconBitmaps.ContainsKey(m.FileName))
                .ToList();

            if (pending.Count == 0) return;

            var tasks = pending.Select(async mod =>
            {
                await _iconGate.WaitAsync();
                try
                {
                    if (token != _batchOwner) return;

                    string? url = await LookupIconAsync(mod.FileName, mod.SearchName);
                    if (string.IsNullOrEmpty(url)) return;

                    var bmp = await TryDownloadImageAsync(url!);
                    if (bmp != null)
                        _iconBitmaps[mod.FileName] = bmp;
                }
                catch { }
                finally
                {
                    _iconGate.Release();
                }
            });

            try
            {
                await System.Threading.Tasks.Task.WhenAll(tasks);
            }
            catch { }

            SaveIconCache();
        }

        private static async System.Threading.Tasks.Task<string?> LookupIconAsync(string fileName, string searchName)
        {
            if (_iconCache.TryGetValue(fileName, out var cached))
                return string.IsNullOrEmpty(cached) ? null : cached;

            string query = Uri.EscapeDataString(searchName);
            string url = $"https://api.modrinth.com/v2/search?query={query}&limit=1&facets=[[\"project_type:mod\"]]";

            string icon = "";
            try
            {
                var resp = await _http.GetAsync(url);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    var obj = JObject.Parse(json);
                    icon = (obj["hits"] as JArray)?.FirstOrDefault()?["icon_url"]?.ToString() ?? "";
                }
            }
            catch { }

            _iconCache[fileName] = icon;
            return string.IsNullOrEmpty(icon) ? null : icon;
        }

        private static void LoadIconCache()
        {
            try
            {
                if (!File.Exists(_iconCachePath)) return;

                var dto = JsonSerializer.Deserialize<ModIconCacheDto>(File.ReadAllText(_iconCachePath));
                if (dto?.Icons == null) return;

                foreach (var kv in dto.Icons)
                    _iconCache[kv.Key] = kv.Value ?? "";
            }
            catch { }
        }

        private static void SaveIconCache()
        {
            try
            {
                var dto = new ModIconCacheDto();
                foreach (var kv in _iconCache)
                    dto.Icons[kv.Key] = kv.Value;

                Directory.CreateDirectory(Path.GetDirectoryName(_iconCachePath)!);
                File.WriteAllText(_iconCachePath,
                    JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private static readonly HttpClient _iconHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        /// <summary>
        /// 下载并解码成可跨线程复用的位图。失败返回 null（调用方落到 📦 兜底图标）。
        /// </summary>
        private static async System.Threading.Tasks.Task<BitmapSource?> TryDownloadImageAsync(string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return null;
                byte[] bytes = await _iconHttp.GetByteArrayAsync(url);
                if (bytes.Length == 0) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        // =====================================================
        // ================== 存档 =============================
        // =====================================================
        private void BtnSavesRefresh_Click(object sender, RoutedEventArgs e) => LoadSaves();

        private void LoadSaves()
        {
            if (SaveListPanel == null) return;

            SaveListPanel.Children.Clear();

            var dirs = new List<DirectoryInfo>();
            try
            {
                if (Directory.Exists(SavesDir))
                    dirs.AddRange(new DirectoryInfo(SavesDir).GetDirectories());
            }
            catch { }

            dirs.Sort((a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));

            if (TbSaveEmpty != null)
                TbSaveEmpty.Visibility = dirs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var d in dirs)
                SaveListPanel.Children.Add(BuildSaveRow(d));
        }

        private Border BuildSaveRow(DirectoryInfo dir)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();

            string name = dir.Name;
            string iconPath = Path.Combine(dir.FullName, "icon.png");
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };

            // 存档图标：优先读存档里的 icon.png（原版存档都有），没有就画个占位方块
            var iconBorder = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7)),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };

            var holder = new Grid();
            holder.Children.Add(new TextBlock
            {
                Text = "🗺",
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8))
            });

            if (File.Exists(iconPath))
            {
                var bmp = TryLoadBitmap(iconPath);
                if (bmp != null)
                {
                    holder.Children.Add(new Image
                    {
                        Source = bmp,
                        Stretch = Stretch.UniformToFill
                    });
                }
            }

            iconBorder.Child = holder;
            titleRow.Children.Add(iconBorder);

            titleRow.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            text.Children.Add(titleRow);
            text.Children.Add(new TextBlock
            {
                Text = string.Format(L("VerSetSaveModified", "最后修改：{0}"),
                    dir.LastWriteTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                Margin = new Thickness(0, 4, 0, 0)
            });

            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            var openBtn = new Button
            {
                Content = L("VerSetOpen", "打开"),
                Padding = new Thickness(12, 5, 12, 5),
                FontSize = 12,
                Cursor = Cursors.Hand,
                Background = Brushes.White,
                Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB)),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Tag = dir.FullName
            };
            openBtn.Click += (s, e) => OpenFolder(dir.FullName);

            Grid.SetColumn(openBtn, 1);
            grid.Children.Add(openBtn);

            row.Child = grid;
            return row;
        }

        // =====================================================
        // ================== 工具 =============================
        // =====================================================
        private static string ExtractSearchName(string baseName)
        {
            string s = baseName;

            // 去掉 Mod 管理样式加的中文前缀，例如 【机械动力】create-1.21.1-6.0.4
            int close = s.IndexOf('】');
            if (s.StartsWith("【") && close > 0) s = s[(close + 1)..];

            close = s.IndexOf(']');
            if (s.StartsWith("[") && close > 0) s = s[(close + 1)..];

            // 去掉常见加载器后缀
            s = System.Text.RegularExpressions.Regex.Replace(s, @"-(fabric|forge|neoforge|quilt|common|universal)$",
                "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // 去掉 -1.21.1 / -0.19.5 这类版本尾巴
            s = System.Text.RegularExpressions.Regex.Replace(s, @"-\d+(\.\d+)+.*$", "");

            // 去掉 mc1.21 这类前缀
            s = System.Text.RegularExpressions.Regex.Replace(s, @"^mc\d+(\.\d+)*", "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            s = s.Replace('_', ' ').Replace('-', ' ').Trim();

            return string.IsNullOrWhiteSpace(s) ? baseName : s;
        }

        private static string ExtractVersionText(string baseName)
        {
            var m = System.Text.RegularExpressions.Regex.Match(baseName, @"\d+(\.\d+)+[A-Za-z0-9\-\.]*");
            return m.Success ? m.Value : "";
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024L) return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " B";
        }
    }
}
