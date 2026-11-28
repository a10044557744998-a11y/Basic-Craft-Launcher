using System.IO;
using System.Linq;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Page
{
    /// <summary>
    /// 下载详情页：
    /// - Modrinth 资源：图标 + 加载器标签 + 简介，下面「游戏版本」→「模组版本」下拉 → 下载。
    /// - 原版游戏：加载器下拉 + 实例名（可选），走 DownloadPage 完整下载流程。
    /// 点「下载」后进入「下载管理」看进度 / 速度（本页不显示进度条）。
    /// </summary>
    public partial class DownloadDetailPage : WpfPage
    {
        private ModItem? _item;
        private GameVersionItem? _gameVer;
        private DownloadPage? _host;
        private string _iconUrl = "";

        private readonly List<ModVerInfo> _modVersions = new();

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        /// <summary>防重入：已发起过下载后，再点按钮 = 跳转下载管理。</summary>
        private bool _downloadStarted;

        private sealed class ModVerInfo
        {
            public string VersionNumber = "";
            public string Name = "";
            public string[] GameVersions = Array.Empty<string>();
            public string FileName = "";
            public string DownloadUrl = "";
            /// <summary>该版本声明的前置（Modrinth dependencies / CurseForge relationships）。</summary>
            public List<ModDependency> Dependencies = new();
        }

        /// <summary>
        /// 一个前置依赖。两种源共用：
        ///   Modrinth   —— version.dependencies[]（version_id 或 project_id 至少有一个）
        ///   CurseForge —— /mods/{id}/relationships 里 relationType=3 的项
        /// </summary>
        private sealed class ModDependency
        {
            /// <summary>展示名（拉不到就显示占位）。</summary>
            public string Title = "";
            /// <summary>Modrinth 的 project_id / CurseForge 的 modId（数字）。</summary>
            public string ProjectId = "";
            /// <summary>该前置要求的版本号说明（Modrinth 才有）。</summary>
            public string VersionId = "";
            /// <summary>依赖种类：required / optional / incompatible / embedded。</summary>
            public string Kind = "required";

            public bool IsRequired => Kind is "required" or "embedded";
        }

        private static string L(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        private static string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }

        // =====================================================
        // ================== 构造 =============================
        // =====================================================

        /// <summary>Modrinth / CurseForge 资源模式。</summary>
        public DownloadDetailPage(ModItem item)
        {
            InitializeComponent();
            _item = item;

            TbTitle.Text = item.Title ?? "";
            GamePanel.Visibility = Visibility.Collapsed;
            ModrinthPanel.Visibility = Visibility.Visible;
            TbLoaders.Visibility = Visibility.Collapsed;

            bool fromCurseForge = item.Source == "curseforge";
            BclLogger.Log($"详情页：{item.Title} 来源={(fromCurseForge ? "CurseForge" : "Modrinth")}");
            UpdateFavoriteButton();
            Loaded += async (s, e) => await (fromCurseForge
                ? LoadCurseForgeInfoAsync()
                : LoadModrinthInfoAsync());
        }

        // =====================================================
        // ================== 收藏 =============================
        // =====================================================

        /// <summary>按当前收藏状态刷新按钮：五角星 + 右侧文字；未收藏灰色☆收藏，已收藏黄色★已收藏。</summary>
        private void UpdateFavoriteButton()
        {
            if (BtnFavorite == null || _item == null) return;
            bool fav = DownloadPage.IsFavorite(_item);

            var tb = new TextBlock { FontSize = 13 };
            tb.Inlines.Add(new Run
            {
                Text = fav ? "★" : "☆",
                Foreground = new SolidColorBrush(Color.FromRgb(
                    (byte)(fav ? 0xF5 : 0x6B), (byte)(fav ? 0xB3 : 0x72), (byte)(fav ? 0x01 : 0x80)))
            });
            tb.Inlines.Add(new Run
            {
                Text = " " + L(fav ? "DlFavCollected" : "DlFavCollect", fav ? "已收藏" : "收藏")
            });
            BtnFavorite.Content = tb;
        }

        private void BtnFavorite_Click(object sender, RoutedEventArgs e)
        {
            if (_item == null) return;

            // 已收藏 → 直接取消收藏（从所在分类移除）
            if (DownloadPage.FindCategoryOf(_item) != null)
            {
                DownloadPage.ToggleFavorite(_item, null);
                UpdateFavoriteButton();
                BclLogger.Log($"详情页：取消收藏 {_item.Title}");
                return;
            }

            // 未收藏 → 弹分类选择
            BuildFavoritePicker();
            FavPicker.IsOpen = true;
        }

        /// <summary>构建收藏分类选择面板：现有分类单选 + 新建分类输入。</summary>
        private void BuildFavoritePicker()
        {
            if (FavPickerPanel == null || _item == null) return;
            FavPickerPanel.Children.Clear();

            var title = new TextBlock
            {
                Text = L("DlFavCatTitle", "收藏到分类"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                Margin = new Thickness(0, 0, 0, 8)
            };
            FavPickerPanel.Children.Add(title);

            RadioButton? firstRb = null;

            // ★ 「默认收藏」永远可选项（用户要求"也可以使用默认的"）
            var defRb = new RadioButton
            {
                Content = $"{DownloadPage.DefaultFavoriteCategory}（{DownloadPage.FindCategory(DownloadPage.DefaultFavoriteCategory)?.Count ?? 0}）",
                Tag = DownloadPage.DefaultFavoriteCategory,
                GroupName = "FavCatPick",
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0x37, 0x41, 0x51)),
                Margin = new Thickness(0, 3, 0, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            defRb.IsChecked = true;
            firstRb = defRb;
            FavPickerPanel.Children.Add(defRb);

            foreach (var cat in DownloadPage.FavoriteCategories)
            {
                // 默认收藏已在上面固定列出，跳过避免重复
                if (cat.Name == DownloadPage.DefaultFavoriteCategory) continue;
                var rb = new RadioButton
                {
                    Content = $"{cat.Name}（{cat.Count}）",
                    Tag = cat.Name,
                    GroupName = "FavCatPick",
                    FontSize = 12.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x37, 0x41, 0x51)),
                    Margin = new Thickness(0, 3, 0, 3),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                if (firstRb == null) { rb.IsChecked = true; firstRb = rb; }
                FavPickerPanel.Children.Add(rb);
            }

            var sep = new Separator { Margin = new Thickness(0, 6, 0, 6) };
            FavPickerPanel.Children.Add(sep);

            var newLabel = new TextBlock
            {
                Text = L("DlFavCatNewLabel", "或输入新分类名"),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                Margin = new Thickness(0, 0, 0, 4)
            };
            FavPickerPanel.Children.Add(newLabel);

            var tb = new TextBox
            {
                FontSize = 13,
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            FavPickerPanel.Children.Add(tb);

            var ok = new Button
            {
                Content = L("DlFavCatConfirm", "确定"),
                Height = 30,
                FontSize = 13,
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0)
            };
            ok.Click += (s, e2) => CommitPickFavorite(tb);
            FavPickerPanel.Children.Add(ok);

            tb.KeyDown += (s, e2) =>
            {
                if (e2.Key == Key.Enter)
                {
                    e2.Handled = true;
                    CommitPickFavorite(tb);
                }
            };

            tb.Focus();
        }

        /// <summary>确认收藏：优先新输入的分类名，否则用勾选的分类（缺省默认收藏）。</summary>
        private void CommitPickFavorite(TextBox tb)
        {
            if (_item == null) return;
            FavPicker.IsOpen = false;

            string? name = tb.Text?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                var picked = FavPickerPanel.Children
                    .OfType<RadioButton>()
                    .FirstOrDefault(r => r.IsChecked == true);
                name = picked?.Tag as string;
            }

            bool nowFav = DownloadPage.ToggleFavorite(_item, name);
            UpdateFavoriteButton();
            BclLogger.Log($"详情页：{(nowFav ? "收藏" : "取消收藏")} {_item.Title} → 分类「{name ?? DownloadPage.DefaultFavoriteCategory}」");
        }

        /// <summary>原版游戏模式（host 提供下载执行）。</summary>
        public DownloadDetailPage(GameVersionItem ver, DownloadPage host)
        {
            InitializeComponent();
            _gameVer = ver;
            _host = host;

            TbTitle.Text = ver.VersionId ?? "";
            GamePanel.Visibility = Visibility.Visible;
            ModrinthPanel.Visibility = Visibility.Collapsed;
            LoadersPanel.Visibility = Visibility.Collapsed;

            TbLoaders.Visibility = Visibility.Visible;
            TbLoaders.Text = L("DdGameLabel", "原版游戏");
            TbDesc.Text = ver.Description ?? "";
            if (string.IsNullOrWhiteSpace(TbDesc.Text))
                TbDesc.Text = L("DdDescNone", "作者没有留下简介。");

            // ★ 游戏本体也要显示图标（用户反馈"下载游戏本体详情页不会显示图标"）：
            //   直接用分类图标（草方块/脉冲命令方块/圆石/金块），与下载列表一致，
            //   本地 pack URI 即取即显，无需网络。
            try
            {
                if (!string.IsNullOrWhiteSpace(ver.IconUrl) &&
                    Uri.TryCreate(ver.IconUrl, UriKind.Absolute, out var iconUri))
                {
                    ImgIcon.Source = new BitmapImage(iconUri);
                    TbIconPlaceholder.Visibility = Visibility.Collapsed;
                }
            }
            catch { /* 图标失败不影响详情页，保留 🧩 占位 */ }

            var loaders = DownloadPage.GetCompatibleLoaders(ver.VersionId);
            BuildLoaderChoices(loaders);

            // 实例名：Vanilla 直接用版本号；选中加载器时自动建议组合名称
            _selectedLoader = "原版(Vanilla)";
            _instanceName = DefaultInstanceName(ver.VersionId ?? "", _selectedLoader);
            TbInstance.Text = _instanceName;
        }

        private static string DefaultInstanceName(string versionId, string loader)
        {
            if (loader == "原版(Vanilla)" || string.IsNullOrEmpty(loader)) return versionId;
            return $"{versionId}-{loader.Replace('+', '-').ToLowerInvariant()}";
        }

        private void BuildLoaderChoices(IEnumerable<string> loaders)
        {
            _loaderCheckBoxes.Clear();
            LoaderChoices.Children.Clear();
            foreach (string loader in loaders)
            {
                var check = new CheckBox
                {
                    Content = loader,
                    Tag = loader,
                    IsChecked = loader == "原版(Vanilla)",
                    Margin = new Thickness(0, 0, 12, 6),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x37, 0x41, 0x51)),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                check.Checked += LoaderChoice_Changed;
                check.Unchecked += LoaderChoice_Changed;
                _loaderCheckBoxes.Add(check);
                LoaderChoices.Children.Add(check);
            }
        }

        private void LoaderChoice_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingLoaderChoices || _gameVer == null || sender is not CheckBox changed) return;
            string name = changed.Tag?.ToString() ?? "";
            _isUpdatingLoaderChoices = true;
            try
            {
                if (changed.IsChecked == true)
                {
                    if (name == "原版(Vanilla)")
                    {
                        foreach (var other in _loaderCheckBoxes.Where(x => !ReferenceEquals(x, changed))) other.IsChecked = false;
                    }
                    else
                    {
                        var vanilla = _loaderCheckBoxes.FirstOrDefault(x => Equals(x.Tag, "原版(Vanilla)"));
                        if (vanilla != null) vanilla.IsChecked = false;
                        string? selectedCore = _loaderCheckBoxes
                            .Where(x => x.IsChecked == true && new[] { "Fabric", "Forge", "Quilt", "NeoForge" }.Contains(x.Tag?.ToString()))
                            .Select(x => x.Tag?.ToString()).FirstOrDefault();
                        bool incompatible = name == "OptiFine"
                            ? !string.IsNullOrEmpty(selectedCore) && selectedCore != "Forge"
                            : !string.IsNullOrEmpty(selectedCore) && !string.Equals(selectedCore, name, StringComparison.OrdinalIgnoreCase);
                        if (incompatible)
                        {
                            changed.IsChecked = false;
                            BCL.Controls.AppDialog.Show("Fabric、Quilt、Forge 和 NeoForge 是互斥的加载器核心；OptiFine 仅支持与 Forge 组合。",
                                L("DlInstallFailedTitle", "不兼容的加载器组合"), MessageBoxButton.OK, MessageBoxImage.Information);
                        }
                        else if (name == "OptiFine")
                        {
                            var forge = _loaderCheckBoxes.FirstOrDefault(x => Equals(x.Tag, "Forge"));
                            if (forge != null && forge.IsChecked != true) forge.IsChecked = true;
                        }
                    }
                }

                if (changed.IsChecked != true && name == "Forge")
                {
                    var optiFine = _loaderCheckBoxes.FirstOrDefault(x => Equals(x.Tag, "OptiFine"));
                    if (optiFine?.IsChecked == true) optiFine.IsChecked = false;
                }

                var selected = _loaderCheckBoxes.Where(x => x.IsChecked == true).Select(x => x.Tag?.ToString() ?? "").ToList();
                if (selected.Count == 0)
                {
                    var vanilla = _loaderCheckBoxes.FirstOrDefault(x => Equals(x.Tag, "原版(Vanilla)"));
                    if (vanilla != null) vanilla.IsChecked = true;
                    selected.Add("原版(Vanilla)");
                }
            // Order cores predictably; OptiFine is an add-on and belongs after Forge.
            _selectedLoader = string.Join("+", selected
                .Where(x => x != "原版(Vanilla)")
                .OrderBy(x => x == "Forge" ? 0 : x == "OptiFine" ? 1 : 2));
                if (string.IsNullOrEmpty(_selectedLoader)) _selectedLoader = "原版(Vanilla)";

                string versionId = _gameVer.VersionId ?? "";
                string current = TbInstance.Text ?? "";
                bool isDefault = string.IsNullOrWhiteSpace(current) || current == versionId || current.StartsWith(versionId + "-");
                if (isDefault)
                {
                    _instanceName = DefaultInstanceName(versionId, _selectedLoader);
                    TbInstance.Text = _instanceName;
                }
            }
            finally { _isUpdatingLoaderChoices = false; }
        }

        // =====================================================
        // ================== Modrinth 资源 =====================

        // =====================================================
        // ================== Modrinth 资源 =====================
        // =====================================================

        private static readonly Dictionary<string, string> LoaderDisplay = new()
        {
            ["fabric"] = "Fabric",
            ["forge"] = "Forge",
            ["neoforge"] = "NeoForge",
            ["quilt"] = "Quilt",
            ["optifine"] = "OptiFine",
            ["liteloader"] = "LiteLoader",
            ["rift"] = "Rift",
            ["modloader"] = "ModLoader",
        };

        private async Task LoadModrinthInfoAsync()
        {
            if (_item == null) return;

            try
            {
                TbStatus.Text = L("DdLoadingInfo", "正在加载资源信息...");
                InfoLoading?.Show(L("DdLoadingInfo", "正在加载资源信息..."));

                // 项目元数据：加载器 / 简介 / 图标
                var metaResp = await _http.GetAsync($"https://api.modrinth.com/v2/project/{_item.ProjectId}");
                if (metaResp.IsSuccessStatusCode)
                {
                    var meta = JObject.Parse(await metaResp.Content.ReadAsStringAsync());

                    // 加载器 → 标签样式展示
                    var found = new List<string>();
                    if (meta["categories"] is JArray cats)
                    {
                        foreach (var c in cats)
                        {
                            string key = (c.ToString() ?? "").ToLowerInvariant();
                            if (LoaderDisplay.TryGetValue(key, out var display) && !found.Contains(display))
                                found.Add(display);
                        }
                    }

                    LoadersPanel.Children.Clear();
                    if (found.Count > 0)
                    {
                        foreach (var display in found)
                            LoadersPanel.Children.Add(MakeLoaderChip(display));
                    }
                    else
                    {
                        LoadersPanel.Children.Add(MakeLoaderChip(L("DdLoadersNone", "（暂无适配）"), muted: true));
                    }

                    string desc = meta["description"]?.ToString() ?? "";
                    TbDesc.Text = string.IsNullOrWhiteSpace(desc)
                        ? L("DdDescNone", "作者没有简介。")
                        : desc;

                    // 图标（Modrinth CDN 在国内可能慢：多试几次）
                    string iconUrl = meta["icon_url"]?.ToString();
                    if (string.IsNullOrWhiteSpace(iconUrl))
                        iconUrl = _item.IconUrl;
                    if (!string.IsNullOrWhiteSpace(iconUrl))
                    {
                        _iconUrl = iconUrl!;
                        _ = LoadIconAsync(iconUrl!);
                    }
                }

                // 版本列表
                var verResp = await _http.GetAsync($"https://api.modrinth.com/v2/project/{_item.ProjectId}/version");
                if (verResp.IsSuccessStatusCode)
                {
                    var arr = JArray.Parse(await verResp.Content.ReadAsStringAsync());
                    foreach (var v in arr)
                    {
                        var files = v["files"] as JArray;
                        if (files == null || files.Count == 0) continue;

                        _modVersions.Add(new ModVerInfo
                        {
                            VersionNumber = v["version_number"]?.ToString() ?? "",
                            Name = v["name"]?.ToString() ?? "",
                            GameVersions = v["game_versions"]?.ToObject<string[]>() ?? Array.Empty<string>(),
                            FileName = files[0]!["filename"]?.ToString() ?? "",
                            DownloadUrl = files[0]!["url"]?.ToString() ?? "",
                            Dependencies = ParseModrinthDeps(v["dependencies"] as JArray),
                        });
                    }
                }

                // 游戏版本下拉（去重倒序，默认最新）
                var gameVersions = _modVersions
                    .SelectMany(v => v.GameVersions)
                    .Distinct()
                    .OrderByDescending(g => g)
                    .ToList();

                CbGameVersion.ItemsSource = gameVersions;
                if (gameVersions.Count > 0)
                    CbGameVersion.SelectedIndex = 0;

                TbStatus.Text = "";
                InfoLoading?.Hide();
            }
            catch (Exception ex)
            {
                TbStatus.Text = $"{L("DdDownloadFail", "加载失败")}：{ex.Message}";
                InfoLoading?.Hide();
            }
        }

        /// <summary>
        /// 解析 Modrinth 版本里的前置声明。
        /// 官方字段：version.dependencies[] = { version_id?, project_id?, file_name?, dependency_type }。
        /// dependency_type 取值 required / optional / incompatible / embedded。
        /// 这里只留能定位到项目的（project_id 有值），否则点了也没地方跳。
        /// </summary>
        private static List<ModDependency> ParseModrinthDeps(JArray? deps)
        {
            var list = new List<ModDependency>();
            if (deps == null) return list;

            foreach (var d in deps)
            {
                string projectId = d["project_id"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(projectId)) continue;   // 只有 file_name，跳不动

                list.Add(new ModDependency
                {
                    ProjectId = projectId,
                    VersionId = d["version_id"]?.ToString() ?? "",
                    Kind = d["dependency_type"]?.ToString() ?? "required",
                    Title = "",   // 名字要再发一次请求，先留空，下载时统一补
                });
            }
            return list;
        }

        // =====================================================
        // ================== CurseForge 资源 ==================
        // =====================================================

        /// <summary>
        /// CurseForge 项目信息：
        /// GET /mods/{id} → summary / logo / latestFilesIndexes（含各文件的 gameVersions）。
        /// 游戏版本下拉取自 latestFilesIndexes 去重；文件列表等用户选了版本再拉。
        /// </summary>
        private async Task LoadCurseForgeInfoAsync()
        {
            if (_item == null) return;

            try
            {
                TbStatus.Text = L("DdLoadingInfo", "正在加载资源信息...");
                InfoLoading?.Show(L("DdLoadingInfo", "正在加载资源信息..."));

                string json = await CurseForgeApi.GetStringAsync(CurseForgeApi.ProjectUrl(_item.ProjectId));
                var data = JObject.Parse(json)["data"] as JObject;
                if (data == null) throw new Exception("CurseForge 返回数据为空");

                // 简介
                string desc = data["summary"]?.ToString() ?? "";
                TbDesc.Text = string.IsNullOrWhiteSpace(desc)
                    ? L("DdDescNone", "作者没有简介。")
                    : desc;

                // 图标
                string iconUrl = data["logo"]?["thumbnailUrl"]?.ToString()
                                 ?? data["logo"]?["url"]?.ToString()
                                 ?? _item.IconUrl;
                if (!string.IsNullOrWhiteSpace(iconUrl))
                {
                    _iconUrl = iconUrl!;
                    _ = LoadIconAsync(iconUrl!);
                }

                // 加载器标签：categories 里没有加载器信息，从 latestFilesIndexes.modLoader 提取
                // modLoader: 1=Forge 4=Fabric 5=Quilt 6=NeoForge（见 CurseForge 文档 ModLoaderType）
                var loaders = new List<string>();
                var versions = new List<string>();
                if (data["latestFilesIndexes"] is JArray indexes)
                {
                    foreach (var f in indexes)
                    {
                        string ver = f["gameVersion"]?.ToString() ?? "";
                        if (CurseForgeApi.LooksLikeGameVersion(ver))
                            versions.Add(ver);

                        int ml = f["modLoader"]?.ToObject<int>() ?? 0;
                        string? name = ml switch
                        {
                            1 => "Forge",
                            4 => "Fabric",
                            5 => "Quilt",
                            6 => "NeoForge",
                            _ => null
                        };
                        if (name != null && !loaders.Contains(name)) loaders.Add(name);
                    }
                }

                LoadersPanel.Children.Clear();
                if (loaders.Count > 0)
                {
                    foreach (var loader in loaders)
                        LoadersPanel.Children.Add(MakeLoaderChip(loader));
                }
                else
                {
                    LoadersPanel.Children.Add(MakeLoaderChip(L("DdLoadersNone", "（暂无适配）"), muted: true));
                }

                // 游戏版本下拉（版本号倒序，默认选最新）
                var gameVersions = CurseForgeApi.OrderGameVersionsDescending(
                    versions.Distinct(StringComparer.OrdinalIgnoreCase)).ToList();

                CbGameVersion.ItemsSource = gameVersions;
                if (gameVersions.Count > 0)
                    CbGameVersion.SelectedIndex = 0; // 触发 LoadCurseForgeFilesAsync
                else
                {
                    TbStatus.Text = L("DdNoModVersion", "该版本没有可下载的模组版本");
                    InfoLoading?.Hide();
                }

                // 前置依赖（/relationships）。失败不影响主体功能，下载时再提示。
                _ = LoadCurseForgeDepsAsync();
            }
            catch (Exception ex)
            {
                BclLogger.Error($"详情页：CurseForge 项目信息加载失败 {ex.Message}");
                TbStatus.Text = $"{L("DdDownloadFail", "加载失败")}：{ex.Message}";
                InfoLoading?.Hide();
            }
        }

        /// <summary>
        /// 拉 CurseForge 前置依赖。只取 relationType=3（RequiredDependency），
        /// 名字靠逐个 /mods/{id} 补齐（关系接口本身不返回名称，只有 modId）。
        /// 失败静默：前置提示是加分项，不该因为它把整个详情页搞挂。
        /// </summary>
        private async Task LoadCurseForgeDepsAsync()
        {
            if (_item == null) return;

            try
            {
                string json = await CurseForgeApi.GetStringAsync(
                    CurseForgeApi.RelationshipsUrl(_item.ProjectId));
                var data = JObject.Parse(json)["data"] as JArray;
                if (data == null) return;

                var deps = new List<ModDependency>();
                foreach (var r in data)
                {
                    int relType = r["relationType"]?.ToObject<int>() ?? 0;
                    if (relType != 3) continue;                       // 只要「前置」

                    int modId = r["modId"]?.ToObject<int>() ?? 0;
                    if (modId <= 0) continue;

                    deps.Add(new ModDependency
                    {
                        ProjectId = modId.ToString(),
                        Kind = "required",
                        Title = await FetchModTitleAsync(modId.ToString(), "curseforge"),
                    });
                }

                if (deps.Count > 0)
                {
                    // CF 的关系是「工程级」而非版本级，挂到所有版本上
                    foreach (var v in _modVersions) v.Dependencies = deps;
                    BclLogger.Log($"详情页：CurseForge {_item.Title} 前置 {deps.Count} 个");
                }
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"详情页：CurseForge 前置拉取失败 {ex.Message}");
            }
        }

        /// <summary>按 id 取工程名（两种源通用）；失败返回空串，由调用方填占位。</summary>
        private async Task<string> FetchModTitleAsync(string id, string source)
        {
            try
            {
                if (source == "curseforge")
                {
                    string cf = await CurseForgeApi.GetStringAsync(CurseForgeApi.ProjectUrl(id));
                    return JObject.Parse(cf)["data"]?["name"]?.ToString() ?? "";
                }

                using var resp = await _http.GetAsync($"https://api.modrinth.com/v2/project/{id}");
                if (!resp.IsSuccessStatusCode) return "";
                return JObject.Parse(await resp.Content.ReadAsStringAsync())["title"]?.ToString() ?? "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// 拉取所选游戏版本下的 CurseForge 文件列表并刷新模组版本下拉。
        /// GET /mods/{id}/files?gameVersion=X（按日期倒序）。
        /// </summary>
        private async Task LoadCurseForgeFilesAsync(string gameVersion)
        {
            if (_item == null) return;

            try
            {
                TbStatus.Text = L("DdLoadingInfo", "正在加载资源信息...");
                InfoLoading?.Show(L("DdLoadingInfo", "正在加载资源信息..."));
                _modVersions.Clear();

                string json = await CurseForgeApi.GetStringAsync(
                    CurseForgeApi.FilesUrl(_item.ProjectId, gameVersion));
                var files = JObject.Parse(json)["data"] as JArray ?? [];

                foreach (var f in files)
                {
                    // 跳过不可用文件（已删除/审核中）
                    if (f["isAvailable"]?.ToObject<bool>() == false) continue;

                    string url = f["downloadUrl"]?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(url)) continue;

                    string fileName = f["fileName"]?.ToString() ?? "";
                    // 保证含查询用的版本：CF 过滤是"打了该版本标签"，但数组里
                    // 可能只写 "1.21" 而查询的是 "1.21.1"，不补上会被 RefreshModVersions 滤掉
                    var fileVersions = (f["gameVersions"] as JArray)?
                        .Select(v => v.ToString()).ToList() ?? [];
                    if (!fileVersions.Contains(gameVersion, StringComparer.OrdinalIgnoreCase))
                        fileVersions.Add(gameVersion);

                    _modVersions.Add(new ModVerInfo
                    {
                        // displayName 通常是 "xx for Forge 1.21.1"；没有就退回文件名
                        VersionNumber = f["displayName"]?.ToString()?.Replace(".jar", "") ?? fileName,
                        Name = f["fileDate"]?.ToString()?.Split('T')[0] ?? "",
                        GameVersions = fileVersions.ToArray(),
                        FileName = fileName,
                        DownloadUrl = CurseForgeApi.FixDownloadUrl(url),
                    });
                }

                TbStatus.Text = "";
                RefreshModVersions();
                BclLogger.Log($"详情页：CurseForge {gameVersion} 文件 {_modVersions.Count} 个");
                InfoLoading?.Hide();
            }
            catch (Exception ex)
            {
                BclLogger.Error($"详情页：CurseForge 文件列表加载失败 {ex.Message}");
                TbStatus.Text = $"{L("DdDownloadFail", "加载失败")}：{ex.Message}";
                InfoLoading?.Hide();
            }
        }

        private static Border MakeLoaderChip(string text, bool muted = false)
        {
            var chip = new Border
            {
                Background = new SolidColorBrush(muted
                    ? Color.FromRgb(0xF3, 0xF4, 0xF6)
                    : Color.FromRgb(0xE8, 0xF2, 0xFE)),
                BorderBrush = new SolidColorBrush(muted
                    ? Color.FromRgb(0xE5, 0xE7, 0xEB)
                    : Color.FromRgb(0xBB, 0xDE, 0xFB)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 6, 2)
            };
            chip.Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(muted
                    ? Color.FromRgb(0x9C, 0xA3, 0xAF)
                    : Color.FromRgb(0x19, 0x76, 0xD2))
            };
            return chip;
        }

        private async Task LoadIconAsync(string url)
        {
            // 国内网络到 Modrinth CDN 较慢：多试几次，失败保留 🧩 占位
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(url)) return;
                    byte[] bytes = await _http.GetByteArrayAsync(url);
                    if (bytes.Length == 0) continue;

                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = new MemoryStream(bytes);
                    bmp.EndInit();
                    bmp.Freeze();
                    ImgIcon.Source = bmp;
                    TbIconPlaceholder.Visibility = Visibility.Collapsed;
                    return;
                }
                catch { }

                await Task.Delay(1500);
            }
        }

        private void CbGameVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // CurseForge：文件按所选版本现拉（全量文件可能几千条，不一次性拉）
            if (_item?.Source == "curseforge")
            {
                if (CbGameVersion.SelectedItem is string gv)
                    _ = LoadCurseForgeFilesAsync(gv);
                return;
            }
            RefreshModVersions();
        }

        private void RefreshModVersions()
        {
            string? sel = CbGameVersion.SelectedItem as string;
            var matched = _modVersions
                .Where(v => sel != null && v.GameVersions.Contains(sel))
                .ToList();

            CbModVersion.ItemsSource = matched
                .Select(v => $"{v.VersionNumber} | {v.Name}")
                .ToList();

            CbModVersion.SelectedIndex = matched.Count > 0 ? 0 : -1;
            TbStatus.Text = matched.Count > 0
                ? ""
                : L("DdNoModVersion", "该版本没有可下载的模组版本");
        }

        // =====================================================
        // ================== 原版游戏 =========================
        // =====================================================

        private bool _isUpdatingLoaderChoices;
        private readonly List<CheckBox> _loaderCheckBoxes = new();
        private string _selectedLoader = "原版(Vanilla)";
        private string _instanceName = "";

        private void TbInstance_TextChanged(object sender, TextChangedEventArgs e)
        {
            _instanceName = TbInstance.Text ?? "";
        }

        // =====================================================
        // ================== 下载 =============================
        // =====================================================

        private async void BtnDownload_Click(object sender, RoutedEventArgs e)
        {
            // 防重入：已发起过 → 直接跳下载管理
            if (_downloadStarted)
            {
                NavigateToDownloadManager();
                return;
            }

            if (_gameVer != null)
            {
                StartGameDownload();
            }
            else if (_item != null)
            {
                await StartModrinthDownload();
            }
        }

        /// <summary>原版游戏：交给下载页的完整流程（进度在下载管理里看）。</summary>
        private void StartGameDownload()
        {
            if (_gameVer == null || _host == null) return;

            string loader = _selectedLoader;
            string instance = (TbInstance.Text ?? "").Trim();

            if (string.IsNullOrWhiteSpace(instance))
                instance = DefaultInstanceName(_gameVer.VersionId ?? "", loader);

            // 不再强制改名：实例名撞上原版版本号时自动加加载器后缀
            if (loader != "原版(Vanilla)"
                && string.Equals(instance, _gameVer.VersionId, StringComparison.OrdinalIgnoreCase))
            {
                instance = DefaultInstanceName(_gameVer.VersionId!, loader);
            }

            _downloadStarted = true;
            TbStatus.Text = L("DdQueued", "已加入下载管理");
            BclLogger.Log($"详情页：下载游戏 {_gameVer.VersionId} 加载器={loader} 实例={instance}");

            _ = _host.RunFullGameDownloadAsync(_gameVer, loader, instance);
            NavigateToDownloadManager();
        }

        /// <summary>Modrinth / CurseForge 资源：加入全局下载管理（进度/速度在管理页看）。</summary>
        private async Task StartModrinthDownload()
        {
            if (_item == null) return;

            var ver = SelectedVersion();
            if (ver == null)
            {
                TbStatus.Text = L("DdNoModVersion", "该版本没有可下载的模组版本");
                return;
            }

            // ★ 前置依赖：有就先把清单摆出来，让人自己决定要不要连依赖一起下。
            //   不自动下载 —— 前置常常跨版本/跨加载器，静默拉错版本反而坑人。
            if (ver.Dependencies.Count > 0)
            {
                // 名字要现拉，弹窗前先补齐（最多十几个，并发拿，避免串行等太久）
                await FillDependencyTitlesAsync(ver.Dependencies);

                if (!ShowDependencyPrompt(ver.Dependencies))
                    return;   // 用户去装前置了，当前模组先不下
            }

            EnqueueMod(_item, ver);
        }

        /// <summary>把前置的名字补上（Modrinth 关系里只给 id）。</summary>
        private async Task FillDependencyTitlesAsync(List<ModDependency> deps)
        {
            var missing = deps.Where(d => string.IsNullOrWhiteSpace(d.Title)).ToList();
            if (missing.Count == 0) return;

            string source = _item?.Source ?? "modrinth";
            await Task.WhenAll(missing.Select(async d =>
                d.Title = await FetchModTitleAsync(d.ProjectId, source)));
        }

        /// <summary>取下拉框当前选中的版本。</summary>
        private ModVerInfo? SelectedVersion()
        {
            // 下拉框是按所选游戏版本过滤后的列表，不能直接拿 SelectedIndex 去索引
            // 未过滤的 _modVersions —— 之前正是这么写的，选了非最新版本会下错文件。
            string? selGame = CbGameVersion.SelectedItem as string;
            var matched = selGame == null
                ? _modVersions
                : _modVersions.Where(v => v.GameVersions.Contains(selGame)).ToList();

            int i = CbModVersion.SelectedIndex;
            if (i < 0 || i >= matched.Count) return null;
            return matched[i];
        }

        /// <summary>把选中的版本丢进下载队列（先让用户自选保存文件夹）。</summary>
        private void EnqueueMod(ModItem item, ModVerInfo ver)
        {
            // ★ 资源下载（模组/光影/材质/数据包/整合包等，非游戏本体）一律由用户自选保存路径：
            //   默认停在 instances/default 下对应的分类目录，但用户可以改到任何位置。
            string defaultDir = GetSaveFolder(item.ProjectType ?? "mod");
            try { Directory.CreateDirectory(defaultDir); } catch { }

            var picker = new Microsoft.Win32.OpenFolderDialog
            {
                Title = LF("DdPickFolder", "选择「{0}」的保存文件夹", item.Title ?? ver.FileName),
                Multiselect = false,
                InitialDirectory = defaultDir
            };
            if (picker.ShowDialog(Window.GetWindow(this)) != true)
            {
                _downloadStarted = false;
                TbStatus.Text = L("DdPickCancelled", "已取消下载");
                return;
            }

            string savePath = Path.Combine(picker.FolderName, ver.FileName);

            // 世界存档：下载完成后自动把 zip 解压到所选文件夹并删掉压缩包（沿用 PCL-CE 的流程）
            bool isWorld = item.ProjectType == "world";

            _downloadStarted = true;
            TbStatus.Text = L("DdQueued", "已加入下载管理");

            BclLauncher_Core.DownloadCenter.Enqueue(
                title: item.Title ?? ver.FileName,
                subTitle: ver.FileName,
                url: ver.DownloadUrl,
                savePath: savePath,
                iconUrl: _iconUrl,
                emoji: isWorld ? "🗺️" : "📦",
                onCompleted: isWorld ? ExtractWorldZip : null);

            NavigateToDownloadManager();
        }

        /// <summary>世界存档：下载完成后把 zip 解压到用户选的文件夹并删除压缩包（沿用 PCL-CE 流程）。</summary>
        private static void ExtractWorldZip(BclLauncher_Core.DownloadTask task)
        {
            try
            {
                string zip = task.SavePath;
                if (string.IsNullOrWhiteSpace(zip) || !File.Exists(zip)) return;
                string folder = Path.GetDirectoryName(zip) ?? Environment.CurrentDirectory;
                System.IO.Compression.ZipFile.ExtractToDirectory(zip, folder, overwriteFiles: true);
                File.Delete(zip);
                BclLogger.Log($"下载中心：世界存档已解压到 {folder}，压缩包已删除");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载中心：世界存档解压失败 {ex.Message}");
            }
        }

        /// <summary>
        /// 前置依赖清单弹窗：每项可点进该前置的详情页，自己下载。
        /// 返回 true 表示用户点了「仍然只下当前模组」。
        /// </summary>
        private bool ShowDependencyPrompt(List<ModDependency> deps)
        {
            var required = deps.Where(d => d.IsRequired).ToList();
            var optional = deps.Where(d => !d.IsRequired).ToList();

            var win = new Window
            {
                Title = L("DdDepTitle", "前置模组"),
                Width = 520,
                SizeToContent = SizeToContent.Height,
                MinWidth = 420,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                ShowInTaskbar = false,
            };
            // 弹窗背景跟随主题。原来写 (Brush)FindResource("BgPage") —— 全工程没有 BgPage 这个键，
            // FindResource 会抛 ResourceReferenceKeyNotFoundException；即便键存在，
            // 取不到值时的 MS.Internal.NamedObject 强转 Brush 还会抛 InvalidCastException
            // （crash.log 里这两种异常各记了多次）。改用动态资源引用：键缺失时安全回退，主题切换也跟随。
            win.SetResourceReference(Window.BackgroundProperty, "ThemePageBg");

            var panel = new StackPanel { Margin = new Thickness(20) };

            panel.Children.Add(new TextBlock
            {
                Text = LF("DdDepIntro", "「{0}」需要以下前置模组，请先下载安装。",
                          _item?.Title ?? ""),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
            });

            void AddGroup(string header, List<ModDependency> group)
            {
                if (group.Count == 0) return;

                panel.Children.Add(new TextBlock
                {
                    Text = header,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.Gray,
                    Margin = new Thickness(0, 4, 0, 6),
                });

                foreach (var dep in group)
                {
                    string label = string.IsNullOrWhiteSpace(dep.Title)
                        ? $"#{dep.ProjectId}"
                        : dep.Title;
                    if (!string.IsNullOrWhiteSpace(dep.VersionId))
                        label += $"  ({dep.VersionId})";

                    var btn = new Button
                    {
                        Content = label,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 0, 0, 4),
                        Padding = new Thickness(8, 4, 8, 4),
                        Cursor = Cursors.Hand,
                        Tag = dep,
                    };
                    btn.Click += (s, e) => OpenDependencyDetail((ModDependency)((Button)s).Tag);
                    panel.Children.Add(btn);
                }
            }

            AddGroup(L("DdDepRequired", "必需"), required);
            AddGroup(L("DdDepOptional", "可选"), optional);

            if (required.Count == 0 && optional.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = L("DdDepNone", "没有前置模组"),
                    FontSize = 13,
                });
            }

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0),
            };

            bool skipAnyway = false;
            var btnSkip = new Button
            {
                Content = L("DdDepSkip", "仍然只下当前模组"),
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
            };
            btnSkip.Click += (s, e) => { skipAnyway = true; win.Close(); };

            var btnClose = new Button
            {
                Content = L("DdDepClose", "关闭"),
                Padding = new Thickness(14, 7, 14, 7),
                Cursor = Cursors.Hand,
            };
            btnClose.Click += (s, e) => win.Close();

            buttons.Children.Add(btnSkip);
            buttons.Children.Add(btnClose);
            panel.Children.Add(buttons);

            win.Content = panel;
            win.ShowDialog();

            return skipAnyway;
        }

        /// <summary>打开某个前置的详情页（沿用本详情页所在的 Frame）。</summary>
        private void OpenDependencyDetail(ModDependency dep)
        {
            if (_item == null || string.IsNullOrWhiteSpace(dep.ProjectId)) return;

            var proxy = new ModItem
            {
                Title = string.IsNullOrWhiteSpace(dep.Title) ? $"#{dep.ProjectId}" : dep.Title,
                ProjectId = dep.ProjectId,
                Source = _item.Source,          // 前置与本体同源
                ProjectType = _item.ProjectType,
                Slug = "",
                Description = "",
                IconUrl = "",
                TagInfo = "",
            };

            var frame = PageTransitionHelper.FindParentFrame(this);
            if (frame == null) return;
            frame.Navigate(new DownloadDetailPage(proxy));
        }

        private void NavigateToDownloadManager()
        {
            try
            {
                var frame = PageTransitionHelper.FindParentFrame(this);
                if (frame != null)
                    frame.Navigate(new DownloadManagerPage());
            }
            catch { }
        }

        /// <summary>保存目录映射：与下载页 GetSaveFolderFor 保持一致。</summary>
        private static string GetSaveFolder(string projectType)
        {
            string baseDir = Path.Combine(Environment.CurrentDirectory, "instances", "default");
            return projectType switch
            {
                "modpack" => Path.Combine(baseDir, "modpacks"),
                "resourcepack" => Path.Combine(baseDir, "resourcepacks"),
                "datapack" => Path.Combine(baseDir, "datapacks"),
                "shader" => Path.Combine(baseDir, "shaderpacks"),
                "world" => Path.Combine(baseDir, "saves"),
                _ => Path.Combine(baseDir, "mods")
            };
        }

        // =====================================================
        // ================== 返回 / 下载管理 ===================
        // =====================================================

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (NavigationService?.CanGoBack == true)
                    NavigationService.GoBack();
                else
                    NavigationService?.Navigate(new DownloadPage());
            }
            catch { }
        }
    }
}
