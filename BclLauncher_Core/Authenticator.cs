using System.IO;

namespace BclLauncher_Core;

/// <summary>登录结果。</summary>
public sealed class AuthResult
{
    public bool Success { get; set; }
    public string Error { get; set; }
    /// <summary>微软账户登录后的 access token（交给启动参数用）。</summary>
    public string AccessToken { get; set; }
    public string Uuid { get; set; }
    public LauncherAccount Account { get; set; }

    internal static AuthResult Ok(string accessToken, string uuid, LauncherAccount acc) =>
        new() { Success = true, AccessToken = accessToken, Uuid = uuid, Account = acc };

    internal static AuthResult Fail(string error) => new() { Success = false, Error = error };
}

/// <summary>
/// 账户登录。
/// - offline：纯本地构造，不联网
/// - microsoft：MSA device code → Xbox → Minecraft（自研协议，见 MicrosoftAuth）
/// - nide8 / yggdrasil：自研协议（见 UnifiedPassAuth / YggdrasilAuth）
/// ★ 全流程不依赖任何第三方 NuGet 登录库。
/// </summary>
public static class Authenticator
{
    // MSA device code client_id：优先用用户配置的（审批通过后的自有 Azure 应用 ID，
    // bcl_config.json → MsaClientId），未配置时回退内置默认公共客户端
    private static string MsaClientId => BclLauncher_Core.AppConfig.EffectiveMsaClientId;

    public static async Task<AuthResult> LoginAsync(LauncherAccount account, string accountFilePath = null,
        IProgress<string> progress = null)
    {
        if (account == null)
            return AuthResult.Fail("请先创建/选择一个账户！");

        switch ((account.Type ?? "offline").ToLowerInvariant())
        {
            case "offline":
                return AuthResult.Ok(account.AccessToken ?? "0", account.UUID ?? Guid.NewGuid().ToString("N"), account);

            case "microsoft":
                return await LoginMicrosoftAsync(account, accountFilePath, progress);

            case "nide8":
                return await LoginNide8Async(account, accountFilePath, progress);

            case "yggdrasil":
                return await LoginYggdrasilAsync(account, accountFilePath, progress);

            default:
                return AuthResult.Fail("未知的账户类型。");
        }
    }

    // =====================================================
    // ============ Microsoft：device code 自研 ============
    // =====================================================
    private static async Task<AuthResult> LoginMicrosoftAsync(
        LauncherAccount account, string accountFilePath, IProgress<string> progress)
    {
        // 账户里已有 Minecraft 令牌：直接回填（过期后走 device code 重新登录）
        if (!string.IsNullOrEmpty(account.AccessToken))
            return AuthResult.Ok(account.AccessToken, account.UUID, account);

        try
        {
            // 1. 申请 device code
            progress?.Report("正在获取设备码...");
            var dc = await MicrosoftAuth.RetrieveDeviceCodeAsync(MsaClientId);

            progress?.Report($"{L("AuthVisit", "请访问")} {dc.VerificationUri}  " +
                             $"{L("AuthUserCode", "用户码")}: {dc.UserCode}");

            // 打开验证页（不阻塞登录流程，由调用方展示用户码）
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dc.VerificationUri)
                {
                    UseShellExecute = true
                });
            }
            catch { /* 用户可手动访问，忽略打开失败 */ }

            // 2. 轮询 token（5s 一次，15 分钟过期）
            var deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, dc.ExpiresIn));
            int interval = Math.Max(3, dc.Interval);

            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval));

                var tk = await MicrosoftAuth.PollTokenOnceAsync(dc);
                if (tk == null) continue;

                if (!string.IsNullOrEmpty(tk.Error))
                {
                    if (tk.Error is "authorization_pending") continue;
                    if (tk.Error is "slow_down") { interval += 5; continue; }
                    return AuthResult.Fail($"微软登录：{tk.ErrorDescription ?? tk.Error}");
                }

                if (string.IsNullOrEmpty(tk.AccessToken))
                    continue;

                // 3. 走完 Xbox → Minecraft，拿到真正的 Minecraft 令牌与档案
                var profile = await MicrosoftAuth.CompleteMinecraftAuthAsync(tk,
                    s => progress?.Report(s));

                account.Name = profile.Name;
                account.UUID = profile.Uuid;
                account.AccessToken = profile.AccessToken;
                account.RefreshToken = profile.RefreshToken;
                account.ClientToken = profile.ClientToken;
                if (!string.IsNullOrEmpty(profile.Email)) account.Email = profile.Email;
                // ★ 皮肤地址存到 SkinUrl，由 AvatarHelper 下载整张皮肤后裁出头部当头像。
                //   旧代码把整张皮肤 URL 塞进 AvatarUrl → 界面直接当头像显示（一张扁平的皮肤图）。
                if (!string.IsNullOrEmpty(profile.SkinUrl))
                {
                    account.SkinUrl = profile.SkinUrl;
                    account.AvatarUrl = "";
                }

                Persist(account, accountFilePath);
                return AuthResult.Ok(profile.AccessToken, profile.Uuid, account);
            }

            return AuthResult.Fail("微软登录超时");
        }
        catch (Exception ex)
        {
            return AuthResult.Fail($"微软登录异常：{ex.Message}");
        }
    }

    // =====================================================
    // ================ Nide8（统一通行证） ================
    // =====================================================
    private static async Task<AuthResult> LoginNide8Async(
        LauncherAccount account, string accountFilePath, IProgress<string> progress)
    {
        try
        {
            progress?.Report("正在登录统一通行证...");
            var task = UnifiedPassAuth.LoginAsync(account.Name, account.Password, account.UserServerId);
            var done = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30)));
            if (done != task) return AuthResult.Fail("统一通行证登录超时。");

            var profile = await task;
            account.AccessToken = profile.AccessToken;
            account.UUID = profile.Uuid;
            if (string.IsNullOrEmpty(account.Name)) account.Name = profile.Name;

            Persist(account, accountFilePath);
            return AuthResult.Ok(profile.AccessToken, profile.Uuid, account);
        }
        catch (Exception ex)
        {
            return AuthResult.Fail($"登录失败：{ex.Message}");
        }
    }

    // =====================================================
    // ================== Yggdrasil（外置） =================
    // =====================================================
    private static async Task<AuthResult> LoginYggdrasilAsync(
        LauncherAccount account, string accountFilePath, IProgress<string> progress)
    {
        try
        {
            progress?.Report("正在登录外置账户...");
            var task = YggdrasilAuth.LoginAsync(account.AuthUrl, account.Name, account.Password);
            var done = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(30)));
            if (done != task) return AuthResult.Fail("外置登录超时。");

            var profile = await task;
            account.AccessToken = profile.AccessToken;
            account.UUID = profile.Uuid;
            if (string.IsNullOrEmpty(account.Name)) account.Name = profile.Name;

            Persist(account, accountFilePath);
            return AuthResult.Ok(profile.AccessToken, profile.Uuid, account);
        }
        catch (Exception ex)
        {
            return AuthResult.Fail($"登录失败：{ex.Message}");
        }
    }

    private static void Persist(LauncherAccount account, string accountFilePath)
    {
        try
        {
            if (string.IsNullOrEmpty(accountFilePath) || !File.Exists(accountFilePath)) return;
            var list = AccountFileStore.Load(accountFilePath);
            var hit = list.FirstOrDefault(a => a.UUID == account.UUID);
            if (hit == null) return;

            hit.AccessToken = account.AccessToken;
            hit.RefreshToken = account.RefreshToken;
            hit.UUID = account.UUID;
            AccountFileStore.Save(accountFilePath, list);
        }
        catch { }
    }

    private static string L(string key, string fallback)
        => System.Windows.Application.Current?.TryFindResource(key) as string ?? fallback;
}
