using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace BCL.Accounts
{
    public class AccountConfig
    {
        public int Version { get; set; } = 1;
        public List<AccountData> Accounts { get; set; } = new List<AccountData>();
    }

    public static class AccountCrypto
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BCL.Salt");

        // ★ 文件级加密：整个账户文件用 DPAPI 再包一层 ——
        //   字段级只保护令牌/密码，名字、邮箱、头像 URL 等仍是明文；
        //   文件级后磁盘上不再有可直接读的内容。前缀用于区分新旧格式：
        //   BCLENC1:Base64(DPAPI(整个 JSON)) / 旧版 = 直接是 JSON 文本。
        private static readonly byte[] FileEntropy = Encoding.UTF8.GetBytes("BCL.File.v1");
        private const string FileHeader = "BCLENC1:";

        public static string Encrypt(string t)
        {
            return string.IsNullOrEmpty(t) ? t : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(t), Entropy, DataProtectionScope.CurrentUser));
        }

        public static string Decrypt(string t)
        {
            if (string.IsNullOrEmpty(t)) return t;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(t), Entropy, DataProtectionScope.CurrentUser));
            }
            catch
            {
                return "";
            }
        }

        /// <summary>文件级加密：JSON → BCLENC1:Base64(DPAPI(当前用户))。</summary>
        public static string EncryptFile(string json)
        {
            byte[] enc = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(json), FileEntropy, DataProtectionScope.CurrentUser);
            return FileHeader + Convert.ToBase64String(enc);
        }

        /// <summary>文件级解密；不是加密格式（旧版明文 / 导出的 .lg）返回 false。</summary>
        public static bool TryDecryptFile(string content, out string json)
        {
            json = "";
            if (string.IsNullOrEmpty(content) ||
                !content.StartsWith(FileHeader, StringComparison.Ordinal))
                return false;

            try
            {
                json = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                    Convert.FromBase64String(content.Substring(FileHeader.Length)),
                    FileEntropy, DataProtectionScope.CurrentUser));
                return true;
            }
            catch
            {
                // DPAPI 解不开（换了 Windows 账户/机器）→ 上层按空文件处理
                json = "";
                return true;
            }
        }
    }

    /// <summary>
    /// 账户文件读写（原 AccountManagerWindow 的静态职责；窗口删除后集中在这里）。
    /// </summary>
    public static class AccountFile
    {
        /// <summary>
        /// 读取账户文件。自动识别两种外壳：
        ///   BCLENC1:... → 文件级 DPAPI 解密（新版保存格式）
        ///   其余        → 旧版明文 JSON / 导出的 .lg 文件（兼容导入）
        /// 解析失败/解密失败一律返回空列表，不让坏文件把启动流程炸掉。
        /// </summary>
        public static List<AccountData> LoadFromFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return new List<AccountData>();

                string text = File.ReadAllText(path);
                if (!AccountCrypto.TryDecryptFile(text, out string json))
                    json = text;   // 非加密格式：旧版文件或外部导入的 .lg

                if (string.IsNullOrWhiteSpace(json)) return new List<AccountData>();

                var cfg = JsonConvert.DeserializeObject<AccountConfig>(json);
                return cfg?.Accounts?.Select(Decrypt).ToList() ?? new List<AccountData>();
            }
            catch (Exception ex)
            {
                try { BclLauncher_Core.BclLogger.Warn($"账户文件读取失败 {path}：{ex.Message}"); } catch { }
                return new List<AccountData>();
            }
        }

        /// <summary>保存到默认路径：字段级加密（令牌/密码）+ 文件级加密（整体外壳）。</summary>
        public static void SaveToDefaultConfig(List<AccountData> accounts)
        {
            var cfg = new AccountConfig { Accounts = accounts.Select(Encrypt).ToList() };
            string json = JsonConvert.SerializeObject(cfg, Formatting.Indented);
            File.WriteAllText(App.DefaultConfigPath, AccountCrypto.EncryptFile(json));
        }

        /// <summary>
        /// 导出为 .lg：明文外壳 + 字段级 DPAPI 密文。
        /// 注意：字段密文绑定当前 Windows 账户，导出文件只能在本机本用户导入。
        /// </summary>
        public static void ExportToFile(List<AccountData> accounts, string path)
        {
            var cfg = new AccountConfig { Accounts = accounts.Select(Encrypt).ToList() };
            File.WriteAllText(path, JsonConvert.SerializeObject(cfg, Formatting.Indented));
        }

        /// <summary>默认头像（皮肤模型 → minotar 地址）。</summary>
        public static string GetDefaultAvatar(string skinModel)
        {
            return skinModel == "alex"
                ? "https://minotar.net/helm/Alex/100.png"
                : "https://minotar.net/helm/Steve/100.png";
        }

        // ---- 账户级字段映射（敏感字段过 AccountCrypto，其余原样） ----

        private static AccountData Encrypt(AccountData src)
        {
            return new AccountData
            {
                Type = src.Type,
                Name = src.Name,
                Email = src.Email,
                UUID = src.UUID,
                SkinModel = src.SkinModel,
                SkinUrl = src.SkinUrl,
                AvatarUrl = src.AvatarUrl,
                AccessToken = AccountCrypto.Encrypt(src.AccessToken),
                RefreshToken = AccountCrypto.Encrypt(src.RefreshToken),
                ClientToken = AccountCrypto.Encrypt(src.ClientToken),
                Password = AccountCrypto.Encrypt(src.Password),
                UserServerId = src.UserServerId,
                AuthUrl = src.AuthUrl
            };
        }

        private static AccountData Decrypt(AccountData src)
        {
            var acc = new AccountData
            {
                Type = src.Type,
                Name = src.Name,
                Email = src.Email,
                UUID = src.UUID,
                SkinModel = src.SkinModel,
                SkinUrl = src.SkinUrl,
                AvatarUrl = src.AvatarUrl,
                AccessToken = AccountCrypto.Decrypt(src.AccessToken),
                RefreshToken = AccountCrypto.Decrypt(src.RefreshToken),
                ClientToken = AccountCrypto.Decrypt(src.ClientToken),
                Password = AccountCrypto.Decrypt(src.Password),
                UserServerId = src.UserServerId,
                AuthUrl = src.AuthUrl
            };
            return acc;
        }
    }
}
