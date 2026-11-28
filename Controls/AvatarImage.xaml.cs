using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace BCL.Controls
{
    public partial class AvatarImage : UserControl
    {
        // 加载动画最少显示多久（毫秒）
        private const int MinLoadingMs = 700;

        // 单个 HTTP 请求超时（秒）
        private const int RequestTimeoutSec = 30;

        // 网络异常时的重试次数（不含首次）
        private const int MaxRetries = 2;

        // 每次重试前等待（毫秒）
        private const int RetryDelayMs = 1500;

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true
            };
            var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            c.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            c.DefaultRequestHeaders.Accept.ParseAdd("image/*,*/*;q=0.8");
            return c;
        }

        private static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BCL", "avatar_cache");

        private CancellationTokenSource? _cts;
        private readonly Stopwatch _loadingWatch = new();

        public static readonly DependencyProperty SourceProperty =
            DependencyProperty.Register(nameof(Source), typeof(string), typeof(AvatarImage),
                new PropertyMetadata(null, OnSourceChanged));

        public static readonly DependencyProperty SizeProperty =
            DependencyProperty.Register(nameof(Size), typeof(double), typeof(AvatarImage),
                new PropertyMetadata(40.0));

        /// <summary>
        /// true = 圆角方形（账户头像用：Minecraft 头部是方的，裁成圆会切掉四角、看着又小又糊）；
        /// false = 圆形（默认，站点图标/品牌图标用）。
        /// </summary>
        public static readonly DependencyProperty SquareProperty =
            DependencyProperty.Register(nameof(Square), typeof(bool), typeof(AvatarImage),
                new PropertyMetadata(false, OnSquareChanged));

        public bool Square
        {
            get => (bool)GetValue(SquareProperty);
            set => SetValue(SquareProperty, value);
        }

        private static void OnSquareChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is AvatarImage a) a.ApplyClip();
        }

        /// <summary>按 Square 设置图片裁剪与底色形状（逻辑坐标固定 40x40，Viewbox 会整体缩放）。</summary>
        private void ApplyClip()
        {
            const double side = 40;
            // 账户头像 = 纯直角方块（Minecraft 头部本身就是正方形像素图，任何圆角都会切像素）；
            // 站点图标 = 圆形。
            Img.Clip = Square
                ? (Geometry)new RectangleGeometry(new Rect(0, 0, side, side))
                : (Geometry)new EllipseGeometry(new Point(side / 2, side / 2), side / 2, side / 2);

            if (Bg != null)
                Bg.CornerRadius = new CornerRadius(Square ? 0 : side / 2);
        }

        public string? Source
        {
            get => (string?)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public double Size
        {
            get => (double)GetValue(SizeProperty);
            set => SetValue(SizeProperty, value);
        }

        public AvatarImage()
        {
            InitializeComponent();
            ApplyClip();
            Loaded += (s, e) => Reload();
            Unloaded += (s, e) => _cts?.Cancel();
        }

        private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is AvatarImage a && a.IsLoaded)
                a.Reload();
        }

        private async void Reload()
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            if (string.IsNullOrWhiteSpace(Source))
            {
                ShowFailed();
                return;
            }

            ShowLoading();

            string src = Source!.Trim();

            // ---------- 本地资源 ----------
            if (!src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                await DelayMinLoadingAsync();
                if (token.IsCancellationRequested) return;
                LoadLocal(src);
                return;
            }

            // ---------- 网络资源：先查缓存 ----------
            string cacheKey = ComputeHash(src) + ".png";
            string cachePath = Path.Combine(CacheDir, cacheKey);

            if (File.Exists(cachePath))
            {
                await DelayMinLoadingAsync();
                if (token.IsCancellationRequested) return;

                if (TryLoadFile(cachePath))
                    return;

                try { File.Delete(cachePath); } catch { }
            }

            // ---------- 网络资源：下载 + 重试 ----------
            await DownloadWithRetryAsync(src, cachePath, token);
        }

        private async Task DownloadWithRetryAsync(string src, string cachePath, CancellationToken token)
        {
            // 主源失败 → 用 mc-heads 等价端点再试（与 minotar 同类的头像服务，路径可直接映射）
            var sources = new List<string> { src };
            string mirror = ToMcHeadsUrl(src);
            if (!string.IsNullOrEmpty(mirror)) sources.Add(mirror);

            foreach (var source in sources)
            {
                if (await TryDownloadSourceAsync(source, cachePath, token).ConfigureAwait(false))
                    return;
                if (token.IsCancellationRequested) return;
            }

            // 所有源都失败 → 演完最短加载动画后显示兜底字母
            await DelayMinLoadingAsync();
            if (token.IsCancellationRequested) return;

            Dispatcher.Invoke(ShowFailed);
        }

        /// <summary>单个源的下载 + 重试；成功（落盘且能解码）返回 true。</summary>
        private async Task<bool> TryDownloadSourceAsync(string src, string cachePath, CancellationToken token)
        {
            Exception lastEx = null;
            bool definitiveFailure = false;

            for (int attempt = 0; attempt <= MaxRetries; attempt++)
            {
                if (token.IsCancellationRequested) return false;

                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    cts.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSec));

                    byte[] bytes = await Http.GetByteArrayAsync(src, cts.Token).ConfigureAwait(false);
                    if (token.IsCancellationRequested) return false;

                    // 明确失败：返回不是图片（HTML 错误页、404 页等）
                    if (!IsValidImageBytes(bytes))
                    {
                        string preview = bytes.Length > 80
                            ? Encoding.UTF8.GetString(bytes, 0, 80).Replace("\r", " ").Replace("\n", " ")
                            : (Application.Current?.TryFindResource("CommonEmpty") as string ?? "(空)");
                        try { BclLogger.Log($"头像不是图片 [{src}]：前 80 字节 → {preview}"); } catch { }
                        definitiveFailure = true;
                        break;
                    }

                    Directory.CreateDirectory(CacheDir);
                    await File.WriteAllBytesAsync(cachePath, bytes, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested) return false;

                    await DelayMinLoadingAsync();
                    if (token.IsCancellationRequested) return false;

                    bool ok = false;
                    Dispatcher.Invoke(() => ok = TryLoadFile(cachePath));
                    if (ok) return true;

                    // 落盘成功但解码失败 → 删掉坏文件，交给下一源 / 收尾
                    try { File.Delete(cachePath); } catch { }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // 用户切页/取消，正常退出
                    return false;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    try { BclLogger.Log($"头像下载失败（{attempt + 1}/{MaxRetries + 1}）[{src}]：{ex.GetType().Name} - {ex.Message}"); }
                    catch { }

                    if (attempt < MaxRetries)
                    {
                        try { await Task.Delay(RetryDelayMs, token).ConfigureAwait(false); }
                        catch { return false; }
                    }
                }
            }

            if (token.IsCancellationRequested) return false;

            if (definitiveFailure && lastEx == null)
            {
                try { BclLogger.Log($"头像源放弃（非图片内容）[{src}]"); } catch { }
            }
            else if (lastEx != null)
            {
                try { BclLogger.Log($"头像源放弃（重试 {MaxRetries} 次仍失败）[{src}]：{lastEx.Message}"); } catch { }
            }

            return false;
        }

        /// <summary>
        /// minotar 头像 URL → mc-heads 等价端点（主源不可用时的镜像兜底）。
        /// 例：minotar.net/helm/Steve/100.png → mc-heads.net/avatar/Steve/100
        ///     minotar.net/avatar/&lt;uuid&gt;/100 → mc-heads.net/avatar/&lt;uuid&gt;/100
        /// </summary>
        private static string ToMcHeadsUrl(string src)
        {
            try
            {
                if (!src.Contains("minotar.net", StringComparison.OrdinalIgnoreCase)) return null;

                var segs = new Uri(src).AbsolutePath.Trim('/')
                    .Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segs.Length < 2) return null;

                string kind = segs[0].Equals("helm", StringComparison.OrdinalIgnoreCase) ? "avatar" : segs[0];
                string id = segs[1];
                string size = segs.Length >= 3
                    ? segs[2].Replace(".png", "", StringComparison.OrdinalIgnoreCase)
                    : "100";

                return $"https://mc-heads.net/{kind}/{id}/{size}";
            }
            catch { return null; }
        }

        // 字节头判断是否是有效图片
        private static bool IsValidImageBytes(byte[] b)
        {
            if (b == null || b.Length < 8) return false;

            // PNG
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;
            // JPEG
            if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;
            // GIF
            if (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 &&
                b[3] == 0x38 && (b[4] == 0x37 || b[4] == 0x39) && b[5] == 0x61) return true;
            // BMP
            if (b[0] == 0x42 && b[1] == 0x4D) return true;
            // WEBP
            if (b.Length >= 12 &&
                b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
                b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return true;
            // ICO
            if (b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0x00) return true;
            // SVG
            string head = Encoding.UTF8.GetString(b, 0, Math.Min(256, b.Length)).TrimStart();
            if (head.StartsWith("<svg") || (head.StartsWith("<?xml") && head.Contains("<svg"))) return true;

            return false;
        }

        private async Task DelayMinLoadingAsync()
        {
            int remain = MinLoadingMs - (int)_loadingWatch.ElapsedMilliseconds;
            if (remain > 0)
                await Task.Delay(remain).ConfigureAwait(false);
        }

        private void LoadLocal(string uri)
        {
            try
            {
                // ★ 绝对文件路径（AvatarHelper 解析出的本地缓存头像）→ 按文件加载。
                //   注意：Path.IsPathRooted 对 "/Resources/x.png" 也返回 True（起始分隔符），
                //   会把 pack 资源路径误判成文件路径（解析到当前盘根目录）→ 必然失败 → 本地图标全灭。
                //   因此这里只把「盘符路径 / UNC 路径」当文件，其余（/Resources 等）走 pack 资源。
                bool isDiskPath =
                    (uri.Length >= 2 && (uri[1] == ':')) ||          // C:\ 或 C:/
                    uri.StartsWith(@"\\", StringComparison.Ordinal); // UNC

                if (isDiskPath)
                {
                    if (!TryLoadFile(uri))
                    {
                        try { BclLogger.Log($"本地头像文件加载失败 [{uri}]"); } catch { }
                        ShowFailed();
                    }
                    return;
                }

                string packUri = uri.StartsWith("pack://", StringComparison.OrdinalIgnoreCase)
                    ? uri
                    : "pack://application:,,," + (uri.StartsWith("/") ? uri : "/" + uri);

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.None;
                bmp.UriSource = new Uri(packUri, UriKind.Absolute);
                bmp.EndInit();
                Img.Source = bmp;
                OnImageLoaded();
            }
            catch (Exception ex)
            {
                try { BclLogger.Log($"本地头像加载失败 [{uri}]：{ex.Message}"); } catch { }
                ShowFailed();
            }
        }

        private bool TryLoadFile(string path)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.None;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                Img.Source = bmp;
                OnImageLoaded();
                return true;
            }
            catch { return false; }
        }

        private static string ComputeHash(string input)
        {
            using var sha = SHA1.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            var sb = new StringBuilder();
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private void Img_ImageFailed(object sender, ExceptionRoutedEventArgs e) => ShowFailed();

        private void OnImageLoaded()
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            FailedPanel.Visibility = Visibility.Collapsed;
            Img.Opacity = 1;
            StopAnimations();
        }

        private void ShowLoading()
        {
            LoadingPanel.Visibility = Visibility.Visible;
            FailedPanel.Visibility = Visibility.Collapsed;
            Img.Opacity = 0;
            _loadingWatch.Restart();
            StartAnimations();
        }

        private void ShowFailed()
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            FailedPanel.Visibility = Visibility.Visible;
            if (FailedText != null)
                FailedText.Text = ExtractFallbackLetter(Source);
            Img.Opacity = 0;
            StopAnimations();
        }

        private static string ExtractFallbackLetter(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "?";
            try
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    string host = uri.Host;
                    string name = host;

                    if (host.Contains("favicon.im") ||
                        host.Contains("iowen.cn") ||
                        host.Contains("cccyun"))
                    {
                        var segs = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                        if (segs.Length > 0) name = segs[0];
                    }

                    int dot = name.IndexOf('.');
                    if (dot > 0) name = name.Substring(0, dot);

                    if (!string.IsNullOrEmpty(name))
                        return name[0].ToString().ToUpperInvariant();
                }
                else
                {
                    string name = Path.GetFileNameWithoutExtension(url);
                    if (!string.IsNullOrEmpty(name))
                        return name[0].ToString().ToUpperInvariant();
                }
            }
            catch { }
            return "?";
        }

        private void StartAnimations()
        {
            if (Resources["PickaxeSwing"] is Storyboard s1) s1.Begin(this, true);
            if (Resources["BlockPulse"] is Storyboard s2) s2.Begin(this, true);
            if (Resources["SparkFlash"] is Storyboard s3) s3.Begin(this, true);
        }

        private void StopAnimations()
        {
            if (Resources["PickaxeSwing"] is Storyboard s1) s1.Stop(this);
            if (Resources["BlockPulse"] is Storyboard s2) s2.Stop(this);
            if (Resources["SparkFlash"] is Storyboard s3) s3.Stop(this);
        }
    }
}