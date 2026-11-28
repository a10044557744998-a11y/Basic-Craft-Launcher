using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Multiplayer
{
    public partial class TerracottaGuestPage : WpfPage
    {
        private TerracottaService? _terra;

        private static string L(string key, string fallback)
            => Application.Current.TryFindResource(key) as string ?? fallback;

        public TerracottaGuestPage()
        {
            InitializeComponent();

            BclLogger.Log("房客页：已加载");

            var exe = Path.Combine(AppContext.BaseDirectory, @"libs\terracotta\terracotta.exe");
            _terra = TerracottaService.GetInstance(exe);

            // ★ 联机切页就断的根因修复：登记房间页，切主标签再切回来时
            //   MainWindow 优先恢复本页（而不是缓存的选择页）。
            TerracottaService.SetActiveRoomPage(this);

            AttachRoomEvents();

            BtnBack.Click += BtnBack_Click;
            BtnJoinRoom.Click += BtnJoinRoom_Click;

            Unloaded += (s, e) =>
            {
                // 只清订阅（轮询/进程/会话都还在）；页面实例由 ActiveRoomPage 持有等待恢复
                _terra?.ClearSubscribers();
                BCL.Page.SettingsPage.PersonalizeChanged -= OnPersonalizeChanged;
            };

            RestoreCurrentState();

            BCL.Page.SettingsPage.PersonalizeChanged += OnPersonalizeChanged;
            Loaded += (s, e) =>
            {
                // ★ Unloaded 清过订阅，重新挂上；状态/邀请码/玩家列表一起刷回来，
                //   否则切页回来页面停在旧状态，看着像掉线。
                AttachRoomEvents();
                RestoreCurrentState();

                Dispatcher.BeginInvoke(new Action(RefreshGlass),
                    System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        /// <summary>订阅陶瓦服务事件（幂等：先清后挂，构造与 Loaded 重挂共用）。</summary>
        private void AttachRoomEvents()
        {
            if (_terra == null) return;
            _terra.ClearSubscribers();

            _terra.Status += s => Dispatcher.Invoke(() =>
            {
                string hint = StateHint(s);
                TbGuestStatus.Text = $"{L("TcStatusPrefix", "状态")}：{hint}";
                UpdateTipByStatus(s);
            });
            _terra.Error += e => Dispatcher.Invoke(() =>
            {
                TbGuestStatus.Text = $"{L("TcErrorPrefix", "错误")}：{e}";
                ShowErrorTip(e);
            });
            _terra.PlayersChanged += () => Dispatcher.Invoke(UpdatePlayerList);
        }

        /// <summary>从服务单例恢复状态显示（构造与 Loaded 重挂共用）。</summary>
        private void RestoreCurrentState()
        {
            try
            {
                if (_terra == null) return;

                if (_terra.IsRunning)
                {
                    string hint = StateHint(_terra.CurrentState);
                    TbGuestStatus.Text = $"{L("TcStatusPrefix", "状态")}：{hint}";
                    UpdateTipByStatus(_terra.CurrentState);
                }

                // 邀请码输入框恢复（切页回来不用重输）
                if (!string.IsNullOrEmpty(_terra.CurrentRoom) &&
                    string.IsNullOrWhiteSpace(TbInviteCode.Text))
                {
                    TbInviteCode.Text = _terra.CurrentRoom;
                }

                UpdatePlayerList();
            }
            catch { }
        }

        // ============ 已加入玩家 ============
        private void UpdatePlayerList()
        {
            try
            {
                var players = _terra?.JoinedPlayers ?? Array.Empty<string>();
                TbPlayersTitle.Text = $"{L("ThPlayers", "已加入玩家")}（{players.Count}）";

                PlayersPanel.Children.Clear();
                TbPlayersEmpty.Visibility = players.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                foreach (var name in players)
                {
                    var chip = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(0xE8, 0xF2, 0xFB)),
                        BorderBrush = new SolidColorBrush(Color.FromRgb(0xB3, 0xD9, 0xF5)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(11),
                        Padding = new Thickness(10, 3, 10, 3),
                        Margin = new Thickness(0, 0, 6, 4)
                    };
                    chip.Child = new TextBlock
                    {
                        Text = name,
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2))
                    };
                    PlayersPanel.Children.Add(chip);
                }
            }
            catch { }
        }

        private void OnPersonalizeChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(OnPersonalizeChanged);
                return;
            }
            RefreshGlass();
        }

        private void RefreshGlass()
        {
            try
            {
                foreach (var border in FindVisualChildren<Border>(this))
                {
                    if (border.Background is SolidColorBrush scb &&
                        scb.Color.A == 255 &&
                        scb.Color.R == 255 &&
                        scb.Color.G == 255 &&
                        scb.Color.B == 255)
                    {
                        BCL.Page.SettingsPage.ApplyGlassToBorder(border);
                    }
                    // ★ 修复残留：玻璃已关闭但卡片仍带模糊背景（DrawingBrush）→ 强制恢复面板色
                    else if (border.Background is DrawingBrush && !BCL.Page.SettingsPage.IsGlassReady)
                    {
                        BCL.Page.SettingsPage.ClearGlassFromBorder(border);
                    }
                }
            }
            catch { }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var d in FindVisualChildren<T>(child))
                    yield return d;
            }
        }

        private void SetTip(string text, string icon = "lightbulb",
                            string bg = "#FFF8E1", string border = "#FFE082", string fg = "#5D4037")
        {
            TipIcon.Kind = icon;
            TipText.Text = text;
            var fgBrush = (Brush)new BrushConverter().ConvertFromString(fg)!;
            TipIcon.IconBrush = fgBrush;
            TipText.Foreground = fgBrush;
            TipBorder.Background = (Brush)new BrushConverter().ConvertFromString(bg)!;
            TipBorder.BorderBrush = (Brush)new BrushConverter().ConvertFromString(border)!;
            TipBorder.Visibility = Visibility.Visible;
        }

        private void UpdateTipByStatus(string rawState)
        {
            switch (rawState)
            {
                case "waiting":
                    SetTip(L("TgTipWaiting", "输入房主发来的邀请码，点击「加入房间」。"));
                    break;

                case "guest-connecting":
                    SetTip(L("TgTipConnecting", "正在连接到房主，请稍候..."),
                           icon: "link", bg: "#E3F2FD", border: "#90CAF9", fg: "#0D47A1");
                    break;

                case "guest-starting":
                    SetTip(L("TgTipStarting", "已建立连接，正在启动 Minecraft 世界..."),
                           icon: "link", bg: "#E3F2FD", border: "#90CAF9", fg: "#0D47A1");
                    break;

                case "guest-ok":
                    SetTip(L("TgTipReady", "已连接到房主的房间！打开 Minecraft 即可看到局域网世界。"),
                           icon: "check", bg: "#E8F5E9", border: "#A5D6A7", fg: "#1B5E20");
                    break;

                case "exception":
                    SetTip(L("TcTipError", "发生错误，请查看下方日志。"),
                           icon: "xmark", bg: "#FFEBEE", border: "#EF9A9A", fg: "#B71C1C");
                    break;

                default:
                    SetTip($"{L("TcStatusPrefix", "状态")}：{rawState}");
                    break;
            }
        }

        private void ShowErrorTip(string error)
        {
            SetTip($"{L("TcErrorPrefix", "错误")}：{error}",
                   icon: "xmark", bg: "#FFEBEE", border: "#EF9A9A", fg: "#B71C1C");
        }

        private static string StateHint(string rawState) => rawState switch
        {
            "waiting" => L("TcStatusWaiting", "等待中"),
            "guest-connecting" => L("TcStatusGuestConnecting", "房客连接中"),
            "guest-starting" => L("TcStatusGuestStarting", "房客启动中"),
            "guest-ok" => L("TcStatusGuestOk", "房客就绪"),
            "exception" => L("TcStatusException", "发生错误"),
            _ => rawState
        };

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("房客页：返回");
            // 用户主动离开房间页 → 注销登记，切回联机标签时恢复选择页（其本意）
            TerracottaService.SetActiveRoomPage(null);

            var frame = PageTransitionHelper.FindParentFrame(this);
            if (frame == null) return;

            // ★ 新建目标页，手动播「从左侧滑入 + 淡入」动画
            var target = new TerracottaSelectPage();

            target.RenderTransformOrigin = new Point(0.5, 0.5);
            target.RenderTransform = new TranslateTransform(-60, 0);
            target.Opacity = 0;

            frame.Content = target;

            var dur = TimeSpan.FromMilliseconds(220);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            var tx = new DoubleAnimation(-60, 0, dur) { EasingFunction = ease };
            var op = new DoubleAnimation(0, 1, dur) { EasingFunction = ease };

            ((TranslateTransform)target.RenderTransform)
                .BeginAnimation(TranslateTransform.XProperty, tx);
            target.BeginAnimation(UIElement.OpacityProperty, op);
        }

        private async void BtnJoinRoom_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TbInviteCode.Text))
            {
                BclLogger.Warn("房客页：邀请码为空");
                BCL.Controls.AppDialog.Show(L("TgInviteCodeEmpty", "请输入邀请码"));
                return;
            }

            BclLogger.Log($"房客页：点击加入房间 {TbInviteCode.Text.Trim()}");

            SetTip(L("TgTipConnecting", "正在连接到房主，请稍候..."),
                   icon: "link", bg: "#E3F2FD", border: "#90CAF9", fg: "#0D47A1");

            BtnJoinRoom.IsEnabled = false;
            try
            {
                await _terra!.JoinRoom(TbInviteCode.Text.Trim());
            }
            finally
            {
                BtnJoinRoom.IsEnabled = true;
            }
        }
    }
}