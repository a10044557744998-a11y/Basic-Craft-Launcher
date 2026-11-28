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
    /// 设置页 → 更多页 · 终端分区（实时日志 / 清空复制导出 / 自动打开终端）。
    /// </summary>
    public partial class ConsoleSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public ConsoleSection()
        {
            InitializeComponent();
        }
        /// <summary>页面打开：恢复自动打开终端勾选 + 订阅日志事件 + 延迟填充（沿用原 Background 优先级推迟，避免首屏卡顿）。</summary>
        public void OnPageOpened()
        {
            ChkAutoOpenConsole.IsChecked = AppConfig.AutoOpenConsole;
            BclLogger.LogAdded += OnNewLog;
            BclLogger.LogRefreshed += OnLogRefreshed;
            Dispatcher.BeginInvoke(new Action(FillConsoleAsync), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>页面关闭：退订日志事件（否则静态事件持有旧实例无法回收、终端空转）。</summary>
        public void OnPageClosed()
        {
            BclLogger.LogAdded -= OnNewLog;
            BclLogger.LogRefreshed -= OnLogRefreshed;
        }


/// <summary>填充控制台（延迟执行 + 埋点，便于定位剩余卡顿）。</summary>
private void FillConsoleAsync()
{
var sw = System.Diagnostics.Stopwatch.StartNew();
string text = BclLogger.GetAll();
long tookGet = sw.ElapsedMilliseconds;
TbConsole.Text = text;
sw.Stop();
if (ChkAutoScroll.IsChecked == true) TbConsole.ScrollToEnd();
int lines = 0;
foreach (var _ in text.Split('\n')) lines++;
// 掩埋到日志里：取串翻译 vs 文本布局各占多少
BclLogger.Log($"更多页：日志就绪（{lines} 行），取串 {tookGet}ms，布局共 {sw.ElapsedMilliseconds}ms");
}

// ★ 语言切换后重新加载全部日志（BclLogger.GetAll 会按当前语言翻译）
private void OnLogRefreshed()
{
if (!Dispatcher.CheckAccess())
{
Dispatcher.Invoke(OnLogRefreshed);
return;
}
try
{
TbConsole.Text = BclLogger.GetAll();
if (ChkAutoScroll.IsChecked == true) TbConsole.ScrollToEnd();
}
catch { }
}

        // ============ 日志 ============
        private void OnNewLog(string line)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    TbConsole.AppendText(line + Environment.NewLine);
                    if (ChkAutoScroll.IsChecked == true) TbConsole.ScrollToEnd();
                }));
            }
            catch { }
        }

        private void BtnClearLog_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Clear();
            TbConsole.Clear();
        }

        private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(TbConsole.Text ?? "");
                BCL.Controls.AppDialog.Show(
                    L("ConsoleCopiedMsg", "日志已复制到剪贴板"),
                    L("ConsoleCopiedTitle", "提示"));
            }
            catch { }
        }

        private void BtnExportLog_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = L("ConsoleExportDialogTitle", "导出日志"),
                Filter = L("ConsoleExportFilter", "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"),
                DefaultExt = ".txt",
                FileName = $"BCL_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            };

            if (dlg.ShowDialog() != true) return;

            try
            {
                System.IO.File.WriteAllText(dlg.FileName, TbConsole.Text ?? "", System.Text.Encoding.UTF8);
                BclLogger.Log($"更多：日志已导出到 {dlg.FileName}");
                BCL.Controls.AppDialog.Show(
                    LF("ConsoleExportOkMsg", "日志已导出到：\n{0}", dlg.FileName),
                    L("ConsoleExportOkTitle", "导出成功"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"更多：导出日志失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(
                    LF("ConsoleExportFailMsg", "导出失败：{0}", ex.Message),
                    L("ConsoleExportFailTitle", "错误"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ChkAutoOpenConsole_Changed(object sender, RoutedEventArgs e)
        {
            AppConfig.AutoOpenConsole = ChkAutoOpenConsole.IsChecked == true;
            BclLogger.Log($"更多：启动时自动打开日志 = {AppConfig.AutoOpenConsole}");
        }

        private void BtnOpenNewWindow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                BclLogger.Log("更多：在新窗口打开日志");
                var consoleWin = new ConsoleWindow();
                consoleWin.Show();
            }
            catch (Exception ex)
            {
                BclLogger.Error($"无法打开日志窗口：{ex.Message}");
                BCL.Controls.AppDialog.Show(
                    LF("MpOpenConsoleFail", "无法打开日志窗口：{0}", ex.Message),
                    L("ConsoleExportFailTitle", "错误"));
            }
        }

        /// <summary>本地化取串（行为与宿主页一致：先查资源再回退）。</summary>
        /// <summary>切到终端页时立即刷一遍日志（宿主 NavList case4 调用）。</summary>
        public void ReloadLog()
        {
            TbConsole.Text = BclLogger.GetAll();
            if (ChkAutoScroll.IsChecked == true) TbConsole.ScrollToEnd();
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

        private string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }
    }
}