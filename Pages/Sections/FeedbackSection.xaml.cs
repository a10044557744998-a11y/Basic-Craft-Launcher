using Microsoft.Win32;
using System;
using System.Diagnostics;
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
    /// 设置页 → 更多页 · 反馈分区（邮件 / GitHub / QQ）。
    /// </summary>
    public partial class FeedbackSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public FeedbackSection()
        {
            InitializeComponent();
        }
        // ============ 反馈按钮 ============
        private void BtnFeedbackEmail_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：发送反馈邮件");
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "mailto:3915488588@qq.com?subject=BCL%20反馈",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void BtnFeedbackGithub_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("更多：打开 GitHub Issues");
            OpenUrl("https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/issues");
        }

        private void BtnFeedbackQQ_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText("1124847329");
                BCL.Controls.AppDialog.Show(
                    L("MpFeedbackQQCopied", "群号已复制到剪贴板"),
                    L("ConsoleCopiedTitle", "提示"));
            }
            catch { }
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