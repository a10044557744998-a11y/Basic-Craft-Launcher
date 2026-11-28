using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
// 访问宿主 SettingsPage 的 internal 静态：Mod/语言配置读写
using static BCL.Page.SettingsPage;

namespace BCL.Page.Sections
{
    /// <summary>
    /// 设置页 → 其他分区（界面语言 / Mod 文件名与管理样式）。
    /// </summary>
    public partial class OtherSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public OtherSection()
        {
            InitializeComponent();
        }
        /// <summary>宿主页实例（跨分区调用，如语言切换刷新 Java 卡）。</summary>
        internal SettingsPage? Host { get; set; }

        // =====================================================
        // ================== Mod 下载选项 =====================
        // =====================================================
        public void InitModSettings()
        {
            LoadModConfig();

            if (CbModFileNameFormat != null)
                CbModFileNameFormat.SelectedIndex = (int)ModNameFormat;

            if (CbModManageStyle != null)
                CbModManageStyle.SelectedIndex = (int)ModStyle;

            UpdateModPreview();
        }

        private void ModSetting_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressConfigSave) return;

            if (CbModFileNameFormat != null && CbModFileNameFormat.SelectedIndex >= 0)
                ModNameFormat = (ModFileNameFormat)CbModFileNameFormat.SelectedIndex;

            if (CbModManageStyle != null && CbModManageStyle.SelectedIndex >= 0)
                ModStyle = (ModManageStyle)CbModManageStyle.SelectedIndex;

            UpdateModPreview();
            SaveModConfig();
        }

        private void UpdateModPreview()
        {
            if (TbModPreview == null) return;

            string sample = ModFileNameHelper.BuildFileName(
                "机械动力", "create", "1.21.1-6.0.4", ModNameFormat);

            TbModPreview.Text = sample;
        }

        // =====================================================
        // ================== 语言 =============================
        // =====================================================
        public void InitLanguageSettings()
        {
            LoadLanguageConfig();

            if (CbLanguage != null)
            {
                // ★ 必须限定 SettingsPage.Language：裸写 Language 会绑定到继承来的
                //   FrameworkElement.Language（XmlLanguage），与字符串配置值冲突。
                CbLanguage.SelectedIndex = SettingsPage.Language == "en-US" ? 1 : 0;
            }
        }

        private void Language_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            if (CbLanguage == null) return;
            if (CbLanguage.SelectedIndex < 0) return;

            string newLang = CbLanguage.SelectedIndex == 1 ? "en-US" : "zh-CN";
            if (SettingsPage.Language == newLang) return;

            SettingsPage.Language = newLang;
            SaveLanguageConfig();

            LanguageManager.Apply(newLang);

            // 跨分区：语言切换后刷新 Java 卡的提示文案（UpdateJavaUi 已迁入游戏分区）
            Host?.PanelGame.RefreshJavaUi();

            BclLogger.Log($"设置页：语言已切换为 {SettingsPage.Language}");
            RaiseLanguageChanged();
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