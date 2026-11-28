using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BclLauncher_Core
{
    /// <summary>
    /// 头像工具：按账户类型从正确的来源获取皮肤，裁成头像并缓存到本地。
    /// 
    /// 微软账户    → Mojang 官方 sessionserver
    /// 统一通行证  → auth.mc-user.com（Nide8）
    /// 外置登录    → 各自皮肤站（从 AuthUrl 推断）
    /// 离线账户    → 本地默认 Steve/Alex
    /// </summary>
    public static class AvatarHelper
    {
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };

        /// <summary>头像缓存目录（%APPDATA%\BasicCraftLauncher\avatars）</summary>
        public static string CacheDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher", "avatars");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>
        /// 同步快速路径：7 天内裁好头并已落地的本地缓存头像路径；没有则返回 null（不联网）。
        /// 供「选择账户」菜单、右上角头像等需要立刻出图的地方先用缓存，
        /// 再由后台 <see cref="ResolveAvatarUrlAsync"/> 解析兜底（无缓存/过期时）。
        /// </summary>
        public static string? TryGetCachedAvatar(AccountData acc)
        {
            if (acc == null || string.IsNullOrEmpty(acc.UUID)) return null;
            try
            {
                // ★ 优先「账户皮肤裁头」缓存（*_head.png）：只由本账户 SkinUrl 裁出，
                //   保证是玩家自己皮肤的头部；旧的 <uuid>.png 可能是第三方渲染或整张皮肤，仅兜底。
                string headFile = SkinHeadCacheFile(acc);
                if (File.Exists(headFile))
                {
                    var hi = new FileInfo(headFile);
                    if ((DateTime.UtcNow - hi.LastWriteTimeUtc).TotalDays < 7) return headFile;
                }

                string cacheFile = Path.Combine(CacheDir,
                    acc.UUID.Replace("-", "").ToLowerInvariant() + ".png");
                if (!File.Exists(cacheFile)) return null;
                var info = new FileInfo(cacheFile);
                if ((DateTime.UtcNow - info.LastWriteTimeUtc).TotalDays < 7) return cacheFile;
            }
            catch { }
            return null;
        }

        /// <summary>「账户皮肤裁头」缓存路径（与旧头像缓存分开存放；128 表示 128x128 最近邻放大）。</summary>
        private static string SkinHeadCacheFile(AccountData acc)
            => Path.Combine(CacheDir,
                acc.UUID.Replace("-", "").ToLowerInvariant() + "_head128.png");

        /// <summary>
        /// 解析账户头像，返回可用的路径或 URL。
        /// 优先本地缓存，缓存过期（>7 天）才重新拉取。
        /// </summary>
        public static async Task<string> ResolveAvatarUrlAsync(AccountData acc)
        {
            if (acc == null) return "";

            // 离线账户：直接用默认头像
            if (acc.Type == "offline")
                return await EnsureDefaultAvatarFileAsync(acc.SkinModel).ConfigureAwait(false);

            if (string.IsNullOrEmpty(acc.UUID))
                return await EnsureDefaultAvatarFileAsync(acc.SkinModel).ConfigureAwait(false);

            // ★★ 第一优先：账户建档/登录时保存的皮肤地址（acc.SkinUrl）
            //   下载整张皮肤 → 裁出头部 → 落盘。这是「头像 = 自己皮肤的头部」的唯一可靠来源；
            //   旧实现把整张皮肤 URL 直接当头像（Authenticator 写进 AvatarUrl）或退到 minotar
            //   第三方渲染，两种情况都不是"截取皮肤头部"。
            string headFile = SkinHeadCacheFile(acc);
            if (File.Exists(headFile))
            {
                var hi = new FileInfo(headFile);
                if ((DateTime.UtcNow - hi.LastWriteTimeUtc).TotalDays < 7)
                    return headFile;
            }

            if (!string.IsNullOrEmpty(acc.SkinUrl))
            {
                try
                {
                    byte[]? skin = await TryDownloadBytesAsync(acc.SkinUrl).ConfigureAwait(false);
                    if (skin != null && skin.Length > 0)
                    {
                        byte[]? head = CropHeadFromSkin(skin);
                        if (head != null && head.Length > 0)
                        {
                            await File.WriteAllBytesAsync(headFile, head).ConfigureAwait(false);
                            try { BclLogger.Log($"头像：已从账户皮肤裁出头部 {acc.Name}（{skin.Length} → {head.Length} 字节）"); } catch { }
                            return headFile;
                        }
                    }
                }
                catch { }
            }

            string cacheFile = Path.Combine(CacheDir,
                acc.UUID.Replace("-", "").ToLowerInvariant() + ".png");

            // 缓存有效（7 天内）→ 直接用
            if (File.Exists(cacheFile))
            {
                var info = new FileInfo(cacheFile);
                if ((DateTime.UtcNow - info.LastWriteTimeUtc).TotalDays < 7)
                    return cacheFile;
            }

            try
            {
                // 直接访问各服务端 profile API（微软→Mojang / 统一通行证→mc-user / 外置→皮肤站）
                byte[]? skinBytes = await TryGetSkinFromServerAsync(acc).ConfigureAwait(false);

                if (skinBytes == null || skinBytes.Length == 0)
                    return await EnsureDefaultAvatarFileAsync(acc.SkinModel).ConfigureAwait(false);

                // 3. 裁出头像并写入缓存
                byte[]? headBytes = CropHeadFromSkin(skinBytes);
                if (headBytes == null || headBytes.Length == 0)
                    return await EnsureDefaultAvatarFileAsync(acc.SkinModel).ConfigureAwait(false);

                await File.WriteAllBytesAsync(headFile, headBytes).ConfigureAwait(false);
                return headFile;
            }
            catch
            {
                return await EnsureDefaultAvatarFileAsync(acc.SkinModel).ConfigureAwait(false);
            }
        }

        /// <summary>下载任意字节（皮肤 PNG）；失败返回 null，不抛。</summary>
        private static async Task<byte[]?> TryDownloadBytesAsync(string url)
        {
            try
            {
                byte[] bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                return bytes.Length > 0 ? bytes : null;
            }
            catch { return null; }
        }

        // =====================================================
        // ============= ① 各服务端 profile API ===============
        // =====================================================
        private static async Task<byte[]?> TryGetSkinFromServerAsync(AccountData acc)
        {
            string? profileUrl = GetProfileUrl(acc);
            if (string.IsNullOrEmpty(profileUrl)) return null;

            try
            {
                string json = await _http.GetStringAsync(profileUrl).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("properties", out var props) ||
                    props.ValueKind != JsonValueKind.Array)
                    return null;

                foreach (var prop in props.EnumerateArray())
                {
                    string name = prop.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name != "textures") continue;

                    string value = prop.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(value)) continue;

                    // 皮肤数据是 base64 编码的 JSON
                    byte[] decoded = Convert.FromBase64String(value);
                    string texturesJson = Encoding.UTF8.GetString(decoded);

                    using var texDoc = JsonDocument.Parse(texturesJson);
                    if (texDoc.RootElement.TryGetProperty("textures", out var textures) &&
                        textures.TryGetProperty("SKIN", out var skin) &&
                        skin.TryGetProperty("url", out var skinUrl))
                    {
                        string url = skinUrl.GetString() ?? "";
                        if (string.IsNullOrEmpty(url)) continue;

                        return await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                    }
                }
            }
            catch { }
            return null;
        }

        private static string? GetProfileUrl(AccountData acc)
        {
            string uuid = acc.UUID.Replace("-", "").ToLowerInvariant();

            switch (acc.Type)
            {
                case "microsoft":
                    // Mojang 官方 sessionserver
                    return $"https://sessionserver.mojang.com/session/minecraft/profile/{uuid}";

                case "yggdrasil":
                    // 外置登录：从 AuthUrl 推断皮肤站 profile 端点
                    if (string.IsNullOrEmpty(acc.AuthUrl)) return null;
                    string baseUrl = acc.AuthUrl.TrimEnd('/');
                    return $"{baseUrl}/sessionserver/session/minecraft/profile/{uuid}";

                case "nide8":
                    // 统一通行证：走 authlib-injector 的服务端
                    // ServerId 不同，端点也不同；UserServerId 一般是服务端标识
                    if (string.IsNullOrEmpty(acc.UserServerId)) return null;
                    return $"https://auth.mc-user.com:233/{acc.UserServerId}/sessionserver/session/minecraft/profile/{uuid}";

                default:
                    return null;
            }
        }

        // =====================================================
        // ============= ③ 从完整皮肤裁出头像 =================
        // =====================================================
        private static byte[]? CropHeadFromSkin(byte[] skinBytes)
        {
            try
            {
                using var ms = new MemoryStream(skinBytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();

                // 64x64 皮肤：头部在 (8, 8) 8x8
                // 128x128 皮肤：头部在 (16, 16) 16x16
                int headSize = bmp.PixelWidth >= 128 ? 16 : 8;
                int offset = headSize;

                var cropped = new CroppedBitmap(bmp,
                    new Int32Rect(offset, offset, headSize, headSize));

                // ★ 整数倍「最近邻」放大到 128x128：
                //   旧实现 TransformedBitmap + ScaleTransform(4,4) 只能到 32x32，
                //   而且是双线性插值 —— 8x8 源被插值后本来就是糊的，再缩到 18~40px 显示更糊
                //   （用户反馈"太糊了头像"）。Minecraft 头像是像素画，必须逐像素复制。
                int factor = 128 / headSize;          // 8 → 16 倍；16 → 8 倍
                int outSize = headSize * factor;      // 128

                var srcBmp = new WriteableBitmap(cropped);
                byte[] srcBuf = new byte[headSize * headSize * 4];
                srcBmp.CopyPixels(srcBuf, headSize * 4, 0);

                byte[] dstBuf = new byte[outSize * outSize * 4];
                for (int y = 0; y < headSize; y++)
                {
                    for (int x = 0; x < headSize; x++)
                    {
                        int si = (y * headSize + x) * 4;
                        for (int dy = 0; dy < factor; dy++)
                        {
                            int rowBase = ((y * factor + dy) * outSize) * 4;
                            for (int dx = 0; dx < factor; dx++)
                            {
                                int di = rowBase + (x * factor + dx) * 4;
                                dstBuf[di] = srcBuf[si];
                                dstBuf[di + 1] = srcBuf[si + 1];
                                dstBuf[di + 2] = srcBuf[si + 2];
                                dstBuf[di + 3] = srcBuf[si + 3];
                            }
                        }
                    }
                }

                var outBmp = new WriteableBitmap(outSize, outSize, 96, 96, PixelFormats.Bgra32, null);
                outBmp.WritePixels(new Int32Rect(0, 0, outSize, outSize), dstBuf, outSize * 4, 0);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(outBmp));

                using var outMs = new MemoryStream();
                encoder.Save(outMs);
                return outMs.ToArray();
            }
            catch { return null; }
        }

        // =====================================================
        // ============ ④ 默认头像（本地缓存） ================
        // =====================================================
        private static async Task<string> EnsureDefaultAvatarFileAsync(string skinModel)
        {
            // ★ 离线账户/无皮肤账户同样走「整张皮肤 → 裁头」：
            //   先取 64x64 官方皮肤帧（minotar /skin/<model>），本地裁 (8,8) 8x8 再放大；
            //   裁不出来才退回旧的 100x100 渲染头像，保证不空白。
            string headFile = Path.Combine(CacheDir,
                skinModel == "alex" ? "crop_alex_128.png" : "crop_steve_128.png");
            if (File.Exists(headFile))
                return headFile;

            string skinUrl = skinModel == "alex"
                ? "https://minotar.net/skin/Alex"
                : "https://minotar.net/skin/Steve";

            try
            {
                byte[]? skin = await TryDownloadBytesAsync(skinUrl).ConfigureAwait(false);
                if (skin != null)
                {
                    byte[]? head = CropHeadFromSkin(skin);
                    if (head != null && head.Length > 0)
                    {
                        await File.WriteAllBytesAsync(headFile, head).ConfigureAwait(false);
                        return headFile;
                    }
                }
            }
            catch { }

            string fileName = skinModel == "alex" ? "default_alex.png" : "default_steve.png";
            string localPath = Path.Combine(CacheDir, fileName);

            if (File.Exists(localPath))
                return localPath;

            string url = skinModel == "alex"
                ? "https://minotar.net/helm/Alex/100.png"
                : "https://minotar.net/helm/Steve/100.png";

            // ★ 首次使用把默认头像下载落地（原实现只返回网络 URL、从不写文件，
            //   导致每次显示都依赖 minotar 可用；落地后除首次外完全离线可用）。
            try
            {
                byte[] bytes = await _http.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes != null && bytes.Length > 0)
                {
                    File.WriteAllBytes(localPath, bytes);
                    return localPath;
                }
            }
            catch { }

            // 下载失败 → 退回网络 URL（下次解析再试落地）
            return url;
        }
    }
}