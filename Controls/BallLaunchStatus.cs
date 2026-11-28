using System;

namespace BCL.Controls
{
    /// <summary>
    /// 「悬浮球静默启动」的状态桥。
    ///
    /// 背景：用户要求从悬浮球点「启动游戏」时**永远不把启动器主窗口拉到前台**。
    /// 但启动流程（HomePage.Button_Click）的状态反馈原本全写在主窗口的 LoadingLayer 上，
    /// 窗口不显示就等于没有任何反馈 —— 所以把进度抄一份出来，由悬浮球自己显示。
    ///
    /// 用法约定：
    ///   悬浮球发起启动 → <see cref="Begin"/>（之后 Update 才有效）
    ///   HomePage 全程  → <see cref="Update"/>（非静默启动时调用是 no-op）
    ///   HomePage finally→ <see cref="End"/>
    ///
    /// 线程：所有方法都应在 UI 线程调用（HomePage 的调用点已包在 Dispatcher 里）。
    /// </summary>
    internal static class BallLaunchStatus
    {
        /// <summary>是否处于静默启动中。false 时其余方法全部 no-op —— 从主窗口正常启动不会打扰悬浮球。</summary>
        internal static bool Active { get; private set; }

        /// <summary>当前阶段文本（最近一次非空值）。</summary>
        internal static string Text { get; private set; } = "";

        /// <summary>当前进度 0–100。</summary>
        internal static int Percent { get; private set; }

        /// <summary>状态变化通知（UI 线程）。悬浮球订阅它刷新球面。</summary>
        internal static event Action? Changed;

        /// <summary>悬浮球点「启动游戏」时调用，开启静默启动。</summary>
        internal static void Begin(string text)
        {
            Active = true;
            Text = text;
            Percent = 0;
            Changed?.Invoke();
        }

        /// <summary>
        /// 上报进度。<paramref name="text"/> 为 null 表示文案不变，
        /// <paramref name="percent"/> 为 null 表示进度不变。
        /// </summary>
        internal static void Update(string? text, int? percent)
        {
            if (!Active) return;   // 主窗口正常启动，不关悬浮球的事

            if (!string.IsNullOrEmpty(text)) Text = text!;
            if (percent is >= 0 and <= 100) Percent = percent.Value;

            Changed?.Invoke();
        }

        /// <summary>结束静默启动（无论成败），悬浮球恢复正常。非静默启动时调用是 no-op。</summary>
        internal static void End()
        {
            if (!Active) return;
            Active = false;
            Text = "";
            Percent = 0;
            Changed?.Invoke();
        }
    }
}
