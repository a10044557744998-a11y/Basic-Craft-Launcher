using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
// 访问宿主 MorePage 的 internal 静态：OpenUrl / 版本号常量
using static BCL.Page.MorePage;

namespace BCL.Page.Sections
{
    /// <summary>
    /// 设置页 → 更多页 · 更新分区（检查更新 / 下载安装 / 更新策略 / 迷你加载动画）。 BCLUpdater.ProgressChanged 由宿主订阅后转发到 OnUpdateProgress。
    /// </summary>
    public partial class UpdateSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public UpdateSection()
        {
            InitializeComponent();
        }

        /// <summary>宿主页实例（毛玻璃刷新回调）。</summary>
        internal MorePage? Host { get; set; }
        private string? _latestDownloadUrl;
        private string? _latestZipUrl;
        /// <summary>该 zip 的 SHA256（GitHub 接口给的）；为空表示只能做结构检查。</summary>
        private string? _latestZipSha256;
        private bool _checkingUpdate;
        private bool _updating;

        /// <summary>构造期恢复更新策略单选（页面未 Loaded 时事件会 return，只刷 UI 不落盘）。</summary>
        public void RestoreUpdateModeRadio()
        {
            switch (AppConfig.UpdateMode)
            {
                case AppConfig.UpdateAuto:   RbUpdateAuto.IsChecked = true; break;
                default:                     RbUpdateNotify.IsChecked = true; break;
            }
        }

        /// <summary>由宿主在 Loaded/语言切换时写入版本号。</summary>
        public void SetVersion(string version) => TbCurrentVersion.Text = $"v{version}";

// =====================================================
// ================== 更新策略 =========================
// =====================================================
/// <summary>切换更新策略（用户手动选择时才会走到这里）。</summary>
private void UpdateMode_Changed(object sender, RoutedEventArgs e)
{
// 初始化时的 IsChecked 赋值也会触发本事件：页面还没 Loaded，只更新 UI 不落盘
if (!IsLoaded) return;
int mode = RbUpdateAuto.IsChecked == true ? AppConfig.UpdateAuto : AppConfig.UpdateNotify;
AppConfig.UpdateMode = mode;
BclLogger.Log(mode switch
{
AppConfig.UpdateAuto => "更多：更新策略 → 自动更新（保持最新）",
_ => "更多：更新策略 → 发现新版本时提醒"
});
}

// ============ 迷你动画启停 ============
private void StartMiniAnim()
{
if (Resources["MiniPickaxeSwing"] is Storyboard s1) s1.Begin(this, true);
if (Resources["MiniBlockPulse"] is Storyboard s2) s2.Begin(this, true);
if (Resources["MiniSparkFlash"] is Storyboard s3) s3.Begin(this, true);
}
private void StopMiniAnim()
{
if (Resources["MiniPickaxeSwing"] is Storyboard s1) s1.Stop(this);
if (Resources["MiniBlockPulse"] is Storyboard s2) s2.Stop(this);
if (Resources["MiniSparkFlash"] is Storyboard s3) s3.Stop(this);
}

        // ============ 检查更新 ============
        private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_checkingUpdate || _updating) return;
            _checkingUpdate = true;

            BtnCheckUpdate.IsEnabled = false;
            BtnCheckUpdate.Content = L("MpUpdateChecking", "正在检查...");
            BtnGoDownload.Visibility = Visibility.Collapsed;
            BtnAutoUpdate.Visibility = Visibility.Collapsed;
            PbUpdateProgress.Visibility = Visibility.Collapsed;

            UpdateSpinner.Visibility = Visibility.Visible;
            StartMiniAnim();

            _latestDownloadUrl = null;
            _latestZipUrl = null;

            ShowUpdateStatus(L("MpUpdateConnecting", "正在检查更新..."), false);
            BclLogger.Log("更多：开始检查更新");

            try
            {
                // ★ 数据获取交给 UpdateChecker —— 与启动时的自动更新共用同一份解析逻辑，
                //   否则换 release 源/改 asset 规则时要改两处，迟早只改了一处。
                //   返回 null = 已是最新；网络失败会抛异常，走下面的 catch 显示。
                var info = await UpdateChecker.CheckAsync(CURRENT_VERSION);

                if (info == null)
                {
                    ShowUpdateStatus(
                        LF("MpUpdateLatest", "当前已是最新版本（v{0}）", CURRENT_VERSION),
                        true);
                }
                else
                {
                    _latestZipUrl = info.ZipUrl;
                    _latestZipSha256 = info.ZipSha256;
                    _latestDownloadUrl = info.PageUrl;

                    BclLogger.Log($"更多：最新版本 {info.Tag}，当前 v{CURRENT_VERSION}，zip={_latestZipUrl}");

                    string extra = string.IsNullOrEmpty(_latestZipUrl)
                        ? L("MpUpdateNoZip", "\n\n（未找到 zip 更新包，只能手动下载）")
                        : "";

                    ShowUpdateStatus(
                        LF("MpUpdateFound",
                           "发现新版本：{0}\n当前版本：v{1}{2}",
                           info.Tag, CURRENT_VERSION, extra),
                        true);

                    if (!string.IsNullOrEmpty(_latestZipUrl))
                        BtnAutoUpdate.Visibility = Visibility.Visible;
                    BtnGoDownload.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                BclLogger.Error($"更多：检查更新失败 {ex.Message}");
                ShowUpdateStatus(
                    LF("MpUpdateFailed", "检查失败：{0}\n\n（请开启加速器）", ex.Message),
                    false);
            }
            finally
            {
                BtnCheckUpdate.IsEnabled = true;
                BtnCheckUpdate.Content = L("MpUpdateCheck", "检查更新");
                _checkingUpdate = false;

                StopMiniAnim();
                UpdateSpinner.Visibility = Visibility.Collapsed;

                Dispatcher.BeginInvoke(new Action(() => Host?.RefreshGlass()),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        // ============ 自动更新 ============
        private async void BtnAutoUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_updating) return;
            if (string.IsNullOrEmpty(_latestZipUrl))
            {
                BCL.Controls.AppDialog.Show(
                    L("MpUpdateNoAutoPkg", "未找到自动更新包，请手动下载。"),
                    L("ConsoleCopiedTitle", "提示"));
                return;
            }

            var confirm = BCL.Controls.AppDialog.Show(
                L("MpUpdateConfirmBody",
                  "即将开始自动更新。\n\n" +
                  "更新过程：\n" +
                  "1. 下载更新包\n" +
                  "2. 自动关闭启动器\n" +
                  "3. 覆盖文件并重启\n\n" +
                  "更新期间请不要关闭电脑或断电。\n\n确定继续？"),
                L("MpUpdateConfirmTitle", "自动更新"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            _updating = true;
            BtnAutoUpdate.IsEnabled = false;
            BtnGoDownload.IsEnabled = false;
            BtnCheckUpdate.IsEnabled = false;
            PbUpdateProgress.Visibility = Visibility.Visible;
            PbUpdateProgress.Value = 0;

            BclLogger.Log("更多：开始自动更新");

            bool ok = await BCLUpdater.UpdateAsync(_latestZipUrl, expectedSha256: _latestZipSha256);

            if (!ok)
            {
                _updating = false;
                BtnAutoUpdate.IsEnabled = true;
                BtnGoDownload.IsEnabled = true;
                BtnCheckUpdate.IsEnabled = true;
                PbUpdateProgress.Visibility = Visibility.Collapsed;
            }
        }

        public void OnUpdateProgress(double pct, string msg)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    PbUpdateProgress.Value = pct;
                    TbUpdateStatus.Text = msg;
                }));
            }
            catch { }
        }

        private void BtnGoDownload_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_latestDownloadUrl)) return;
            BclLogger.Log($"更多：打开下载页 {_latestDownloadUrl}");
            OpenUrl(_latestDownloadUrl);
        }

        private void ShowUpdateStatus(string msg, bool hasResult)
        {
            UpdateStatusBorder.Visibility = Visibility.Visible;
            TbUpdateStatus.Text = msg;
            TbUpdateStatus.Foreground = hasResult
                ? new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#333333"))
                : new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D32F2F"));
        }

        /// <summary>本地化取串（行为与宿主页一致：先查资源再回退）。</summary>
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

        private string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }
    }
}