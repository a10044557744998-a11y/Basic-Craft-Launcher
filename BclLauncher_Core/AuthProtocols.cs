using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BclLauncher_Core;

// =====================================================
// 自研登录协议（替代 StarLight_Core.Authentication）
//   - 微软：device code → XBL → XSTS → login_with_xbox → profile
//   - 统一通行证（Nide8）：auth.mc-user.com Yggdrasil 变体
//   - 外置登录（Yggdrasil）：{站点}/authserver/authenticate
// 端点与请求体与原实现逐字段一致，保证行为不回归。
// =====================================================

/// <summary>登录返回的玩家档案（三种登录方式共用）。</summary>
public sealed class AuthProfile
{
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string ClientToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string SkinUrl { get; set; } = "";
    public string Email { get; set; } = "";
}

// ---------------- 微软登录 DTO ----------------

/// <summary>device code 响应。</summary>
public sealed class DeviceCodeInfo
{
    [JsonPropertyName("device_code")] public string DeviceCode { get; set; } = "";
    [JsonPropertyName("user_code")] public string UserCode { get; set; } = "";
    [JsonPropertyName("verification_uri")] public string VerificationUri { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("interval")] public int Interval { get; set; } = 5;
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; } = 900;

    /// <summary>发起 device code 时用的 client_id，轮询 token 时要回传。</summary>
    [JsonIgnore] public string ClientId { get; set; } = "";
}

/// <summary>MSA OAuth token 响应。</summary>
public sealed class MsaToken
{
    [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
    [JsonPropertyName("refresh_token")] public string RefreshToken { get; set; } = "";
    [JsonPropertyName("id_token")] public string IdToken { get; set; } = "";
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("error_description")] public string? ErrorDescription { get; set; }

    [JsonIgnore] public string ClientId { get; set; } = "";
}

/// <summary>Xbox Live / XSTS 响应。</summary>
public sealed class XboxTokenResponse
{
    [JsonPropertyName("Token")] public string Token { get; set; } = "";
    [JsonPropertyName("DisplayClaims")] public XboxDisplayClaims? DisplayClaims { get; set; }
    [JsonPropertyName("XErr")] public long XErr { get; set; }
    [JsonPropertyName("Message")] public string? Message { get; set; }
}

public sealed class XboxDisplayClaims
{
    [JsonPropertyName("xui")] public XboxXui[]? Xui { get; set; }
}

public sealed class XboxXui
{
    [JsonPropertyName("uhs")] public string UserHash { get; set; } = "";
}

/// <summary>minecraftservices login_with_xbox 响应。</summary>
public sealed class MinecraftLoginResponse
{
    [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
}

/// <summary>minecraftservices /minecraft/profile 响应。</summary>
public sealed class MinecraftProfileResponse
{
    [JsonPropertyName("id")] public string Uuid { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("skins")] public MinecraftSkin[]? Skins { get; set; }
}

public sealed class MinecraftSkin
{
    [JsonPropertyName("url")] public string Url { get; set; } = "";
}

// ---------------- Nide8 / Yggdrasil DTO ----------------

public sealed class YggProfile
{
    [JsonPropertyName("id")] public string Uuid { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class YggAuthenticateResponse
{
    [JsonPropertyName("accessToken")] public string AccessToken { get; set; } = "";
    [JsonPropertyName("clientToken")] public string? ClientToken { get; set; }
    [JsonPropertyName("availableProfiles")] public List<YggProfile>? AvailableProfiles { get; set; }
    [JsonPropertyName("selectedProfile")] public YggProfile? SelectedProfile { get; set; }
    [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

// =====================================================
// ===================== HTTP 底座 =====================
// =====================================================
internal static class AuthHttp
{
    /// <summary>共享 HttpClient：避免每次登录新建连接。</summary>
    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// POST。失败时抛出带服务端 errorMessage 的异常（Yggdrasil 的错误都在响应体里）。
    /// </summary>
    public static async Task<string> PostAsync(string url, string body, string contentType, string stage = null)
    {
        using var resp = await Http.PostAsync(url, new StringContent(body, Encoding.UTF8, contentType));
        string text = await resp.Content.ReadAsStringAsync();
        if (resp.IsSuccessStatusCode) return text;

        string msg = ExtractError(text);
        if (string.IsNullOrEmpty(msg))
            msg = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";

        throw new HttpRequestException(WithStage(stage, msg));
    }

    public static async Task<string> PostFormAsync(string url, Dictionary<string, string> form)
    {
        using var resp = await Http.PostAsync(url, new FormUrlEncodedContent(form));
        return await resp.Content.ReadAsStringAsync();   // devicecode 轮询需要读 400 body，交上层判断
    }

    /// <summary>
    /// 带 Bearer 的 GET。
    /// ★ 失败时也读 body —— 否则像 403 这种服务端把原因放在 body 里的，客户端只能看到 "HTTP 403"。
    /// </summary>
    public static async Task<string> GetWithBearerAsync(string url, string bearer, string stage = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var resp = await Http.SendAsync(req);
        string text = await resp.Content.ReadAsStringAsync();
        if (resp.IsSuccessStatusCode) return text;

        string msg = ExtractError(text);
        if (string.IsNullOrEmpty(msg))
            msg = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";

        throw new HttpRequestException(WithStage(stage, msg));
    }

    /// <summary>给错误消息加阶段前缀，例如 “[登录 Minecraft] Invalid app registration …”。</summary>
    private static string WithStage(string stage, string msg)
        => string.IsNullOrEmpty(stage) ? msg : $"[{stage}] {msg}";

    /// <summary>从 Yggdrasil / MSA 错误体里挖出可读消息。</summary>
    private static string ExtractError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var k in new[] { "errorMessage", "error_description", "error", "message" })
                {
                    if (doc.RootElement.TryGetProperty(k, out var v) &&
                        v.ValueKind == JsonValueKind.String)
                    {
                        string s = v.GetString() ?? "";
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
            }
        }
        catch { }
        return body.Length > 300 ? body.Substring(0, 300) : body;
    }
}

// =====================================================
// ===================== 微软登录 =====================
// =====================================================
public static class MicrosoftAuth
{
    /// <summary>与原实现相同的公共客户端 ID。</summary>
    public const string DefaultClientId = "59b51213-99e5-4d40-af34-3ccffd1f7a53";

    private static readonly string[] Scopes =
        { "XboxLive.signin", "offline_access", "openid", "profile", "email" };

    /// <summary>① 申请 device code（返回用户码 + 验证地址）。</summary>
    public static async Task<DeviceCodeInfo> RetrieveDeviceCodeAsync(string clientId = DefaultClientId)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = string.Join(" ", Scopes)
        };
        string json = await AuthHttp.PostFormAsync(
            "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode", form);

        var info = JsonSerializer.Deserialize<DeviceCodeInfo>(json)
                   ?? throw new InvalidOperationException("设备码响应解析失败。");
        if (string.IsNullOrEmpty(info.DeviceCode))
            throw new InvalidOperationException("获取设备码失败。");

        info.ClientId = clientId;
        return info;
    }

    /// <summary>
    /// ② 轮询 token（5 秒一次，最长 15 分钟）。返回 null 表示用户还没输入码，可继续轮询。
    /// </summary>
    public static async Task<MsaToken?> PollTokenOnceAsync(DeviceCodeInfo info)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = info.DeviceCode,
            ["client_id"] = info.ClientId,
            ["tenant"] = "/consumers"
        };
        string json = await AuthHttp.PostFormAsync(
            "https://login.microsoftonline.com/consumers/oauth2/v2.0/token", form);

        var token = JsonSerializer.Deserialize<MsaToken>(json);
        if (token == null) return null;

        // authorization_pending / slow_down → 继续等；其它 error 交给上层
        if (!string.IsNullOrEmpty(token.Error)) return token;

        return string.IsNullOrEmpty(token.AccessToken) ? token : token;
    }

    /// <summary>
    /// ③ 拿 MSA token 走完 Xbox Live → XSTS → Minecraft，返回玩家档案。
    /// </summary>
    /// <param name="token">MSA access token</param>
    /// <param name="notify">步骤回调（"正在获取 XBL 令牌"…）</param>
    public static async Task<AuthProfile> CompleteMinecraftAuthAsync(
        MsaToken token, Action<string>? notify = null)
    {
        if (string.IsNullOrEmpty(token?.AccessToken))
            throw new InvalidOperationException("微软令牌为空。");

        // ---- XBL ----
        notify?.Invoke("正在获取 XBL 令牌");
        var xblBody = JsonSerializer.Serialize(new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = "d=" + token.AccessToken
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        });
        var xbl = JsonSerializer.Deserialize<XboxTokenResponse>(
            await AuthHttp.PostAsync("https://user.auth.xboxlive.com/user/authenticate",
                xblBody, "application/json", "Xbox Live 令牌"))
            ?? throw new InvalidOperationException("XBL 响应解析失败。");

        if (string.IsNullOrEmpty(xbl.Token))
            throw new InvalidOperationException("获取 XBL 令牌失败。");

        string userHash = xbl.DisplayClaims?.Xui?.FirstOrDefault()?.UserHash ?? "";
        if (string.IsNullOrEmpty(userHash))
            throw new InvalidOperationException("XBL 响应缺少 userHash。");

        // ---- XSTS ----
        notify?.Invoke("正在获取 XSTS 令牌");
        var xstsBody = JsonSerializer.Serialize(new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xbl.Token }
            },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT"
        });
        var xsts = JsonSerializer.Deserialize<XboxTokenResponse>(
            await AuthHttp.PostAsync("https://xsts.auth.xboxlive.com/xsts/authorize",
                xstsBody, "application/json", "XSTS 授权"))
            ?? throw new InvalidOperationException("XSTS 响应解析失败。");

        if (string.IsNullOrEmpty(xsts.Token))
        {
            string detail = !string.IsNullOrEmpty(xsts.Message) ? xsts.Message
                : xsts.XErr != 0 ? $"XErr={xsts.XErr}" : "响应为空";
            throw new InvalidOperationException($"获取 XSTS 令牌失败：{detail}");
        }

        // ---- Minecraft ----
        notify?.Invoke("正在获取 Minecraft 账户信息");
        var mcBody = JsonSerializer.Serialize(new
        {
            identityToken = "XBL3.0 x=" + userHash + ";" + xsts.Token
        });
        var mc = JsonSerializer.Deserialize<MinecraftLoginResponse>(
            await AuthHttp.PostAsync("https://api.minecraftservices.com/authentication/login_with_xbox",
                mcBody, "application/json", "登录 Minecraft (login_with_xbox)"))
            ?? throw new InvalidOperationException("Minecraft 登录响应解析失败。");

        if (string.IsNullOrEmpty(mc.AccessToken))
            throw new InvalidOperationException("未获取到 Minecraft 访问令牌。");

        // ---- 所有权 ----
        notify?.Invoke("正在检查游戏所有权");
        string entitlements = await AuthHttp.GetWithBearerAsync(
            "https://api.minecraftservices.com/entitlements/mcstore", mc.AccessToken, "游戏所有权校验");
        bool owns = false;
        try
        {
            using var doc = JsonDocument.Parse(entitlements);
            if (doc.RootElement.TryGetProperty("items", out var items))
                owns = items.GetArrayLength() > 0;
        }
        catch { }
        if (!owns)
            throw new InvalidOperationException("该微软账户未购买 Minecraft！");

        // ---- profile ----
        notify?.Invoke("开始获取玩家档案");
        string profileJson = await AuthHttp.GetWithBearerAsync(
            "https://api.minecraftservices.com/minecraft/profile", mc.AccessToken, "获取玩家档案");
        var profile = JsonSerializer.Deserialize<MinecraftProfileResponse>(profileJson)
                      ?? throw new InvalidOperationException("玩家档案解析失败。");
        if (string.IsNullOrEmpty(profile.Uuid))
            throw new InvalidOperationException("玩家档案为空（可能未创建 Minecraft 角色）。");

        notify?.Invoke("微软登录完成");

        return new AuthProfile
        {
            Name = profile.Name,
            Uuid = profile.Uuid,
            AccessToken = mc.AccessToken,
            ClientToken = Guid.NewGuid().ToString("N"),
            RefreshToken = token.RefreshToken ?? "",
            SkinUrl = profile.Skins?.FirstOrDefault()?.Url ?? "",
            Email = ReadEmailFromIdToken(token.IdToken)
        };
    }

    /// <summary>从 id_token 的 JWT payload 里取邮箱（preferred_username / email）。</summary>
    private static string ReadEmailFromIdToken(string? idToken)
    {
        if (string.IsNullOrEmpty(idToken)) return "";
        try
        {
            var parts = idToken.Split('.');
            if (parts.Length < 2) return "";
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var doc = JsonDocument.Parse(json);
            foreach (var key in new[] { "preferred_username", "email", "upn" })
                if (doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    string s = v.GetString() ?? "";
                    if (!string.IsNullOrEmpty(s)) return s;
                }
        }
        catch { }
        return "";
    }
}

// =====================================================
// ============ 统一通行证（Nide8）登录 ============
// =====================================================
public static class UnifiedPassAuth
{
    private const string DefaultBaseUrl = "https://auth.mc-user.com:233/";

    /// <summary>
    /// 统一通行证登录：POST {base}/{serverId}/authserver/authenticate
    /// </summary>
    public static async Task<AuthProfile> LoginAsync(
        string username, string password, string serverId, string baseUrl = DefaultBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("统一通行证信息不完整。");
        if (string.IsNullOrWhiteSpace(serverId))
            throw new InvalidOperationException("缺少服务端 ID（UserServerId）。");

        string url = new Uri(new Uri(baseUrl), serverId.Trim('/') + "/authserver/authenticate").ToString();

        // agent 字段与原实现保持一致：服务端可能校验，勿改
        string body = JsonSerializer.Serialize(new
        {
            agent = new { name = "StarLight.Core", version = "2.0.5" },
            username,
            password,
            clientToken = (string?)null,
            requestUser = true
        });

        string json = await AuthHttp.PostAsync(url, body, "application/json");
        var resp = JsonSerializer.Deserialize<YggAuthenticateResponse>(json)
                   ?? throw new InvalidOperationException("统一通行证响应解析失败。");

        var profile = resp.AvailableProfiles?.FirstOrDefault() ?? resp.SelectedProfile;
        if (profile == null || string.IsNullOrEmpty(profile.Name))
            throw new InvalidOperationException(
                string.IsNullOrEmpty(resp.ErrorMessage) ? "登录失败，请检查账户信息。" : resp.ErrorMessage!);

        return new AuthProfile
        {
            Name = profile.Name,
            Uuid = profile.Uuid,
            AccessToken = resp.AccessToken ?? "",
            ClientToken = resp.ClientToken ?? Guid.NewGuid().ToString("N")
        };
    }
}

// =====================================================
// ================ 外置登录（Yggdrasil） ================
// =====================================================
public static class YggdrasilAuth
{
    /// <summary>登录地址为空时回退到 Mojang 官方（与原实现一致）。</summary>
    private const string FallbackUrl = "https://authserver.mojang.com";

    /// <summary>
    /// Yggdrasil 登录：POST {authUrl}/authserver/authenticate
    /// ★ authUrl 是用户在对话框里填的皮肤站地址 —— 必须作为服务端使用。
    /// </summary>
    public static async Task<AuthProfile> LoginAsync(
        string authUrl, string username, string password, string clientToken = "")
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("外置登录信息不完整。");

        string base_ = string.IsNullOrWhiteSpace(authUrl) ? FallbackUrl : authUrl.TrimEnd('/');
        string ct = IsValidUuid(clientToken) ? clientToken : Guid.NewGuid().ToString("N");

        string body = JsonSerializer.Serialize(new
        {
            clientToken = ct,
            username,
            password,
            requestUser = false,
            agent = new { name = "Minecraft", version = 1 }
        });

        string json = await AuthHttp.PostAsync(base_ + "/authserver/authenticate", body, "application/json");
        var resp = JsonSerializer.Deserialize<YggAuthenticateResponse>(json)
                   ?? throw new InvalidOperationException("外置登录响应解析失败。");

        // 标准实现返回 availableProfiles；部分站点只回 selectedProfile
        var profile = resp.AvailableProfiles?.FirstOrDefault() ?? resp.SelectedProfile;
        if (profile == null || string.IsNullOrEmpty(profile.Name))
            throw new InvalidOperationException(
                string.IsNullOrEmpty(resp.ErrorMessage) ? "外置登录返回空。" : resp.ErrorMessage!);

        return new AuthProfile
        {
            Name = profile.Name,
            Uuid = NormalizeUuid(profile.Uuid),
            AccessToken = resp.AccessToken ?? "",
            ClientToken = resp.ClientToken ?? ct,
            Email = username
        };
    }

    /// <summary>UUID 统一成带连字符的标准形式（部分站点返回无连字符）。</summary>
    private static string NormalizeUuid(string? uuid)
    {
        if (string.IsNullOrEmpty(uuid)) return "";
        try { return Guid.Parse(uuid).ToString(); }
        catch { return uuid; }
    }

    private static bool IsValidUuid(string? s)
        => !string.IsNullOrEmpty(s) && Guid.TryParse(s, out _);
}
