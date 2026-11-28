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
    /// 设置页 → 更多页 · 关于分区（版本 / 鸣谢外链）。
    /// </summary>
    public partial class AboutSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public AboutSection()
        {
            InitializeComponent();
        }
        /// <summary>由宿主在 Loaded/语言切换时写入版本号。</summary>
        public void SetVersion(string version)
        {
            if (TbAboutVersion != null) TbAboutVersion.Text = $"v{version}";
        }

        // ============ 鸣谢按钮 ============
        private void BtnAwaEricDoc_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开陶瓦联机文档");
            OpenUrl("https://www.awaeric.xyz/articles/terracotta/");
        }

        private void BtnCurseForge_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 CurseForge");
            OpenUrl("https://www.curseforge.com/");
        }

        private void BtnModrinth_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 Modrinth");
            OpenUrl("https://modrinth.com/");
        }

        private void BtnFontAwesome_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 Font Awesome");
            OpenUrl("https://fontawesome.com/");
        }

        private void BtnDoubao_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开豆包");
            OpenUrl("https://www.doubao.com/chat/?channel=xiazais");
        }

        private void BtnDeepSeek_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 DeepSeek");
            OpenUrl("https://www.deepseek.com/");
        }

        private void BtnTerracotta_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开陶瓦联机文档");
            OpenUrl("https://github.com/burningtnt/Terracotta/");
        }

        private void BtnVisualStudio_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 Visual Studio");
            OpenUrl("https://visualstudio.microsoft.com/");
        }

        private void BtnShiyuan_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 Shiyuan GitHub");
            OpenUrl("https://github.com/Shiyuan-318");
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