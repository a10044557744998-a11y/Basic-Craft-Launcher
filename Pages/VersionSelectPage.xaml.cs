using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace BCL.Page;

public partial class VersionSelectPage : System.Windows.Controls.Page
{
    private static readonly string VersionConfigPath =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lastversion.txt");

    private bool _initializing;

    /// <summary>当前侧边栏选中的游戏文件夹（.minecraft 根目录）。</summary>
    private string _currentMcDir = "";

    public VersionSelectPage()
    {
        InitializeComponent();
        Loaded += (s, e) =>
        {
            PlayEnterAnimation();
        };
        LoadFolders();
        LoadVersions();
    }

    private static string L(string key, string fallback)
        => Application.Current?.TryFindResource(key) as string ?? fallback;

    private void PlayEnterAnimation()
    {
        if (RootGrid == null) return;

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        var dur = TimeSpan.FromMilliseconds(340);

        var sx = new DoubleAnimation(0.9, 1, dur) { EasingFunction = ease };
        var sy = new DoubleAnimation(0.9, 1, dur) { EasingFunction = ease };
        var op = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        RootGrid.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        RootGrid.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        RootGrid.BeginAnimation(OpacityProperty, op);
    }

    // ───────────────────────── 侧边栏：游戏文件夹 ─────────────────────────

    /// <summary>把侧边栏重建为配置里的全部 .minecraft 目录，并选中当前那个。</summary>
    private void LoadFolders()
    {
        _initializing = true;
        try
        {
            FolderList.Items.Clear();

            var folders = BclLauncher_Core.GameFolderStore.EnsureDefaults();
            var selected = BclLauncher_Core.GameFolderStore.Selected;
            if (string.IsNullOrWhiteSpace(selected) ||
                !folders.Any(f => string.Equals(f, selected, StringComparison.OrdinalIgnoreCase)))
            {
                selected = folders.FirstOrDefault() ?? "";
            }
            _currentMcDir = selected;

            ListBoxItem? toSelect = null;
            foreach (var folder in folders)
            {
                var xBtn = BuildRemoveButton(folder);
                var item = new ListBoxItem
                {
                    Tag = folder,
                    Style = (Style)FindResource("SideItem"),
                    ToolTip = folder,
                    Content = BuildFolderContent(folder, xBtn)
                };
                AttachFolderX(item, xBtn, folder);
                FolderList.Items.Add(item);
                if (string.Equals(folder, selected, StringComparison.OrdinalIgnoreCase))
                    toSelect = item;
            }

            if (toSelect != null) FolderList.SelectedItem = toSelect;
        }
        catch (Exception ex)
        {
            BCL.Controls.AppDialog.Show("加载游戏文件夹失败：" + ex.Message);
        }
        finally
        {
            _initializing = false;
        }
    }

    /// <summary>
    /// 侧边栏条目内容：文件夹图标 + 名称（过长省略，完整路径在 ToolTip）+ 行尾红叉。
    /// 红叉放在最右（* 列吃掉名字与叉之间的空隙），不是紧贴名字后面。
    /// </summary>
    private static Grid BuildFolderContent(string path, Button xBtn)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new BCL.Controls.Icon
        {
            Kind = "folder",
            Size = 15,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(icon, 0);

        var text = new TextBlock
        {
            Text = FolderDisplayName(path),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(text, 1);

        Grid.SetColumn(xBtn, 2);

        grid.Children.Add(icon);
        grid.Children.Add(text);
        grid.Children.Add(xBtn);
        return grid;
    }

    /// <summary>行尾红色小叉：从侧边栏列表移除该文件夹（只动列表，不删磁盘目录）。</summary>
    private Button BuildRemoveButton(string folder)
    {
        var btn = new Button
        {
            Tag = folder,
            Width = 18,
            Height = 18,
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = L("VerSetFolderRemove", "从列表移除")
        };

        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Xb";   // 模板里给子元素登记名字必须走 FEF.Name，Setter 的 TargetName 才找得到
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);

        var stack = new FrameworkElementFactory(typeof(Grid));
        var icon = new FrameworkElementFactory(typeof(BCL.Controls.Icon));
        icon.SetValue(BCL.Controls.Icon.KindProperty, "xmark");
        icon.SetValue(BCL.Controls.Icon.SizeProperty, 9.0);
        icon.SetValue(BCL.Controls.Icon.IconBrushProperty, Hex("#E5484D"));
        icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        stack.AppendChild(icon);
        border.AppendChild(stack);

        var tpl = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, Hex("#FDECEC"), "Xb"));
        tpl.Triggers.Add(over);

        btn.Template = tpl;
        return btn;
    }

    /// <summary>
    /// 点行尾红叉时直接执行移除，并吞掉这次按下 —— 否则 ListBoxItem 会先把自己选中，
    /// 侧边栏跟着跳文件夹、右侧版本列表跟着重扫一遍。
    /// </summary>
    private void AttachFolderX(ListBoxItem item, Button xBtn, string folder)
    {
        item.PreviewMouseLeftButtonDown += (s, e) =>
        {
            if (!IsInside(e.OriginalSource as DependencyObject, xBtn)) return;
            e.Handled = true;
            RemoveFolder(folder);
        };
    }

    private static bool IsInside(DependencyObject? node, DependencyObject target)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, target)) return true;
            node = ParentOf(node);
        }
        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject d)
    {
        try
        {
            if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
                return VisualTreeHelper.GetParent(d);
            return LogicalTreeHelper.GetParent(d);
        }
        catch
        {
            return null;
        }
    }

    private static Brush Hex(string hex)
    {
        try
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        catch
        {
            return Brushes.Gray;
        }
    }

    /// <summary>
    /// 侧边栏只显示 176 宽，所以名字取短：`H:\BCL\.minecraft` → `BCL`；
    /// 目录本身不叫 .minecraft 时就用它自己的名字。
    /// </summary>
    private static string FolderDisplayName(string path)
    {
        try
        {
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            var parent = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? "");
            if (string.Equals(name, ".minecraft", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(parent))
                return parent;
            return name;
        }
        catch
        {
            return path;
        }
    }

    /// <summary>把某个游戏文件夹从侧边栏列表里移除（磁盘目录原样保留）。</summary>
    private void RemoveFolder(string folder)
    {
        var folders = BclLauncher_Core.GameFolderStore.EnsureDefaults();
        if (folders.Count <= 1)
        {
            BCL.Controls.AppDialog.Show(
                L("VerSetFolderAtLeastOne", "侧边栏至少要保留一个游戏文件夹。"),
                L("VerSetFolderTitle", ".minecraft 文件夹"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirm = BCL.Controls.AppDialog.Show(
            string.Format(L("VerSetFolderRemoveConfirm",
                "从侧边栏移除「{0}」吗？\n\n只从列表移除，不会删除磁盘上的文件夹。"),
                FolderDisplayName(folder)),
            L("VerSetFolderTitle", ".minecraft 文件夹"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        BclLauncher_Core.GameFolderStore.Remove(folder);
        BclLauncher_Core.BclLogger.Log("选择版本：从侧边栏移除游戏文件夹 " + folder);
        LoadFolders();
        LoadVersions();
    }

    private void FolderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        if (FolderList.SelectedItem is not ListBoxItem li || li.Tag is not string folder) return;

        _currentMcDir = folder;
        BclLauncher_Core.GameFolderStore.Select(folder);
        BclLauncher_Core.BclLogger.Log("选择版本：切换到游戏文件夹 " + folder);
        LoadVersions();
    }

    private void BtnAddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L("VerSetFolderPickerTitle", "选择 .minecraft 文件夹"),
            Multiselect = false
        };

        bool ok;
        try { ok = dlg.ShowDialog(Window.GetWindow(this)) == true; }
        catch (Exception ex)
        {
            BCL.Controls.AppDialog.Show("打开文件夹选择框失败：" + ex.Message);
            return;
        }
        if (!ok) return;

        var folder = NormalizeFolder(dlg.FolderName);
        var isNew = BclLauncher_Core.GameFolderStore.Add(folder);
        BclLauncher_Core.BclLogger.Log((isNew ? "选择版本：添加游戏文件夹 " : "选择版本：切换到已有游戏文件夹 ") + folder);

        LoadFolders();
        LoadVersions();

        if (!Directory.Exists(Path.Combine(folder, "versions")))
        {
            BCL.Controls.AppDialog.Show(
                L("VerSetFolderNoVersions", "这个文件夹里还没有 versions 目录，下载或安装版本后才会出现在列表里。"),
                L("VerSetFolderTitle", ".minecraft 文件夹"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    /// <summary>
    /// 用户选的可能不是 .minecraft 本身而是它的父目录（例如选了 `H:\BCL`）：
    /// 那种情况下如果 `子\.minecraft` 存在就自动深入一层。
    /// </summary>
    private static string NormalizeFolder(string raw)
    {
        try
        {
            var full = Path.GetFullPath(raw);
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            if (!string.Equals(name, ".minecraft", StringComparison.OrdinalIgnoreCase))
            {
                var sub = Path.Combine(trimmed, ".minecraft");
                if (Directory.Exists(sub)) return sub;
            }
            return trimmed;
        }
        catch
        {
            return raw;
        }
    }

    // ───────────────────────── 右列：版本列表 ─────────────────────────

    private void LoadVersions()
    {
        _initializing = true;
        VersionListBox.Items.Clear();
        EmptyTip.Visibility = Visibility.Collapsed;

        try
        {
            if (string.IsNullOrWhiteSpace(_currentMcDir))
                _currentMcDir = BclLauncher_Core.GameDirs.ResolveMcDir();

            // ★ 版本来源跟随侧边栏当前选中的游戏文件夹
            var versionsDir = Path.Combine(_currentMcDir, "versions");

            if (!Directory.Exists(versionsDir))
            {
                EmptyTip.Visibility = Visibility.Visible;
                return;
            }

            var dirs = Directory.GetDirectories(versionsDir);
            if (dirs.Length == 0)
            {
                EmptyTip.Visibility = Visibility.Visible;
                return;
            }

            foreach (var dir in dirs)
            {
                var name = Path.GetFileName(dir);

                // ★ 用户在「版本设置」里取过名字就显示自定义名，Tag 仍存文件夹名
                // ★ 按版本 ID 分类显示图标（正式版=草方块 / 预览版=命令方块 / 远古版=圆石 / 愚人节版=金块）
                var displayName = VersionMetaStore.GetDisplayName(name);
                var category = McVersionClassifier.ClassifyById(name);
                var iconUri = "pack://application:,,,/" + McVersionClassifier.GetCategoryIcon(category);
                VersionListBox.Items.Add(new ListBoxItem
                {
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new Image
                            {
                                Source = new BitmapImage(new Uri(iconUri)),
                                Width = 22,
                                Height = 22,
                                Margin = new Thickness(0, 0, 10, 0)
                            },
                            new TextBlock
                            {
                                Text = displayName,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        }
                    },
                    Tag = name
                });
            }

            var current = GetLastVersion();
            if (!string.IsNullOrEmpty(current))
            {
                foreach (var item in VersionListBox.Items)
                {
                    if (item is ListBoxItem li &&
                        string.Equals(li.Tag as string, current, StringComparison.OrdinalIgnoreCase))
                    {
                        VersionListBox.SelectedItem = li;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            BCL.Controls.AppDialog.Show("加载版本列表失败：" + ex.Message);
        }
        finally
        {
            _initializing = false;
        }
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (NavigationService?.CanGoBack == true)
            NavigationService.GoBack();
        else
            NavigationService?.Navigate(new HomePage());
    }

    private void VersionListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;

        if (VersionListBox.SelectedItem is string version)
        {
            SaveLastVersion(version);

            if (NavigationService?.CanGoBack == true)
                NavigationService.GoBack();
            else
                NavigationService?.Navigate(new HomePage());
        }
        else if (VersionListBox.SelectedItem is ListBoxItem li && li.Tag is string tag)
        {
            SaveLastVersion(tag);

            if (NavigationService?.CanGoBack == true)
                NavigationService.GoBack();
            else
                NavigationService?.Navigate(new HomePage());
        }
    }

    public static string? GetLastVersion()
    {
        try
        {
            return File.Exists(VersionConfigPath)
                ? File.ReadAllText(VersionConfigPath).Trim()
                : null;
        }
        catch { return null; }
    }

    public static void SaveLastVersion(string version)
    {
        try { File.WriteAllText(VersionConfigPath, version); }
        catch { }
    }
}
