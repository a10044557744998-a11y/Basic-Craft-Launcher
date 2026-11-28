using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace BclLauncher_Core;

// =====================================================
// ============ 账户模型 + 文件存储（accounts.lg） ======
// =====================================================

/// <summary>启动器账户（与启动器 AccountData 字段一致，JSON 格式兼容）。</summary>
public class LauncherAccount : INotifyPropertyChanged
{
    public string Type { get; set; } = "offline";      // offline | microsoft | nide8 | yggdrasil
    public string Name { get; set; } = "";
    public string Email { get; set; }
    public string UUID { get; set; }
    public string AccessToken { get; set; }
    public string RefreshToken { get; set; }
    public string SkinModel { get; set; }
    public string SkinUrl { get; set; }
    public string ClientToken { get; set; }
    public string AuthUrl { get; set; }
    public string Password { get; set; }
    public string UserServerId { get; set; }

    private string _avatarUrl = "";
    public string AvatarUrl
    {
        get => _avatarUrl;
        set
        {
            if (_avatarUrl != value)
            {
                _avatarUrl = value ?? "";
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvatarUrl)));
            }
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public LauncherAccount Clone() => (LauncherAccount)MemberwiseClone();
}

/// <summary>
/// accounts.lg 读写：与启动器加密格式完全一致
/// （仅对 AccessToken / RefreshToken / ClientToken / Password 四个敏感字段做 DPAPI 加密，
///  熵值 BCL.Salt，CurrentUser 作用域 —— 与原实现字节级兼容）。
/// </summary>
public static class AccountFileStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BCL.Salt");

    private sealed class AccountConfig
    {
        public int Version { get; set; } = 1;
        public List<LauncherAccount> Accounts { get; set; } = new();
    }

    public static List<LauncherAccount> Load(string path)
    {
        if (!File.Exists(path)) return new List<LauncherAccount>();
        try
        {
            var cfg = JsonConvert.DeserializeObject<AccountConfig>(File.ReadAllText(path));
            return cfg?.Accounts?.Select(DecryptField).ToList() ?? new List<LauncherAccount>();
        }
        catch
        {
            return new List<LauncherAccount>();
        }
    }

    public static void Save(string path, IList<LauncherAccount> accounts)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var cfg = new AccountConfig { Accounts = accounts.Select(EncryptField).ToList() };
        File.WriteAllText(path, JsonConvert.SerializeObject(cfg, Formatting.Indented));
    }

    public static string EncryptString(string t)
        => string.IsNullOrEmpty(t)
            ? t
            : Convert.ToBase64String(ProtectedData.Protect(
                Encoding.UTF8.GetBytes(t), Entropy, DataProtectionScope.CurrentUser));

    public static string DecryptString(string t)
    {
        if (string.IsNullOrEmpty(t)) return t;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(t), Entropy, DataProtectionScope.CurrentUser));
        }
        catch
        {
            return "";
        }
    }

    private static LauncherAccount EncryptField(LauncherAccount src) => new()
    {
        Type = src.Type,
        Name = src.Name,
        Email = src.Email,
        UUID = src.UUID,
        SkinModel = src.SkinModel,
        SkinUrl = src.SkinUrl,
        AvatarUrl = src.AvatarUrl,
        AccessToken = EncryptString(src.AccessToken),
        RefreshToken = EncryptString(src.RefreshToken),
        ClientToken = EncryptString(src.ClientToken),
        Password = EncryptString(src.Password),
        UserServerId = src.UserServerId,
        AuthUrl = src.AuthUrl
    };

    private static LauncherAccount DecryptField(LauncherAccount src) => new()
    {
        Type = src.Type,
        Name = src.Name,
        Email = src.Email,
        UUID = src.UUID,
        SkinModel = src.SkinModel,
        SkinUrl = src.SkinUrl,
        AvatarUrl = src.AvatarUrl,
        AccessToken = DecryptString(src.AccessToken),
        RefreshToken = DecryptString(src.RefreshToken),
        ClientToken = DecryptString(src.ClientToken),
        Password = DecryptString(src.Password),
        UserServerId = src.UserServerId,
        AuthUrl = src.AuthUrl
    };
}

