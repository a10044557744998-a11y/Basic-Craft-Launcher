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
    /// 设置页 → 更多页 · 帮助分区（站内搜索过滤 / 教程·官网·Wiki 外链）。
    /// </summary>
    public partial class HelpSection : UserControl
    {
        // ★ WPF 分区类不会自动调用 InitializeComponent —— 没有它 XAML 不加载、
        //   x:Name 字段全为 null，宿主一进 Init 就 NRE（实测教训）。
        public HelpSection()
        {
            InitializeComponent();
        }

        /// <summary>宿主页实例（毛玻璃刷新回调）。</summary>
        internal MorePage? Host { get; set; }
        // ============ 帮助搜索 ============
        private void TbHelpSearch_TextChanged(object sender, TextChangedEventArgs e)
        {

            string keyword = (TbHelpSearch.Text ?? "").Trim().ToLowerInvariant();

            // 关键词同时覆盖中英文（无论当前语言是什么，用户都可能输入中/英关键词）
            var expanders = new (Expander exp, string keywords)[]
            {
                (ExpHelpGuide,
                    "指南 教程 minecraft 教程 guide tutorial minecraft tutorial"),
                (ExpHelpMinecraft,
                    "minecraft 官网 mc 我的世界 official website"),
                (ExpHelpWiki,
                    "百科 wiki 维基 minecraft encyclopedia"),
                (ExpHelpLauncher,
                    "启动器 版本 java 内存 启动 失败 设置 下载 安装 镜像 forge fabric quilt neoforge optifine "
                  + "账户 登录 微软 正版 导入 导出 加密 邮箱 陶瓦 联机 邀请 玩家 字体 悬浮球 主页 语言 窗口 标题 优先级 全屏 最大化 终端 日志 更新 "
                  + "launcher version memory launch fail settings download install mirror "
                  + "account login microsoft import export encryption email terracotta multiplayer invite "
                  + "font floating home language window title priority fullscreen log update"),
                (ExpHelpPersonalize,
                    "个性化 账户 头像 配置 文件 多账户 微软 离线 外置 personalize account avatar config file multi-account microsoft offline external")
            };

            int visibleCount = 0;

            foreach (var (exp, keywords) in expanders)
            {
                if (string.IsNullOrEmpty(keyword))
                {
                    exp.Visibility = Visibility.Visible;
                    exp.IsExpanded = false;
                    visibleCount++;
                }
                else
                {
                    bool hit = keywords.Contains(keyword);
                    exp.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                    exp.IsExpanded = hit;
                    if (hit) visibleCount++;
                }
            }

            TbHelpNoResult.Visibility = visibleCount == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            Dispatcher.BeginInvoke(new Action(() => Host?.RefreshGlass()),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ============ 帮助里的链接 ============
        private void BtnHelpMinecraftTutorial_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("帮助：打开 Minecraft 教程");
            OpenUrl("https://zh.minecraft.wiki/w/%E6%95%99%E7%A8%8B");
        }

        private void BtnHelpMinecraftOfficial_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("帮助：打开 Minecraft 官网");
            OpenUrl("https://www.minecraft.net/");
        }

        private void BtnHelpMinecraftCn_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("帮助：打开 Minecraft 中文官网");
            OpenUrl("https://www.minecraft.net/zh-hans");
        }

        private void BtnHelpMinecraftWiki_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("帮助：打开 Minecraft Wiki");
            OpenUrl("https://zh.minecraft.wiki/");
        }

        private void BtnHelpMsAppReg_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("帮助：打开微软 AppID 审批入口");
            OpenUrl("https://aka.ms/AppRegInfo");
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