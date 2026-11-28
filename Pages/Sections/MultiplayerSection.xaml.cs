using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
// 访问宿主 SettingsPage 的 internal 静态：联机配置读写 / 共享抑制开关
using static BCL.Page.SettingsPage;

namespace BCL.Page.Sections
{
    /// <summary>
    /// 设置页 → 联机分区（陶瓦联机选项 + 联机日志）。
    /// 日志轮询计时器与 TerracottaService 实例随分区迁移；
    /// 宿主页 Unloaded 通过 PanelMultiplayer.StopMpLogPoller() 停表。
    /// </summary>
    public partial class MultiplayerSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public MultiplayerSection()
        {
            InitializeComponent();
        }
        private TerracottaService? _terracotta;
        private bool _terracottaHooked;
        private DispatcherTimer? _mpLogTimer;
        private int _mpLogLastIndex = 0;


        // =====================================================
        // ================== 联机设置 ==========================
        // =====================================================
        public void InitMultiplayerSettings()
        {
            LoadMultiplayerConfig();

            if (string.IsNullOrEmpty(MpTerracottaPath))
                MpTerracottaPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "libs", "terracotta", "terracotta.exe");

            TbMpTerracottaPath.Text = MpTerracottaPath;

            ChkMpAutoDetect.IsChecked = MpAutoDetect;
            ChkMpCloseOnGameExit.IsChecked = MpCloseOnGameExit;
            TbMpTimeout.Text = MpTimeoutSeconds.ToString();
        }

        private void PanelMultiplayer_Loaded(object sender, RoutedEventArgs e)
        {
            EnsureTerracottaHooked();
            StartMpLogPoller();
        }

        private void EnsureTerracottaHooked()
        {
            if (_terracottaHooked) return;

            try
            {
                _terracotta = TerracottaService.GetInstance();
                _terracottaHooked = true;
                BclLogger.Log("设置页：陶瓦联机服务已绑定");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"设置页：绑定陶瓦失败 {ex.Message}");
            }
        }

        private void StartMpLogPoller()
        {
            if (_mpLogTimer != null) return;

            _mpLogTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            _mpLogTimer.Tick += (s, e) =>
            {
                try
                {
                    if (_terracotta == null) return;
                    var logs = _terracotta.GetRecentLogs();
                    while (_mpLogLastIndex < logs.Count)
                    {
                        string line = logs[_mpLogLastIndex++];
                        AppendMpLog(line);
                    }
                }
                catch { }
            };
            _mpLogTimer.Start();
        }

        /// <summary>停止联机日志轮询（页面切走时调用，避免 400ms 空转）。</summary>
        public void StopMpLogPoller()
        {
            try
            {
                _mpLogTimer?.Stop();
                _mpLogTimer = null;
            }
            catch { }
        }

        private void AppendMpLog(string line)
        {
            if (TbMpLog == null) return;
            TbMpLog.AppendText($"{DateTime.Now:HH:mm:ss} {line}\n");
            TbMpLog.ScrollToEnd();
        }

        private void TbMpTerracottaPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            MpTerracottaPath = TbMpTerracottaPath.Text;
            SaveMultiplayerConfig();
        }

        private void ChkMpAutoDetect_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressConfigSave || ChkMpAutoDetect == null) return;
            MpAutoDetect = ChkMpAutoDetect.IsChecked == true;
            SaveMultiplayerConfig();
        }

        private void ChkMpCloseOnGameExit_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressConfigSave || ChkMpCloseOnGameExit == null) return;
            MpCloseOnGameExit = ChkMpCloseOnGameExit.IsChecked == true;
            SaveMultiplayerConfig();
        }

        private void TbMpTimeout_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            if (int.TryParse(TbMpTimeout.Text, out int v) && v > 0 && v <= 120)
            {
                MpTimeoutSeconds = v;
                SaveMultiplayerConfig();
            }
        }

        private void BtnMpBrowseTerracotta_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = Res("SetChooseTerracottaTitle", "选择 terracotta.exe"),
                Filter = Res("SetTerracottaFilter",
                             "terracotta.exe|terracotta.exe|可执行文件|*.exe|所有文件|*.*"),
                InitialDirectory = Path.GetDirectoryName(TbMpTerracottaPath.Text)
                                   ?? AppDomain.CurrentDomain.BaseDirectory
            };
            if (dlg.ShowDialog() == true)
            {
                TbMpTerracottaPath.Text = dlg.FileName;
            }
        }


        /// <summary>本地化取串（行为与宿主页一致：先查资源再回退）。</summary>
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

    }
}