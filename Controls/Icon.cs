using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BCL.Controls
{
    /// <summary>
    /// 图标控件：按名称显示 Font Awesome 图标（几何资源见 <see cref="BCL.Icons"/>）。
    ///
    /// <code>
    /// &lt;ctrl:Icon Kind="house" Size="16" /&gt;
    /// </code>
    ///
    /// 颜色：显式设置 <see cref="IconBrush"/> 优先；否则取 WPF 继承下来的
    /// <see cref="TextElement.ForegroundProperty"/>（导航项选中/hover 换色时图标同步换色）。
    /// </summary>
    public class Icon : FrameworkElement
    {
        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
            nameof(Kind), typeof(string), typeof(Icon),
            new PropertyMetadata(null, OnVisualChanged));

        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
            nameof(Size), typeof(double), typeof(Icon),
            new PropertyMetadata(16.0, OnVisualChanged));

        public static readonly DependencyProperty IconBrushProperty = DependencyProperty.Register(
            nameof(IconBrush), typeof(Brush), typeof(Icon),
            new PropertyMetadata(null, OnVisualChanged));

        /// <summary>图标名（如 "house"、"download"、"cube"），大小写不敏感。</summary>
        public string? Kind
        {
            get => (string?)GetValue(KindProperty);
            set => SetValue(KindProperty, value);
        }

        /// <summary>图标边长（像素）。</summary>
        public double Size
        {
            get => (double)GetValue(SizeProperty);
            set => SetValue(SizeProperty, value);
        }

        /// <summary>图标颜色；null = 继承环境 Foreground。</summary>
        public Brush? IconBrush
        {
            get => (Brush?)GetValue(IconBrushProperty);
            set => SetValue(IconBrushProperty, value);
        }

        static Icon()
        {
            // 图标不吃鼠标，避免挡住下层按钮/列表项
            IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon),
                new FrameworkPropertyMetadata(false));
        }

        public Icon()
        {
            Loaded += (_, _) => UpdateSize();
        }

        private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var icon = (Icon)d;
            if (e.Property == SizeProperty) icon.UpdateSize();
            icon.InvalidateVisual();
        }

        private void UpdateSize()
        {
            var v = Size;
            if (double.IsNaN(v) || v <= 0) v = 16;
            Width = v;
            Height = v;
            InvalidateMeasure();
        }

        /// <summary>继承属性（Foreground）变化 → 重画。</summary>
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == TextElement.ForegroundProperty)
                InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var g = Icons.Get(Kind);
            if (g == null) return;

            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            var brush = ResolveBrush();
            if (brush == null) return;

            var bounds = g.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            // 几何原始坐标约 0..512，各图标的 bounds 宽高比差异很大
            // （Play 416x448、Terminal 512x384、Download 更扁）。
            // 用 Math.Min 同时受宽高约束，保证几何完整落在框内、不溢出也不裁切，
            // 再居中放置 —— 这是唯一对所有 Kind 都成立的做法。
            double scale = Math.Min(w / bounds.Width, h / bounds.Height);
            double ox = (w - bounds.Width * scale) / 2 - bounds.X * scale;
            double oy = (h - bounds.Height * scale) / 2 - bounds.Y * scale;

            var scaled = g.Clone();
            scaled.Transform = new MatrixTransform(scale, 0, 0, scale, ox, oy);
            if (scaled.CanFreeze) scaled.Freeze();

            dc.DrawGeometry(brush, null, scaled);
        }

        private Brush? ResolveBrush()
        {
            if (ReadLocalValue(IconBrushProperty) != DependencyProperty.UnsetValue)
                return IconBrush;

            // TextElement.Foreground 是附加的可继承属性（Control.Foreground 的同一属性），
            // 直接读自身即可拿到祖先生效值——包括 Style/Trigger 设置的值。
            if (GetValue(TextElement.ForegroundProperty) is Brush b && b != null)
                return b;

            return NeutralBrush;
        }

        private static readonly Brush NeutralBrush = MakeNeutral();

        private static Brush MakeNeutral()
        {
            var b = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
            b.Freeze();
            return b;
        }
    }
}
