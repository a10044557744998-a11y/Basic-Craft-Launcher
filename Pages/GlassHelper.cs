using System.Windows;

namespace BCL.Page
{
    /// <summary>给任意 Border 打标记，让 SettingsPage 的毛玻璃逻辑覆盖它。</summary>
    public static class GlassHelper
    {
        public static readonly DependencyProperty UseGlassProperty =
            DependencyProperty.RegisterAttached(
                "UseGlass",
                typeof(bool),
                typeof(GlassHelper),
                new PropertyMetadata(false));

        public static void SetUseGlass(DependencyObject element, bool value)
            => element.SetValue(UseGlassProperty, value);

        public static bool GetUseGlass(DependencyObject element)
            => (bool)element.GetValue(UseGlassProperty);
    }
}