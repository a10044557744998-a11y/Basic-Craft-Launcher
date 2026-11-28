using System.Windows;

namespace BCL
{
    public partial class ConsoleWindow : Window
    {
        public ConsoleWindow()
        {
            InitializeComponent();

            // 加载已有日志
            TbConsole.Text = BclLogger.GetAll();
            if (ChkAutoScroll.IsChecked == true) TbConsole.ScrollToEnd();

            // 订阅新日志
            BclLogger.LogAdded += OnNewLog;

            // ★ 订阅语言切换后的日志刷新
            BclLogger.LogRefreshed += OnLogRefreshed;

            // 关闭时取消订阅
            Closed += (s, e) =>
            {
                BclLogger.LogAdded -= OnNewLog;
                BclLogger.LogRefreshed -= OnLogRefreshed;
            };
        }

        // =====================================================
        // ================== 本地化辅助 ========================
        // =====================================================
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
                    L("ConsoleCopiedTitle", "提示"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch { }
        }

        // ★ 导出日志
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
                BclLogger.Log($"日志窗口：日志已导出到 {dlg.FileName}");
                BCL.Controls.AppDialog.Show(
                    LF("ConsoleExportOkMsg", "日志已导出到：\n{0}", dlg.FileName),
                    L("ConsoleExportOkTitle", "导出成功"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                BclLogger.Error($"日志窗口：导出日志失败 {ex.Message}");
                BCL.Controls.AppDialog.Show(
                    LF("ConsoleExportFailMsg", "导出失败：{0}", ex.Message),
                    L("ConsoleExportFailTitle", "错误"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnMin_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}