using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Multiplayer
{
    public partial class TerracottaHostPage : WpfPage
    {
        private TerracottaService? _terra;
        private string _currentRoomCode = "";

        private static string L(string key, string fallback)
            => Application.Current.TryFindResource(key) as string ?? fallback;

        public TerracottaHostPage()
        {
            InitializeComponent();

            BclLogger.Log("房主页：已加载");

            var exe = Path.Combine(AppContext.BaseDirectory, @"libs\terracotta\terracotta.exe");
            _terra = TerracottaService.GetInstance(exe);

            // ★ 联机切页就断的根因修复：登记房间页，切主标签再切回来时
            //   MainWindow 优先恢复本页（而不是缓存的选择页）。
            TerracottaService.SetActiveRoomPage(this);

            AttachRoomEvents();

            BtnBack.Click += BtnBack_Click;
            BtnCreateRoom.Click += BtnCreateRoom_Click;
            BtnStopRoom.Click += BtnStopRoom_Click;
            BtnCopyRoomCode.Click += BtnCopyRoomCode_Click;

            Unloaded += (s, e) =>
            {
                // 只清订阅（轮询/进程/房间都还在）；页面实例由 ActiveRoomPage 持有等待恢复
                _terra?.ClearSubscribers();
                BCL.Page.SettingsPage.PersonalizeChanged -= OnPersonalizeChanged;
            };

            RestoreCurrentState();

            BCL.Page.SettingsPage.PersonalizeChanged += OnPersonalizeChanged;
            Loaded += (s, e) =>
            {
                // ★ Unloaded 清过订阅，重新挂上；同时把房间码/状态/玩家列表刷回来，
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
                TbHostStatus.Text = $"{L("TcStatusPrefix", "状态")}：{hint}";
                UpdateTipByStatus(s);
            });
            _terra.RoomCode += c => Dispatcher.Invoke(() => OnRoomCodeReceived(c));
            _terra.Error += e => Dispatcher.Invoke(() =>
            {
                TbHostStatus.Text = $"{L("TcErrorPrefix", "错误")}：{e}";
                ShowErrorTip(e);
            });
            _terra.PlayersChanged += () => Dispatcher.Invoke(UpdatePlayerList);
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

        // ============ 提示条 ============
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
                    SetTip(L("ThTipWaiting", "点击「创建房间」后，请到 Minecraft 中按 ESC → 对局域网开放你的单人世界。"));
                    break;

                case "host-scanning":
                    SetTip(L("ThTipScanning", "正在扫描局域网世界... 请到 Minecraft 中按 ESC → 对局域网开放你的单人世界！"),
                           icon: "hourglass", bg: "#E3F2FD", border: "#90CAF9", fg: "#0D47A1");
                    break;

                case "host-starting":
                    SetTip(L("ThTipStarting", "已找到世界，正在建立 P2P 通道...请稍候。"),
                           icon: "link", bg: "#E8F5E9", border: "#A5D6A7", fg: "#1B5E20");
                    break;

                case "host-ok":
                    SetTip(L("ThTipReady", "房间已就绪！复制邀请码发给朋友即可。"),
                           icon: "check", bg: "#E8F5E9", border: "#A5D6A7", fg: "#1B5E20");
                    break;

                case "exception":
                    SetTip(L("TcTipError", "发生错误，请查看下方日志。"),
                           icon: "xmark", bg: "#FFEBEE", border: "#EF9A9A", fg: "#B71C1C");
                    break;

                case "stopped":
                    SetTip(L("ThTipStopped", "联机已停止。可再次点击「创建房间」重新开始。"));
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
            "host-scanning" => L("TcStatusHostScanning", "主机扫描中"),
            "host-starting" => L("TcStatusHostStarting", "主机启动中"),
            "host-ok" => L("TcStatusHostOk", "主机就绪"),
            "exception" => L("TcStatusException", "发生错误"),
            "stopped" => L("TcStatusStopped", "已停止"),
            _ => rawState
        };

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

        // ============ 原有逻辑 ============
        private void RestoreCurrentState()
        {
            if (_terra == null) return;

            if (_terra.CurrentRoom != null)
                OnRoomCodeReceived(_terra.CurrentRoom);

            if (_terra.IsRunning)
            {
                string hint = StateHint(_terra.CurrentState);
                TbHostStatus.Text = $"{L("TcStatusPrefix", "状态")}：{hint}";
                UpdateTipByStatus(_terra.CurrentState);
            }

            UpdatePlayerList();
        }

        private void OnRoomCodeReceived(string code)
        {
            _currentRoomCode = code?.Trim() ?? "";
            TbRoomCode.Text = $"{L("ThRoomCodeLabel", "房间邀请码")}：{_currentRoomCode}";
            BtnCopyRoomCode.Visibility = string.IsNullOrEmpty(_currentRoomCode)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("房主页：返回");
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

        private async void BtnCreateRoom_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("房主页：点击创建房间");

            SetTip(L("ThTipCreating", "正在启动陶瓦联机...请到 Minecraft 中按 ESC → 对局域网开放你的单人世界！"),
                   icon: "hourglass", bg: "#E3F2FD", border: "#90CAF9", fg: "#0D47A1");

            BtnCreateRoom.IsEnabled = false;
            try
            {
                await _terra!.CreateRoom();
            }
            finally
            {
                BtnCreateRoom.IsEnabled = true;
            }
        }

        private void BtnStopRoom_Click(object sender, RoutedEventArgs e)
        {
            BclLogger.Log("房主页：用户主动停止联机");
            _terra?.Stop();
            // 房间已停 → 会话结束，切回联机标签时回选择页
            TerracottaService.SetActiveRoomPage(null);
            _currentRoomCode = "";
            TbRoomCode.Text = "";
            BtnCopyRoomCode.Visibility = Visibility.Collapsed;
            TbHostStatus.Text = $"{L("TcStatusPrefix", "状态")}：{L("TcStatusStopped", "已停止")}";
            UpdateTipByStatus("stopped");
            UpdatePlayerList();
        }

        private void BtnCopyRoomCode_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentRoomCode)) return;

            try
            {
                TrySetClipboardText(_currentRoomCode);
                ShowCopyTip(L("ThCopyOk", "已复制！"));
                BclLogger.Log($"房主页：已复制邀请码 {_currentRoomCode}");
            }
            catch (Exception ex)
            {
                ShowCopyTip(L("ThCopyFailed", "复制失败"));
                BclLogger.Error($"房主页：复制失败 {ex.Message}");
            }
        }

        private static void TrySetClipboardText(string text)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return;
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    System.Threading.Thread.Sleep(80);
                }
            }
            Clipboard.SetDataObject(text, true);
        }

        private void ShowCopyTip(string msg)
        {
            TbCopyTip.Text = msg;
            var fade = new DoubleAnimation
            {
                From = 1.0,
                To = 0.0,
                Duration = TimeSpan.FromSeconds(1.2),
                BeginTime = TimeSpan.FromSeconds(0.6)
            };
            TbCopyTip.BeginAnimation(OpacityProperty, fade);
        }
    }
}