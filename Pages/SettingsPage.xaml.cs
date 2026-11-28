using BclLauncher_Core;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace BCL.Page
{
    public partial class SettingsPage
    {
        public static string JavaLibrary { get; set; } = "";
        public static string LastAccountName { get; set; } = "";
        public static bool IsAutoJava { get; set; } = true;
        public static ObservableCollection<JavaEntry> JavaEntries { get; } = new();

        public static bool IsAutoMemory { get; set; } = true;
        public static int MaxMemoryMB { get; set; } = 2048;
        public static bool OptimizeMemoryBeforeLaunch { get; set; } = true;

        public static string GameVersionIsolation { get; set; } = "隔离所有版本";
        public static string GameWindowTitle { get; set; } = "";
        public static string GameCustomInfo { get; set; } = "BCL";
        public static string GameLauncherVisibility { get; set; } = "游戏启动后仍保持不变";
        public static string GameProcessPriority { get; set; } = "中（平衡）";
        public static string GameWindowSize { get; set; } = "默认";
        public static int GameWindowWidth { get; set; } = 1280;
        public static int GameWindowHeight { get; set; } = 720;

        public static string MpTerracottaPath { get; set; } = "";
        public static bool MpAutoDetect { get; set; } = true;
        public static bool MpCloseOnGameExit { get; set; } = true;
        public static int MpTimeoutSeconds { get; set; } = 12;

        public static string PersonalizeMode { get; set; } = "default";
        public static string PersonalizeColor { get; set; } = "#F7FAFC";
        public static string PersonalizeImagePath { get; set; } = "";
        public static double PersonalizeImageOpacity { get; set; } = 1.0;
        public static double PersonalizeImageBlur { get; set; } = 0;
        public static double PersonalizePanelOpacity { get; set; } = 1.0;
        public static double PersonalizePanelBlur { get; set; } = 0;

        public static string PersonalizeVideoPath { get; set; } = "";
        public static bool PersonalizeVideoSound { get; set; } = false;
        public static double PersonalizeVideoOpacity { get; set; } = 1.0;
        public static double PersonalizeVideoBlur { get; set; } = 0;
        public static double PersonalizeVideoVolume { get; set; } = 0.5;

        public static string HomeMode { get; set; } = "default";
        public static string HomeWebUrl { get; set; } = "";

        // ★ 个性化字体：bcl（内置 阿里妈妈方圆体 VF，启动器默认）/ default（系统字体，不设资源）/ font:（用户导入字体）
        public static string PersonalizeFont { get; set; } = "bcl";

        // ★ 个性化字重：normal / medium / semibold / bold
        //   （默认 normal = 不设 AppFontWeight 资源 → 回落 WPF 默认 Normal）
        public static string PersonalizeFontWeight { get; set; } = "normal";

        /// <summary>
        /// 应用界面字体到全局。
        /// 所有窗口根的 FontFamily 都是 DynamicResource AppFont，改这个资源即实时切换整棵可视树。
        /// 字体固定为内置「阿里妈妈方圆体 VF」（官网同款），设置里不再提供切换。
        /// ★ 引用内嵌 ttf 时族名必须写 ttf 内部真实族名（AlimamaFangYuanTi），
        ///   写成别的自定义名字 WPF 匹配不到，会静默回落系统字体。
        /// </summary>
        public static void ApplyFont()
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;

                var ff = BclFont;
                if (ff != null)
                    app.Resources["AppFont"] = ff;
                else
                    app.Resources.Remove("AppFont");

                // 字重固定走字体自身默认实例（VF 只报 Bold 一个 face，再叠 FontWeight 会让字形失真）。
                app.Resources.Remove("AppFontWeight");

                BclLogger.Log($"个性化：界面字体 = 阿里妈妈方圆体 VF（{(ff != null ? "已应用" : "加载失败，回落系统字体")}）");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"个性化：应用字体失败 {ex.Message}");
            }
        }

        private static FontFamily? _bclFont;

        /// <summary>内置界面字体（官网同款「阿里妈妈方圆体 VF」）。
        /// 族名必须用 ttf 内部真实族名 AlimamaFangYuanTi（zh-CN 为「阿里妈妈方圆体 VF」）。</summary>
        internal static FontFamily? BclFont
        {
            get
            {
                if (_bclFont != null) return _bclFont;
                try
                {
                    _bclFont = new FontFamily(
                        new Uri("pack://application:,,,/Resources/Fonts/BasicCraftLauncherSans.ttf", UriKind.Absolute),
                        "./#AlimamaFangYuanTi");
                }
                catch (Exception ex)
                {
                    BclLogger.Warn($"个性化：内置字体构造失败 {ex.Message}");
                }
                return _bclFont;
            }
        }

        /// <summary>启动时调用：读字体配置并应用（必须在 Application.Resources 就绪后、主窗口创建前）。</summary>
        public static void InitFont()
        {
            try
            {
                LoadPersonalizeConfig();
                ApplyFont();
            }
            catch (Exception ex)
            {
                BclLogger.Error($"个性化：字体初始化失败 {ex.Message}");
            }
        }

        public static string BgmPath { get; set; } = "";
        public static double BgmVolume { get; set; } = 0.5;
        public static bool BgmEnabled { get; set; } = true;

        public static ModFileNameFormat ModNameFormat { get; set; } = ModFileNameFormat.ChineseBracket2Space;
        public static ModManageStyle ModStyle { get; set; } = ModManageStyle.TitleChineseDetailFileName;

        public static new string Language { get; set; } = "zh-CN";
        public static event Action? LanguageChanged;

        /// <summary>跨类型安全触发（C# 事件只能在声明类内 Invoke）。</summary>
        internal static void RaiseLanguageChanged() => LanguageChanged?.Invoke();

        internal static Grid? _mainRootGrid;
        internal static BitmapSource? _blurBitmap;
        private static bool _updatingGlass = false;

        internal static Image? _backgroundImage;
        internal static string _lastLoadedImagePath = "";

        internal static MediaPlayer? _videoPlayer;
        internal static VideoDrawing? _videoDrawing;
        internal static Shapes.Rectangle? _videoRect;

        internal static bool _suppressConfigSave = true;

        public SettingsPage()
        {
            // 分阶段计时：只记录 >=50ms 的慢阶段，用于定位"打开设置页卡一下"的残余来源。
            // （Java 扫描已移到后台线程，这里能看到剩下的大头是 XAML 构建、毛玻璃还是某个 Init）
            var stageSw = System.Diagnostics.Stopwatch.StartNew();

            InitializeComponent();
            MarkStage(stageSw, "XAML 构建");
            BclLogger.Log("设置页：已加载");

            // ★ 抑制开关改为跨实例共享的 static 后，每个实例初始化前显式置回 true，
            //   保持原「初始化期间不回写配置」的语义（原为实例字段初始化器）。
            _suppressConfigSave = true;

            PanelPersonalize.Host = this;   // 毛玻璃重算回调，必须在 Init 前接好
            PanelOther.Host = this;

            PageFadeIn();

            PanelGame.InitGameSettings();       MarkStage(stageSw, "游戏设置");
            PanelGame.InitJavaSettings();       MarkStage(stageSw, "Java 设置");
            PanelGame.InitMemorySettings();     MarkStage(stageSw, "内存设置");
            PanelMultiplayer.InitMultiplayerSettings(); MarkStage(stageSw, "联机设置");
            PanelPersonalize.InitPersonalizeSettings(); MarkStage(stageSw, "个性化设置");
            PanelPersonalize.InitBgmSettings();        MarkStage(stageSw, "BGM 设置");
            PanelPersonalize.InitHomeModeUi();         MarkStage(stageSw, "主页模式");
            PanelOther.InitModSettings();        MarkStage(stageSw, "Mod 设置");
            PanelOther.InitLanguageSettings();   MarkStage(stageSw, "语言设置");

            _suppressConfigSave = false;
            BclLogger.Log($"设置页：配置目录 {ConfigDir}");
            stageSw.Stop();
            BclLogger.Log($"设置页：初始化完成，总计 {stageSw.ElapsedMilliseconds}ms");

            PersonalizeChanged += OnPersonalizeChangedStatic;

            Loaded += (s, e) =>
            {
                RefreshGlassAll();
            };

            Unloaded += (s, e) =>
            {
                // ★ 页面切走：停掉联机日志轮询 + 退订静态事件。
                //   否则 400ms 的 timer 会一直空转，且静态事件持有旧页面实例无法回收。
                PanelMultiplayer.StopMpLogPoller();
                PersonalizeChanged -= OnPersonalizeChangedStatic;
            };

            SizeChanged += (s, e) =>
            {
                RegenerateBlurBitmap();
                RefreshGlassAll();
                UpdateVideoRectSize();
            };
        }

        /// <summary>记录距上一阶段的耗时；&lt;50ms 的跳过，避免刷屏。</summary>
        internal static void MarkStage(System.Diagnostics.Stopwatch sw, string name)
        {
            sw.Stop();
            long ms = sw.ElapsedMilliseconds;
            if (ms >= 50) BclLogger.Log($"设置页：[耗时] {name} {ms}ms");
            sw.Restart();
        }

        private void OnPersonalizeChangedStatic()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnPersonalizeChangedStatic);
                return;
            }
            RegenerateBlurBitmap();
            RefreshGlassAll();
            UpdateVideoRectSize();
        }

        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (NavList == null) return;

            if (PanelGame != null)
                PanelGame.Visibility = NavList.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (PanelMultiplayer != null)
                PanelMultiplayer.Visibility = NavList.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (PanelPersonalize != null)
                PanelPersonalize.Visibility = NavList.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (PanelOther != null)
                PanelOther.Visibility = NavList.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshGlassAll();
                UpdateVideoRectSize();
            }), DispatcherPriority.Loaded);
        }

        private string Res(string key, string fallback = "")
        {
            try
            {
                if (TryFindResource(key) is string s && !string.IsNullOrEmpty(s))
                    return s;
            }
            catch { }
            return fallback;
        }

        // =====================================================
        // ================== 图片背景辅助 ======================
        // =====================================================
        internal static void UpdateImageProperties()
        {
            try
            {
                if (_backgroundImage == null) return;

                _backgroundImage.Opacity = PersonalizeImageOpacity;

                if (PersonalizeImageBlur > 0)
                {
                    _backgroundImage.Effect = new BlurEffect
                    {
                        Radius = PersonalizeImageBlur,
                        KernelType = KernelType.Gaussian,
                        RenderingBias = RenderingBias.Quality
                    };
                }
                else
                {
                    _backgroundImage.Effect = null;
                }
            }
            catch { }
        }

        // =====================================================
        // ================== 视频背景辅助 ======================
        // =====================================================
        internal static void StopVideoBackground()
        {
            try
            {
                if (_videoRect != null)
                {
                    _videoRect.Fill = null;
                    _videoRect = null;
                }

                if (_videoPlayer != null)
                {
                    try { _videoPlayer.Stop(); } catch { }
                    try { _videoPlayer.Close(); } catch { }
                    _videoPlayer = null;
                }

                _videoDrawing = null;
            }
            catch { }
        }

        internal static void UpdateVideoRectSize()
        {
            try
            {
                if (_videoRect == null || _mainRootGrid == null) return;
                double w = _mainRootGrid.ActualWidth;
                double h = _mainRootGrid.ActualHeight;
                if (w > 1 && h > 1)
                {
                    _videoRect.Width = w;
                    _videoRect.Height = h;

                    if (_videoDrawing != null)
                        _videoDrawing.Rect = new Rect(0, 0, w, h);
                }
            }
            catch { }
        }

        internal static void ApplyVideoVisualSettings()
        {
            try
            {
                if (_videoPlayer != null)
                {
                    _videoPlayer.IsMuted = !PersonalizeVideoSound;
                    _videoPlayer.Volume = PersonalizeVideoSound ? PersonalizeVideoVolume : 0.0;
                }

                if (_videoRect != null)
                {
                    _videoRect.Opacity = PersonalizeVideoOpacity;

                    if (PersonalizeVideoBlur > 0)
                    {
                        _videoRect.Effect = new BlurEffect
                        {
                            Radius = PersonalizeVideoBlur,
                            KernelType = KernelType.Gaussian,
                            RenderingBias = RenderingBias.Quality
                        };
                    }
                    else
                    {
                        _videoRect.Effect = null;
                    }
                }
            }
            catch { }
        }

        // =====================================================
        // ================== 毛玻璃核心 ========================
        // =====================================================
        internal void RegenerateBlurBitmap()
        {
            try
            {
                _blurBitmap = null;

                if (_mainRootGrid == null) return;
                if (PersonalizeMode != "image") return;
                if (PersonalizePanelBlur <= 0) return;
                if (!File.Exists(PersonalizeImagePath)) return;

                double w = _mainRootGrid.ActualWidth;
                double h = _mainRootGrid.ActualHeight;
                if (w <= 1 || h <= 1) return;

                var src = new BitmapImage();
                src.BeginInit();
                src.UriSource = new Uri(PersonalizeImagePath, UriKind.Absolute);
                src.CacheOption = BitmapCacheOption.OnLoad;
                src.EndInit();
                src.Freeze();

                _blurBitmap = CreateBlurredBitmap(src, w, h,
                    PersonalizeImageBlur + PersonalizePanelBlur);
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"设置页：生成模糊位图失败 {ex.Message}");
                _blurBitmap = null;
            }
        }

        internal static BitmapSource? CreateBlurredBitmap(BitmapSource src, double w, double h, double blurRadius)
        {
            try
            {
                if (w <= 1 || h <= 1) return null;

                var img = new Image
                {
                    Source = src,
                    Stretch = Stretch.UniformToFill,
                    Width = w,
                    Height = h,
                    Effect = new BlurEffect
                    {
                        Radius = Math.Max(1, blurRadius),
                        KernelType = KernelType.Gaussian,
                        RenderingBias = RenderingBias.Quality
                    }
                };

                img.Measure(new Size(w, h));
                img.Arrange(new Rect(0, 0, w, h));
                img.UpdateLayout();

                var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(img);
                rtb.Freeze();
                return rtb;
            }
            catch { return null; }
        }

        /// <summary>
        /// ★ 全窗口毛玻璃刷新：遍历主窗口 RootGrid 下所有 SettingCard 样式卡片
        ///   和挂了 GlassHelper.UseGlass 的 Border（设置页/下载页/更多页/联机页等）。
        ///   静态：页面切换后由 MainWindow 调用，无需 SettingsPage 实例在场。
        /// </summary>
        public static void RefreshGlassAll()
        {
            if (_updatingGlass) return;
            _updatingGlass = true;

            try
            {
                var root = _mainRootGrid;
                if (root == null) return;

                var cards = FindAllGlassCards(root).ToList();

                bool glassOn = (_blurBitmap != null) && (_mainRootGrid != null);

                foreach (var card in cards)
                {
                    card.SizeChanged -= Card_SizeChanged;

                    if (!glassOn)
                    {
                        // 玻璃关闭：面板底色跟随主题（深色下不再纯白），保留面板不透明度
                        card.Background = ThemePanelBrush();
                        continue;
                    }

                    card.SizeChanged += Card_SizeChanged;
                    UpdateCardGlass(card);
                }
            }
            catch { }
            finally
            {
                _updatingGlass = false;
            }
        }

        private static void Card_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_updatingGlass) return;
            _updatingGlass = true;
            try
            {
                if (sender is Border b) UpdateCardGlass(b);
            }
            catch { }
            finally
            {
                _updatingGlass = false;
            }
        }

        private static void UpdateCardGlass(Border card)
        {
            ApplyGlassToBorder(card);
        }

        private static IEnumerable<Border> FindAllGlassCards(FrameworkElement root)
        {
            Style? cardStyle = null;
            try { cardStyle = root.TryFindResource("SettingCard") as Style; }
            catch { }

            return FindVisualChildren<Border>(root).Where(b =>
            {
                try { return b.Style == cardStyle || GlassHelper.GetUseGlass(b); }
                catch { return false; }
            });
        }

        internal static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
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

        public static bool IsGlassReady => _blurBitmap != null && _mainRootGrid != null;

        public static void ApplyGlassToBorder(Border card)
        {
            try
            {
                if (card == null) return;
                if (card.ActualWidth <= 1 || card.ActualHeight <= 1) return;

                byte whiteAlpha = (byte)Math.Round(PersonalizePanelOpacity * 255);

                if (_blurBitmap == null || _mainRootGrid == null)
                {
                    card.Background = new SolidColorBrush(Color.FromArgb(whiteAlpha, 0xFF, 0xFF, 0xFF));
                    return;
                }

                var t = card.TransformToVisual(_mainRootGrid);
                var rect = t.TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));

                var imageBrush = new ImageBrush(_blurBitmap)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewbox = rect,
                    Viewport = new Rect(0, 0, card.ActualWidth, card.ActualHeight)
                };

                var group = new DrawingGroup();
                group.Children.Add(new GeometryDrawing
                {
                    Brush = imageBrush,
                    Geometry = new RectangleGeometry(new Rect(0, 0, card.ActualWidth, card.ActualHeight))
                });
                group.Children.Add(new GeometryDrawing
                {
                    Brush = new SolidColorBrush(Color.FromArgb(whiteAlpha, 0xFF, 0xFF, 0xFF)),
                    Geometry = new RectangleGeometry(new Rect(0, 0, card.ActualWidth, card.ActualHeight))
                });
                var db = new DrawingBrush(group) { Stretch = Stretch.None };
                card.Background = db;
            }
            catch { }
        }

        public static void ClearGlassFromBorder(Border card)
        {
            try
            {
                if (card == null) return;
                card.Background = ThemePanelBrush();
            }
            catch { }
        }

        /// <summary>
        /// 玻璃关闭/清除时的面板底色：主题卡片色 × 面板不透明度。
        /// 深色主题下不再恢复成纯白（原来写死 0xFF 白色，深色下「面板一片白」）。
        /// </summary>
        internal static SolidColorBrush ThemePanelBrush()
        {
            byte a = (byte)Math.Round(PersonalizePanelOpacity * 255);
            if (Application.Current.TryFindResource("ThemeCardBg") is SolidColorBrush tb)
                return new SolidColorBrush(Color.FromArgb(a, tb.Color.R, tb.Color.G, tb.Color.B));
            return new SolidColorBrush(Color.FromArgb(a, 0xFF, 0xFF, 0xFF));
        }

        private class GameConfigDto
        {
            public string VersionIsolation { get; set; } = "隔离所有版本";
            public string WindowTitle { get; set; } = "";
            public string CustomInfo { get; set; } = "BCL";
            public string LauncherVisibility { get; set; } = "游戏启动后仍保持不变";
            public string ProcessPriority { get; set; } = "中（平衡）";
            public string WindowSize { get; set; } = "默认";
            public int WindowWidth { get; set; } = 1280;
            public int WindowHeight { get; set; } = 720;
        }

        internal static void LoadGameConfig()
        {
            try
            {
                if (!File.Exists(GameConfigPath)) return;
                var json = File.ReadAllText(GameConfigPath);
                var cfg = JsonSerializer.Deserialize<GameConfigDto>(json);
                if (cfg == null) return;

                GameVersionIsolation = cfg.VersionIsolation;
                GameWindowTitle = cfg.WindowTitle ?? "";
                GameCustomInfo = cfg.CustomInfo ?? "BCL";
                GameLauncherVisibility = cfg.LauncherVisibility;
                GameProcessPriority = cfg.ProcessPriority;
                GameWindowSize = cfg.WindowSize;
                GameWindowWidth = cfg.WindowWidth > 0 ? cfg.WindowWidth : 1280;
                GameWindowHeight = cfg.WindowHeight > 0 ? cfg.WindowHeight : 720;
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"读取游戏设置失败：{ex.Message}");
            }
        }

        internal static void SaveGameConfig()
        {
            try
            {
                var cfg = new GameConfigDto
                {
                    VersionIsolation = GameVersionIsolation,
                    WindowTitle = GameWindowTitle,
                    CustomInfo = GameCustomInfo,
                    LauncherVisibility = GameLauncherVisibility,
                    ProcessPriority = GameProcessPriority,
                    WindowSize = GameWindowSize,
                    WindowWidth = GameWindowWidth,
                    WindowHeight = GameWindowHeight
                };
                File.WriteAllText(GameConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"保存游戏设置失败：{ex.Message}");
            }
        }

        // =====================================================
        // ★ 供「版本设置」窗口写回启动设置
        //   （这几个属性原来是 private set，外部窗口改不了）
        // =====================================================
        public static void SetGameVersionIsolation(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            GameVersionIsolation = value;
            SaveGameConfig();
        }

        public static void SetGameWindowTitle(string value)
        {
            GameWindowTitle = value ?? "";
            SaveGameConfig();
        }

        public static void SetGameLauncherVisibility(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            GameLauncherVisibility = value;
            SaveGameConfig();
        }

        public static void SetGameProcessPriority(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            GameProcessPriority = value;
            SaveGameConfig();
        }

        public static void SetGameWindowSize(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            GameWindowSize = value;
            SaveGameConfig();
        }


        /// <summary>
        /// 同步扫描（阻塞调用方）。
        /// ★ 保留给"列表还没填好就点启动游戏"的兜底场景 —— 见 HomePage.BuildLaunchOptions。
        /// </summary>
        public static void RefreshJavaEntries()
        {
            try
            {
                ApplyJavaEntries(ScanJavaEntries());
                BclLogger.Log($"设置页：Java 扫描完成（同步），共 {JavaEntries.Count} 个");
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"设置页：扫描 Java 列表失败 {ex.Message}");
            }
        }

        /// <summary>纯扫描：不碰 UI，可在后台线程调用。</summary>
        internal static System.Collections.Generic.List<JavaEntry> ScanJavaEntries()
        {
            var result = new System.Collections.Generic.List<JavaEntry>();
            var javas = JavaScanner.GetInstalledJavas();
            if (javas == null) return result;

            foreach (var java in javas)
            {
                if (java == null) continue;

                string path = SafeGetString(java, "JavaPath", "Path", "FilePath", "FullPath");
                string ver = SafeGetString(java, "JavaVersion", "Version", "VersionString", "VersionDisplay");

                if (string.IsNullOrEmpty(path)) continue;

                result.Add(new JavaEntry { JavaPath = path, JavaVersion = ver });
            }
            return result;
        }

        /// <summary>把扫描结果写入 static ObservableCollection（必须在 UI 线程调用）。</summary>
        internal static void ApplyJavaEntries(System.Collections.Generic.IEnumerable<JavaEntry> entries)
        {
            JavaEntries.Clear();
            foreach (var e in entries) JavaEntries.Add(e);
        }

        internal static string SafeGetString(object obj, params string[] names)
        {
            if (obj == null) return "";
            try
            {
                var t = obj.GetType();
                foreach (var name in names)
                {
                    var p = t.GetProperty(name);
                    if (p == null) continue;
                    var v = p.GetValue(obj);
                    if (v == null) continue;
                    string s = v.ToString() ?? "";
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return "";
        }


        public static event Action? PersonalizeChanged;

        private class PersonalizeConfigDto
        {
            public string Mode { get; set; } = "default";
            public string Color { get; set; } = "#F7FAFC";
            public string ImagePath { get; set; } = "";
            public double ImageOpacity { get; set; } = 1.0;
            public double ImageBlur { get; set; } = 0;
            public double PanelOpacity { get; set; } = 1.0;
            public double PanelBlur { get; set; } = 0;

            public string VideoPath { get; set; } = "";
            public bool VideoSound { get; set; } = false;
            public double VideoOpacity { get; set; } = 1.0;
            public double VideoBlur { get; set; } = 0;
            public double VideoVolume { get; set; } = 0.5;

            public string HomeMode { get; set; } = "default";
            public string HomeWebUrl { get; set; } = "";

            public string Font { get; set; } = "default";
            public string FontWeight { get; set; } = "normal";
        }

        internal static void LoadPersonalizeConfig()
        {
            try
            {
                if (!File.Exists(PersonalizeConfigPath)) return;
                var json = File.ReadAllText(PersonalizeConfigPath);
                var cfg = JsonSerializer.Deserialize<PersonalizeConfigDto>(json);
                if (cfg == null) return;

                PersonalizeMode = cfg.Mode ?? "default";
                PersonalizeColor = cfg.Color ?? "#F7FAFC";
                PersonalizeImagePath = cfg.ImagePath ?? "";
                PersonalizeImageOpacity = cfg.ImageOpacity;
                PersonalizeImageBlur = cfg.ImageBlur;
                PersonalizePanelOpacity = cfg.PanelOpacity;
                PersonalizePanelBlur = cfg.PanelBlur;

                PersonalizeVideoPath = cfg.VideoPath ?? "";
                PersonalizeVideoSound = cfg.VideoSound;
                PersonalizeVideoOpacity = cfg.VideoOpacity <= 0 ? 1.0 : cfg.VideoOpacity;
                PersonalizeVideoBlur = cfg.VideoBlur;
                PersonalizeVideoVolume = cfg.VideoVolume <= 0 ? 0.5 : cfg.VideoVolume;

                HomeMode = string.IsNullOrEmpty(cfg.HomeMode) ? "default" : cfg.HomeMode;
                HomeWebUrl = cfg.HomeWebUrl ?? "";

                // 字体固定为内置「阿里妈妈方圆体 VF」，不再从配置读取（设置里已无字体板块）。
                PersonalizeFont = "bcl";
                PersonalizeFontWeight = "normal";
            }
            catch { }
        }

        internal static void SavePersonalizeConfig()
        {
            try
            {
                var cfg = new PersonalizeConfigDto
                {
                    Mode = PersonalizeMode,
                    Color = PersonalizeColor,
                    ImagePath = PersonalizeImagePath,
                    ImageOpacity = PersonalizeImageOpacity,
                    ImageBlur = PersonalizeImageBlur,
                    PanelOpacity = PersonalizePanelOpacity,
                    PanelBlur = PersonalizePanelBlur,

                    VideoPath = PersonalizeVideoPath,
                    VideoSound = PersonalizeVideoSound,
                    VideoOpacity = PersonalizeVideoOpacity,
                    VideoBlur = PersonalizeVideoBlur,
                    VideoVolume = PersonalizeVideoVolume,

                    HomeMode = HomeMode,
                    HomeWebUrl = HomeWebUrl,

                    Font = PersonalizeFont,
                    FontWeight = PersonalizeFontWeight
                };
                File.WriteAllText(PersonalizeConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));

                PersonalizeChanged?.Invoke();
            }
            catch { }
        }


        // =====================================================
        // ================== 主窗口背景 =======================
        // =====================================================
        /// <summary>颜色解析（ApplyBackground 与个性化分区共用）。</summary>
        internal static bool TryParseColor(string hex, out Color c)
        {
            try
            {
                c = (Color)ColorConverter.ConvertFromString(hex);
                return true;
            }
            catch
            {
                c = Colors.White;
                return false;
            }
        }

        /// <summary>跨类型安全地触发 PersonalizeChanged（C# 事件只能在声明类内 Invoke）。</summary>
        internal static void RaisePersonalizeChanged() => PersonalizeChanged?.Invoke();

        public static void ApplyBackground(Grid? rootGrid)
        {
            if (rootGrid == null) return;

            LoadPersonalizeConfig();

            _mainRootGrid = rootGrid;

            var bgDefault = new SolidColorBrush(Color.FromRgb(0xF7, 0xFA, 0xFC));

            switch (PersonalizeMode)
            {
                case "color":
                    CleanupOldBackground(rootGrid);
                    StopVideoBackground();
                    _backgroundImage = null;
                    _lastLoadedImagePath = "";

                    if (TryParseColor(PersonalizeColor, out Color c))
                        rootGrid.Background = new SolidColorBrush(c);
                    else
                        rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                    break;

                case "image":
                    StopVideoBackground();

                    if (_backgroundImage != null
                        && _lastLoadedImagePath == PersonalizeImagePath
                        && rootGrid.Children.Contains(_backgroundImage))
                    {
                        _backgroundImage.Opacity = PersonalizeImageOpacity;

                        if (PersonalizeImageBlur > 0)
                        {
                            _backgroundImage.Effect = new BlurEffect
                            {
                                Radius = PersonalizeImageBlur,
                                KernelType = KernelType.Gaussian,
                                RenderingBias = RenderingBias.Quality
                            };
                        }
                        else
                        {
                            _backgroundImage.Effect = null;
                        }

                        rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");

                        _blurBitmap = null;
                        if (PersonalizePanelBlur > 0 && rootGrid.ActualWidth > 1 && rootGrid.ActualHeight > 1)
                        {
                            try
                            {
                                var src = new BitmapImage();
                                src.BeginInit();
                                src.UriSource = new Uri(PersonalizeImagePath, UriKind.Absolute);
                                src.CacheOption = BitmapCacheOption.OnLoad;
                                src.EndInit();
                                src.Freeze();
                                _blurBitmap = CreateBlurredBitmap(src,
                                    rootGrid.ActualWidth, rootGrid.ActualHeight,
                                    PersonalizeImageBlur + PersonalizePanelBlur);
                            }
                            catch { }
                        }
                        break;
                    }

                    CleanupOldBackground(rootGrid);
                    _backgroundImage = null;
                    _lastLoadedImagePath = "";
                    _blurBitmap = null;

                    if (File.Exists(PersonalizeImagePath))
                    {
                        try
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.UriSource = new Uri(PersonalizeImagePath, UriKind.Absolute);
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.EndInit();
                            bmp.Freeze();

                            var img = new Image
                            {
                                Source = bmp,
                                Stretch = Stretch.UniformToFill,
                                Opacity = PersonalizeImageOpacity
                            };
                            if (PersonalizeImageBlur > 0)
                                img.Effect = new BlurEffect { Radius = PersonalizeImageBlur };

                            Grid.SetRowSpan(img, 999);
                            Grid.SetColumnSpan(img, 999);
                            Panel.SetZIndex(img, -1);

                            rootGrid.Children.Insert(0, img);
                            rootGrid.Tag = img;
                            rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");

                            _backgroundImage = img;
                            _lastLoadedImagePath = PersonalizeImagePath;

                            if (PersonalizePanelBlur > 0 && rootGrid.ActualWidth > 1 && rootGrid.ActualHeight > 1)
                            {
                                _blurBitmap = CreateBlurredBitmap(bmp,
                                    rootGrid.ActualWidth, rootGrid.ActualHeight,
                                    PersonalizeImageBlur + PersonalizePanelBlur);
                            }
                        }
                        catch
                        {
                            rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                        }
                    }
                    else
                    {
                        rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                    }
                    break;

                case "video":
                    CleanupOldBackground(rootGrid);
                    _backgroundImage = null;
                    _lastLoadedImagePath = "";
                    _blurBitmap = null;

                    StopVideoBackground();

                    if (File.Exists(PersonalizeVideoPath))
                    {
                        try
                        {
                            double vw = rootGrid.ActualWidth > 0 ? rootGrid.ActualWidth : 800;
                            double vh = rootGrid.ActualHeight > 0 ? rootGrid.ActualHeight : 600;

                            var player = new MediaPlayer
                            {
                                IsMuted = !PersonalizeVideoSound,
                                Volume = PersonalizeVideoSound ? PersonalizeVideoVolume : 0.0
                            };

                            player.MediaEnded += (s, ev) =>
                            {
                                try
                                {
                                    player.Position = TimeSpan.Zero;
                                    player.Play();
                                }
                                catch { }
                            };

                            player.Open(new Uri(PersonalizeVideoPath, UriKind.Absolute));

                            var vd = new VideoDrawing
                            {
                                Rect = new Rect(0, 0, vw, vh),
                                Player = player
                            };

                            var brush = new DrawingBrush(vd)
                            {
                                Stretch = Stretch.UniformToFill,
                                AlignmentX = AlignmentX.Center,
                                AlignmentY = AlignmentY.Center
                            };

                            var rect = new Shapes.Rectangle
                            {
                                Width = vw,
                                Height = vh,
                                Opacity = PersonalizeVideoOpacity,
                                Fill = brush
                            };

                            if (PersonalizeVideoBlur > 0)
                            {
                                rect.Effect = new BlurEffect
                                {
                                    Radius = PersonalizeVideoBlur,
                                    KernelType = KernelType.Gaussian,
                                    RenderingBias = RenderingBias.Quality
                                };
                            }

                            Grid.SetRowSpan(rect, 999);
                            Grid.SetColumnSpan(rect, 999);
                            Panel.SetZIndex(rect, -1);

                            rootGrid.Children.Insert(0, rect);
                            rootGrid.Tag = rect;
                            rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");

                            _videoPlayer = player;
                            _videoDrawing = vd;
                            _videoRect = rect;

                            player.MediaOpened += (s, ev) =>
                            {
                                try { player.Play(); } catch { }
                            };

                            player.Play();
                        }
                        catch (Exception ex)
                        {
                            BclLogger.Warn($"设置页：加载视频背景失败 {ex.Message}");
                            rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                        }
                    }
                    else
                    {
                        rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                    }
                    break;

                default:
                    CleanupOldBackground(rootGrid);
                    StopVideoBackground();
                    _backgroundImage = null;
                    _lastLoadedImagePath = "";
                    _blurBitmap = null;
                    rootGrid.SetResourceReference(Grid.BackgroundProperty, "ThemePageBg");
                    break;
            }
        }

        internal static void CleanupOldBackground(Grid rootGrid)
        {
            try
            {
                if (rootGrid.Tag is FrameworkElement oldBg && rootGrid.Children.Contains(oldBg))
                    rootGrid.Children.Remove(oldBg);
                rootGrid.Tag = null;
            }
            catch { }
        }


        internal static void LoadBgmConfig()
        {
            try
            {
                if (!File.Exists(BgmConfigPath)) return;
                var json = File.ReadAllText(BgmConfigPath);
                var cfg = JsonSerializer.Deserialize<BgmConfig>(json);
                if (cfg == null) return;

                BgmPath = cfg.Path ?? "";
                BgmVolume = Math.Clamp(cfg.Volume, 0.0, 1.0);
                BgmEnabled = cfg.Enabled;
            }
            catch { }
        }

        internal static void SaveBgmConfig()
        {
            try
            {
                var cfg = new BgmConfig
                {
                    Path = BgmPath ?? "",
                    Volume = BgmVolume,
                    Enabled = BgmEnabled
                };
                File.WriteAllText(BgmConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }


        private class ModConfigDto
        {
            public int NameFormat { get; set; } = 0;
            public int ManageStyle { get; set; } = 0;
        }

        internal static void LoadModConfig()
        {
            try
            {
                if (!File.Exists(ModConfigPath)) return;
                var json = File.ReadAllText(ModConfigPath);
                var cfg = JsonSerializer.Deserialize<ModConfigDto>(json);
                if (cfg == null) return;

                ModNameFormat = (ModFileNameFormat)Math.Clamp(cfg.NameFormat, 0, 4);
                ModStyle = (ModManageStyle)Math.Clamp(cfg.ManageStyle, 0, 3);
            }
            catch { }
        }

        internal static void SaveModConfig()
        {
            try
            {
                var cfg = new ModConfigDto
                {
                    NameFormat = (int)ModNameFormat,
                    ManageStyle = (int)ModStyle
                };
                File.WriteAllText(ModConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }


        private class LanguageConfigDto
        {
            public string Language { get; set; } = "zh-CN";
        }

        internal static void LoadLanguageConfig()
        {
            try
            {
                if (!File.Exists(LanguageConfigPath)) return;
                var json = File.ReadAllText(LanguageConfigPath);
                var cfg = JsonSerializer.Deserialize<LanguageConfigDto>(json);
                if (cfg == null) return;

                Language = string.IsNullOrEmpty(cfg.Language) ? "zh-CN" : cfg.Language;
            }
            catch { }
        }

        internal static void SaveLanguageConfig()
        {
            try
            {
                var cfg = new LanguageConfigDto { Language = Language };
                File.WriteAllText(LanguageConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private void PageFadeIn()
        {
            DoubleAnimation anim = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.25));
            this.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        internal static string ConfigDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        internal static string GameConfigPath => Path.Combine(ConfigDir, "bcl_game.json");
        internal static string JavaConfigPath => Path.Combine(ConfigDir, "bcl_java.json");
        internal static string MemoryConfigPath => Path.Combine(ConfigDir, "bcl_memory.json");
        internal static string MultiplayerConfigPath => Path.Combine(ConfigDir, "bcl_multiplayer.json");
        internal static string PersonalizeConfigPath => Path.Combine(ConfigDir, "bcl_personalize.json");
        internal static string BgmConfigPath => Path.Combine(ConfigDir, "bcl_bgm.json");
        internal static string ModConfigPath => Path.Combine(ConfigDir, "bcl_mod.json");
        internal static string LanguageConfigPath => Path.Combine(ConfigDir, "bcl_language.json");

        private class JavaConfigDto
        {
            public bool IsAuto { get; set; } = true;
            public string Library { get; set; } = "";
        }

        internal static void LoadJavaConfig()
        {
            try
            {
                if (!File.Exists(JavaConfigPath)) return;
                var json = File.ReadAllText(JavaConfigPath);
                var cfg = JsonSerializer.Deserialize<JavaConfigDto>(json);
                if (cfg == null) return;

                IsAutoJava = cfg.IsAuto;
                JavaLibrary = cfg.Library ?? "";
            }
            catch { }
        }

        internal static void SaveJavaConfig()
        {
            try
            {
                var cfg = new JavaConfigDto
                {
                    IsAuto = IsAutoJava,
                    Library = JavaLibrary ?? ""
                };
                File.WriteAllText(JavaConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private class MemoryConfigDto
        {
            public bool IsAuto { get; set; } = true;
            public int CustomMB { get; set; } = 2048;
            public bool OptimizeMem { get; set; } = true;
        }

        internal static void LoadMemoryConfig()
        {
            try
            {
                if (!File.Exists(MemoryConfigPath)) return;
                var json = File.ReadAllText(MemoryConfigPath);
                var cfg = JsonSerializer.Deserialize<MemoryConfigDto>(json);
                if (cfg == null) return;

                IsAutoMemory = cfg.IsAuto;
                MaxMemoryMB = cfg.CustomMB > 0 ? cfg.CustomMB : 2048;
                OptimizeMemoryBeforeLaunch = cfg.OptimizeMem;
            }
            catch { }
        }

        internal static void SaveMemoryConfig()
        {
            try
            {
                var cfg = new MemoryConfigDto
                {
                    IsAuto = IsAutoMemory,
                    CustomMB = MaxMemoryMB,
                    OptimizeMem = OptimizeMemoryBeforeLaunch
                };
                File.WriteAllText(MemoryConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        /// <summary>★ 供「版本设置」窗口写回最大内存。</summary>
        public static void SetMaxMemoryMB(int mb)
        {
            MaxMemoryMB = Math.Clamp(mb, 512, 32768);
            IsAutoMemory = false;
            SaveMemoryConfig();
        }

        private class MultiplayerConfigDto
        {
            public string MpTerracottaPath { get; set; } = "";
            public bool MpAutoDetect { get; set; } = true;
            public bool MpCloseOnGameExit { get; set; } = true;
            public int MpTimeoutSeconds { get; set; } = 12;
        }

        internal static void LoadMultiplayerConfig()
        {
            try
            {
                if (!File.Exists(MultiplayerConfigPath)) return;
                var json = File.ReadAllText(MultiplayerConfigPath);
                var cfg = JsonSerializer.Deserialize<MultiplayerConfigDto>(json);
                if (cfg == null) return;

                MpTerracottaPath = cfg.MpTerracottaPath ?? "";
                MpAutoDetect = cfg.MpAutoDetect;
                MpCloseOnGameExit = cfg.MpCloseOnGameExit;
                MpTimeoutSeconds = cfg.MpTimeoutSeconds > 0 ? cfg.MpTimeoutSeconds : 12;
            }
            catch { }
        }

        internal static void SaveMultiplayerConfig()
        {
            try
            {
                var cfg = new MultiplayerConfigDto
                {
                    MpTerracottaPath = MpTerracottaPath ?? "",
                    MpAutoDetect = MpAutoDetect,
                    MpCloseOnGameExit = MpCloseOnGameExit,
                    MpTimeoutSeconds = MpTimeoutSeconds
                };
                File.WriteAllText(MultiplayerConfigPath,
                    JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }


    public class JavaEntry
    {
        public string JavaVersion { get; set; } = "";
        public string JavaPath { get; set; } = "";
    }
}