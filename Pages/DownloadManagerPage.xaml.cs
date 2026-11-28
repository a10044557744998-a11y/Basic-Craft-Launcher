using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfPage = System.Windows.Controls.Page;

namespace BCL.Page
{
    /// <summary>
    /// 下载管理页：展示全局下载任务（图标 / 进度 / 速度 / 状态）。
    /// 数据来自 BclLauncher_Core.DownloadCenter；250ms 轮询刷新进行中任务。
    /// </summary>
    public partial class DownloadManagerPage : WpfPage
    {
        private sealed class Row
        {
            public BclLauncher_Core.DownloadTask? Task;
            public ProgressBar Bar = null!;
            public TextBlock Info = null!;
            public FrameworkElement? OpenButton;
            public Border Root = null!;
        }

        private readonly List<Row> _rows = new();
        private DispatcherTimer? _refreshTimer;
        private readonly Dictionary<string, BitmapSource> _iconCache = new();

        private static string L(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;



        public DownloadManagerPage()
        {
            InitializeComponent();

            BclLauncher_Core.DownloadCenter.TaskListChanged += OnTaskListChanged;
            Unloaded += (s, e) =>
            {
                BclLauncher_Core.DownloadCenter.TaskListChanged -= OnTaskListChanged;
                _refreshTimer?.Stop();
                _refreshTimer = null;
            };

            BuildList();

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _refreshTimer.Tick += (s, e) => RefreshRows();
            _refreshTimer.Start();
        }

        private void OnTaskListChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(BuildList);
                return;
            }
            BuildList();
        }

        private void BuildList()
        {
            if (TaskListPanel == null) return;

            TaskListPanel.Children.Clear();
            _rows.Clear();

            var tasks = BclLauncher_Core.DownloadCenter.Tasks;
            TbEmpty.Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var t in tasks)
            {
                var row = BuildRow(t);
                _rows.Add(row);
                TaskListPanel.Children.Add(row.Root);
            }
        }

        private Row BuildRow(BclLauncher_Core.DownloadTask task)
        {
            var root = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 图标
            var iconBorder = new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7)),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            var iconHolder = new Grid();
            iconHolder.Children.Add(new TextBlock
            {
                Text = task.Emoji,
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            var iconImg = new Image { Stretch = Stretch.UniformToFill };
            iconHolder.Children.Add(iconImg);
            iconBorder.Child = iconHolder;

            if (!string.IsNullOrEmpty(task.IconUrl))
            {
                if (_iconCache.TryGetValue(task.IconUrl, out var cached) && cached != null)
                {
                    iconImg.Source = cached;
                }
                else
                {
                    _ = LoadIconAsync(task.IconUrl, iconImg);
                }
            }

            Grid.SetColumn(iconBorder, 0);
            grid.Children.Add(iconBorder);

            // 中间：标题 + 副标题 + 进度条 + 进度/速度文本
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            var title = new TextBlock
            {
                Text = task.Title,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            mid.Children.Add(title);

            var sub = new TextBlock
            {
                Text = task.SubTitle,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            };
            mid.Children.Add(sub);

            var bar = new ProgressBar
            {
                Height = 6,
                Minimum = 0,
                Maximum = 100,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x4A, 0x90, 0xD9)),
                Background = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)),
                BorderThickness = new Thickness(0)
            };
            mid.Children.Add(bar);

            var info = new TextBlock
            {
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
                Margin = new Thickness(0, 4, 0, 0)
            };
            mid.Children.Add(info);

            Grid.SetColumn(mid, 1);
            grid.Children.Add(mid);

            // 右侧：完成后[打开] + [移除]
            var actions = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Orientation = Orientation.Horizontal
            };

            FrameworkElement? openBtn = null;
            if (task.Status == BclLauncher_Core.DownloadStatus.Completed && !string.IsNullOrEmpty(task.SavePath))
            {
                openBtn = MakeSmallButton(L("VerSetOpen", "打开"), () => OpenPath(task.SavePath));
                actions.Children.Add(openBtn);
            }

            actions.Children.Add(MakeSmallButton(L("DmRemove", "移除"), () =>
            {
                BclLauncher_Core.DownloadCenter.Remove(task);
            }));

            Grid.SetColumn(actions, 2);
            grid.Children.Add(actions);

            root.Child = grid;

            var row = new Row { Task = task, Bar = bar, Info = info, OpenButton = openBtn, Root = root };
            UpdateRow(row);
            return row;
        }

        private Button MakeSmallButton(string text, Action onClick)
        {
            var btn = new Button
            {
                Content = text,
                Margin = new Thickness(6, 0, 0, 0),
                Background = Brushes.White,
                Foreground = new SolidColorBrush(Color.FromRgb(0x19, 0x76, 0xD2)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 12,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private void OpenPath(string path)
        {
            try
            {
                if (File.Exists(path))
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
                else if (Directory.Exists(path))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
            }
            catch { }
        }

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        private async Task LoadIconAsync(string url, Image target)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return;
                if (_iconCache.TryGetValue(url, out var cached))
                {
                    target.Source = cached;
                    return;
                }
                byte[] bytes = await _http.GetByteArrayAsync(url);
                if (bytes.Length == 0) return;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                _iconCache[url] = bmp;
                target.Source = bmp;
            }
            catch { }
        }


        /// <summary>刷新行显示：进度/速度/状态（完成后出现"打开"按钮）。</summary>
        private void RefreshRows()
        {
            try
            {
                foreach (var row in _rows.ToArray())
                {
                    if (row.Task == null) continue;
                    if (!BclLauncher_Core.DownloadCenter.Tasks.Contains(row.Task))
                    {
                        TaskListPanel.Children.Remove(row.Root);
                        _rows.Remove(row);
                        continue;
                    }
                    UpdateRow(row);
                }
            }
            catch { }
        }

        private void UpdateRow(Row row)
        {
            var t = row.Task!;
            if (t.Status == BclLauncher_Core.DownloadStatus.Completed || t.Status == BclLauncher_Core.DownloadStatus.Failed)
                row.Bar.Value = t.Percent >= 100 ? 100 : Math.Max(row.Bar.Value, t.Percent);
            else
                row.Bar.Value = t.Percent;

            string statusText = t.Status switch
            {
                BclLauncher_Core.DownloadStatus.Waiting => L("DmWaiting", "排队中"),
                BclLauncher_Core.DownloadStatus.Running => "",
                BclLauncher_Core.DownloadStatus.Completed => L("DmDone", "已完成"),
                BclLauncher_Core.DownloadStatus.Failed => $"{L("DmFailed", "失败")}：{t.Error}",
                _ => ""
            };

            string parts = t.Status == BclLauncher_Core.DownloadStatus.Completed
                ? L("DmDone", "已完成")
                : $"{t.ProgressText}  {t.SpeedText}".Trim();

            if (!string.IsNullOrEmpty(statusText) && t.Status == BclLauncher_Core.DownloadStatus.Failed)
                parts = statusText;
            else if (t.Status == BclLauncher_Core.DownloadStatus.Waiting)
                parts = statusText;

            row.Info.Text = parts;
            row.Info.Foreground = t.Status == BclLauncher_Core.DownloadStatus.Failed
                ? new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26))
                : new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));

            // 完成后补"打开"按钮（构建时还没有）
            if (t.Status == BclLauncher_Core.DownloadStatus.Completed && row.OpenButton == null
                && !string.IsNullOrEmpty(t.SavePath))
            {
                // 触发重建该行（简单起见整表重建，仅在状态跳变时发生一次）
                Dispatcher.Invoke(BuildList);
            }
        }

        private void BtnClearFinished_Click(object sender, RoutedEventArgs e)
        {
            var tasks = BclLauncher_Core.DownloadCenter.Tasks
                .Where(t => t.Status == BclLauncher_Core.DownloadStatus.Completed || t.Status == BclLauncher_Core.DownloadStatus.Failed)
                .ToList();
            foreach (var t in tasks)
                BclLauncher_Core.DownloadCenter.Remove(t);
            BuildList();
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (NavigationService?.CanGoBack == true)
                    NavigationService.GoBack();
                else
                    NavigationService?.Navigate(new DownloadPage());
            }
            catch { }
        }
    }
}
