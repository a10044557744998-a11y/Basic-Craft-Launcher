using BclLauncher_Core;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;

namespace BCL.Accounts
{
    /// <summary>
    /// 账户创建流程（原 AccountManagerWindow 的 Create* 方法）。
    /// 下拉栏「新建账户」直达各自的创建对话框，不再经过账户管理窗口。
    /// </summary>
    public static class AccountCreator
    {
        private static string L(string key, string fallback = "")
        {
            try
            {
                if (Application.Current?.TryFindResource(key) is string s && !string.IsNullOrEmpty(s))
                    return s;
            }
            catch { }
            return fallback;
        }

        private static string LF(string key, string fallback, params object[] args)
        {
            string fmt = L(key, fallback);
            try { return string.Format(fmt, args); } catch { return fmt; }
        }

        // =====================================================
        // ==================== 离线账户 ========================
        // =====================================================
        public static Task CreateOfflineAsync(Window owner)
        {
            var dialog = new OfflineAccountDialog { Owner = owner };
            if (dialog.ShowDialog() == true)
            {
                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                accounts.Add(new AccountData
                {
                    Type = "offline",
                    Name = dialog.PlayerName,
                    Email = "",   // 离线账户没有后端身份，不存邮箱
                    SkinModel = dialog.SkinModel,
                    UUID = Guid.NewGuid().ToString(),
                    AvatarUrl = AccountFile.GetDefaultAvatar(dialog.SkinModel)
                });
                AccountFile.SaveToDefaultConfig(accounts);
                BclLogger.Log($"账户创建：离线账户 {dialog.PlayerName}");
            }

            return Task.CompletedTask;
        }

        // =====================================================
        // ==================== 微软账户 ========================
        // =====================================================
        public static async Task CreateMicrosoftAsync(Window owner)
        {
            try
            {
                BclLogger.Log("账户创建：开始微软登录");

                // ① 申请 device code（client_id 可在 bcl_config.json 的 MsaClientId 覆盖，
                //    用于审批通过后换上自有 Azure 应用的 ID）
                var dc = await MicrosoftAuth.RetrieveDeviceCodeAsync(BclLauncher_Core.AppConfig.EffectiveMsaClientId);

                Clipboard.SetText(dc.UserCode);
                BclLogger.Log($"账户创建：微软用户码 {dc.UserCode}");
                BCL.Controls.AppDialog.Show(owner,
                    LF("AccountMgrMsLoginMsg",
                       "请访问 {0} 并输入用户码：{1}\n（已复制到剪贴板）",
                       dc.VerificationUri, dc.UserCode),
                    L("AccountMgrMsLoginTitle", "微软登录"));

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dc.VerificationUri) { UseShellExecute = true });

                // ② 轮询 token（按服务端 interval，15 分钟过期）
                BclLogger.Log("账户创建：等待用户完成微软验证...");
                MsaToken token = null;
                var deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, dc.ExpiresIn));
                int interval = Math.Max(3, dc.Interval);
                while (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(TimeSpan.FromSeconds(interval));
                    token = await MicrosoftAuth.PollTokenOnceAsync(dc);
                    if (token == null) continue;
                    if (string.IsNullOrEmpty(token.Error)) break;
                    if (token.Error is "authorization_pending") continue;
                    if (token.Error is "slow_down") { interval += 5; continue; }
                    throw new InvalidOperationException(token.ErrorDescription ?? token.Error);
                }
                if (token == null || string.IsNullOrEmpty(token.AccessToken))
                    throw new TimeoutException("微软登录超时，请重试。");

                // ③ Xbox → XSTS → Minecraft → 玩家档案
                var account = await MicrosoftAuth.CompleteMinecraftAuthAsync(token);

                string email = string.IsNullOrEmpty(account.Email)
                    ? GetEmailFromMicrosoftAccount(token)
                    : account.Email;

                var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                accounts.Add(new AccountData
                {
                    Type = "microsoft",
                    Name = account.Name,
                    Email = email,
                    UUID = account.Uuid,
                    AccessToken = account.AccessToken,
                    RefreshToken = account.RefreshToken,
                    ClientToken = account.ClientToken,
                    SkinUrl = account.SkinUrl ?? "",
                    AvatarUrl = ""   // 头像由 AvatarHelper 从 SkinUrl 裁出头部，不再存整张皮肤地址
                });
                AccountFile.SaveToDefaultConfig(accounts);
                BclLogger.Log($"账户创建：微软账户 {account.Name} 登录成功，邮箱={email}");
            }
            catch (Exception ex)
            {
                BclLogger.Error($"账户创建：微软登录失败 {ex.Message}");

                // ★ Microsoft 侧拦截（login_with_xbox → 403 Invalid app registration）：
                //   OAuth / Xbox Live / XSTS 全部通过，卡在最后一步 —— client_id 的 Azure
                //   应用注册未获 Minecraft 登录服务授权。官方入口即错误信息里的链接：
                //   https://aka.ms/AppRegInfo（Mojang 审批流程，wiki「编写启动器」§正版验证亦有记载）。
                //   BCL 已支持在 bcl_config.json 的 MsaClientId 配置自有 client_id，
                //   审批通过后用户自行填入即可，无需改代码。
                string msg;
                if (ex.Message.Contains("Invalid app registration", StringComparison.OrdinalIgnoreCase))
                {
                    msg = LF("AccountMgrMsBlocked",
                        "微软登录暂不可用（非启动器故障）\n\n" +
                        "登录链路（OAuth → Xbox Live → XSTS）本身正常，卡在最后一步：" +
                        "403 Invalid app registration —— 当前 client_id 的 Azure 应用注册未获 Minecraft 登录服务授权。\n\n" +
                        "官方申请入口（技术详情中的链接即为此）：https://aka.ms/AppRegInfo\n" +
                        "按流程为自有 Azure 应用提交审批；通过后把 client_id 写入启动目录 bcl_config.json 的 " +
                        "MsaClientId 字段，无需改代码即可登录。\n\n" +
                        "审批期间可先用「统一通行证 / 外置登录」游玩。\n\n" +
                        "技术详情：{0}",
                        ex.Message);
                }
                else
                {
                    msg = LF("AccountMgrMsLoginFail", "微软登录失败：{0}", ex.Message);
                }

                BCL.Controls.AppDialog.Show(owner, msg, "", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // =====================================================
        // ==================== 统一通行证 ======================
        // =====================================================
        public static async Task CreateNide8Async(Window owner)
        {
            var dialog = new Nide8AccountDialog { Owner = owner };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    BclLogger.Log($"账户创建：开始统一通行证登录 {dialog.PlayerName}");

                    var account = await UnifiedPassAuth.LoginAsync(dialog.PlayerName, dialog.Password, dialog.ServerId);

                    var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                    accounts.Add(new AccountData
                    {
                        Type = "nide8",
                        Name = account.Name,
                        Email = dialog.Email,   // ★ 选填的电子邮件随账户一起保存
                        UUID = account.Uuid,
                        AccessToken = account.AccessToken,
                        UserServerId = dialog.ServerId,
                        Password = dialog.Password,
                        AvatarUrl = ""   // 头像由 AvatarHelper 走 profile API 取皮肤裁头
                    });
                    AccountFile.SaveToDefaultConfig(accounts);
                    BclLogger.Log($"账户创建：统一通行证 {account.Name} 登录成功 email={dialog.Email}");
                }
                catch (Exception ex)
                {
                    BclLogger.Error($"账户创建：统一通行证登录失败 {ex.Message}");
                    BCL.Controls.AppDialog.Show(owner, LF("AccountMgrLoginFail", "登录失败：{0}", ex.Message), "", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // =====================================================
        // ==================== 外置登录 ========================
        // =====================================================
        public static async Task CreateYggdrasilAsync(Window owner)
        {
            var dialog = new YggdrasilAccountDialog { Owner = owner };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    BclLogger.Log($"账户创建：开始外置登录 {dialog.PlayerName} @ {dialog.AuthUrl}");

                    var account = await YggdrasilAuth.LoginAsync(dialog.AuthUrl, dialog.PlayerName, dialog.Password);

                    // 手填了电子邮件就存用户填的；没填则回退 name@host 伪邮箱（保持历史行为）
                    string email = string.IsNullOrWhiteSpace(dialog.Email)
                        ? BuildYggdrasilFakeEmail(account.Name, dialog.AuthUrl)
                        : dialog.Email;

                    var accounts = AccountFile.LoadFromFile(App.DefaultConfigPath);
                    accounts.Add(new AccountData
                    {
                        Type = "yggdrasil",
                        Name = account.Name,
                        Email = email,
                        UUID = account.Uuid,
                        AccessToken = account.AccessToken,
                        AuthUrl = dialog.AuthUrl,
                        Password = dialog.Password,
                        AvatarUrl = ""   // 头像由 AvatarHelper 走 profile API 取皮肤裁头
                    });
                    AccountFile.SaveToDefaultConfig(accounts);
                    BclLogger.Log($"账户创建：外置账户 {account.Name} 登录成功");
                }
                catch (Exception ex)
                {
                    BclLogger.Error($"账户创建：外置登录失败 {ex.Message}");
                    BCL.Controls.AppDialog.Show(owner, LF("AccountMgrLoginFail", "登录失败：{0}", ex.Message), "", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // =====================================================
        // ==================== 辅助 ============================
        // =====================================================
        private static string GetEmailFromMicrosoftAccount(object account)
        {
            if (account == null) return "";
            try
            {
                var t = account.GetType();
                foreach (var name in new[]
                {
                    "Email", "Mail", "EmailAddress",
                    "AccountEmail", "UserEmail",
                    "PreferredUsername", "Preferred_Username",
                    "Upn", "UserPrincipalName"
                })
                {
                    var p = t.GetProperty(name);
                    if (p == null) continue;
                    var v = p.GetValue(account);
                    if (v == null) continue;
                    string s = v.ToString() ?? "";
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return "";
        }

        private static string BuildYggdrasilFakeEmail(string playerName, string authUrl)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(playerName)) return "";

                string host = "";
                if (Uri.TryCreate(authUrl, UriKind.Absolute, out var uri))
                    host = uri.Host;

                if (string.IsNullOrEmpty(host))
                    return "";

                return $"{playerName}@{host}";
            }
            catch { return ""; }
        }
    }
}
