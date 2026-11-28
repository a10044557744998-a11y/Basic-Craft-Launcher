using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace BclLauncher_Core
{
    /// <summary>
    /// 全局日志收集器：任何地方调用 BclLogger.Log("...") 都能被终端页面读到。
    /// 缓冲区存原始中文，输出时按当前语言翻译。
    /// </summary>
    public static class BclLogger
    {
        private static readonly ConcurrentQueue<string> _buffer = new();
        private const int MaxLines = 2000;

        public static event Action<string>? LogAdded;

        /// <summary>语言切换后触发，UI 应重新调用 GetAll() 刷新历史日志。</summary>
        public static event Action? LogRefreshed;

        static BclLogger()
        {
            try
            {
                LanguageManager.Changed += () =>
                {
                    try { LogRefreshed?.Invoke(); } catch { }
                };
            }
            catch { }
        }

        public static void Log(string message)
        {
            // 缓冲区保存原始中文
            string raw = $"[{DateTime.Now:HH:mm:ss}] {message}";
            _buffer.Enqueue(raw);
            while (_buffer.Count > MaxLines)
                _buffer.TryDequeue(out _);

            // ★ 同时落盘：BclLogger 只在内存时，页面创建失败这类被 catch 吞掉的
            //   异常（如预热页面失败/切换页面失败）事后根本查不到，加文件镜像便于定位。
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher");
                Directory.CreateDirectory(dir);
                // ★ 落盘也跟随当前语言：英文模式下 bcl.log 里不再全中文
                //   （原来写的是 message 原文，切英文后日志文件仍是中文）。
                File.AppendAllText(Path.Combine(dir, "bcl.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {LogTranslator.Translate(message)}\r\n", System.Text.Encoding.UTF8);
            }
            catch { }

            // 推送时翻译
            string display = LogTranslator.TranslateLine(raw);
            try { LogAdded?.Invoke(display); } catch { }
        }

        public static void Info(string msg) => Log("[INFO] " + msg);

        public static void Warn(string msg) => Log("[WARN] " + msg);

        public static void Error(string msg) => Log("[ERROR] " + msg);

        public static string GetAll()
        {
            var sb = new StringBuilder();
            foreach (var line in _buffer)
                sb.AppendLine(LogTranslator.TranslateLine(line));
            return sb.ToString();
        }

        public static void Clear()
        {
            while (_buffer.TryDequeue(out _)) { }
        }
    }
}