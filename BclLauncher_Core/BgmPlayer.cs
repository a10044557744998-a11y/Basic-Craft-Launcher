using System.IO;
using System.Windows.Media;

namespace BclLauncher_Core
{
    /// <summary>
    /// 启动器内部背景音乐播放器。
    /// 音量通过 MediaPlayer.Volume 控制，仅影响本程序，不影响系统音量。
    /// </summary>
    public static class BgmPlayer
    {
        private static readonly MediaPlayer _player = new();
        private static bool _opened;
        private static bool _shouldPlay;

        public static string MusicPath { get; private set; } = "";
        public static double Volume { get; private set; } = 0.5;
        public static bool Enabled { get; private set; }

        static BgmPlayer()
        {
            _player.MediaEnded += OnMediaEnded;
            _player.MediaOpened += OnMediaOpened;
            _player.MediaFailed += OnMediaFailed;
        }

        private static void OnMediaEnded(object? s, EventArgs e)
        {
            if (!Enabled || string.IsNullOrEmpty(MusicPath)) return;
            try
            {
                _player.Position = TimeSpan.Zero;
                _player.Play();
            }
            catch { }
        }

        private static void OnMediaOpened(object? s, EventArgs e)
        {
            _opened = true;
            if (_shouldPlay && Enabled)
            {
                try { _player.Play(); } catch { }
            }
        }

        private static void OnMediaFailed(object? s, ExceptionEventArgs e)
        {
            BclLogger.Warn($"BGM：播放失败 {e.ErrorException?.Message}");
            _opened = false;
        }

        public static void SetMusic(string path)
        {
            try
            {
                path ??= "";

                if (MusicPath == path && _opened) return;

                _player.Stop();
                _player.Close();
                _opened = false;
                _shouldPlay = false;

                MusicPath = path;

                if (string.IsNullOrEmpty(MusicPath) || !File.Exists(MusicPath))
                    return;

                _player.Open(new Uri(MusicPath, UriKind.Absolute));
                _player.Volume = Volume;
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"BGM：加载失败 {ex.Message}");
            }
        }

        public static void Play()
        {
            if (string.IsNullOrEmpty(MusicPath) || !File.Exists(MusicPath)) return;

            _shouldPlay = true;
            try
            {
                if (_opened) _player.Play();
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"BGM：播放失败 {ex.Message}");
            }
        }

        public static void Pause()
        {
            try { _player.Pause(); } catch { }
        }

        public static void Stop()
        {
            _shouldPlay = false;
            try { _player.Stop(); } catch { }
        }

        public static void SetVolume(double v)
        {
            Volume = Math.Clamp(v, 0.0, 1.0);
            try { _player.Volume = Volume; } catch { }
        }

        public static void SetEnabled(bool enabled)
        {
            Enabled = enabled;
            if (enabled) Play();
            else Stop();
        }

    }

    public class BgmConfig
    {
        public string Path { get; set; } = "";
        public double Volume { get; set; } = 0.5;
        public bool Enabled { get; set; } = true;
    }
}