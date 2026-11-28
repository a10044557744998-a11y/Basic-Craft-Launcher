using BclLauncher_Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;
using Window = System.Windows.Window;

namespace BCL.Page
{
    public partial class DownloadPage : System.Windows.Controls.Page
    {
        private string _currentType = "game";
        /// <summary>当前游戏版本分组（Release/Snapshot/BeforeRelease/AprilFools/all），后台合并 UVMC 后用它刷新。</summary>
        private string _currentGroup = "Release";

        /// <summary>
        /// 列表加载序号：每次发起加载自增。
        /// 渐进渲染下旧任务可能晚于新任务返回，过期加载（序号不匹配）直接丢弃，
        /// 防止切换分类/来源后旧结果覆盖新列表。
        /// </summary>
        private int _loadSeq;

        private static readonly HttpClient _httpClient;
        private static readonly HttpClient _loaderDownloadClient;
        private static readonly SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(16);
        private List<GameVersionItem> _allGameVersions = new List<GameVersionItem>();

        public static event Action VersionsChanged;

        /// <summary>游戏下载进度：(百分比, 状态文本) —— 供详情页同步显示。</summary>
        public static event Action<double, string>? GameProgress;

        /// <summary>游戏下载结束（成功或失败）。</summary>
        public static event Action? GameDownloadFinished;

        // =====================================================
        // ================== 收藏夹（分类版） ===================
        // =====================================================
        /// <summary>收藏分类集合（默认收藏 + 用户自建），持久化到 %APPDATA%\BasicCraftLauncher\favorites.json。</summary>
        public static ObservableCollection<FavoriteCategory> FavoriteCategories { get; } = new();

        /// <summary>收藏变化（详情页增删后，下载页收藏夹列表同步刷新）。</summary>
        public static event Action? FavoritesChanged;

        public const string DefaultFavoriteCategory = "默认收藏";

        private static string FavoritesPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BasicCraftLauncher", "favorites.json");

        /// <summary>加载收藏：新格式 {categories:[{name,items}]}；兼容旧格式（资源数组 → 归入默认收藏）。</summary>
        public static void LoadFavorites()
        {
            try
            {
                if (!File.Exists(FavoritesPath)) return;
                string raw = File.ReadAllText(FavoritesPath);
                if (string.IsNullOrWhiteSpace(raw)) return;

                FavoriteCategories.Clear();
                int loaded = 0;

                // ★ 修复：按顶层 JSON 类型分流，而不是先试 List<ModItem>——
                //   旧实现对对象 JSON 调用 DeserializeObject<List<ModItem>> 会抛异常被 catch 吞掉，
                //   导致整个收藏夹加载失败、下次启动所有收藏丢失
                var root = JsonConvert.DeserializeObject<JToken>(raw);

                // 旧格式：顶层为纯 ModItem 数组（收藏夹刚上线时写入的）
                if (root is JArray)
                {
                    var legacy = root.ToObject<List<ModItem>>();
                    if (legacy != null)
                    {
                        var def = new FavoriteCategory { Name = DefaultFavoriteCategory };
                        foreach (var item in legacy)
                        {
                            if (item == null || string.IsNullOrEmpty(item.ProjectId)) continue;
                            if (def.Items.Any(f => f.Source == item.Source && f.ProjectId == item.ProjectId)) continue;
                            def.Items.Add(item);
                            loaded++;
                        }
                        if (def.Items.Count > 0) FavoriteCategories.Add(def);
                        BclLogger.Log($"收藏夹：旧格式迁移 {loaded} 个收藏到「{DefaultFavoriteCategory}」");
                        SaveFavorites();
                        FavoritesChanged?.Invoke();
                        return;
                    }
                }

                // 新格式：分类集合（JSON 属性名大小写不敏感：SaveFavorites 写入的是 "Name"/"Items"）
                if (root is JObject doc && doc["categories"] is JArray cats)
                {
                    foreach (JToken t in cats)
                    {
                        if (t is not JObject co) continue;
                        var props = co.Properties()
                            .ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
                        if (!props.TryGetValue("name", out var nameTok)
                            || string.IsNullOrEmpty(nameTok?.ToString())) continue;

                        var cat = new FavoriteCategory { Name = nameTok.ToString() };

                        var items = new List<ModItem>();
                        if (props.TryGetValue("items", out var itemsTok) && itemsTok is JArray arr)
                            items = arr.ToObject<List<ModItem>>() ?? new List<ModItem>();
                        items = items
                            .Where(i => i != null && !string.IsNullOrEmpty(i.ProjectId))
                            .GroupBy(i => i.Source + "|" + i.ProjectId)
                            .Select(g => g.First())
                            .ToList();
                        cat.Items = items;
                        loaded += items.Count;
                        FavoriteCategories.Add(cat);
                    }
                }

                BclLogger.Log($"收藏夹：已加载 {FavoriteCategories.Count} 个分类，{loaded} 个收藏");
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"收藏夹：读取失败 {ex.Message}");
            }
        }

        public static void SaveFavorites()
        {
            try
            {
                string dir = Path.GetDirectoryName(FavoritesPath)!;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var doc = new JObject { ["categories"] = JArray.FromObject(FavoriteCategories) };
                File.WriteAllText(FavoritesPath, doc.ToString(Formatting.Indented));
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"收藏夹：保存失败 {ex.Message}");
            }
        }

        /// <summary>按名称查找分类。</summary>
        public static FavoriteCategory? FindCategory(string? name)
            => string.IsNullOrEmpty(name)
                ? null
                : FavoriteCategories.FirstOrDefault(c => c.Name == name);

        /// <summary>默认收藏分类（不存在则创建）。</summary>
        public static FavoriteCategory GetDefaultCategory()
        {
            var def = FindCategory(DefaultFavoriteCategory);
            if (def != null) return def;
            def = new FavoriteCategory { Name = DefaultFavoriteCategory };
            FavoriteCategories.Add(def);
            return def;
        }

        /// <summary>新建分类，重名返回 false。</summary>
        public static bool AddFavoriteCategory(string name)
        {
            name = (name ?? "").Trim();
            if (string.IsNullOrEmpty(name) || FindCategory(name) != null) return false;
            FavoriteCategories.Add(new FavoriteCategory { Name = name });
            SaveFavorites();
            FavoritesChanged?.Invoke();
            return true;
        }

        /// <summary>按 来源+项目ID 判断是否已收藏（任意分类）。</summary>
        public static bool IsFavorite(ModItem? item)
            => FindCategoryOf(item) != null;

        /// <summary>返回该资源所在的分类（未收藏返回 null）。</summary>
        public static FavoriteCategory? FindCategoryOf(ModItem? item)
        {
            if (item == null) return null;
            foreach (var cat in FavoriteCategories)
            {
                if (cat.Items.Any(f => f.Source == item.Source && f.ProjectId == item.ProjectId))
                    return cat;
            }
            return null;
        }

        /// <summary>
        /// 收藏到指定分类 / 取消收藏（若已在某分类则从原分类移除）。
        /// categoryName 为空时收藏到默认分类。
        /// 返回操作后是否已收藏。
        /// </summary>
        public static bool ToggleFavorite(ModItem item, string? categoryName)
        {
            if (item == null) return false;

            var existing = FindCategoryOf(item);
            if (existing != null)
            {
                existing.Items.RemoveAll(f => f.Source == item.Source && f.ProjectId == item.ProjectId);
                SaveFavorites();
                FavoritesChanged?.Invoke();
                return false;
            }

            var cat = FindCategory(categoryName) ?? GetDefaultCategory();
            cat.Items.Add(item);
            SaveFavorites();
            FavoritesChanged?.Invoke();
            return true;
        }

        /// <summary>删除分类（连同其收藏）。返回是否删除成功。</summary>
        public static bool RemoveFavoriteCategory(string name)
        {
            var cat = FindCategory(name);
            if (cat == null) return false;
            FavoriteCategories.Remove(cat);
            SaveFavorites();
            FavoritesChanged?.Invoke();
            return true;
        }

        private static string L(string key, string fallback)
            => Application.Current.TryFindResource(key) as string ?? fallback;

        private static string LF(string key, string fallback, params object[] args)
            => string.Format(L(key, fallback), args);

        static DownloadPage()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10
            };
            _httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            _httpClient.DefaultRequestVersion = new Version(2, 0);
            _httpClient.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;

            var loaderHandler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10
            };
            _loaderDownloadClient = new HttpClient(loaderHandler) { Timeout = Timeout.InfiniteTimeSpan };
            _loaderDownloadClient.DefaultRequestVersion = new Version(2, 0);
            _loaderDownloadClient.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
        }

        public DownloadPage()
        {
            InitializeComponent();
            PlaceholderTip.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

            // 默认选中「游戏」分类 → 首屏即原版游戏版本列表（0 = DlSideGame，触发 MenuSelectionChanged 走 game 分支）
            MenuList.SelectedIndex = 0;

            // 构造时订阅一次即可：页面实例被主窗口缓存复用，Unloaded 退订后
            // Loaded 不会重订（第二次进本页就再也收不到个性化变更通知）。
            SettingsPage.PersonalizeChanged += OnPersonalizeChanged;

            // ★ 收藏夹：启动加载 + 增删同步（详情页收藏后，收藏夹分类实时刷新）
            LoadFavorites();
            FavoritesChanged += OnFavoritesChanged;

            Loaded += (s, e) => RefreshGlass();

            // ★ 毛玻璃刷新去抖：虚拟化列表滚动时容器会成批再生（920 个版本能触发上百次），
            //   旧实现每批都 BeginInvoke 全视觉树扫描 FindVisualChildren<Border>，
            //   一次扫描又是 O(整棵树) —— 滚动/切页卡顿的主要来源。
            //   改为 120ms 合并：一批批容器生成只触发最后一次全树扫描。
            _glassDebounce = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _glassDebounce.Tick += (s, e) =>
            {
                _glassDebounce.Stop();
                RefreshGlass();
            };
            ResultList.ItemContainerGenerator.StatusChanged += (s, e) =>
            {
                if (ResultList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated
                    && !_glassDebounce.IsEnabled)
                {
                    _glassDebounce.Start();
                }
            };
        }

        /// <summary>毛玻璃刷新去抖计时器（见构造函数注释）。</summary>
        private readonly System.Windows.Threading.DispatcherTimer _glassDebounce;

        // =====================================================
        // ================== 毛玻璃刷新 =======================
        // =====================================================
        private void OnPersonalizeChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnPersonalizeChanged);
                return;
            }
            RefreshGlass();
        }

        private void RefreshGlass()
        {
            try
            {
                if (MenuBorder != null) SettingsPage.ApplyGlassToBorder(MenuBorder);
                if (SearchBorder != null) SettingsPage.ApplyGlassToBorder(SearchBorder);

                foreach (var border in FindVisualChildren<Border>(this))
                {
                    if (border == MenuBorder || border == SearchBorder) continue;

                    if (border.Background is SolidColorBrush scb &&
                        scb.Color.A == 255 &&
                        scb.Color.R >= 240 &&
                        scb.Color.G >= 240 &&
                        scb.Color.B >= 240)
                    {
                        SettingsPage.ApplyGlassToBorder(border);
                    }
                    // ★ 修复残留：玻璃已关闭但卡片仍带模糊背景（DrawingBrush）→ 强制恢复面板色
                    else if (border.Background is DrawingBrush && !SettingsPage.IsGlassReady)
                    {
                        SettingsPage.ClearGlassFromBorder(border);
                    }
                }
            }
            catch { }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var d in FindVisualChildren<T>(child))
                    yield return d;
            }
        }

        // =====================================================
        // ==================== 以下是原有代码 ==================
        // =====================================================

        private string GetSaveFolder()
        {
            return GetSaveFolderFor(_currentType);
        }

        private string GetSaveFolderFor(string type)
        {
            string baseDir = Path.Combine(Environment.CurrentDirectory, "instances", "default");
            return type switch
            {
                "game" => Path.Combine(baseDir, "versions"),
                "mod" => Path.Combine(baseDir, "mods"),
                "modpack" => Path.Combine(baseDir, "modpacks"),
                "resourcepack" => Path.Combine(baseDir, "resourcepacks"),
                "datapack" => Path.Combine(baseDir, "datapacks"),
                "shader" => Path.Combine(baseDir, "shaderpacks"),
                "world" => Path.Combine(baseDir, "saves"),
                _ => Path.Combine(baseDir, "downloads")
            };
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            PlaceholderTip.Visibility = string.IsNullOrWhiteSpace(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void MenuSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MenuList.SelectedItem is not ListBoxItem item || item.Tag is not string tag)
                return;

            _currentType = tag;
            // ★ 偏移修复：收藏夹折叠顶部两行（搜索行/筛选行）高度为 0，
            //   收藏夹内容直接从列表区顶部开始，不再被 75px 空白下压
            if (RowTop != null) RowTop.Height = new GridLength(tag == "favorites" ? 0 : 35);
            if (RowFilter != null) RowFilter.Height = new GridLength(tag == "favorites" ? 0 : 40);
            // ★ 切分类即作废所有在途加载（版本清单 / 热门榜 / 搜索）：
            //   旧实现只在 LoadHotContent / SearchBtnClick 内部自增 _loadSeq，
            //   "热门/搜索加载中 → 切到游戏" 时旧 Render 仍持有有效序号，
            //   会把资源结果画进游戏版本列表 —— 串页。
            int seq = ++_loadSeq;
            BclLogger.Log($"下载页：切换到分类 {_currentType}");

            ResultList.ItemsSource = null;
            ResultList.Visibility = Visibility.Collapsed;
            ResultList.Margin = new Thickness(0);
            DownloadTip.Text = string.Empty;
            DownloadBar.Visibility = Visibility.Collapsed;
            // ★ 串页修复：切出收藏夹必须整体隐藏收藏夹控件（按钮行/分类列表/搜索框/空提示），
            //   否则会叠在其它分类列表上，造成"点什么页面都是收藏夹页面"
            if (FavContainer != null) FavContainer.Visibility = Visibility.Collapsed;
            if (FavCatTopBar != null) FavCatTopBar.Visibility = Visibility.Collapsed;
            if (FavoriteCategoryList != null) FavoriteCategoryList.Visibility = Visibility.Collapsed;
            if (FavEmptyTip != null) FavEmptyTip.Visibility = Visibility.Collapsed;

            // ★ 切分类先铺一层加载动画（钻石镐敲方块），后续分支再换成各自的提示文案
            ListLoading?.Show(L("CommonLoading", "加载中..."));

            if (tag == "game")
            {
                SearchPanel.Visibility = Visibility.Collapsed;
                FilterPanel.Visibility = Visibility.Collapsed;
                VersionGroupPanel.Visibility = Visibility.Visible;
                EmptyTip.Text = L("DlLoadingVersions", "正在加载官方游戏版本...");
                EmptyTip.Visibility = Visibility.Visible;
                await LoadAllOfficialVersions();
                // ★ await 之后必须复核：期间用户可能已切到别的分类。
                //   旧实现无条件 ShowVersionGroup("Release")，清单晚到时会把
                //   游戏版本画进当前资源分类 —— 最典型的"切换串页"。
                if (seq != _loadSeq || _currentType != tag) return;
                ShowVersionGroup("Release");
                ListLoading?.Hide();
            }
            else if (tag == "favorites")
            {
                // 收藏夹：本地数据，不需要网络加载
                SearchPanel.Visibility = Visibility.Collapsed;
                FilterPanel.Visibility = Visibility.Collapsed;
                VersionGroupPanel.Visibility = Visibility.Collapsed;
                ListLoading?.Hide();
                if (seq != _loadSeq || _currentType != tag) return;
                ShowFavorites();
            }
            else
            {
                SearchPanel.Visibility = Visibility.Visible;
                FilterPanel.Visibility = Visibility.Visible;
                VersionGroupPanel.Visibility = Visibility.Collapsed;
                SearchBox.Text = "";
                LoaderBox.IsEnabled = tag == "mod" || tag == "modpack";
                // 世界存档只有 CurseForge 有，来源下拉对世界禁用，避免选了 Modrinth 后一片空白
                SourceBox.IsEnabled = tag != "world";

                await LoadHotContent(tag);
                // ★ 同上：加载完成后若已切走（分类/序号变了），不再做任何收尾
                if (seq != _loadSeq || _currentType != tag) return;
            }
        }

        private void VersionGroupClick(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            ShowVersionGroup(btn.Tag.ToString());
        }

        /// <summary>收藏夹当前视图：null=分类主页，否则为所在分类名。</summary>
        private string? _favCategoryView;

        /// <summary>展示收藏夹：分类主页（本地数据，无网络请求）。</summary>
        private void ShowFavorites()
        {
            _favCategoryView = null;
            ResultList.ItemsSource = null;
            ResultList.Visibility = Visibility.Collapsed;
            ResultList.Margin = new Thickness(0);
            EmptyTip.Visibility = Visibility.Collapsed;
            // ★ 防御：收藏夹主页也隐藏游戏版本分组筛选行（防非菜单路径进入时残留混排）
            if (VersionGroupPanel != null) VersionGroupPanel.Visibility = Visibility.Collapsed;
            // ★ 收藏夹整组容器（按钮行/搜索框/分类卡/空提示）统一显示
            if (FavContainer != null) FavContainer.Visibility = Visibility.Visible;

            // ★ 回到分类主页清空搜索框（避免残留关键词过滤新视图）
            if (FavSearchBox != null) FavSearchBox.Text = string.Empty;
            // ★ 回到分类主页恢复新建分类按钮行（分类内时被隐藏），并隐藏返回键（主页无上一级）
            if (FavCatBtnRow != null) FavCatBtnRow.Visibility = Visibility.Visible;
            if (BtnBackFromFavCategory != null) BtnBackFromFavCategory.Visibility = Visibility.Collapsed;
            // ★ 复位新建分类输入行：离开后隐藏输入框/确定按钮（防残留）
            if (TbNewFavoriteCategory != null) TbNewFavoriteCategory.Visibility = Visibility.Collapsed;
            if (BtnConfirmNewFavoriteCategory != null) BtnConfirmNewFavoriteCategory.Visibility = Visibility.Collapsed;

            var cats = BuildFavoriteCategoryList();

            if (cats.Count == 0)
            {
                FavCatTopBar.Visibility = Visibility.Visible;
                FavoriteCategoryList.Visibility = Visibility.Collapsed;
                // ★ 偏移修复：收藏夹空状态提示顶对齐（不用全局居中的 EmptyTip）
                FavEmptyTip.Visibility = Visibility.Visible;
                FavEmptyTip.Text = L("DlNoFavorites", "还没有收藏任何资源\n在资源详情页点「收藏」即可");
                DownloadTip.Text = string.Empty;
                RefreshFavGlass();
                return;
            }

            FavCatTopBar.Visibility = Visibility.Visible;
            FavoriteCategoryList.Visibility = Visibility.Visible;
            FavoriteCategoryList.ItemsSource = cats;
            FavEmptyTip.Visibility = Visibility.Collapsed;
            DownloadTip.Text = LF("DlFavCatTotal", "收藏夹，共 {0} 个分类 / {1} 个资源",
                cats.Count, cats.Sum(c => c.Count));
            ResultList.UpdateLayout();
            RefreshFavGlass();
        }

        /// <summary>收藏夹卡片/搜索框生成后再刷一次毛玻璃（DataTemplate 项是切页后才创建的）。</summary>
        private void RefreshFavGlass()
        {
            Dispatcher.BeginInvoke(new Action(SettingsPage.RefreshGlassAll),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// 收藏分类展示列表：始终在最前放一张「默认收藏」卡片（即使尚未创建），
        /// 满足"可以使用默认的"需求；不写入文件，仅在展示层构造。
        /// </summary>
        private static List<FavoriteCategory> BuildFavoriteCategoryList()
        {
            var cats = FavoriteCategories.ToList();
            if (cats.All(c => c.Name != DefaultFavoriteCategory))
                cats.Insert(0, new FavoriteCategory { Name = DefaultFavoriteCategory });
            return cats;
        }

        /// <summary>进入某个收藏分类的资源列表。</summary>
        private void OpenFavoriteCategory(string name)
        {
            _favCategoryView = name;
            FavoriteCategoryList.Visibility = Visibility.Collapsed;
            FavEmptyTip.Visibility = Visibility.Collapsed;
            // ★ 分类内：保留搜索框（可搜收藏资源），隐藏新建分类按钮行，显示返回键
            FavCatTopBar.Visibility = Visibility.Visible;
            if (FavCatBtnRow != null) FavCatBtnRow.Visibility = Visibility.Collapsed;
            if (BtnBackFromFavCategory != null) BtnBackFromFavCategory.Visibility = Visibility.Visible;
            // ★ 分类内：整组容器保持可见，资源列表下推 84px 让出搜索框行（防覆盖）
            if (FavContainer != null) FavContainer.Visibility = Visibility.Visible;
            if (ResultList != null) ResultList.Margin = new Thickness(0, 84, 0, 0);

            // ★ 进入分类清空搜索框（触发 ApplyFavSearch 会按空关键词显示全量，幂等无害）
            if (FavSearchBox != null) FavSearchBox.Text = string.Empty;

            var cat = FindCategory(name);
            var items = cat?.Items ?? new List<ModItem>();

            // ★ 用户最新要求：取消收藏后不切换页面。空分类不再自动跳回分类主页，
            //   而是留在分类内显示空提示（顶部有「← 返回」键可回主页）。
            if (items.Count == 0)
            {
                if (ResultList != null) { ResultList.ItemsSource = null; ResultList.Visibility = Visibility.Collapsed; }
                EmptyTip.Text = L("DlNoFavInCategory", "该分类暂无收藏");
                EmptyTip.Visibility = Visibility.Visible;
                DownloadTip.Text = string.Empty;
                RefreshFavGlass();
                return;
            }

            // ★ 防御：绑定副本而非集合本身，取消收藏 RemoveAll 时列表不再持有被改引用
            ResultList.ItemsSource = items.ToList();
            ResultList.Visibility = Visibility.Visible;
            EmptyTip.Visibility = Visibility.Collapsed;
            DownloadTip.Text = LF("DlFavInCategory", "收藏夹 · {0} · 共 {1} 个资源", name, items.Count);
            ResultList.UpdateLayout();
            RefreshFavGlass();
        }

        /// <summary>收藏夹搜索框：分类主页按名称过滤分类；分类内按标题过滤资源。</summary>
        private void FavSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (FavSearchPlaceholder != null)
                FavSearchPlaceholder.Visibility = string.IsNullOrWhiteSpace(FavSearchBox?.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            ApplyFavSearch();
        }

        private void ApplyFavSearch()
        {
            string kw = (FavSearchBox?.Text ?? "").Trim();

            if (_favCategoryView == null)
            {
                // 分类主页：过滤分类卡片（含默认收藏卡）
                var all = BuildFavoriteCategoryList();
                var filtered = string.IsNullOrEmpty(kw)
                    ? all
                    : all.Where(c => (c.Name ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();
                FavoriteCategoryList.ItemsSource = filtered;
                FavoriteCategoryList.Visibility = filtered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                FavEmptyTip.Text = filtered.Count == 0
                    ? L("DlFavSearchNoResult", "没有找到匹配的内容")
                    : L("DlNoFavorites", "还没有收藏任何资源\n在资源详情页点「收藏」即可");
                FavEmptyTip.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                // 分类内：过滤收藏资源（标题）
                var cat = FindCategory(_favCategoryView);
                var items = cat?.Items ?? new List<ModItem>();
                var filtered = string.IsNullOrEmpty(kw)
                    ? items
                    : items.Where(i => (i.Title ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();
                ResultList.ItemsSource = filtered.ToList();
                ResultList.Visibility = Visibility.Visible;
                EmptyTip.Text = filtered.Count == 0
                    ? L("DlFavSearchNoResult", "没有找到匹配的内容")
                    : L("DlFavCatEmpty", "该分类还没有收藏任何资源\n在资源详情页点「收藏」即可");
                EmptyTip.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>收藏分类卡片上的「删除」按钮：删除分类并回到分类主页。</summary>
        private void FavoriteCategoryRemoveClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.DataContext is not FavoriteCategory cat) return;
            if (!RemoveFavoriteCategory(cat.Name))
            {
                DownloadTip.Text = L("DlFavNameNotFound", "分类不存在或已删除");
                return;
            }
            // 正停留在此分类内 → 删除后回分类主页
            if (_favCategoryView == cat.Name) _favCategoryView = null;
            ShowFavorites();
            DownloadTip.Text = LF("DlFavCatRemoved", "已删除分类「{0}」", cat.Name);
        }

        /// <summary>收藏分类卡片上的「打开」按钮。</summary>
        private void FavoriteCategoryClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.DataContext is not FavoriteCategory cat) return;
            OpenFavoriteCategory(cat.Name);
        }

        /// <summary>「＋ 新建分类」：展开输入行。</summary>
        private void BtnNewFavoriteCategory_Click(object sender, RoutedEventArgs e)
        {
            if (TbNewFavoriteCategory == null || BtnConfirmNewFavoriteCategory == null) return;
            TbNewFavoriteCategory.Visibility = Visibility.Visible;
            BtnConfirmNewFavoriteCategory.Visibility = Visibility.Visible;
            TbNewFavoriteCategory.Text = string.Empty;
            TbNewFavoriteCategory.Focus();
        }

        private void BtnConfirmNewFavoriteCategory_Click(object sender, RoutedEventArgs e) => CommitNewFavoriteCategory();

        private void TbNewFavoriteCategory_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                CommitNewFavoriteCategory();
            }
        }

        private void CommitNewFavoriteCategory()
        {
            if (TbNewFavoriteCategory == null || BtnConfirmNewFavoriteCategory == null) return;
            string name = TbNewFavoriteCategory.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(name))
            {
                DownloadTip.Text = L("DlFavNameEmpty", "分类名称不能为空");
                return;
            }
            if (!AddFavoriteCategory(name))
            {
                DownloadTip.Text = L("DlFavNameExists", "该分类已存在");
                return;
            }
            TbNewFavoriteCategory.Visibility = Visibility.Collapsed;
            BtnConfirmNewFavoriteCategory.Visibility = Visibility.Collapsed;
            ShowFavorites();
            DownloadTip.Text = LF("DlFavCatCreated", "已创建分类「{0}」", name);
        }

        /// <summary>收藏增删后：若正在收藏夹分类，实时刷新列表。</summary>
        private void OnFavoritesChanged()
        {
            // ★ 防御：收藏刷新任何异常都不得外泄，避免 UI 线程假死（用户报告的"卡 bug"）
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.Invoke(OnFavoritesChanged);
                    return;
                }
                if (_currentType != "favorites") return;
                if (_favCategoryView == null) ShowFavorites();
                else OpenFavoriteCategory(_favCategoryView);
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"收藏夹：刷新失败 {ex.Message}");
            }
        }

        private void ShowVersionGroup(string groupTag)
        {
            _currentGroup = groupTag;
            List<GameVersionItem> filtered;
            if (groupTag == "all")
            {
                filtered = _allGameVersions;
                DownloadTip.Text = LF("DlStatusAllVersions", "全部版本，共 {0} 个", filtered.Count);
            }
            else if (Enum.TryParse<McVersionCategory>(groupTag, out var category))
            {
                filtered = _allGameVersions.Where(v => v.Category == category).ToList();
                DownloadTip.Text = LF("DlStatusSeries", "{0}，共 {1} 个版本",
                    McVersionClassifier.GetCategoryDisplayName(category), filtered.Count);
            }
            else
            {
                filtered = new List<GameVersionItem>();
                DownloadTip.Text = L("DlNoGroupVersions", "该分组暂无版本");
            }
            ResultList.ItemsSource = null;
            if (filtered.Count > 0)
            {
                ResultList.ItemsSource = filtered;
                ResultList.Visibility = Visibility.Visible;
                EmptyTip.Visibility = Visibility.Collapsed;
            }
            else
            {
                ResultList.Visibility = Visibility.Collapsed;
                EmptyTip.Text = L("DlNoGroupVersions", "该分组暂无版本");
                EmptyTip.Visibility = Visibility.Visible;
            }
            ResultList.UpdateLayout();
        }

        /// <summary>版本清单在途加载任务：并发进入时复用同一次请求（单飞），避免重复拉 1MB+ 清单。</summary>
        private Task? _manifestTask;

        private async Task LoadAllOfficialVersions()
        {
            if (_allGameVersions.Count > 0) return;   // 已有数据，直接用
            if (_manifestTask != null) { await _manifestTask; return; }

            _manifestTask = LoadAllOfficialVersionsCore();
            try { await _manifestTask; }
            finally { _manifestTask = null; }   // 失败也释放，下次进分类可重试
        }

        private async Task LoadAllOfficialVersionsCore()
        {
            try
            {
                BclLogger.Log("下载页：加载官方版本列表");
                string json = await GetVersionManifestWithFallbackAsync();
                JObject manifest = JObject.Parse(json);
                if (manifest["versions"] is not JArray versions || versions.Count == 0)
                    throw new InvalidOperationException("版本清单不含任何版本");

                // ★ 有内容就加载完成：先用官方清单上屏；
                //   未列出版本（UVMC）在后台合并，完成后自动重建并刷新当前分组
                BuildVersionItems(versions);
                BclLogger.Log($"下载页：版本列表加载完成，共 {_allGameVersions.Count} 个");
                _ = RefreshAfterUnlistedMergeAsync(versions);
            }
            catch (Exception ex)
            {
                EmptyTip.Text = L("DlVersionsFailed", "加载版本列表失败");
                BclLogger.Error($"下载页：版本列表加载失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(L("DlVersionsFailed", "加载版本列表失败") + $"\n{ex.Message}");
            }
        }

        /// <summary>由版本清单（官方 + 已合并的 UVMC）重建版本项。</summary>
        private void BuildVersionItems(JArray versions)
        {
            _allGameVersions.Clear();
            foreach (JToken ver in versions)
            {
                if (ver is not JObject verObj) continue;
                string id = verObj["id"]?.ToString() ?? "";
                string releaseTime = verObj["releaseTime"]?.ToString().Split('T')[0] ?? "";
                string detailUrl = verObj["url"]?.ToString() ?? "";
                string type = verObj["type"]?.ToString() ?? "未知";
                var category = McVersionClassifier.Classify(verObj);
                _allGameVersions.Add(new GameVersionItem
                {
                    Title = id,
                    Description = McVersionClassifier.GetCategoryDisplayName(category),
                    VersionId = id,
                    DetailUrl = detailUrl,
                    Category = category,
                    IconUrl = "pack://application:,,,/" + McVersionClassifier.GetCategoryIcon(category),
                    TagInfo = $"Type: {type}, Release: {releaseTime}"
                });
            }
        }

        /// <summary>
        /// 后台合并 UVMC 未列出版本：完成后重建列表；若用户仍停留在游戏版本分类则刷新当前分组。
        /// ★ 有内容就加载完成：官方清单先行上屏，不再等这个可有可无的补充清单。
        /// </summary>
        private async Task RefreshAfterUnlistedMergeAsync(JArray versions)
        {
            try
            {
                await MergeUnlistedVersionsAsync(versions);
                BuildVersionItems(versions);
                BclLogger.Log($"下载页：合并未列出版本后刷新，共 {_allGameVersions.Count} 个");
                if (_currentType == "game")
                    ShowVersionGroup(_currentGroup);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：合并未列出版本刷新失败，忽略 {ex.Message}");
            }
        }

        /// <summary>
        /// 版本列表源（与 PCL2 同款策略）：Mojang 官方源优先，失败自动切换到 BMCLAPI 镜像。
        /// </summary>
        private async Task<string> GetVersionManifestWithFallbackAsync()
        {
            string[] sources =
            {
                "https://launchermeta.mojang.com/mc/game/version_manifest.json",
                "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json"
            };
            foreach (var url in sources)
            {
                try
                {
                    // ★ 每源 15 秒超时：官方源在国内慢/不可达时快速切 BMCLAPI，不再干等 30 秒
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    string json = await _httpClient.GetStringAsync(url, cts.Token);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        BclLogger.Log($"下载页：版本列表源 {url} 加载成功");
                        return json;
                    }
                }
                catch (Exception ex)
                {
                    BclLogger.Error($"下载页：版本列表源 {url} 失败 {ex.Message}");
                }
            }
            throw new InvalidOperationException("Mojang 与 BMCLAPI 版本列表源均不可用");
        }

        /// <summary>
        /// 合并“未列出的版本”（UVMC，与 PCL2 同款）：将 alist 镜像中的补充清单并入主列表，
        /// 使远古版 / 愚人节版等未列出版本可选。失败时静默忽略，不影响主流程。
        /// ★ 卡顿修复：旧实现 GetStringAsync(...).GetAwaiter().GetResult() 在 UI 线程同步阻塞，
        ///   镜像源慢/不可达时最多卡 30 秒（HttpClient 默认超时）——启动器直接冻住；
        ///   改为异步 await + 10 秒超时，加载期间界面保持流畅。
        /// </summary>
        /// <summary>UVMC 补充清单上次失败时间：失败后进入冷却，避免每进一次下载页都去撞同一个 502 源。</summary>
        private static DateTime _uvmcLastFail = DateTime.MinValue;
        private static readonly TimeSpan UvmcRetryCooldown = TimeSpan.FromMinutes(30);

        private async Task MergeUnlistedVersionsAsync(JArray versions)
        {
            if (versions == null) return;
            try
            {
                string cachePath = Path.Combine(Path.GetTempPath(), "bcl-uvmc-download.json");
                string json;
                if (File.Exists(cachePath) && (DateTime.Now - File.GetLastWriteTime(cachePath)).TotalHours < 24)
                {
                    json = File.ReadAllText(cachePath);
                }
                else if (DateTime.Now - _uvmcLastFail < UvmcRetryCooldown)
                {
                    // ★ 冷却中：这份补充清单可有可无（官方清单已上屏），
                    //   上游 alist 镜像 502 时不该每进一次下载页就空等 10 秒、再刷一条 ERROR。
                    return;
                }
                else
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    json = await _httpClient.GetStringAsync(
                        "https://alist.8mi.tech/d/mirror/unlisted-versions-of-minecraft/Auto/version_manifest.json",
                        cts.Token);
                    try { File.WriteAllText(cachePath, json); } catch { }
                }

                var extra = JObject.Parse(json);
                if (extra["versions"] is JArray extraVersions)
                {
                    var known = new HashSet<string>(versions.Select(v => v["id"]?.ToString() ?? ""));
                    foreach (JToken v in extraVersions)
                    {
                        if (v is JObject vo && vo["id"] != null && known.Add(vo["id"]!.ToString()))
                            versions.Add(vo);
                    }
                    BclLogger.Log($"下载页：合并未列出版本 {extraVersions.Count} 个");
                }
            }
            catch (Exception ex)
            {
                // 上游镜像故障（502/超时）属于预期内，降为 WARN，并进入 30 分钟冷却
                _uvmcLastFail = DateTime.Now;
                BclLogger.Warn($"下载页：合并未列出版本失败，忽略 {ex.Message}");
            }
        }

        private async Task LoadHotContent(string projectType)
        {
            int seq = ++_loadSeq;
            var (wantMr, wantCf) = SelectedSources();
            bool showSource = wantMr && wantCf;
            BclLogger.Log($"下载页：加载 {projectType} 热门资源（来源 {CurrentSourceTag()}）");
            DownloadTip.Text = L("DlLoadingHot", "正在加载热门资源...");
            EmptyTip.Visibility = Visibility.Collapsed;
            ResultList.Visibility = Visibility.Visible;
            ResultList.ItemsSource = null;

            // ★ 加载动画替代空白等待
            ListLoading?.Show(L("DlLoadingHot", "正在加载热门资源..."));

            // ★ 渐进渲染（修复"全部来源加载不出来，单个却可以"）：
            //   旧实现 await Task.WhenAll 等两个源**全部**完成才上屏，而 CF 热门响应约 1.28MB
            //   （每个工程内嵌 latestFiles），与 Modrinth 并行时互相挤带宽 —— 实测并行总耗时
            //   可超 40 秒，叠加两源各 12s 的超时 → 双双超时 → 整页失败。
            //   现在每个源完成（成功或失败）立即合并渲染：快的源先上屏，慢的源补进来；
            //   单源彻底失败也不拖垮另一页结果。
            var merged = new List<ModItem>();
            var errors = new List<Exception>();
            int doneCount = 0;
            int totalCount = (wantMr ? 1 : 0) + (wantCf ? 1 : 0);

            void Render()
            {
                if (seq != _loadSeq) return;   // 已切分类/来源，丢弃过期结果

                var sorted = merged.OrderByDescending(m => m.Downloads).ToList();
                ResultList.ItemsSource = sorted;

                bool allDone = doneCount >= totalCount;
                bool hasContent = sorted.Count > 0;
                string tip;
                if (!hasContent)
                {
                    tip = allDone
                        ? (errors.Count > 0
                            ? L("DlHotFailed", "加载热门资源失败")
                            : L("DlNoHotResources", "该分类暂无热门资源"))
                        : L("DlLoadingHot", "正在加载热门资源...");
                }
                else
                {
                    // ★ 有内容就加载完成：不再显示"另一来源加载中"、不等慢的那个源
                    tip = LF("DlStatusHotCount", "热门排行榜，共 {0} 个资源", sorted.Count);
                    if (errors.Count > 0) tip += " · " + L("DlPartialSources", "部分来源暂时不可用，已显示其余结果");
                }
                DownloadTip.Text = tip;

                // ★ 有内容（或全部来源结束）就收掉加载动画，慢源回来时渐进补进列表；
                //   过期序号不动它 —— 新一次加载已接管动画所有权
                if (hasContent || allDone) ListLoading?.Hide();
            }

            async Task RunSource(string name, Func<Task<List<ModItem>>> fetch)
            {
                try
                {
                    var items = await fetch();
                    merged.AddRange(items);
                    BclLogger.Log($"下载页：{name} 热门返回 {items.Count} 条");
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                    BclLogger.Warn($"下载页：{name} 热门源失败：{ex.Message}");
                }
                finally
                {
                    doneCount++;
                    Render();   // 谁先完成谁先上屏
                }
            }

            try
            {
                var tasks = new List<Task>();
                if (wantMr) tasks.Add(RunSource("Modrinth", () => FetchModrinthHotAsync(projectType, showSource)));
                if (wantCf) tasks.Add(RunSource("CurseForge", () => FetchCurseForgeHotAsync(projectType, showSource)));
                await Task.WhenAll(tasks);

                if (seq != _loadSeq) return;
                Render();

                // 两源全部失败才弹错误；单源失败已在 tip 里注明
                if (merged.Count == 0 && errors.Count > 0)
                {
                    DownloadTip.Text = L("DlHotFailed", "加载热门资源失败");
                    BclLogger.Error($"下载页：热门资源加载失败 {errors[0].Message}");
                    BCL.Controls.AppDialog.Show(FriendlyNetError(errors[0]));
                }
                else
                {
                    BclLogger.Log($"下载页：热门资源加载完成，共 {merged.Count} 个（失败源 {errors.Count}）");
                }
            }
            catch (Exception ex)
            {
                if (seq != _loadSeq) return;
                ListLoading?.Hide();
                DownloadTip.Text = L("DlHotFailed", "加载热门资源失败");
                BclLogger.Error($"下载页：热门资源加载异常 {ex.Message}");
                BCL.Controls.AppDialog.Show(FriendlyNetError(ex));
            }
        }

        private async Task<List<ModItem>> FetchModrinthHotAsync(string projectType, bool showSource)
        {
            string apiUrl = $"https://api.modrinth.com/v2/search?limit=50&index=downloads&facets=[[\"project_type:{projectType}\"]]";
            string json = await GetModrinthAsync(apiUrl);
            return ParseModrinthHits(json, projectType, forHot: true, showSource);
        }

        private async Task<List<ModItem>> FetchCurseForgeHotAsync(string projectType, bool showSource)
        {
            string url = CurseForgeApi.BuildSearchUrl(projectType, null, null, null);
            string json = await CurseForgeApi.GetStringAsync(url);
            return ParseCurseForgeHits(json, projectType, forHot: true, showSource);
        }

        private async void SearchBtnClick(object sender, RoutedEventArgs e)
        {
            string keyword = SearchBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(keyword))
            {
                BCL.Controls.AppDialog.Show(L("DlSearchEmpty", "请输入搜索关键词！"));
                return;
            }

            int seq = ++_loadSeq;
            var (wantMr, wantCf) = SelectedSources();
            bool showSource = wantMr && wantCf;
            BclLogger.Log($"下载页：搜索 {_currentType} 关键词={keyword} 来源={CurrentSourceTag()}");

            DownloadTip.Text = wantMr && wantCf
                ? L("DlLoadingSearchAny", "正在从 Modrinth 与 CurseForge 加载资源...")
                : wantCf
                    ? L("DlLoadingSearchCf", "正在从 CurseForge 加载资源...")
                    : L("DlLoadingSearch", "正在从Modrinth加载资源...");
            EmptyTip.Visibility = Visibility.Collapsed;
            ResultList.Visibility = Visibility.Visible;
            ResultList.ItemsSource = null;

            // ★ 加载动画替代空白等待
            ListLoading?.Show(L("DlLoadingSearch", "正在搜索资源..."));

            string selectGameVer = ((ComboBoxItem)GameVersionBox.SelectedItem).Content?.ToString() ?? "";
            string selectLoader = ((ComboBoxItem)LoaderBox.SelectedItem).Content?.ToString() ?? "";
            string allVersionsText = L("DlAllVersions", "全部版本");
            string allLoadersText = L("DlAllLoaders", "全部加载器");
            string gameVer = selectGameVer == allVersionsText ? "" : selectGameVer;
            string loader = LoaderBox.IsEnabled && selectLoader != allLoadersText ? selectLoader : "";

            // 与热门榜同款渐进渲染：单源失败/慢不拖垮整体，先到先显示
            var merged = new List<ModItem>();
            var errors = new List<Exception>();
            int doneCount = 0;
            int totalCount = (wantMr ? 1 : 0) + (wantCf ? 1 : 0);

            void Render()
            {
                if (seq != _loadSeq) return;   // 已切分类/重新搜索，丢弃过期结果

                // 保持 Modrinth 在前、CurseForge 在后的稳定顺序（与谁先返回无关）
                var ordered = merged.OrderBy(m => m.Source == "curseforge" ? 1 : 0).ToList();
                ResultList.ItemsSource = ordered;

                bool allDone = doneCount >= totalCount;
                bool hasContent = ordered.Count > 0;
                string tip;
                if (!hasContent)
                {
                    tip = allDone
                        ? (errors.Count > 0
                            ? L("DlSearchFailed", "搜索失败")
                            : L("DlNoResults", "未找到相关资源"))
                        : DownloadTip.Text;   // 保持"正在加载..."不动
                }
                else
                {
                    // ★ 有内容就加载完成：不再等慢的那个源
                    tip = LF("DlStatusSearchCount", "搜索完成，共找到 {0} 个资源", ordered.Count);
                    if (errors.Count > 0) tip += " · " + L("DlPartialSources", "部分来源暂时不可用，已显示其余结果");
                }
                DownloadTip.Text = tip;

                // ★ 有内容（或全部来源结束）就收掉加载动画，慢源回来时渐进补进列表
                if (hasContent || allDone) ListLoading?.Hide();
            }

            async Task RunSource(string name, Func<Task<List<ModItem>>> fetch)
            {
                try
                {
                    var items = await fetch();
                    merged.AddRange(items);
                    BclLogger.Log($"下载页：{name} 搜索返回 {items.Count} 条");
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                    BclLogger.Warn($"下载页：{name} 搜索源失败：{ex.Message}");
                }
                finally
                {
                    doneCount++;
                    Render();
                }
            }

            try
            {
                var tasks = new List<Task>();
                if (wantMr) tasks.Add(RunSource("Modrinth", () => FetchModrinthSearchAsync(keyword, gameVer, loader, showSource)));
                if (wantCf) tasks.Add(RunSource("CurseForge", () => FetchCurseForgeSearchAsync(keyword, gameVer, loader, showSource)));
                await Task.WhenAll(tasks);

                if (seq != _loadSeq) return;
                Render();

                if (merged.Count == 0 && errors.Count > 0)
                {
                    DownloadTip.Text = L("DlSearchFailed", "搜索失败");
                    BclLogger.Error($"下载页：搜索失败 {errors[0].Message}");
                    BCL.Controls.AppDialog.Show(FriendlyNetError(errors[0]));
                }
                else
                {
                    BclLogger.Log($"下载页：搜索完成，共 {merged.Count} 个结果（失败源 {errors.Count}）");
                }
            }
            catch (Exception ex)
            {
                if (seq != _loadSeq) return;
                ListLoading?.Hide();
                DownloadTip.Text = L("DlSearchFailed", "搜索失败");
                BclLogger.Error($"下载页：搜索失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(FriendlyNetError(ex));
            }
        }

        private async Task<List<ModItem>> FetchModrinthSearchAsync(string keyword, string gameVer, string loader, bool showSource)
        {
            List<string> facets = new List<string> { $"[\"project_type:{_currentType}\"]" };
            if (!string.IsNullOrEmpty(gameVer)) facets.Add($"[\"versions:{gameVer}\"]");
            if (!string.IsNullOrEmpty(loader)) facets.Add($"[\"categories:{loader.ToLower()}\"]");
            string apiUrl = $"https://api.modrinth.com/v2/search?query={Uri.EscapeDataString(keyword)}&facets=[{string.Join(",", facets)}]&limit=50";
            string json = await GetModrinthAsync(apiUrl);
            return ParseModrinthHits(json, _currentType, forHot: false, showSource);
        }

        private async Task<List<ModItem>> FetchCurseForgeSearchAsync(string keyword, string gameVer, string loader, bool showSource)
        {
            string url = CurseForgeApi.BuildSearchUrl(_currentType, keyword, gameVer, loader);
            string json = await CurseForgeApi.GetStringAsync(url);
            return ParseCurseForgeHits(json, _currentType, forHot: false, showSource);
        }

        // =====================================================
        // ============== 双源解析 → 共用 ModItem ==============
        // =====================================================

        private static List<ModItem> ParseModrinthHits(string json, string fallbackType, bool forHot, bool showSource)
        {
            JObject data = JObject.Parse(json);
            JArray hits = (JArray)data["hits"]!;

            List<ModItem> list = new List<ModItem>();
            foreach (JToken item in hits)
            {
                string projType = item["project_type"]?.ToString() ?? fallbackType;
                long downloads = item["downloads"]?.ToObject<long>() ?? 0;
                string[] categories = item["categories"]?.ToObject<string[]>() ?? Array.Empty<string>();
                string[] versions = item["versions"]?.ToObject<string[]>() ?? Array.Empty<string>();

                string tagInfo = forHot
                    ? $"🔥 {ProjectTypeDisplay(projType)} | Downloads: {FormatDownloads(downloads)} | Tags: {string.Join(" ", categories.Take(5))}"
                    : $"Versions: {string.Join(",", versions.Take(8))} | Tags: {string.Join(" ", categories)}";
                if (showSource) tagInfo += " | Modrinth";

                list.Add(new ModItem
                {
                    Title = item["title"]?.ToString() ?? "",
                    Description = item["description"]?.ToString() ?? "",
                    ProjectId = item["project_id"]?.ToString() ?? "",
                    IconUrl = item["icon_url"]?.ToString() ?? "",
                    Slug = item["slug"]?.ToString() ?? "",
                    ProjectType = projType,
                    Source = "modrinth",
                    Downloads = downloads,
                    TagInfo = tagInfo
                });
            }
            return list;
        }

        /// <summary>
        /// 解析 CurseForge /mods/search 响应（data 数组）。
        /// 字段差异：name/summary/id、logo.thumbnailUrl、downloadCount、latestFilesIndexes[].gameVersion。
        /// </summary>
        private static List<ModItem> ParseCurseForgeHits(string json, string projectType, bool forHot, bool showSource)
        {
            JObject data = JObject.Parse(json);
            JArray hits = data["data"] as JArray ?? new JArray();

            List<ModItem> list = new List<ModItem>();
            foreach (JToken item in hits)
            {
                long downloads = item["downloadCount"]?.ToObject<long>() ?? 0;
                string[] categories = (item["categories"] as JArray)?
                    .Select(c => c["slug"]?.ToString() ?? "")
                    .Where(s => s.Length > 0)
                    .ToArray() ?? Array.Empty<string>();
                string[] versions = (item["latestFilesIndexes"] as JArray)?
                    .Select(f => f["gameVersion"]?.ToString() ?? "")
                    .Where(CurseForgeApi.LooksLikeGameVersion)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray() ?? Array.Empty<string>();
                string iconUrl = item["logo"]?["thumbnailUrl"]?.ToString()
                                 ?? item["logo"]?["url"]?.ToString() ?? "";

                string tagInfo = forHot
                    ? $"🔥 {ProjectTypeDisplay(projectType)} | Downloads: {FormatDownloads(downloads)} | Tags: {string.Join(" ", categories.Take(5))}"
                    : $"Versions: {string.Join(",", versions.Take(8))} | Tags: {string.Join(" ", categories)}";
                if (showSource) tagInfo += " | CurseForge";

                list.Add(new ModItem
                {
                    Title = item["name"]?.ToString() ?? "",
                    Description = item["summary"]?.ToString() ?? "",
                    ProjectId = item["id"]?.ToString() ?? "",
                    IconUrl = iconUrl,
                    Slug = item["slug"]?.ToString() ?? "",
                    ProjectType = projectType,
                    Source = "curseforge",
                    Downloads = downloads,
                    TagInfo = tagInfo
                });
            }
            return list;
        }

        private static string ProjectTypeDisplay(string projType) => projType switch
        {
            "mod" => "Mod",
            "modpack" => L("DlTypeModpack", "整合包"),
            "resourcepack" => L("DlTypeResourcepack", "资源包"),
            "shader" => L("DlTypeShader", "光影"),
            "datapack" => L("DlTypeDatapack", "数据包"),
            "world" => L("DlTypeWorld", "世界"),
            _ => projType
        };

        private static string FormatDownloads(long downloads) =>
            downloads >= 1_000_000 ? $"{downloads / 1_000_000.0:F1}M"
            : downloads >= 1_000 ? $"{downloads / 1_000.0:F1}K"
            : downloads.ToString();

        // =====================================================
        // ================== 来源切换器 =======================
        // =====================================================

        /// <summary>当前选中的来源 tag：any / modrinth / curseforge。</summary>
        private string CurrentSourceTag() =>
            (SourceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "any";

        /// <summary>返回 (是否查 Modrinth, 是否查 CurseForge)。</summary>
        private (bool modrinth, bool curseforge) SelectedSources()
        {
            // 世界存档只有 CurseForge 有（与 PCL-CE 一致：PageDownloadWorld SupportModrinth=False），
            // 不管来源下拉选什么，一律只查 CurseForge。
            if (_currentType == "world") return (false, true);
            return CurrentSourceTag() switch
            {
                "modrinth" => (true, false),
                "curseforge" => (false, true),
                _ => (true, true)
            };
        }

        /// <summary>切换来源后立即按新来源刷新当前列表（搜索框有词就重新搜索，否则重新拉热门）。</summary>
        private async void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || MenuList.SelectedItem is not ListBoxItem || _currentType == "game")
                return;

            BclLogger.Log($"下载页：来源切换为 {CurrentSourceTag()}");
            await RefreshCurrentViewAsync();
        }

        private async Task RefreshCurrentViewAsync()
        {
            if (!string.IsNullOrWhiteSpace(SearchBox.Text.Trim()))
            {
                SearchBtnClick(SearchBtn, new RoutedEventArgs());
            }
            else
            {
                await LoadHotContent(_currentType);
            }
        }

        private async void DownloadItemClick(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            DownloadBar.Visibility = Visibility.Collapsed;

            // ★ 点击条目进入详情页（不再直接下载/弹对话框）：
            //   原版游戏 → 详情页里选加载器、填实例名；
            //   Modrinth 资源 → 详情页里选游戏版本、模组版本。
            if (_currentType == "game")
            {
                if (btn?.DataContext is GameVersionItem gv)
                    NavigateToDetail(gv);
            }
            else
            {
                if (btn?.DataContext is ModItem mi)
                    NavigateToDetail(mi);
            }
        }

        /// <summary>返回键：从收藏分类内回到收藏夹分类主页。</summary>
        private void BtnBackFromFavCategory_Click(object sender, RoutedEventArgs e)
            => ShowFavorites();

        /// <summary>
        /// 星标收藏/取消收藏（版本卡与收藏夹分类内通用）。
        /// 已收藏 → 直接取消；未收藏 → 弹出分类选择菜单，收藏到所选分类。
        /// </summary>
        private void FavoriteVersionClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var dc = (sender as FrameworkElement)?.DataContext;
                ModItem? item = dc switch
                {
                    GameVersionItem gv => gv.ToModItem(),
                    ModItem mi => mi,
                    _ => null
                };
                if (item == null) return;

                if (FindCategoryOf(item) != null)
                {
                    // 已收藏 → 取消收藏（并刷新当前列表）
                    ToggleFavorite(item, null);
                    RefreshResultAfterFavoriteChange();
                    DownloadTip.Text = LF("DlFavUncollected", "已取消收藏「{0}」", item.Title);
                }
                else
                {
                    ShowFavoriteCategoryPicker(sender, item);
                }
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"版本收藏失败 {ex.Message}");
            }
        }

        /// <summary>收藏后刷新当前视图：分类内条目变化实时反映，列表重建触发星标 DataTrigger。</summary>
        private void RefreshResultAfterFavoriteChange()
        {
            if (ResultList == null) return;
            if (_favCategoryView != null)
            {
                // 收藏分类内：重读分类数据，空了自动回分类主页
                var cat = FindCategory(_favCategoryView);
                var items = cat?.Items ?? new List<ModItem>();
                if (items.Count == 0)
                {
                    ShowFavorites();
                    return;
                }
                ResultList.ItemsSource = null;
                ResultList.ItemsSource = items;
                ResultList.UpdateLayout();
            }
            else if (ResultList.ItemsSource != null)
            {
                var src = ResultList.ItemsSource;
                ResultList.ItemsSource = null;
                ResultList.ItemsSource = src;
                ResultList.UpdateLayout();
            }
        }

        /// <summary>未收藏时弹出分类选择菜单：列出全部收藏分类，点击即收藏到该分类。</summary>
        private void ShowFavoriteCategoryPicker(object sender, ModItem item)
        {
            var menu = new ContextMenu();
            menu.SetResourceReference(Control.FontFamilyProperty, "AppFont");
            var cats = FavoriteCategories.Count > 0
                ? FavoriteCategories.ToList()
                : new List<FavoriteCategory> { GetDefaultCategory() };
            foreach (var cat in cats)
            {
                var mi = new MenuItem
                {
                    // ★ 下划线双写转义：分类名里的 _ 在 WPF 菜单是助记符会被吞
                    Header = (cat.Name == DefaultFavoriteCategory
                        ? L("DlFavDefault", "默认收藏")
                        : cat.Name).Replace("_", "__")
                };
                mi.Click += (_, _) =>
                {
                    ToggleFavorite(item, cat.Name);
                    RefreshResultAfterFavoriteChange();
                    DownloadTip.Text = LF("DlFavCollected", "已收藏「{0}」到「{1}」", item.Title, cat.Name);
                };
                menu.Items.Add(mi);
            }
            if (sender is FrameworkElement fe)
                menu.PlacementTarget = fe;
            menu.IsOpen = true;
        }

        private void NavigateToDetail(object data)
        {
            var frame = PageTransitionHelper.FindParentFrame(this);
            if (frame == null) return;

            System.Windows.Controls.Page? page = data switch
            {
                GameVersionItem gv => new DownloadDetailPage(gv, this),
                // 收藏夹分类内点击版本收藏项（Source=mojang 的包装 ModItem）→ 还原成版本详情
                ModItem mi when mi.Source == "mojang" => new DownloadDetailPage(GameVersionItem.FromModItem(mi)!, this),
                ModItem mi => new DownloadDetailPage(mi),
                _ => null
            };
            if (page == null) return;

            BclLogger.Log($"下载页：进入详情页 {data switch { GameVersionItem g => g.VersionId, ModItem m => m.Title, _ => "?" }}");
            frame.Navigate(page);
        }

        internal static List<string> GetCompatibleLoaders(string versionId)
        {
            List<string> loaders = new List<string> { "原版(Vanilla)" };

            string clean = versionId.Split('-')[0];
            if (!Version.TryParse(clean, out Version ver))
                return loaders;

            if (ver >= new Version(1, 14))
                loaders.Add("Fabric");
            // Forge 官方支持到最新版（实测 1.20.4 有 76 个、1.21 有 25 个），
            // 原来误写 <= 1.20.1 导致新版本选不到 Forge
            if (ver >= new Version(1, 5, 2))
            {
                loaders.Add("Forge");
                loaders.Add("OptiFine");
            }
            // 1.20.1 的 NeoForge(47.1.x/6.0.x) 已从官方 maven 下架，选了也装不上 → 从 1.20.2 起列
            if (ver >= new Version(1, 20, 2))
                loaders.Add("NeoForge");
            if (ver >= new Version(1, 18))
                loaders.Add("Quilt");

            return loaders;
        }

        private async Task<string?> GetOptiFineLatestUrl(string mcVersion)
        {
            var versions = await GetOptiFineVersions();
            return versions.TryGetValue(mcVersion, out string? url) ? url : null;
        }

        private async Task<Dictionary<string, string>> GetOptiFineVersions()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string html = await _httpClient.GetStringAsync("https://optifine.net/downloads");
                var rows = Regex.Matches(html,
                    @"<tr\b[^>]*downloadLineMain[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                foreach (Match row in rows)
                {
                    string rowHtml = row.Groups[1].Value;
                    int mirrorColumn = rowHtml.IndexOf("colMirror", StringComparison.OrdinalIgnoreCase);
                    if (mirrorColumn < 0) continue;
                    string mirrorHtml = rowHtml[mirrorColumn..];
                    Match hrefMatch = Regex.Match(mirrorHtml,
                        @"href\s*=\s*['""](?<url>[^'""]+)['""]", RegexOptions.IgnoreCase);
                    if (!hrefMatch.Success) continue;
                    string mirror = System.Net.WebUtility.HtmlDecode(hrefMatch.Groups["url"].Value);
                    Match fileMatch = Regex.Match(mirror, @"[?&]f=([^&]+\.jar)", RegexOptions.IgnoreCase);
                    if (!fileMatch.Success) continue;
                    string fileName = Uri.UnescapeDataString(fileMatch.Groups[1].Value);
                    Match mcMatch = Regex.Match(fileName, @"^OptiFine_(.+?)_HD_U_", RegexOptions.IgnoreCase);
                    if (!mcMatch.Success) continue;
                    result.TryAdd(mcMatch.Groups[1].Value, "https://optifine.net/adloadx?f=" + Uri.EscapeDataString(fileName));
                }
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"下载页：读取 OptiFine 版本列表失败：{ex.Message}");
            }
            return result;
        }

        private async Task DownloadFullGame(GameVersionItem ver, string loaderType, string instanceName)
        {
            BclLogger.Log($"下载页：开始下载游戏 {ver.VersionId} 加载器={loaderType} 实例={instanceName}");

            string mcRoot = BclLauncher_Core.GameDirs.ResolveMcDir();
            string assetsDir = Path.Combine(mcRoot, "assets");
            string versionsRoot = Path.Combine(mcRoot, "versions");

            string vanillaDir = Path.Combine(versionsRoot, ver.VersionId);
            string vanillaJsonPath = Path.Combine(vanillaDir, $"{ver.VersionId}.json");
            string instanceDir = Path.Combine(versionsRoot, instanceName);

            if (loaderType != "原版(Vanilla)" && Directory.Exists(instanceDir))
            {
                if (BCL.Controls.AppDialog.Show(
                    LF("DlInstanceExists", "实例 {0} 已存在，是否重新下载？", instanceName),
                    L("DlTipTitle", "提示"), MessageBoxButton.YesNo) == MessageBoxResult.No)
                {
                    DownloadTip.Text = L("DlCancelled", "已取消下载");
                    return;
                }
                try { Directory.Delete(instanceDir, true); } catch { }
            }

            // ★ 版本 json 与 client jar 都存在才跳过：只有 json 而缺 jar 时
            //   原来会整体秒跳过（看起来像"秒下载"），实际游戏跑不起来。
            //   下方 libs/assets 循环自带存在性检查，走全量分支即幂等补齐。
            // ★ 资产失败明细收集：不在 100% 处弹阻塞框（会卡住加载器安装），最后统一提示
            ConcurrentBag<string> assetFailures = new();
            bool needDownloadVanilla = !File.Exists(vanillaJsonPath)
                                    || !File.Exists(Path.Combine(vanillaDir, $"{ver.VersionId}.jar"));
            if (needDownloadVanilla)
            {
                BclLogger.Log($"下载页：下载原版 {ver.VersionId}");
                DownloadTip.Text = LF("DlGettingVersionInfo", "正在获取 {0} 的版本信息...", ver.VersionId);
                DownloadBar.Visibility = Visibility.Visible;
                DownloadBar.Value = 0;
                try
                {
                    string jsonContent = await DownloadWithRetry(ver.DetailUrl);
                    JObject versionJson = JObject.Parse(jsonContent);
                    Directory.CreateDirectory(vanillaDir);
                    File.WriteAllText(vanillaJsonPath, versionJson.ToString());
                    UpdateProgress(5, L("DlVersionInfoDone", "版本信息已下载"));

                    JToken clientToken = versionJson["downloads"]?["client"];
                    if (clientToken == null) throw new Exception(L("DlMissingClient", "缺少 client 下载信息"));
                    string clientUrl = clientToken["url"].ToString();
                    string clientJarPath = Path.Combine(vanillaDir, $"{ver.VersionId}.jar");
                    Task clientTask = DownloadFileDualSource(clientUrl, clientJarPath);

                    JArray libraries = (JArray)versionJson["libraries"];
                    string osName = GetOSName();
                    List<LibraryEntry> libEntries = new List<LibraryEntry>();
                    foreach (JToken lib in libraries)
                    {
                        JObject libObj = (JObject)lib;
                        if (libObj.ContainsKey("rules"))
                        {
                            JArray rules = (JArray)libObj["rules"];
                            bool allowed = false;
                            foreach (JToken rule in rules)
                            {
                                string action = rule["action"].ToString();
                                if (action == "allow" && (rule["os"] == null || rule["os"]["name"].ToString() == osName)) allowed = true;
                                else if (action == "disallow" && rule["os"] != null && rule["os"]["name"].ToString() == osName) allowed = false;
                            }
                            if (!allowed) continue;
                        }
                        JObject downloads = (JObject)libObj["downloads"];
                        if (downloads != null)
                        {
                            JObject artifact = (JObject)downloads["artifact"];
                            if (artifact != null)
                                libEntries.Add(new LibraryEntry { Url = artifact["url"].ToString(), Path = artifact["path"].ToString() });
                            if (downloads.ContainsKey("classifiers"))
                            {
                                JObject classifiers = (JObject)downloads["classifiers"];
                                string classifierKey = osName switch
                                {
                                    "windows" => "natives-windows",
                                    "macos" => "natives-macos",
                                    "linux" => "natives-linux",
                                    _ => null
                                };
                                if (classifierKey != null && classifiers.ContainsKey(classifierKey))
                                {
                                    JObject nativeObj = (JObject)classifiers[classifierKey];
                                    libEntries.Add(new LibraryEntry { Url = nativeObj["url"].ToString(), Path = nativeObj["path"].ToString() });
                                }
                            }
                        }
                    }
                    int totalLibs = libEntries.Count, completedLibs = 0;
                    object libLock = new object();
                    List<Task> libTasks = new List<Task>();
                    foreach (var entry in libEntries)
                    {
                        libTasks.Add(Task.Run(async () =>
                        {
                            await _downloadSemaphore.WaitAsync();
                            try
                            {
                                string savePath = Path.Combine(mcRoot, "libraries", entry.Path);
                                Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                                if (!File.Exists(savePath) || new FileInfo(savePath).Length == 0)
                                    await DownloadFileDualSource(entry.Url, savePath);
                            }
                            catch (Exception ex) { Debug.WriteLine($"Library error: {ex.Message}"); }
                            finally
                            {
                                _downloadSemaphore.Release();
                                lock (libLock)
                                {
                                    completedLibs++;
                                    double pct = 15 + (completedLibs * 60.0 / totalLibs);
                                    // ★ 走 UpdateProgress：同步到 GameProgress → 全局下载中心
                                    //   （原来只更本页进度条，右下角圆钮/任务栏收不到中间进度，卡 5%）
                                    UpdateProgress(pct, LF("DlDownloadingLibs", "下载库文件 ({0}/{1})", completedLibs, totalLibs));
                                }
                            }
                        }));
                    }
                    libTasks.Add(clientTask);
                    await Task.WhenAll(libTasks);
                    UpdateProgress(75, L("DlLibsClientDone", "库文件与客户端下载完成"));

                    JToken assetIndexToken = versionJson["assetIndex"];
                    if (assetIndexToken == null) throw new Exception(L("DlMissingAssetIndex", "缺少 assetIndex"));
                    string assetIndexUrl = assetIndexToken["url"].ToString();
                    string assetIndexId = assetIndexToken["id"].ToString();
                    string assetIndexPath = Path.Combine(assetsDir, "indexes", $"{assetIndexId}.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(assetIndexPath));
                    string assetIndexJson = await DownloadWithRetry(assetIndexUrl);
                    File.WriteAllText(assetIndexPath, assetIndexJson);
                    JObject assetIndex = JObject.Parse(assetIndexJson);
                    JObject objects = (JObject)assetIndex["objects"];
                    var assetList = objects.Properties().Select(p => new { Key = p.Name, Hash = p.Value["hash"].ToString() }).ToList();
                    int totalAssets = assetList.Count, completedAssets = 0;
                    ConcurrentBag<string> failed = assetFailures;
                    const int maxRetry = 3;
                    List<Task> assetTasks = new List<Task>();
                    foreach (var asset in assetList)
                    {
                        assetTasks.Add(Task.Run(async () =>
                        {
                            string hash = asset.Hash, subDir = hash.Substring(0, 2);
                            string savePath = Path.Combine(assetsDir, "objects", subDir, hash);
                            await _downloadSemaphore.WaitAsync();
                            try
                            {
                                if (File.Exists(savePath) && new FileInfo(savePath).Length > 0)
                                {
                                    Interlocked.Increment(ref completedAssets);
                                    return;
                                }
                                Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                                bool ok = false;
                                for (int i = 0; i < maxRetry && !ok; i++)
                                {
                                    try
                                    {
                                        string url = $"https://resources.download.minecraft.net/{subDir}/{hash}";
                                        string mirror = $"https://bmclapi2.bangbang93.com/assets/{subDir}/{hash}";
                                        ok = await DownloadAssetWithRetry(url, mirror, savePath);
                                    }
                                    catch (IOException) when (i < maxRetry - 1) { await Task.Delay(1000 * (i + 1)); }
                                }
                                if (!ok) failed.Add($"{asset.Key} (hash: {hash})");
                            }
                            finally
                            {
                                _downloadSemaphore.Release();
                                int cur = Interlocked.Increment(ref completedAssets);
                                double pct = 75 + (cur * 25.0 / totalAssets);
                                // ★ 同库文件循环：进度同步到 GameProgress → 右下角圆钮/任务栏
                                UpdateProgress(pct, LF("DlDownloadingAssets", "下载资源文件 ({0}/{1})", cur, totalAssets));
                            }
                        }));
                    }
                    await Task.WhenAll(assetTasks);
                    if (failed.Count > 0)
                        BclLogger.Warn($"下载页：{failed.Count} 个资源失败，将在下载结束后统一提示");
                }
                catch (Exception ex)
                {
                    DownloadBar.Visibility = Visibility.Collapsed;
                    DownloadTip.Text = L("DlFailed", "下载失败");
                    BclLogger.Error($"下载页：游戏下载失败 {ex.Message}");
                    BCL.Controls.AppDialog.Show(L("DlException", "异常") + $": {ex.Message}", L("DlErrorTitle", "错误"));
                    return;
                }
            }
            else
            {
                BclLogger.Log($"下载页：原版 {ver.VersionId} 已存在，跳过下载");
                DownloadTip.Text = LF("DlVanillaExists", "原版 {0} 已存在，跳过下载", ver.VersionId);
            }

            try
            {
                var selectedLoaders = loaderType.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string? coreLoader = selectedLoaders.FirstOrDefault(x => x is "Fabric" or "Forge" or "Quilt" or "NeoForge");
                bool addOptiFine = selectedLoaders.Contains("OptiFine", StringComparer.OrdinalIgnoreCase);
                if (addOptiFine && coreLoader != "Forge")
                {
                    BCL.Controls.AppDialog.Show("OptiFine 当前仅支持与 Forge 核心组合安装。", L("DlInstallFailedTitle", "加载器组合不兼容"));
                    return;
                }

                if (loaderType == "原版(Vanilla)")
                {
                    if (instanceName != ver.VersionId)
                    {
                        if (Directory.Exists(instanceDir)) Directory.Delete(instanceDir, true);
                        CopyDirectory(vanillaDir, instanceDir);
                        RenameVersionFiles(instanceDir, ver.VersionId, instanceName);
                    }
                }
                else if (coreLoader != null)
                {
                    UpdateProgress(96, LF("DlInstallingLoader", "正在安装 {0}...", coreLoader));
                    bool installed = await InstallLoader(coreLoader, ver.VersionId, instanceName, vanillaDir);
                    if (!installed)
                    {
                        BCL.Controls.AppDialog.Show(
                            LF("DlLoaderInstallFailed", "{0} 自动安装失败，请手动安装。", coreLoader),
                            L("DlTipTitle", "提示"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    if (addOptiFine)
                    {
                        UpdateProgress(99, L("DlInstallingOptifine", "正在下载 OptiFine..."));
                        bool optiFineInstalled = await InstallOptiFine(ver.VersionId, mcRoot);
                        if (!optiFineInstalled) return;
                    }
                }
                else if (addOptiFine)
                {
                    BCL.Controls.AppDialog.Show("请至少选择一个兼容的加载器核心。", L("DlInstallFailedTitle", "加载器组合不兼容"));
                    return;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：加载器处理失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(L("DlLoaderProcessFailed", "加载器处理失败") + $": {ex.Message}", L("DlErrorTitle", "错误"));
                return;
            }

            // ★ 资源失败统一在这里提示（下载+加载器都走完才弹，不再在 100% 处阻塞加载器安装）
            if (assetFailures.Count > 0)
            {
                string msg = LF("DlAssetsFailed", "{0} 个资源失败，可能影响游戏运行。\n{1}",
                    assetFailures.Count, string.Join("\n", assetFailures.Take(10)));
                if (assetFailures.Count > 10) msg += "\n... " + L("DlMore", "更多");
                BCL.Controls.AppDialog.Show(msg, L("DlPartialFailed", "部分资源失败"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            DownloadBar.Visibility = Visibility.Collapsed;
            DownloadTip.Text = LF("DlInstanceDone", "✅ {0} 下载完成", instanceName);
            VersionsChanged?.Invoke();
            BclLogger.Log($"下载页：游戏下载完成 {instanceName}");
            BCL.Controls.AppDialog.Show(
                LF("DlInstanceDoneMsg", "🎉 实例 {0} 下载完成！\n可在「选择版本」中找到它。", instanceName),
                L("DlDoneTitle", "完成"));
        }

        private async Task<bool> InstallOptiFine(string mcVersion, string instanceDir)
        {
            BclLogger.Log($"下载页：安装 OptiFine {mcVersion} 到实例 {instanceDir}");
            string? adUrl = await GetOptiFineLatestUrl(mcVersion);
            if (string.IsNullOrWhiteSpace(adUrl))
            {
                BclLogger.Warn($"下载页：未找到适配 {mcVersion} 的 OptiFine");
                BCL.Controls.AppDialog.Show(LF("DlOptifineNotFound", "未找到适配 {0} 的 OptiFine，请手动下载。", mcVersion),
                    L("DlTipTitle", "提示"));
                return false;
            }

            string tempInstaller = Path.Combine(Path.GetTempPath(), $"optifine-{Guid.NewGuid():N}.jar");
            try
            {
                DownloadTip.Text = L("DlDownloadingOptifine", "正在下载 OptiFine...");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                string interstitial = await _loaderDownloadClient.GetStringAsync(adUrl, timeout.Token);
                Match finalLink = Regex.Match(interstitial,
                    @"href\s*=\s*['""](?<url>[^'""]*downloadx\?f=[^'""]+)['""]",
                    RegexOptions.IgnoreCase);
                if (!finalLink.Success)
                    throw new InvalidDataException("OptiFine 官方下载页没有返回最终下载链接（可能需要稍后重试）。");

                string directUrl = new Uri(new Uri(adUrl), System.Net.WebUtility.HtmlDecode(finalLink.Groups["url"].Value)).AbsoluteUri;
                bool downloaded = await DownloadLoaderInstallerAsync("OptiFine", new[] { directUrl }, tempInstaller);
                if (!downloaded)
                    throw new IOException("OptiFine 安装器下载失败或返回内容不是有效 JAR。");

                string modsDir = Path.Combine(instanceDir, "mods");
                Directory.CreateDirectory(modsDir);
                Match fileMatch = Regex.Match(directUrl, @"[?&]f=([^&]+\.jar)", RegexOptions.IgnoreCase);
                string fileName = fileMatch.Success
                    ? Uri.UnescapeDataString(fileMatch.Groups[1].Value)
                    : $"OptiFine_{mcVersion}_latest.jar";
                string savePath = Path.Combine(modsDir, Path.GetFileName(fileName));
                File.Move(tempInstaller, savePath, true);
                BclLogger.Log($"下载页：OptiFine 安装完成 {savePath}");
                return true;
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：OptiFine 安装失败 {ex.Message}");
                BCL.Controls.AppDialog.Show($"OptiFine 安装失败：{ex.Message}", L("DlInstallFailedTitle", "安装失败"));
                return false;
            }
            finally
            {
                try { if (File.Exists(tempInstaller)) File.Delete(tempInstaller); } catch { }
            }
        }

        private async Task<bool> InstallLoader(string loaderType, string mcVersion, string instanceName, string vanillaDir)
        {
            BclLogger.Log($"下载页：安装加载器 {loaderType} {mcVersion} 实例={instanceName}");

            string mcRoot = BclLauncher_Core.GameDirs.ResolveMcDir();
            string versionsRoot = Path.Combine(mcRoot, "versions");
            string instanceDir = Path.Combine(versionsRoot, instanceName);

            // ★ Forge 走专门的 ForgeInstaller（2026-10 重写）。
            //   旧实现有两处硬伤：
            //     1) 调 BMCLAPI /forge/download 漏了文档里必填的 format 参数，
            //        服务端拼出 "...installer.undefined" → 302 → 404，第一个候选永远是死链；
            //        fallback 里的 &latest 同样 404。
            //     2) 用 versions.Last() 当“最新版”，但 /forge/minecraft/{mc} 返回的列表是无序的
            //        （1.20.1 实测末条 47.4.24，真正最新 47.4.26 在倒数第 3 位）。
            //   现在版本解析、maven 直链、headless 安装、进度与结果全部收敛到 ForgeInstaller，
            //   下面只负责把产物改成用户指定的实例名。
            if (loaderType == "Forge")
            {
                string forgeJava = await EnsureJavaForLoaderAsync(mcVersion) ?? "";
                if (string.IsNullOrEmpty(forgeJava))
                {
                    int requiredJava = JavaSelector.GetRequiredJavaMajor(mcVersion);
                    BCL.Controls.AppDialog.Show(
                        $"未能准备 Forge 安装所需的 Java {requiredJava}。请检查网络后重试，或手动安装对应 Java。",
                        L("DlErrorTitle", "错误"));
                    return false;
                }

                var forgeResult = await ForgeInstaller.InstallAsync(
                    new ForgeInstallOptions
                    {
                        GameRoot = mcRoot,
                        McVersion = mcVersion,
                        JavaPath = forgeJava
                    },
                    new Progress<ForgeProgress>(p => UpdateProgress(96 + p.Percent * 0.03, p.Message)));

                if (!forgeResult.Success)
                {
                    BclLogger.Error($"下载页：Forge 安装失败 {forgeResult.Error}");

                    // 源站明确说该 MC 版本没有 Forge（预发布版常见）→ 给准确提示，不甩锅网络
                    if (forgeResult.Error.Contains("没有可用的 Forge", StringComparison.Ordinal))
                        BCL.Controls.AppDialog.Show(
                            LF("DlLoaderNoVersion", "该 Minecraft 版本没有可用的 {0} 版本。", loaderType),
                            L("DlErrorTitle", "错误"));
                    else
                        BCL.Controls.AppDialog.Show(
                            forgeResult.Error + ForgeFailureHint(forgeResult),
                            L("DlInstallFailedTitle", "安装失败"));
                    return false;
                }

                return FinalizeLoaderInstance(forgeResult.VersionDir, loaderType, instanceName, mcVersion,
                    vanillaDir, versionsRoot, instanceDir);
            }

            string installerPath = Path.Combine(Path.GetTempPath(), $"{loaderType.ToLowerInvariant()}-installer-{Guid.NewGuid():N}.jar");
            string[] urls;
            try
            {
                urls = await GetLoaderUrlsAsync(loaderType, mcVersion);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：获取 {loaderType} 安装器地址失败：{ex}");
                BCL.Controls.AppDialog.Show($"无法查询 {loaderType} 安装器版本。\n\n{FriendlyNetError(ex)}", L("DlInstallFailedTitle", "安装失败"));
                return false;
            }

            if (urls.Length == 0)
            {
                BCL.Controls.AppDialog.Show(
                    LF("DlLoaderNoVersion", "该 Minecraft 版本没有可用的 {0} 版本。", loaderType),
                    L("DlErrorTitle", "错误"));
                return false;
            }

            bool downloaded = await DownloadLoaderInstallerAsync(loaderType, urls, installerPath);
            if (!downloaded)
            {
                BclLogger.Error($"下载页：{loaderType} 安装器所有下载源均失败：{string.Join(" | ", urls)}");
                BCL.Controls.AppDialog.Show(L("DlInstallerDownloadFailed", "无法下载安装器，请检查网络。") +
                                "\n\n已自动重试多个下载源；请检查网络代理或稍后重试。",
                    L("DlErrorTitle", "错误"));
                return false;
            }

            string javaPath = await EnsureJavaForLoaderAsync(mcVersion);
            if (string.IsNullOrEmpty(javaPath))
            {
                int requiredJava = JavaSelector.GetRequiredJavaMajor(mcVersion);
                BclLogger.Error($"下载页：未能准备 MC {mcVersion} 加载器安装所需 Java {requiredJava}");
                BCL.Controls.AppDialog.Show(
                    $"未能准备 {mcVersion} 加载器安装所需的 Java {requiredJava}。\n请检查网络后重试，或手动安装对应 Java。",
                    L("DlNoJavaForLoader", "未找到 Java，无法自动安装。请手动安装加载器。"));
                try { File.Delete(installerPath); } catch { }
                return false;
            }
            BclLogger.Log($"下载页：使用 Java {javaPath} 安装 {loaderType} {mcVersion}");

            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                WorkingDirectory = mcRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            string headless = "-Djava.awt.headless=true ";

            if (loaderType == "Fabric")
            {
                psi.Arguments = $"{headless}-jar \"{installerPath}\" client -dir \"{mcRoot}\" -mcversion {mcVersion}";
            }
            else if (loaderType == "Quilt")
            {
                psi.Arguments = $"{headless}-jar \"{installerPath}\" install client {mcVersion} --install-dir=\"{mcRoot}\"";
            }
            else
            {
                psi.Arguments = $"{headless}-jar \"{installerPath}\" --installClient \"{mcRoot}\"";
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    string parent = Directory.GetParent(mcRoot)!.FullName;
                    psi.Environment["APPDATA"] = parent;
                    psi.Environment["USERPROFILE"] = parent;
                    psi.Environment["HOME"] = parent;
                }

                // ★ Forge/NeoForge 安装器硬性要求目标 .minecraft 里存在 launcher_profiles.json
                //   （原版启动器的配置文件），缺失时直接报
                //   "There is no minecraft launcher profile ... you need to run the launcher first!"
                //   并以退出码 1 结束 —— BCL 是自研启动器，从不生成该文件，导致 Forge 安装必失败。
                //   这里缺失时补写最小合法结构，安装器会自行往 profiles 里追加 Forge 条目。
                EnsureLauncherProfiles(mcRoot);
            }

            DownloadTip.Text = LF("DlInstallingLoaderLong", "正在安装 {0}...（首次安装需下载依赖，请耐心等待）", loaderType);
            BclLogger.Log($"下载页：{loaderType} 安装命令 {psi.FileName} {psi.Arguments}");

            try
            {
                using var proc = new Process { StartInfo = psi };
                proc.Start();
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();

                bool exited = await Task.Run(() => proc.WaitForExit(900000));
                if (!exited)
                {
                    try { proc.Kill(); } catch { }
                    BclLogger.Error($"下载页：{loaderType} 安装超时（15 分钟）");
                    BCL.Controls.AppDialog.Show(
                        LF("DlInstallTimeout", "{0} 安装超时（15 分钟），已强制结束。\n可能原因：网络慢，或安装器要求下载大量依赖。", loaderType),
                        L("DlInstallTimeoutTitle", "安装超时"));
                    try { File.Delete(installerPath); } catch { }
                    return false;
                }

                string stdout = await stdoutTask;
                string stderr = await stderrTask;

                BclLogger.Log($"下载页：{loaderType} 安装器 stdout:\n{stdout}");
                if (!string.IsNullOrWhiteSpace(stderr))
                    BclLogger.Log($"下载页：{loaderType} 安装器 stderr:\n{stderr}");

                if (proc.ExitCode != 0)
                {
                    string errText = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                    if (string.IsNullOrWhiteSpace(errText))
                        errText = L("DlInstallNoOutput", "安装器未产生任何输出。");

                    // ★ 安装器输出的前段是 JVM info / Host 诊断，真正的报错在末尾。
                    //   原先截"前 500 字符"会把关键错误截掉（实测 Forge 缺 launcher_profiles
                    //   的报错排在 600+ 字符处，用户只能看到一堆 Host 诊断）→ 改截尾部。
                    //   完整输出全部进 BclLogger，可在终端页查看。
                    string shortErr = errText.Length > 500
                        ? "...\n" + errText.Substring(errText.Length - 500)
                        : errText;

                    BclLogger.Error($"下载页：{loaderType} 安装失败 退出码 {proc.ExitCode}\n{errText}");

                    // Forge/NeoForge 安装器会把完整日志写到工作目录（<安装器名>.log），附上路径
                    string installerLog = Path.Combine(mcRoot, Path.GetFileName(installerPath) + ".log");
                    string logHint = File.Exists(installerLog)
                        ? "\n\n" + LF("DlInstallLogPath", "安装器完整日志：{0}", installerLog)
                        : "";

                    BCL.Controls.AppDialog.Show(
                        LF("DlInstallErrorCode", "安装器返回错误代码 {0}\n{1}", proc.ExitCode, shortErr) + logHint,
                        L("DlInstallFailedTitle", "安装失败"));
                    try { File.Delete(installerPath); } catch { }
                    return false;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：{loaderType} 安装异常 {ex.Message}");
                BCL.Controls.AppDialog.Show(L("DlInstallException", "安装异常") + $": {ex.Message}", L("DlErrorTitle", "错误"));
                try { File.Delete(installerPath); } catch { }
                return false;
            }
            finally
            {
                try { File.Delete(installerPath); } catch { }
            }

            var candidateRoots = new List<string> { mcRoot };
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(appData))
                    candidateRoots.Add(Path.Combine(appData, ".minecraft"));
            }
            catch { }
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile))
                    candidateRoots.Add(Path.Combine(userProfile, ".minecraft"));
            }
            catch { }

            string loaderLower = loaderType.ToLowerInvariant();

            string targetDir = null;
            foreach (var root in candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string vRoot = Path.Combine(root, "versions");
                if (!Directory.Exists(vRoot)) continue;
                BclLogger.Log($"下载页：扫描 {vRoot}");
                foreach (var dir in Directory.EnumerateDirectories(vRoot))
                {
                    string dirName = Path.GetFileName(dir);
                    BclLogger.Log($"  - {dirName}");

                    if (string.Equals(dir, vanillaDir, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(dir, instanceDir, StringComparison.OrdinalIgnoreCase)) continue;

                    bool containsVersion = dirName.IndexOf(mcVersion, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool containsLoader = dirName.IndexOf(loaderLower, StringComparison.OrdinalIgnoreCase) >= 0;

                    if (containsVersion && containsLoader)
                    {
                        targetDir = dir;
                        BclLogger.Log($"下载页：命中目标目录 {dir}");
                        break;
                    }
                }
                if (targetDir != null) break;
            }

            if (targetDir == null)
            {
                BclLogger.Error($"下载页：{loaderType} 安装后未找到新版本目录");
                BCL.Controls.AppDialog.Show(
                    LF("DlLoaderDirNotFound", "{0} 安装后未找到版本目录。\n已扫描：{1}\n请查看 BCL 日志了解详情。",
                       loaderType, string.Join("、", candidateRoots.Distinct())),
                    L("DlTipTitle", "提示"));
                return false;
            }

            return FinalizeLoaderInstance(targetDir, loaderType, instanceName, mcVersion,
                vanillaDir, versionsRoot, instanceDir);
        }

        /// <summary>
        /// 把安装器新生成的版本目录改成用户指定的实例名：
        /// 移动/复制目录 → 重写 json 的 id 与 inheritsFrom → 补齐原版 jar。
        /// Forge（走 ForgeInstaller）与其它加载器共用这段收尾逻辑。
        /// </summary>
        private bool FinalizeLoaderInstance(string targetDir, string loaderType, string instanceName,
            string mcVersion, string vanillaDir, string versionsRoot, string instanceDir)
        {
            try
            {
                if (Directory.Exists(instanceDir))
                    Directory.Delete(instanceDir, true);

                Directory.CreateDirectory(versionsRoot);

                if (!string.Equals(targetDir, instanceDir, StringComparison.OrdinalIgnoreCase))
                {
                    CopyDirectory(targetDir, instanceDir);
                    try { Directory.Delete(targetDir, true); } catch { }
                }

                string jsonFile = Directory.GetFiles(instanceDir, "*.json")
                    .FirstOrDefault(f => !f.EndsWith(".installer.json", StringComparison.OrdinalIgnoreCase));
                if (jsonFile == null)
                {
                    BclLogger.Error($"下载页：{loaderType} 版本目录里没有 JSON");
                    return false;
                }

                string newJsonPath = Path.Combine(instanceDir, $"{instanceName}.json");
                var json = JObject.Parse(File.ReadAllText(jsonFile));
                json["id"] = instanceName;
                json["inheritsFrom"] = mcVersion;
                File.WriteAllText(newJsonPath, json.ToString());
                if (!string.Equals(jsonFile, newJsonPath, StringComparison.OrdinalIgnoreCase))
                    File.Delete(jsonFile);

                string vanillaJar = Path.Combine(vanillaDir, $"{mcVersion}.jar");
                string instanceJar = Path.Combine(instanceDir, $"{instanceName}.jar");
                if (File.Exists(vanillaJar) && !File.Exists(instanceJar))
                    File.Copy(vanillaJar, instanceJar, true);

                BclLogger.Log($"下载页：{loaderType} 安装完成，实例目录 {instanceDir}");
                return true;
            }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：重命名加载器目录失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(L("DlHandleLoaderDirFailed", "处理加载器目录失败") + $": {ex.Message}", L("DlErrorTitle", "错误"));
                return false;
            }
        }

        /// <summary>
        /// 失败提示补充：安装器输出尾部 + 完整日志路径。
        /// 安装器输出的前段是 JVM/Host 诊断，真正的报错在末尾，所以直接透传 ForgeInstaller 截好的尾部。
        /// </summary>
        private string ForgeFailureHint(ForgeInstallResult result)
        {
            string text = "";

            if (!string.IsNullOrWhiteSpace(result.OutputTail))
                text += "\n\n" + result.OutputTail;

            if (!string.IsNullOrEmpty(result.InstallerLog) && File.Exists(result.InstallerLog))
                text += "\n\n" + LF("DlInstallLogPath", "安装器完整日志：{0}", result.InstallerLog);

            return text;
        }

        /// <summary>
        /// 确保目标 .minecraft 里存在 launcher_profiles.json。
        /// Forge/NeoForge 安装器缺失该文件时直接报
        /// "There is no minecraft launcher profile ... you need to run the launcher first!" 并退出码 1
        /// （该文件是原版启动器的配置，BCL 自研启动器从不生成）。
        /// 已存在则绝不改动；缺失时写入最小合法结构，安装器会自行往 profiles 里追加 Forge 条目。
        /// </summary>
        private static void EnsureLauncherProfiles(string mcRoot)
        {
            try
            {
                string path = Path.Combine(mcRoot, "launcher_profiles.json");
                if (File.Exists(path)) return;

                const string minimal =
                    "{\n" +
                    "  \"profiles\": {},\n" +
                    "  \"settings\": {},\n" +
                    "  \"version\": 3\n" +
                    "}";
                File.WriteAllText(path, minimal);
                BclLogger.Log($"下载页：已补建 {path}（Forge/NeoForge 安装器要求）");
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"下载页：补建 launcher_profiles.json 失败 {ex.Message}");
            }
        }

        private async Task<string[]> GetLoaderUrlsAsync(string loaderType, string mcVersion)
        {
            switch (loaderType)
            {
                case "Fabric":
                    try
                    {
                        string meta = await _httpClient.GetStringAsync("https://meta.fabricmc.net/v2/versions/installer");
                        JArray arr = JArray.Parse(meta);
                        string latest = arr[0]!["version"]!.ToString();
                        return new[]
                        {
                            $"https://maven.fabricmc.net/net/fabricmc/fabric-installer/{latest}/fabric-installer-{latest}.jar"
                        };
                    }
                    catch
                    {
                        // Fabric 官方安装器发布入口的稳定 fallback。
                        return new[]
                        {
                            "https://maven.fabricmc.net/net/fabricmc/fabric-installer/1.1.2/fabric-installer-1.1.2.jar"
                        };
                    }
                case "Forge":
                    // Forge 主流程已改走 ForgeInstaller（见 InstallLoader 开头），这里保留一份
                    // 正确实现作为兜底。切勿改回 /forge/download?...&category=installer：
                    // 该接口文档里 format 是必填项，漏传会被拼成 "...installer.undefined" → 404，
                    // 且 &latest 这种写法文档里根本不存在（2026-10-05 实测均为 404）。
                    try
                    {
                        var forgeBuild = await ForgeInstaller.ResolveBuildAsync(mcVersion);
                        return forgeBuild is null
                            ? Array.Empty<string>()
                            : ForgeInstaller.GetInstallerUrls(forgeBuild).ToArray();
                    }
                    catch
                    {
                        return Array.Empty<string>();
                    }
                case "NeoForge":
                    return await GetNeoForgeInstallerUrlsAsync(mcVersion);
                case "Quilt":
                    try
                    {
                        string metadata = await _httpClient.GetStringAsync(
                            "https://maven.quiltmc.org/repository/release/org/quiltmc/quilt-installer/maven-metadata.xml");
                        string version = Regex.Match(metadata, @"<release>([^<]+)</release>").Groups[1].Value.Trim();
                        if (string.IsNullOrWhiteSpace(version))
                            version = Regex.Match(metadata, @"<latest>([^<]+)</latest>").Groups[1].Value.Trim();
                        if (string.IsNullOrWhiteSpace(version)) version = "0.9.1";

                        string jar = $"org/quiltmc/quilt-installer/{version}/quilt-installer-{version}.jar";
                        return new[]
                        {
                            $"https://maven.quiltmc.org/repository/release/{jar}"
                        };
                    }
                    catch
                    {
                        return new[]
                        {
                            "https://maven.quiltmc.org/repository/release/org/quiltmc/quilt-installer/0.15.1/quilt-installer-0.15.1.jar",
                            "https://maven.quiltmc.org/repository/release/org/quiltmc/quilt-installer/0.9.1/quilt-installer-0.9.1.jar"
                        };
                    }

                default:
                    return Array.Empty<string>();
            }
        }

        /// <summary>
        /// MC 版本 → NeoForge 版本前缀。
        /// 规律（来自官方 maven-metadata 实测）：1.21.1 → "21.1."、1.21 → "21.0."、
        /// 1.20.4 → "20.4."、新编号 26.3 → "26.3."。
        /// </summary>
        private static string NeoForgeVersionPrefix(string mcVersion)
        {
            string clean = mcVersion.Split('-')[0];
            var parts = clean.Split('.');
            if (parts.Length >= 2 && parts[0] == "1")
                return parts.Length >= 3 ? $"{parts[1]}.{parts[2]}." : $"{parts[1]}.0.";
            return clean + ".";
        }

        /// <summary>
        /// NeoForge 安装器下载地址。
        /// BMCLAPI 的 /neoforge/* 接口已全部下线（实测 404），改用官方 maven-metadata.xml：
        /// 取「匹配前缀 + 非 beta 的最大版本」生成 installer jar 地址。
        /// 注意：1.20.1 的 NeoForge(47.1.x/6.0.x) 已被官方从 metadata 下架，这里自然查不到，
        /// InstallLoader 会报"无法下载安装器"（与直接 404 一致，但不再依赖死接口）。
        /// </summary>
        private async Task<string[]> GetNeoForgeInstallerUrlsAsync(string mcVersion)
        {
            string xml = await _httpClient.GetStringAsync(
                "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml");

            string prefix = NeoForgeVersionPrefix(mcVersion);

            // 按去掉预发布后缀的数字主版本排序；优先正式版，只有 beta 时退级用 beta
            // （实测：1.21.1→21.1.252、1.21→21.0.167、1.20.4→20.4.251、1.21.4→21.4.158 均 200）
            var candidates = Regex.Matches(xml, @"<version>([^<]+)</version>")
                .Select(m => m.Groups[1].Value.Trim())
                .Where(v => v.StartsWith(prefix, StringComparison.Ordinal)
                            && Version.TryParse(v.Split('-')[0], out _))
                .OrderByDescending(v => Version.Parse(v.Split('-')[0]))
                .ToList();

            string best = candidates.FirstOrDefault(v => v.IndexOf('-') < 0)
                          ?? candidates.FirstOrDefault();

            if (string.IsNullOrEmpty(best))
            {
                BclLogger.Warn($"下载页：未找到 {mcVersion} 对应的 NeoForge（前缀 {prefix}）");
                return Array.Empty<string>();
            }

            BclLogger.Log($"下载页：NeoForge {mcVersion} → {best}");
            return new[]
            {
                $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{best}/neoforge-{best}-installer.jar"
            };
        }

        private async Task<bool> DownloadLoaderInstallerAsync(string loaderType, string[] sourceUrls, string destinationPath)
        {
            var urls = ExpandLoaderInstallerMirrors(sourceUrls)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string stagingPath = destinationPath + ".partial";
            var errors = new List<string>();

            try { Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!); }
            catch (Exception ex)
            {
                BclLogger.Error($"下载页：无法创建安装器临时目录：{ex.Message}");
                return false;
            }

            foreach (string url in urls)
            {
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    try
                    {
                        try { File.Delete(stagingPath); } catch { }
                        DownloadTip.Text = $"正在下载 {loaderType} 安装器（来源 {Array.IndexOf(urls, url) + 1}/{urls.Length}，重试 {attempt}/2）…";
                        BclLogger.Log($"下载页：下载 {loaderType} 安装器 {url}（{attempt}/2）");

                        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
                        using var response = await _loaderDownloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                        if (!response.IsSuccessStatusCode)
                        {
                            errors.Add($"HTTP {(int)response.StatusCode} {new Uri(url).Host}");
                            BclLogger.Warn($"下载页：{loaderType} 安装器源返回 HTTP {(int)response.StatusCode}：{url}");
                            break;
                        }

                        await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
                        await using (var file = new FileStream(stagingPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
                            await source.CopyToAsync(file, 131072, timeout.Token);

                        var info = new FileInfo(stagingPath);
                        if (info.Length < 4096 || !await IsValidJarAsync(stagingPath))
                        {
                            errors.Add($"下载内容不是有效 JAR：{new Uri(url).Host}");
                            BclLogger.Warn($"下载页：{loaderType} 安装器文件损坏/非 JAR（{info.Length} 字节）：{url}");
                            File.Delete(stagingPath);
                            break;
                        }

                        File.Move(stagingPath, destinationPath, true);
                        BclLogger.Log($"下载页：{loaderType} 安装器下载并校验完成（{info.Length:N0} 字节）");
                        return true;
                    }
                    catch (OperationCanceledException)
                    {
                        errors.Add($"下载超时：{new Uri(url).Host}");
                        BclLogger.Warn($"下载页：{loaderType} 安装器下载超时：{url}");
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{new Uri(url).Host}: {ex.Message}");
                        BclLogger.Warn($"下载页：{loaderType} 安装器下载异常：{url}；{ex.Message}");
                    }
                    finally
                    {
                        try { if (File.Exists(stagingPath)) File.Delete(stagingPath); } catch { }
                    }

                    if (attempt < 2) await Task.Delay(600 * attempt);
                }
            }

            BclLogger.Error($"下载页：{loaderType} 安装器下载失败详情：{string.Join("；", errors)}");
            return false;
        }

        private static IEnumerable<string> ExpandLoaderInstallerMirrors(IEnumerable<string> sourceUrls)
        {
            foreach (string url in sourceUrls)
            {
                yield return url;

                string? mirror = null;
                if (url.StartsWith("https://maven.neoforged.net/releases/", StringComparison.OrdinalIgnoreCase))
                    mirror = "https://bmclapi2.bangbang93.com/maven/" + new Uri(url).AbsolutePath.Replace("/releases/", "/").TrimStart('/');

                if (!string.IsNullOrWhiteSpace(mirror)) yield return mirror;
            }
        }

        private static async Task<bool> IsValidJarAsync(string path)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
                if (stream.Length < 4) return false;
                byte[] signature = new byte[4];
                int read = await stream.ReadAsync(signature.AsMemory(0, signature.Length));
                return read == 4 && signature[0] == 0x50 && signature[1] == 0x4B &&
                       (signature[2] is 0x03 or 0x05 or 0x07) &&
                       (signature[3] is 0x04 or 0x06 or 0x08);
            }
            catch { return false; }
        }

        private async Task<string?> EnsureJavaForLoaderAsync(string mcVersion)
        {
            string? java = FindJavaForVersion(mcVersion);
            if (!string.IsNullOrWhiteSpace(java)) return java;

            int required = JavaSelector.GetRequiredJavaMajor(mcVersion);
            DownloadTip.Text = $"本机缺少安装加载器所需的 Java {required}，正在自动准备…";
            BclLogger.Log($"下载页：缺少 Java {required}，自动下载后用于 {mcVersion} 加载器安装");
            var progress = new Progress<double>(percent =>
                UpdateProgress(96, $"下载 Java {required}… {percent:F0}%"));

            string? javaw = await JavaDownloader.EnsureAsync(required, progress);
            if (string.IsNullOrWhiteSpace(javaw)) return null;

            string javaExe = Path.Combine(Path.GetDirectoryName(javaw)!, "java.exe");
            if (File.Exists(javaExe)) return javaExe;
            return File.Exists(javaw) ? javaw : null;
        }

        private string FindJavaForVersion(string mcVersion)
        {
            int required = JavaSelector.GetRequiredJavaMajor(mcVersion);

            var candidates = new List<string>();

            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrWhiteSpace(javaHome))
            {
                string javaExe = Path.Combine(javaHome, "bin", "java.exe");
                if (File.Exists(javaExe) && !candidates.Contains(javaExe, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(javaExe);
            }

            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string full = Path.Combine(p.Trim(), "java.exe");
                    if (File.Exists(full) && !candidates.Contains(full, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(full);
                }
                catch { }
            }

            string[] commonRoots = new[]
            {
                @"C:\Program Files\Java",
                @"C:\Program Files (x86)\Java",
                @"C:\Program Files\Eclipse Adoptium",
                @"C:\Program Files\Microsoft",
                @"C:\Program Files\Zulu",
                @"C:\Program Files\BellSoft",
                @"C:\Program Files\Amazon Corretto",
                @"C:\Program Files\Semeru"
            };
            foreach (var root in commonRoots)
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var sub in Directory.GetDirectories(root))
                    {
                        string exe = Path.Combine(sub, "bin", "java.exe");
                        if (File.Exists(exe) && !candidates.Contains(exe, StringComparer.OrdinalIgnoreCase))
                            candidates.Add(exe);
                    }
                }
                catch { }
            }

            string? best = null;
            int bestMajor = int.MaxValue;
            foreach (var exe in candidates)
            {
                int major = GetJavaMajor(exe);
                if (major <= 0) continue;
                BclLogger.Log($"下载页：候选 Java {exe} 主版本 {major}");

                // 安装器需要至少达到 MC 所需主版本；不足的 Java 不能因“差距较近”而被选中。
                if (major < required) continue;
                if (major < bestMajor)
                {
                    bestMajor = major;
                    best = exe;
                }
                if (major == required) break;
            }

            if (!string.IsNullOrEmpty(best))
            {
                BclLogger.Log($"下载页：为 {mcVersion} 选择 Java {best}（最低需要 Java {required}，实际 Java {bestMajor}）");
                return best;
            }

            BclLogger.Warn($"下载页：未找到满足 Java {required} 的运行时；拒绝用过低版本启动加载器安装器");
            return null;
        }

        private int GetJavaMajor(string javaExe)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = javaExe,
                    Arguments = "-version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return -1;
                string output = proc.StandardError.ReadToEnd() + proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(3000);

                var m = Regex.Match(output, @"version\s+""(?:1\.)?(\d+)");
                if (m.Success && int.TryParse(m.Groups[1].Value, out int major))
                    return major;
                return -1;
            }
            catch
            {
                return -1;
            }
        }


        private void UpdateProgress(double value, string tip)
        {
            Dispatcher.Invoke(() =>
            {
                DownloadBar.Value = value;
                DownloadTip.Text = tip;
            });
            GameProgress?.Invoke(value, tip);
        }

        /// <summary>
        /// 供「下载详情页」调用的原版下载入口：包装 DownloadFullGame，
        /// 结束时统一触发 GameDownloadFinished。
        /// </summary>
        internal async Task RunFullGameDownloadAsync(GameVersionItem ver, string loaderType, string instanceName)
        {
            try
            {
                await DownloadFullGame(ver, loaderType, instanceName);
            }
            finally
            {
                GameDownloadFinished?.Invoke();
            }
        }

        /// <summary>
        /// 多源文本下载（PCL-CE 同款原理）：官方地址 + BMCLAPI 镜像逐源竞速，先到先得；
        /// 每源 15 秒超时，全部失败退避重试。官方源在国内慢/不可达时不再干等 30 秒。
        /// </summary>
        private async Task<string> DownloadWithRetry(string url, int retries = 3)
        {
            var sources = new List<string>();
            foreach (var mirror in BclLauncher_Core.DownloadSources.BmclapiMirrorCandidates(url))
                if (!string.IsNullOrWhiteSpace(mirror) && !sources.Contains(mirror))
                    sources.Add(mirror);
            if (!sources.Contains(url)) sources.Add(url);

            for (int i = 0; i < retries; i++)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var tasks = sources.Select(s => FetchTextAsync(s, cts.Token)).ToList();
                while (tasks.Count > 0)
                {
                    var completed = await Task.WhenAny(tasks);
                    tasks.Remove(completed);
                    var (ok, text) = await completed;
                    if (ok && !string.IsNullOrWhiteSpace(text))
                    {
                        cts.Cancel();
                        return text;
                    }
                }
                if (i < retries - 1) await Task.Delay(600 * (i + 1));
            }
            throw new Exception(L("DlDownloadFailed", "下载失败") + $": {url}");
        }

        private async Task<(bool ok, string text)> FetchTextAsync(string url, CancellationToken ct)
        {
            try { return (true, await _httpClient.GetStringAsync(url, ct)); }
            catch { return (false, ""); }
        }

        /// <summary>
        /// Modrinth 请求：单次 20 秒快速失败 + 最多 3 次重试。
        /// 用独立 CancellationToken 而不是改 _httpClient.Timeout —— 后者还服务于版本清单等长下载，不能一刀切调短。
        /// 原实现直接 GetStringAsync（30 秒一次性超时、无重试），国内访问 Modrinth 时很容易整页失败。
        /// ★ 20s 而非 12s：与 CurseForge 并行拉取时两源互相挤占带宽（CF 响应约 1.28MB），
        ///   实测并行总耗时可超 40 秒，12s 会让两源双双超时 → "全部来源加载不出来，单个却可以"。
        /// </summary>
        private async Task<string> GetModrinthAsync(string url, int retries = 3)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    return await _httpClient.GetStringAsync(url, cts.Token);
                }
                catch (Exception ex) when (i < retries - 1 && IsTimeout(ex))
                {
                    BclLogger.Log($"下载页：Modrinth 请求超时，{800 * (i + 1)}ms 后第 {i + 2}/{retries} 次重试");
                    await Task.Delay(800 * (i + 1));
                }
            }
        }

        /// <summary>是否为超时类异常（HttpClient 超时会抛 TaskCanceledException）。</summary>
        private static bool IsTimeout(Exception ex) =>
            ex is TaskCanceledException || ex is OperationCanceledException ||
            ex.Message.Contains("Timeout", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("canceled due to the configured HttpClient", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 把 HttpClient 的英文技术报错翻成用户能看懂、且知道下一步做什么的中文提示。
        /// 例：The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.
        ///    → 网络超时（30 秒未响应）...
        /// </summary>
        private string FriendlyNetError(Exception ex)
        {
            if (IsTimeout(ex))
                return L("DlTimeout",
                    "网络超时：服务器在 30 秒内没有响应。\n\n" +
                    "Modrinth 在国内访问偶尔会很慢，建议先重试；仍失败的话可开启网络代理/加速器。\n\n" +
                    "原始错误：") + ex.Message;

            if (ex is HttpRequestException)
                return L("DlConnFailed", "无法连接服务器，请检查网络后重试。") + $"\n\n原始错误：{ex.Message}";

            return ex.Message;
        }

        private async Task DownloadFileDualSource(string originalUrl, string savePath)
        {
            if (File.Exists(savePath) && new FileInfo(savePath).Length > 0) return;
            var urls = new List<string>();
            // ★ 镜像候选由 DownloadSources.BmclapiMirrorCandidates 统一给出（PCL-CE 同款 host 改写表）
            foreach (var mirror in BclLauncher_Core.DownloadSources.BmclapiMirrorCandidates(originalUrl))
                if (!string.IsNullOrWhiteSpace(mirror) && !urls.Contains(mirror))
                    urls.Add(mirror);
            if (!urls.Contains(originalUrl)) urls.Add(originalUrl);
            if (!await DownloadAnySource(urls.ToArray(), savePath))
                throw new Exception(L("DlDownloadFailed", "下载失败") + $": {originalUrl}");
        }

        /// <summary>
        /// 多源下载：镜像 + 官方竞速，先到先得。
        /// ★ PCL-CE 原理：临时文件 .tmp 落盘 → 校验非空 → 原子提升到最终路径；
        ///   失败即清理临时文件，整体 3 次退避重试，绝不在最终路径留半截坏档。
        /// </summary>
        private async Task<bool> DownloadAnySource(string[] urls, string savePath)
        {
            const int maxRetry = 3;
            string tmpPath = savePath + ".tmp";
            for (int attempt = 0; attempt < maxRetry; attempt++)
            {
                try { File.Delete(tmpPath); } catch { }
                using var cts = new CancellationTokenSource();
                var tasks = urls.Select(url => DownloadStreamAsync(url, cts.Token)).ToList();
                try
                {
                    while (tasks.Count > 0)
                    {
                        var completed = await Task.WhenAny(tasks);
                        tasks.Remove(completed);
                        var (success, stream) = await completed;
                        if (success && stream != null)
                        {
                            cts.Cancel();
                            try
                            {
                                using (stream)
                                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    // ★ 落盘有独立 3 分钟预算：响应体假死不再无限挂起
                                    using var copyCts = new CancellationTokenSource(TimeSpan.FromSeconds(180));
                                    await stream.CopyToAsync(fs, copyCts.Token);
                                }
                                if (new FileInfo(tmpPath).Length > 0)
                                {
                                    if (File.Exists(savePath)) File.Delete(savePath);
                                    File.Move(tmpPath, savePath);
                                    return true;
                                }
                            }
                            catch { /* 落盘失败，走下一轮重试 */ }
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch { }
                try { File.Delete(tmpPath); } catch { }
                if (attempt < maxRetry - 1) await Task.Delay(600 * (attempt + 1));
            }
            return false;
        }

        private async Task<bool> DownloadAssetWithRetry(string url1, string url2, string savePath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savePath));
            string tmpPath = savePath + ".tmp";
            try { File.Delete(tmpPath); } catch { }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var task1 = DownloadStreamAsync(url1, cts.Token);
            var task2 = DownloadStreamAsync(url2, cts.Token);
            var tasks = new List<Task<(bool success, Stream stream)>> { task1, task2 };
            while (tasks.Count > 0)
            {
                var completed = await Task.WhenAny(tasks);
                tasks.Remove(completed);
                var (success, stream) = await completed;
                if (success && stream != null)
                {
                    cts.Cancel();
                    try
                    {
                        // ★ 临时文件 + 成功后提升（PCL 同款）：失败不留半截坏档
                        using (stream)
                        using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            // ★ 落盘有独立 30 秒预算：响应体假死不再无限挂起
                            using var copyCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                            await stream.CopyToAsync(fs, copyCts.Token);
                        }
                        if (new FileInfo(tmpPath).Length > 0)
                        {
                            if (File.Exists(savePath)) File.Delete(savePath);
                            File.Move(tmpPath, savePath);
                            return true;
                        }
                    }
                    catch { }
                }
            }
            try { File.Delete(tmpPath); } catch { }
            return false;
        }

        private async Task<(bool success, Stream stream)> DownloadStreamAsync(string url, CancellationToken ct)
        {
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                var resp = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                if (!resp.IsSuccessStatusCode) return (false, null);
                var stream = await resp.Content.ReadAsStreamAsync();
                return (true, stream);
            }
            catch (TaskCanceledException) { return (false, null); }
            catch { return (false, null); }
        }

        private string GetOSName()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "windows";
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return "macos";
            return "linux";
        }

        private static void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (var file in Directory.GetFiles(sourceDir))
            {
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
            }
            foreach (var dir in Directory.GetDirectories(sourceDir))
            {
                CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)));
            }
        }

        private static void RenameVersionFiles(string dir, string oldId, string newId)
        {
            string oldJson = Path.Combine(dir, $"{oldId}.json");
            string newJson = Path.Combine(dir, $"{newId}.json");
            if (File.Exists(oldJson))
            {
                var json = JObject.Parse(File.ReadAllText(oldJson));
                json["id"] = newId;
                File.WriteAllText(newJson, json.ToString());
                if (!string.Equals(oldJson, newJson, StringComparison.OrdinalIgnoreCase))
                    File.Delete(oldJson);
            }
            string oldJar = Path.Combine(dir, $"{oldId}.jar");
            string newJar = Path.Combine(dir, $"{newId}.jar");
            if (File.Exists(oldJar) && !string.Equals(oldJar, newJar, StringComparison.OrdinalIgnoreCase))
            {
                File.Move(oldJar, newJar);
            }
        }


        private class LibraryEntry
        {
            public string Url { get; set; }
            public string Path { get; set; }
        }
    }

    public class ModItem
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string ProjectId { get; set; }
        public string IconUrl { get; set; }
        public string TagInfo { get; set; }
        public string ProjectType { get; set; }
        public string Slug { get; set; }
        /// <summary>来源：modrinth / curseforge。详情页据此选择 API。</summary>
        public string Source { get; set; } = "modrinth";
        /// <summary>下载量，用于热门榜跨源排序。</summary>
        public long Downloads { get; set; }

        /// <summary>收藏状态（资源卡星标用）：已收藏到任意分类返回 true。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsFav => DownloadPage.FindCategoryOf(this) != null;
    }

    /// <summary>收藏分类：名称 + 收藏的资源列表。持久化于 favorites.json。</summary>
    public class FavoriteCategory
    {
        public string Name { get; set; } = "";

        public List<ModItem> Items { get; set; } = new();

        /// <summary>收藏数量（仅界面显示用，不写入 JSON）。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public int Count => Items?.Count ?? 0;
    }

    public class GameVersionItem
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string VersionId { get; set; }
        public string DetailUrl { get; set; }
        public string TagInfo { get; set; }
        /// <summary>版本分类（正式版/预览版/远古版/愚人节版），用于分组筛选。</summary>
        public McVersionCategory Category { get; set; } = McVersionCategory.Release;
        /// <summary>分类图标（pack URI，null 时列表显示默认方块占位）。</summary>
        public string IconUrl { get; set; }

        /// <summary>收藏状态（版本卡星标用）：版本按 Source=mojang + ProjectId=VersionId 复用资源收藏体系。</summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsFav => DownloadPage.IsFavorite(ToModItem());

        /// <summary>把版本包装成收藏体系可用的 ModItem（Source=mojang 与资源收藏完全隔离，不会混淆）。</summary>
        public ModItem ToModItem()
            => new ModItem
            {
                Title = Title,
                Description = Description,
                ProjectId = VersionId,
                IconUrl = IconUrl,
                TagInfo = TagInfo,
                ProjectType = "minecraft",
                Slug = VersionId,
                Source = "mojang"
            };

        /// <summary>从收藏包装还原版本项（收藏夹分类内点击版本收藏时用）。</summary>
        public static GameVersionItem? FromModItem(ModItem? item)
        {
            if (item == null || item.Source != "mojang") return null;
            return new GameVersionItem
            {
                Title = item.Title,
                Description = item.Description,
                VersionId = item.ProjectId,
                DetailUrl = "",
                TagInfo = item.TagInfo,
                IconUrl = item.IconUrl
            };
        }
    }

}