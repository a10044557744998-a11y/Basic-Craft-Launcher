using Newtonsoft.Json;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace BCL.Accounts
{
    public partial class OfflineAccountDialog : Window
    {
        public string PlayerName => PlayerNameBox.Text.Trim();
        public string SkinModel => AlexRadio.IsChecked == true ? "alex" : "steve";

        public OfflineAccountDialog()
        {
            InitializeComponent();

            Loaded += (s, e) =>
            {
                ApplyPersonalizedBackground();

                if (Resources["DialogShowAnim"] is Storyboard showAnim)
                    showAnim.Begin();
            };
        }

        private string L(string key, string fallback = "")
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
        // ============ 应用个性化背景（含模糊） ==============
        // =====================================================
        private void ApplyPersonalizedBackground()
        {
            try
            {
                string configDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher");
                string personalizePath = Path.Combine(configDir, "bcl_personalize.json");

                var defaultBrush = new SolidColorBrush(Color.FromRgb(0xF7, 0xFA, 0xFC));

                if (!File.Exists(personalizePath))
                {
                    RootGrid.Background = defaultBrush;
                    return;
                }

                var json = File.ReadAllText(personalizePath);
                var cfg = JsonConvert.DeserializeObject<PersonalizeSnapshot>(json);
                if (cfg == null)
                {
                    RootGrid.Background = defaultBrush;
                    return;
                }

                double w = Math.Max(1, ActualWidth > 0 ? ActualWidth : Width);
                double h = Math.Max(1, ActualHeight > 0 ? ActualHeight : Height);

                switch (cfg.Mode)
                {
                    case "color":
                        if (TryParseColor(cfg.Color, out var c))
                            RootGrid.Background = new SolidColorBrush(c);
                        else
                            RootGrid.Background = defaultBrush;
                        break;

                    case "image":
                        if (File.Exists(cfg.ImagePath))
                        {
                            var brush = BuildBlurredBrush(
                                cfg.ImagePath, w, h,
                                cfg.ImageOpacity,
                                cfg.ImageBlur + cfg.PanelBlur);
                            RootGrid.Background = brush ?? defaultBrush;
                        }
                        else
                        {
                            RootGrid.Background = defaultBrush;
                        }
                        break;

                    default:
                        RootGrid.Background = defaultBrush;
                        break;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"离线账户对话框：应用背景失败 {ex.Message}");
            }
        }

        private static Brush? BuildBlurredBrush(string imagePath, double w, double h,
                                                double opacity, double blurRadius)
        {
            try
            {
                var src = new BitmapImage();
                src.BeginInit();
                src.UriSource = new Uri(imagePath, UriKind.Absolute);
                src.CacheOption = BitmapCacheOption.OnLoad;
                src.EndInit();
                src.Freeze();

                double radius = blurRadius > 0 ? blurRadius : 24;

                var blurred = CreateBlurredBitmap(src, w, h, radius);
                if (blurred == null)
                {
                    return new ImageBrush(src)
                    {
                        Stretch = Stretch.UniformToFill,
                        Opacity = opacity
                    };
                }

                return new ImageBrush(blurred)
                {
                    Stretch = Stretch.UniformToFill,
                    Opacity = opacity
                };
            }
            catch { return null; }
        }

        private static BitmapSource? CreateBlurredBitmap(BitmapSource src, double w, double h, double blurRadius)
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

        private static bool TryParseColor(string hex, out Color c)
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

        private class PersonalizeSnapshot
        {
            public string Mode { get; set; } = "default";
            public string Color { get; set; } = "#F7FAFC";
            public string ImagePath { get; set; } = "";
            public double ImageOpacity { get; set; } = 1.0;
            public double ImageBlur { get; set; } = 0;
            public double PanelOpacity { get; set; } = 1.0;
            public double PanelBlur { get; set; } = 0;
        }

        // =====================================================
        // ==================== 原有逻辑 =======================
        // =====================================================
        private void PlayerNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (WarningText == null) return;

            string name = PlayerNameBox.Text ?? "";
            bool hasInvalid = Regex.IsMatch(name, @"[^A-Za-z0-9_]");

            WarningText.Visibility = hasInvalid
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(PlayerName))
            {
                BCL.Controls.AppDialog.Show(L("OfflineNameRequired", "玩家名不能为空"));
                return;
            }

            BclLogger.Log($"离线账户对话框：确定 玩家={PlayerName} 皮肤={SkinModel}");

            if (Resources["DialogHideAnim"] is Storyboard hideAnim)
            {
                hideAnim.Completed += (s, a) =>
                {
                    DialogResult = true;
                    Close();
                };
                hideAnim.Begin();
            }
            else
            {
                DialogResult = true;
                Close();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("离线账户对话框：取消");
            if (Resources["DialogHideAnim"] is Storyboard hideAnim)
            {
                hideAnim.Completed += (s, a) =>
                {
                    DialogResult = false;
                    Close();
                };
                hideAnim.Begin();
            }
            else
            {
                DialogResult = false;
                Close();
            }
        }
    }
}