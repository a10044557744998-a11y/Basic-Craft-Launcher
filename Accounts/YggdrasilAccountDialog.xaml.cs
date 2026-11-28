using Newtonsoft.Json;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace BCL.Accounts
{
    public partial class YggdrasilAccountDialog : Window
    {
        private static readonly HttpClient _http = new HttpClient();

        public string PlayerName => PlayerNameBox.Text;
        public string Password => PasswordBox.Password;
        public string AuthUrl => AuthUrlBox.Text;
        public string Email => (EmailBox.Text ?? "").Trim();

        public BitmapSource AvatarSource { get; private set; }

        public YggdrasilAccountDialog()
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
                BclLogger.Warn($"外置登录对话框：应用背景失败 {ex.Message}");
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
            catch
            {
                return null;
            }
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
        private async void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(PlayerName) ||
                string.IsNullOrWhiteSpace(Password) ||
                string.IsNullOrWhiteSpace(AuthUrl))
            {
                BCL.Controls.AppDialog.Show(L("YggFieldsRequired", "玩家ID、密码、验证地址不能为空"));
                return;
            }

            BclLogger.Log($"外置登录对话框：确定 玩家={PlayerName.Trim()} 地址={AuthUrl.Trim()}");

            AvatarSource = await LoadAvatarAsync(PlayerName.Trim());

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
            BclLogger.Log("外置登录对话框：取消");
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

        private static async Task<BitmapSource> LoadAvatarAsync(string playerName)
        {
            try
            {
                var url = $"https://mc-heads.net/skin/{Uri.EscapeDataString(playerName)}";
                byte[] bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);

                return await Task.Run(() =>
                {
                    using (var ms = new MemoryStream(bytes))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();

                        return CropHeadFromSkin(bmp);
                    }
                }).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }

        private static BitmapSource CropHeadFromSkin(BitmapImage skin)
        {
            if (skin.PixelWidth < 16 || skin.PixelHeight < 16)
                return skin;

            int headSize = 8;
            int offset = 8;

            if (skin.PixelWidth >= 128 && skin.PixelHeight >= 128)
            {
                headSize = 16;
                offset = 16;
            }

            try
            {
                var cropped = new CroppedBitmap(skin, new Int32Rect(offset, offset, headSize, headSize));
                var scaled = new TransformedBitmap(cropped, new ScaleTransform(4, 4));
                scaled.Freeze();
                return scaled;
            }
            catch
            {
                return skin;
            }
        }
    }
}