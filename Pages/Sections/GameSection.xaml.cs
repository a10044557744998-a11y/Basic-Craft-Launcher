using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
// 访问宿主 SettingsPage 的 internal 静态：配置读写 / 下拉辅助 / 共享抑制开关
using static BCL.Page.SettingsPage;

namespace BCL.Page.Sections
{
    /// <summary>
    /// 设置页 → 游戏分区（启动选项 / Java / 内存 三张卡）。
    /// 原先内联在 SettingsPage 内，拆出以减小宿主页 XAML/代码构建量。
    /// </summary>
    public partial class GameSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public GameSection()
        {
            InitializeComponent();
        }
        private static ulong _totalPhysicalMB = 0;

        // =====================================================
        // ================== 游戏设置 ==========================
        // =====================================================
        public void InitGameSettings()
        {
            LoadGameConfig();

            SelectComboByTag(CbVersionIsolation, GameVersionIsolation);
            TbWindowTitle.Text = GameWindowTitle;
            TbCustomInfo.Text = GameCustomInfo;
            SelectComboByTag(CbLauncherVisibility, GameLauncherVisibility);
            SelectComboByTag(CbProcessPriority, GameProcessPriority);
            SelectComboByTag(CbWindowSize, GameWindowSize);

            if (TbGameWidth != null) TbGameWidth.Text = GameWindowWidth.ToString();
            if (TbGameHeight != null) TbGameHeight.Text = GameWindowHeight.ToString();
            UpdateCustomSizeRowVisibility();
        }

        /// <summary>供宿主在语言切换后调用：刷新 Java 卡提示文案。</summary>
        public void RefreshJavaUi() => UpdateJavaUi();

        private static void SelectComboByTag(ComboBox cb, string tag)
        {
            if (cb == null || string.IsNullOrEmpty(tag)) return;
            foreach (ComboBoxItem item in cb.Items)
            {
                if ((item.Tag as string) == tag)
                {
                    cb.SelectedItem = item;
                    return;
                }
            }
        }

        private static string GetComboTag(ComboBox cb)
        {
            if (cb?.SelectedItem is ComboBoxItem item)
                return item.Tag as string ?? (item.Content as string) ?? "";
            return "";
        }

        private void GameSetting_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressConfigSave) return;

            GameVersionIsolation = GetComboTag(CbVersionIsolation);
            GameLauncherVisibility = GetComboTag(CbLauncherVisibility);
            GameProcessPriority = GetComboTag(CbProcessPriority);
            GameWindowSize = GetComboTag(CbWindowSize);

            UpdateCustomSizeRowVisibility();
            SaveGameConfig();
        }

        private void GameSetting_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;

            GameWindowTitle = TbWindowTitle.Text;
            GameCustomInfo = TbCustomInfo.Text;

            SaveGameConfig();
        }

        private void UpdateCustomSizeRowVisibility()
        {
            if (CustomSizeRow == null) return;
            var sel = CbWindowSize?.SelectedItem as ComboBoxItem;
            bool isCustom = (sel?.Tag as string) == "自定义尺寸";
            CustomSizeRow.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TbGameWidth_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            if (int.TryParse(TbGameWidth.Text, out int w) && w >= 320 && w <= 7680)
            {
                GameWindowWidth = w;
                SaveGameConfig();
            }
        }

        private void TbGameHeight_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            if (int.TryParse(TbGameHeight.Text, out int h) && h >= 240 && h <= 4320)
            {
                GameWindowHeight = h;
                SaveGameConfig();
            }
        }


        // =====================================================
        // ================== Java 设置 =========================
        // =====================================================
        public void InitJavaSettings()
        {
            LoadJavaConfig();

            RbJavaAuto.IsChecked = IsAutoJava;
            RbJavaManual.IsChecked = !IsAutoJava;

            RefreshJavaList();
            UpdateJavaUi();
        }

        private void JavaMode_Changed(object sender, RoutedEventArgs e)
        {
            if (RbJavaAuto == null) return;
            IsAutoJava = RbJavaAuto.IsChecked == true;
            UpdateJavaUi();
            if (!_suppressConfigSave) SaveJavaConfig();
        }

        private void UpdateJavaUi()
        {
            if (CbJavaList == null) return;

            CbJavaList.IsEnabled = !IsAutoJava;

            if (TbJavaInfo != null)
            {
                if (IsAutoJava)
                {
                    TbJavaInfo.Text = Res("SetJavaAutoTip", "将根据所选游戏版本自动匹配 Java。");
                }
                else
                {
                    var sel = CbJavaList.SelectedItem as ComboBoxItem;
                    TbJavaInfo.Text = sel != null
                        ? string.Format(Res("SetJavaManualTipPrefix", "已指定：{0}"), sel.Content)
                        : Res("SetJavaManualTipNone", "请选择一个 Java。");
                }
            }
        }

        private void CbJavaList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            if (CbJavaList.SelectedItem is ComboBoxItem item && item.Content is string p && !string.IsNullOrEmpty(p))
            {
                JavaLibrary = p;
                UpdateJavaUi();
                SaveJavaConfig();
                BclLogger.Log($"设置页：手动选择 Java = {p}");
            }
        }

        private void BtnRefreshJava_Click(object sender, RoutedEventArgs e)
        {
            RefreshJavaList();
            BclLogger.Log("设置页：重新扫描 Java 列表");
        }

        private void RefreshJavaList()
        {
            try
            {
                CbJavaList.Items.Clear();

                // ★ Java 扫描是全盘遍历（实测首轮 ~850ms），原实现同步跑在 UI 线程上，
                //   这就是"打开设置页卡一下"的最大来源。改为后台扫描、回 UI 线程填充。
                _ = FillJavaListAsync();
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"设置页：扫描 Java 列表失败 {ex.Message}");
            }
        }

        private async System.Threading.Tasks.Task FillJavaListAsync()
        {
            System.Collections.Generic.List<JavaEntry> entries;
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                // 纯扫描放线程池：不碰任何 UI / ObservableCollection
                entries = await System.Threading.Tasks.Task.Run(() => ScanJavaEntries());
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"设置页：扫描 Java 列表失败 {ex.Message}");
                return;
            }

            sw.Stop();
            BclLogger.Log($"设置页：Java 扫描耗时 {sw.ElapsedMilliseconds}ms，共 {entries.Count} 个（后台线程）");

            try
            {
                // 回 UI 线程填充
                await Dispatcher.InvokeAsync(() =>
                {
                    ApplyJavaEntries(entries);

                    // 页面已被切走：静态列表已更新（启动流程要用），但不再碰已卸载的控件
                    if (!IsLoaded) return;

                    foreach (var entry in JavaEntries)
                    {
                        CbJavaList.Items.Add(new ComboBoxItem
                        {
                            Content = entry.JavaPath,
                            Tag = entry
                        });
                    }

                    if (!string.IsNullOrEmpty(JavaLibrary))
                    {
                        foreach (ComboBoxItem item in CbJavaList.Items)
                        {
                            if ((string)item.Content == JavaLibrary)
                            {
                                CbJavaList.SelectedItem = item;
                                break;
                            }
                        }
                    }
                    else if (CbJavaList.Items.Count > 0)
                    {
                        CbJavaList.SelectedIndex = 0;
                        JavaLibrary = (string)((ComboBoxItem)CbJavaList.SelectedItem).Content;
                    }

                    UpdateJavaUi();
                });
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"设置页：填充 Java 列表失败 {ex.Message}");
            }
        }


        // =====================================================
        // ================== 内存 ==============================
        // =====================================================
        public void InitMemorySettings()
        {
            _totalPhysicalMB = GetTotalPhysicalMemoryMB();

            if (_totalPhysicalMB > 1024)
            {
                int maxAllowed = (int)Math.Max(2048, _totalPhysicalMB - 1024);
                SldMemory.Maximum = maxAllowed;
            }

            LoadMemoryConfig();

            SldMemory.ValueChanged -= SldMemory_ValueChanged;

            RbMemoryAuto.IsChecked = IsAutoMemory;
            RbMemoryCustom.IsChecked = !IsAutoMemory;
            SldMemory.IsEnabled = !IsAutoMemory;

            if (IsAutoMemory)
            {
                MaxMemoryMB = GetRecommendedMemoryMB();
            }
            else
            {
                int v = Math.Max((int)SldMemory.Minimum,
                        Math.Min((int)SldMemory.Maximum, MaxMemoryMB));
                SldMemory.Value = v;
                MaxMemoryMB = v;
            }

            SldMemory.ValueChanged += SldMemory_ValueChanged;

            ChkMemoryOptimize.IsChecked = OptimizeMemoryBeforeLaunch;

            UpdateMemoryDisplay();
        }

        private void MemoryMode_Changed(object sender, RoutedEventArgs e)
        {
            if (SldMemory == null || TbMemoryAllocated == null) return;

            IsAutoMemory = RbMemoryAuto.IsChecked == true;
            SldMemory.IsEnabled = !IsAutoMemory;

            if (IsAutoMemory)
            {
                MaxMemoryMB = GetRecommendedMemoryMB();

                SldMemory.ValueChanged -= SldMemory_ValueChanged;
                SldMemory.Value = Math.Max(SldMemory.Minimum,
                                   Math.Min(SldMemory.Maximum, MaxMemoryMB));
                SldMemory.ValueChanged += SldMemory_ValueChanged;
            }
            else
            {
                MaxMemoryMB = (int)SldMemory.Value;
            }

            UpdateMemoryDisplay();
            if (!_suppressConfigSave) SaveMemoryConfig();
        }

        private void SldMemory_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbMemoryAllocated == null || RbMemoryCustom == null) return;
            if (RbMemoryCustom.IsChecked != true) return;

            MaxMemoryMB = (int)e.NewValue;
            UpdateMemoryDisplay();
            if (!_suppressConfigSave) SaveMemoryConfig();
        }

        private void ChkMemoryOptimize_Changed(object sender, RoutedEventArgs e)
        {
            if (ChkMemoryOptimize == null) return;
            OptimizeMemoryBeforeLaunch = ChkMemoryOptimize.IsChecked == true;
            if (!_suppressConfigSave) SaveMemoryConfig();
        }

        private void UpdateMemoryDisplay()
        {
            if (TbMemoryAllocated == null) return;

            double totalMB = _totalPhysicalMB > 0 ? _totalPhysicalMB : 8192;
            double usedMB = GetUsedPhysicalMemoryMB();
            if (usedMB <= 0) usedMB = totalMB * 0.88;

            TbMemoryAllocated.Text = $"{MaxMemoryMB / 1024.0:F1} GB";
            TbMemoryUsed.Text = $"{usedMB / 1024.0:F1} GB / {totalMB / 1024.0:F1} GB";

            double usedRatio = Math.Min(usedMB / totalMB, 1.0);
            double allocRatio = Math.Min(MaxMemoryMB / totalMB, 1.0);

            double sum = usedRatio + allocRatio;
            if (sum > 1.0)
            {
                usedRatio /= sum;
                allocRatio /= sum;
            }

            ColUsed.Width = new GridLength(usedRatio, GridUnitType.Star);
            ColAllocated.Width = new GridLength(allocRatio, GridUnitType.Star);
        }

        private static int GetRecommendedMemoryMB()
        {
            if (_totalPhysicalMB == 0) return 2048;
            int rec = (int)(_totalPhysicalMB / 4);
            if (rec < 2048) rec = 2048;
            if (rec > 8192) rec = 8192;
            return rec;
        }


        // =====================================================
        // ================== 物理内存读取 =======================
        // =====================================================
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private static ulong GetTotalPhysicalMemoryMB()
        {
            try
            {
                var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref m))
                    return m.ullTotalPhys / (1024UL * 1024UL);
            }
            catch { }
            return 0;
        }

        private static ulong GetAvailablePhysicalMemoryMB()
        {
            try
            {
                var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref m))
                    return m.ullAvailPhys / (1024UL * 1024UL);
            }
            catch { }
            return 0;
        }

        private static double GetUsedPhysicalMemoryMB()
        {
            var total = GetTotalPhysicalMemoryMB();
            var avail = GetAvailablePhysicalMemoryMB();
            if (total == 0) return 0;
            return total - avail;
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