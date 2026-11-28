using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace BCL.Controls
{
    public partial class LoadingOverlay : UserControl
    {
        private Storyboard? _pickaxeStory;
        private Storyboard? _blockStory;
        private Storyboard? _sparkStory;
        private Storyboard? _dotStory;

        public LoadingOverlay()
        {
            InitializeComponent();
        }

        public void Show(string text = null, double progress = 0)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => Show(text, progress));
                return;
            }

            Visibility = Visibility.Visible;
            IsHitTestVisible = true;

            if (LoadingText != null)
            {
                LoadingText.Text = string.IsNullOrEmpty(text)
                    ? (Application.Current?.TryFindResource("CommonLoading") as string ?? "Loading")
                    : text;
            }
            SetProgress(progress);

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fade);

            StartAnimations();
        }

        public void Hide()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(Hide);
                return;
            }

            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fade.Completed += (s, e) =>
            {
                Visibility = Visibility.Collapsed;
                StopAnimations();
            };
            BeginAnimation(OpacityProperty, fade);
        }

        public void SetProgress(double percent)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetProgress(percent));
                return;
            }
            if (ProgressFill == null) return;

            percent = Math.Clamp(percent, 0, 100);
            const double totalWidth = 220.0;
            ProgressFill.Width = totalWidth * percent / 100.0;
        }

        public void SetText(string text)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => SetText(text));
                return;
            }
            if (LoadingText != null) LoadingText.Text = text;
        }

        private void StartAnimations()
        {
            if (_pickaxeStory == null && TryFindResource("PickaxeSwing") is Storyboard s1)
            {
                _pickaxeStory = s1;
                _pickaxeStory.Begin(this, true);
            }
            if (_blockStory == null && TryFindResource("BlockPulse") is Storyboard s2)
            {
                _blockStory = s2;
                _blockStory.Begin(this, true);
            }
            if (_sparkStory == null && TryFindResource("SparkFlash") is Storyboard s3)
            {
                _sparkStory = s3;
                _sparkStory.Begin(this, true);
            }
            if (_dotStory == null && TryFindResource("DotBounce") is Storyboard s4)
            {
                _dotStory = s4;
                _dotStory.Begin(this, true);
            }
        }

        private void StopAnimations()
        {
            try { _pickaxeStory?.Stop(this); } catch { }
            try { _blockStory?.Stop(this); } catch { }
            try { _sparkStory?.Stop(this); } catch { }
            try { _dotStory?.Stop(this); } catch { }

            _pickaxeStory = null;
            _blockStory = null;
            _sparkStory = null;
            _dotStory = null;
        }
    }
}