using System;
using System.Collections.Generic;

namespace BclLauncher_Core
{
    /// <summary>
    /// 下载地址集中定义 —— 启动器更新包、陶瓦联机组件都从这里拿 URL。
    ///
    /// ★ 自建国内节点已于 2026-11 彻底下线（服务器到期），相关开关、地址与提示一并移除；
    ///   更新检查 / 更新包 / 陶瓦组件全部走 GitHub（gh-proxy 加速前缀 + 直连两级回落）。
    /// </summary>
    public static class DownloadSources
    {
        /// <summary>
        /// Mojang 系官方地址 → BMCLAPI 镜像候选（PCL-CE 同款镜像原理，host 级改写）：
        ///   版本清单 / 版本 json / assetIndex / 客户端   → bmclapi2.bangbang93.com 同路径
        ///   库文件 libraries.minecraft.net              → /libraries 与 /maven 两种镜像都给出
        ///   资源文件 resources.download.minecraft.net    → /assets 前缀镜像
        /// 不认识的主机返回空列表 —— 调用方只追加认识的镜像，不强行改写。
        /// </summary>
        public static List<string> BmclapiMirrorCandidates(string originalUrl)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(originalUrl)) return result;
            try
            {
                var uri = new Uri(originalUrl);
                string path = uri.PathAndQuery;
                switch (uri.Host.ToLowerInvariant())
                {
                    case "launchermeta.mojang.com":
                    case "piston-meta.mojang.com":
                    case "piston-data.mojang.com":
                    case "launcher.mojang.com":
                        result.Add("https://bmclapi2.bangbang93.com" + path);
                        break;
                    case "libraries.minecraft.net":
                        result.Add("https://bmclapi2.bangbang93.com/libraries" + path);
                        result.Add("https://bmclapi2.bangbang93.com/maven" + path);
                        break;
                    case "resources.download.minecraft.net":
                        result.Add("https://bmclapi2.bangbang93.com/assets" + path);
                        break;
                }
            }
            catch { }
            return result;
        }
    }
}
