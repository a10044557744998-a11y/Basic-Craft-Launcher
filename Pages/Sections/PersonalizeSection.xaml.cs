using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
// 访问宿主 SettingsPage 的 internal 静态：个性化/小组件/BGM 配置读写、视频背景静态、共享抑制开关
using static BCL.Page.SettingsPage;

namespace BCL.Page.Sections
{
    /// <summary>
    /// 设置页 → 个性化分区（悬浮球 / 背景 / 面板效果 / 主页 / BGM）。
    /// 毛玻璃重算调用宿主实例（Host.RegenerateBlurBitmap / Host.RefreshGlassEffect）。
    /// </summary>
    public partial class PersonalizeSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public PersonalizeSection()
        {
            InitializeComponent();

            Unloaded += (s, e) => { /* 保留订阅：分区随宿主常驻，避免重复订阅 */ };
        }

        /// <summary>宿主页实例（毛玻璃重算等实例方法）。</summary>
        internal SettingsPage? Host { get; set; }

        // =====================================================
        // ================== 个性化设置 ========================
        // =====================================================
        public void InitPersonalizeSettings()
        {
            LoadPersonalizeConfig();

            switch (PersonalizeMode)
            {
                case "color": RbBgColor.IsChecked = true; break;
                case "image": RbBgImage.IsChecked = true; break;
                case "video": RbBgVideo.IsChecked = true; break;
                default: RbBgDefault.IsChecked = true; break;
            }

            TbColorHex.Text = PersonalizeColor;
            UpdateColorPreview();
            TbBgImagePath.Text = PersonalizeImagePath;
            SldBgOpacity.Value = PersonalizeImageOpacity * 100;
            TbBgOpacityValue.Text = $"{(int)(PersonalizeImageOpacity * 100)}%";
            SldBgBlur.Value = PersonalizeImageBlur;
            TbBgBlurValue.Text = ((int)PersonalizeImageBlur).ToString();

            if (TbBgVideoPath != null) TbBgVideoPath.Text = PersonalizeVideoPath;
            if (ChkVideoSound != null) ChkVideoSound.IsChecked = PersonalizeVideoSound;
            if (SldVideoOpacity != null) SldVideoOpacity.Value = PersonalizeVideoOpacity * 100;
            if (TbVideoOpacityValue != null) TbVideoOpacityValue.Text = $"{(int)(PersonalizeVideoOpacity * 100)}%";
            if (SldVideoBlur != null) SldVideoBlur.Value = PersonalizeVideoBlur;
            if (TbVideoBlurValue != null) TbVideoBlurValue.Text = ((int)PersonalizeVideoBlur).ToString();
            if (SldVideoVolume != null) SldVideoVolume.Value = PersonalizeVideoVolume * 100;
            if (TbVideoVolumeValue != null) TbVideoVolumeValue.Text = $"{(int)(PersonalizeVideoVolume * 100)}%";
            if (SldVideoVolume != null) SldVideoVolume.IsEnabled = PersonalizeVideoSound;

            SldPanelOpacity.Value = PersonalizePanelOpacity * 100;
            TbPanelOpacityValue.Text = $"{(int)(PersonalizePanelOpacity * 100)}%";
            SldPanelBlur.Value = PersonalizePanelBlur;
            TbPanelBlurValue.Text = ((int)PersonalizePanelBlur).ToString();

            if (PanelBlurTip != null)
                PanelBlurTip.Visibility = PersonalizePanelBlur > 0
                    ? Visibility.Visible : Visibility.Collapsed;

            // 桌面悬浮球：按配置恢复单选状态。
            // 此刻页面尚未 Loaded，Checked 事件会因 IsLoaded=false 直接 return —— 只恢复 UI、不写回配置。
            if (RbFloatingOn != null && RbFloatingOff != null)
            {
                if (AppConfig.FloatingEnabled) RbFloatingOn.IsChecked = true;
                else RbFloatingOff.IsChecked = true;
            }

            UpdatePersonalizeEnabled();
        }

        // =====================================================
        // ================== 桌面悬浮球 ========================
        // =====================================================
        private void FloatingMode_Changed(object sender, RoutedEventArgs e)
        {
            // 初始化时的 IsChecked 赋值也会触发本事件，页面没显示出来时不要动配置
            if (!IsLoaded) return;
            if (RbFloatingOn == null || RbFloatingOff == null) return;

            bool on = RbFloatingOn.IsChecked == true;
            AppConfig.FloatingEnabled = on;

            if (on) FloatingBallWindow.ShowBall();
            else FloatingBallWindow.HideBall();

            BclLogger.Log(on ? "个性化：已开启桌面悬浮球" : "个性化：已关闭桌面悬浮球");
        }


        private void BackgroundMode_Changed(object sender, RoutedEventArgs e)
        {
            if (RbBgDefault == null) return;

            if (RbBgDefault.IsChecked == true) PersonalizeMode = "default";
            else if (RbBgColor.IsChecked == true) PersonalizeMode = "color";
            else if (RbBgImage.IsChecked == true) PersonalizeMode = "image";
            else if (RbBgVideo.IsChecked == true) PersonalizeMode = "video";

            UpdatePersonalizeEnabled();
            if (!_suppressConfigSave) SavePersonalizeConfig();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Host?.RegenerateBlurBitmap();
                SettingsPage.RefreshGlassAll();
                UpdateVideoRectSize();
            }), DispatcherPriority.Loaded);
        }


        private void UpdatePersonalizeEnabled()
        {
            if (ColorPickRow == null || ColorPresetsRow == null || ImageOptionsCard == null) return;

            bool colorOn = RbBgColor.IsChecked == true;
            ColorPickRow.Visibility = colorOn ? Visibility.Visible : Visibility.Collapsed;
            ColorPresetsRow.Visibility = colorOn ? Visibility.Visible : Visibility.Collapsed;

            bool imageOn = RbBgImage.IsChecked == true;
            ImageOptionsCard.Visibility = imageOn ? Visibility.Visible : Visibility.Collapsed;

            bool videoOn = RbBgVideo != null && RbBgVideo.IsChecked == true;
            if (VideoOptionsCard != null)
                VideoOptionsCard.Visibility = videoOn ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TbColorHex_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            PersonalizeColor = TbColorHex.Text;
            UpdateColorPreview();
            SavePersonalizeConfig();
        }

        private void PresetColor_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string hex)
            {
                TbColorHex.Text = hex;
            }
        }

        private void UpdateColorPreview()
        {
            if (ColorPreview == null) return;
            if (TryParseColor(PersonalizeColor, out Color c))
                ColorPreview.Background = new SolidColorBrush(c);
        }


        private void TbBgImagePath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            PersonalizeImagePath = TbBgImagePath.Text;
            SavePersonalizeConfig();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Host?.RegenerateBlurBitmap();
                SettingsPage.RefreshGlassAll();
            }), DispatcherPriority.Loaded);
        }

        private void BtnBrowseImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = Res("SetChooseBgImageTitle", "选择背景图片"),
                Filter = Res("SetImageFilter",
                             "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*"),
                InitialDirectory = File.Exists(TbBgImagePath.Text)
                    ? Path.GetDirectoryName(TbBgImagePath.Text)
                    : AppDomain.CurrentDomain.BaseDirectory
            };
            if (dlg.ShowDialog() == true)
            {
                TbBgImagePath.Text = dlg.FileName;
            }
        }

        private void SldBgOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbBgOpacityValue == null) return;
            TbBgOpacityValue.Text = $"{(int)e.NewValue}%";
            PersonalizeImageOpacity = e.NewValue / 100.0;

            UpdateImageProperties();

            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
        }

        private void SldBgBlur_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbBgBlurValue == null) return;
            TbBgBlurValue.Text = ((int)e.NewValue).ToString();
            PersonalizeImageBlur = e.NewValue;

            UpdateImageProperties();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Host?.RegenerateBlurBitmap();
                SettingsPage.RefreshGlassAll();
            }), DispatcherPriority.Loaded);

            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
        }

        private void TbBgVideoPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            PersonalizeVideoPath = TbBgVideoPath.Text ?? "";
            SavePersonalizeConfig();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateVideoRectSize();
            }), DispatcherPriority.Loaded);
        }

        private void BtnBrowseVideo_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = Res("SetChooseVideoTitle", "选择背景视频"),
                Filter = Res("SetVideoFilter",
                             "视频文件|*.mp4;*.wmv;*.avi;*.mov;*.m4v|所有文件|*.*"),
                InitialDirectory = File.Exists(TbBgVideoPath.Text)
                    ? Path.GetDirectoryName(TbBgVideoPath.Text)
                    : AppDomain.CurrentDomain.BaseDirectory
            };
            if (dlg.ShowDialog() == true)
            {
                TbBgVideoPath.Text = dlg.FileName;
            }
        }

        private void SldVideoOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbVideoOpacityValue == null) return;
            TbVideoOpacityValue.Text = $"{(int)e.NewValue}%";
            PersonalizeVideoOpacity = e.NewValue / 100.0;

            ApplyVideoVisualSettings();

            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
        }

        private void SldVideoBlur_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbVideoBlurValue == null) return;
            TbVideoBlurValue.Text = ((int)e.NewValue).ToString();
            PersonalizeVideoBlur = e.NewValue;

            ApplyVideoVisualSettings();

            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
        }

        private void ChkVideoSound_Changed(object sender, RoutedEventArgs e)
        {
            if (ChkVideoSound == null) return;
            PersonalizeVideoSound = ChkVideoSound.IsChecked == true;

            if (SldVideoVolume != null)
                SldVideoVolume.IsEnabled = PersonalizeVideoSound;

            ApplyVideoVisualSettings();

            if (!_suppressConfigSave) SavePersonalizeConfig();
        }

        private void SldVideoVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbVideoVolumeValue == null) return;
            TbVideoVolumeValue.Text = $"{(int)e.NewValue}%";
            PersonalizeVideoVolume = e.NewValue / 100.0;

            ApplyVideoVisualSettings();

            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
        }

        private void SldPanelOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbPanelOpacityValue == null) return;
            TbPanelOpacityValue.Text = $"{(int)e.NewValue}%";
            PersonalizePanelOpacity = e.NewValue / 100.0;
            if (_suppressConfigSave) return;
            SavePersonalizeConfig();
            SettingsPage.RefreshGlassAll();
        }

        private void SldPanelBlur_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbPanelBlurValue == null) return;
            TbPanelBlurValue.Text = ((int)e.NewValue).ToString();

            if (PanelBlurTip != null)
                PanelBlurTip.Visibility = e.NewValue > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_suppressConfigSave) return;
            PersonalizePanelBlur = e.NewValue;
            SavePersonalizeConfig();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Host?.RegenerateBlurBitmap();
                SettingsPage.RefreshGlassAll();
            }), DispatcherPriority.Loaded);
        }

        private void BtnResetPersonalize_Click(object sender, RoutedEventArgs e)
        {
            RbBgDefault.IsChecked = true;
            TbColorHex.Text = "#F7FAFC";
            TbBgImagePath.Text = "";
            TbBgVideoPath.Text = "";
            ChkVideoSound.IsChecked = false;
            SldVideoOpacity.Value = 100;
            SldVideoBlur.Value = 0;
            SldVideoVolume.Value = 50;
            SldBgOpacity.Value = 100;
            SldBgBlur.Value = 0;
            SldPanelOpacity.Value = 100;
            SldPanelBlur.Value = 0;

            RbHomeDefault.IsChecked = true;
            TbHomeWebUrl.Text = "";

            if (PanelBlurTip != null)
                PanelBlurTip.Visibility = Visibility.Collapsed;

            SavePersonalizeConfig();

            RaisePersonalizeChanged();
        }

        // =====================================================
        // ================== 主页显示 =========================
        // =====================================================
        public void InitHomeModeUi()
        {
            switch (HomeMode)
            {
                case "web": RbHomeWeb.IsChecked = true; break;
                default: RbHomeDefault.IsChecked = true; break;
            }

            if (TbHomeWebUrl != null) TbHomeWebUrl.Text = HomeWebUrl ?? "";
            UpdateHomeModeUi();
        }

        private void HomeMode_Changed(object sender, RoutedEventArgs e)
        {
            if (RbHomeDefault == null) return;

            if (RbHomeDefault.IsChecked == true) HomeMode = "default";
            else if (RbHomeWeb.IsChecked == true) HomeMode = "web";

            UpdateHomeModeUi();
            if (!_suppressConfigSave) SavePersonalizeConfig();

            RaisePersonalizeChanged();
        }

        private void UpdateHomeModeUi()
        {
            if (HomeWebUrlRow == null || TbHomeWebTip == null) return;

            bool isWeb = RbHomeWeb?.IsChecked == true;
            HomeWebUrlRow.Visibility = isWeb ? Visibility.Visible : Visibility.Collapsed;
            TbHomeWebTip.Visibility = isWeb ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TbHomeWebUrl_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;
            HomeWebUrl = TbHomeWebUrl.Text ?? "";
            SavePersonalizeConfig();
            RaisePersonalizeChanged();
        }

        // =====================================================
        // ================== 背景音乐 ==========================
        // =====================================================
        public void InitBgmSettings()
        {
            LoadBgmConfig();

            if (TbBgmPath != null) TbBgmPath.Text = BgmPath;
            if (SldBgmVolume != null) SldBgmVolume.Value = Math.Clamp(BgmVolume * 100, 0, 100);
            if (TbBgmVolumeValue != null) TbBgmVolumeValue.Text = $"{(int)(BgmVolume * 100)}%";
            if (ChkBgmEnabled != null) ChkBgmEnabled.IsChecked = BgmEnabled;

            BgmPlayer.SetMusic(BgmPath);
            BgmPlayer.SetVolume(BgmVolume);
            BgmPlayer.SetEnabled(BgmEnabled);
        }

        private void TbBgmPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressConfigSave) return;

            BgmPath = TbBgmPath.Text ?? "";
            SaveBgmConfig();

            BgmPlayer.SetMusic(BgmPath);
            if (BgmEnabled) BgmPlayer.Play();
        }

        private void BtnBrowseBgm_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = Res("SetChooseBgmTitle", "选择背景音乐文件"),
                Filter = Res("SetAudioFilter",
                             "音频文件|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|所有文件|*.*"),
                InitialDirectory = File.Exists(TbBgmPath.Text)
                    ? Path.GetDirectoryName(TbBgmPath.Text)
                    : AppDomain.CurrentDomain.BaseDirectory
            };
            if (dlg.ShowDialog() == true)
            {
                TbBgmPath.Text = dlg.FileName;
            }
        }

        private void SldBgmVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TbBgmVolumeValue == null) return;

            TbBgmVolumeValue.Text = $"{(int)e.NewValue}%";

            BgmVolume = e.NewValue / 100.0;
            BgmPlayer.SetVolume(BgmVolume);

            if (_suppressConfigSave) return;
            SaveBgmConfig();
        }

        private void ChkBgmEnabled_Changed(object sender, RoutedEventArgs e)
        {
            if (ChkBgmEnabled == null) return;

            BgmEnabled = ChkBgmEnabled.IsChecked == true;
            BgmPlayer.SetEnabled(BgmEnabled);

            if (_suppressConfigSave) return;
            SaveBgmConfig();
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
