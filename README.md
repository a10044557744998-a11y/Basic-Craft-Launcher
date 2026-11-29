<p align="center">
<a href="https://ifdian.net/a/w1155">
<img width="3312" height="244" alt="top" src="https://github.com/user-attachments/assets/4130a8a6-a31c-4aba-8e8e-3c1262e9bc32" />
  </a>
   <a href="https://bcl.qingserver.top">
  <img width="2172" height="724" alt="header" src="https://github.com/user-attachments/assets/7c77bff6-6333-4a9c-b840-86602c4e9e5d" />
  </a>
</p>
<p align="start">

<p align="start">
  <a href="https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/releases"><img src="https://img.shields.io/github/v/release/a10044557744998-a11y/Basic-Craft-Launcher?display_name=tag&label=%E5%8F%91%E5%B8%83&logo=github&logoColor=white&color=ff007f&style=for-the-badge" alt="最新发布"></a>
  <a href="https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/releases"><img src="https://img.shields.io/github/downloads/a10044557744998-a11y/Basic-Craft-Launcher/total?label=%E4%B8%8B%E8%BD%BD%E9%87%8F&logo=github&logoColor=white&color=388bfd&style=for-the-badge" alt="下载量"></a>
  <a href="https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/stargazers"><img src="https://img.shields.io/github/stars/a10044557744998-a11y/Basic-Craft-Launcher?label=%E6%98%9F%E6%A0%87&logo=github&logoColor=white&color=eac54f&style=for-the-badge" alt="星标"></a>
  <img src="https://img.shields.io/badge/%E8%AE%B8%E5%8F%AF%E8%AF%81-GPL--3.0-9d4edd?style=for-the-badge" alt="许可证">
  <img src="https://img.shields.io/static/v1?label=%E5%B9%B3%E5%8F%B0&message=Windows%2010%20%2F%2011%20x64&color=0078d4&logo=windows&logoColor=white&style=for-the-badge" alt="平台">
  <img src="https://img.shields.io/static/v1?label=.NET&message=10&color=512bd4&logo=dotnet&logoColor=white&style=for-the-badge" alt=".NET">
  <a href="https://bcl.qingserver.top"><img src="https://img.shields.io/static/v1?label=%E5%AE%98%E7%BD%91&message=bcl.qingserver.top&color=38ce8f&logo=globe&logoColor=white&style=for-the-badge" alt="官网"></a>
  <a href="https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/issues"><img src="https://img.shields.io/github/issues/a10044557744998-a11y/Basic-Craft-Launcher?label=%E5%8F%8D%E9%A6%88&logo=github&logoColor=white&color=orange&style=for-the-badge" alt="反馈"></a>
</p>

---

## 纯粹、极简，专为 Minecraft 打造

<a href="https://bcl.qingserver.top">Basic Craft Launcher</a>（BCL）是一款开源、面向 Windows 10 / 11 的 Minecraft 启动器与实例管理器，支持 Java 版，覆盖从游戏安装、账户登录到资源查找与联机开房的一整条流程。

界面只留五个页签：**主页 · 下载 · 联机 · 设置 · 更多**。需要折腾的东西（版本、Java、Mod、联机）各在各的页签里，不堆在一屏上；主页只做三件事——启动游戏、选择版本、版本设置。

## 下载

从 [Releases](https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/releases) 下载最新版本：

| 平台                    | 正式版                                                                                                     | 说明                     |
| ----------------------- | ---------------------------------------------------------------------------------------------------------- | ------------------------ |
| **Windows 10 / 11 x64** | [Windows_x64.zip](https://github.com/a10044557744998-a11y/Basic-Craft-Launcher/releases/latest/download/Windows_x64.zip) | 解压到任意目录，双击 exe |

> [!IMPORTANT]
> 需要 **.NET 10 Desktop Runtime（x64）**。没装的话程序起不来，先到 [.NET 10 下载页](https://dotnet.microsoft.com/download/dotnet/10.0) 装好 Desktop Runtime 再运行。
>
> 启动器是便携式的：配置、账户都写在程序自己所在的目录里，换台机器把整个文件夹拷走就能接着用。

## 界面

### 游戏设置

<img width="1020" height="660" alt="01-settings-game" src="https://github.com/user-attachments/assets/8445bc3f-5e94-44b7-b5fb-ec3b90a28c38" />

启动选项一屏看全：版本隔离、游戏窗口标题、自定义信息、启动器可见性、进程优先级、窗口大小；下面是 Java 设置与内存分配。

### 个性化

<img width="1020" height="660" alt="02-personalize" src="https://github.com/user-attachments/assets/b254517a-fe9e-4e88-ba05-182c49bb5550" />

### 联机 · 陶瓦

<img width="1020" height="660" alt="03-multiplayer" src="https://github.com/user-attachments/assets/d027df67-770e-466e-823d-4723acb9249a" />

### 更新

<img width="1020" height="660" alt="04-update" src="https://github.com/user-attachments/assets/1b7d9abf-3f97-4386-8071-7f6a55d4e356" />

### 鸣谢

<img width="1020" height="660" alt="05-thanks" src="https://github.com/user-attachments/assets/badb2cc7-99b1-48cf-b58e-f56942fd2938" />

## 功能

### 游戏管理

- 主页一键启动，内存、Java、窗口参数按版本配置自动套用
- 多个 `.minecraft` 目录：左侧侧栏列出每个目录下的版本，点哪个目录就切哪个
- 版本设置独立成页，配置按版本分别保存（默认开启版本隔离）
- 启动前可选做一次内存优化

### 资源安装

- 原版版本清单取自 Mojang，内置 BMCLAPI 镜像加速；Forge 安装走镜像 + 官方双源
- 模组、整合包、资源包、光影、数据包、世界按分类浏览，资源来自 CurseForge 与 Modrinth
- 详情页给图标、加载器标签和简介，按「游戏版本 → 模组版本」两级下拉选具体文件
- 资源声明了前置依赖时，详情页会提示缺哪些前置
- 收藏夹：自建分类收藏，支持打开与删除

### 账户登录

| 类型         | 说明                          |
| ------------ | ----------------------------- |
| 离线         | 起个名字直接进游戏            |
| 微软正版     | 设备码登录                    |
| 统一通行证   | Nide8                         |
| 第三方认证   | Yggdrasil（自填认证服务器地址） |

账户文件在磁盘上是 DPAPI 加密的，明文令牌不会直接躺在硬盘上。

### 联机

- **创建房间 / 加入房间**两条路，底层是陶瓦（Terracotta）
- 可选自动检测、启动时复用已运行的陶瓦实例、退出启动器时关闭陶瓦、自定义核心路径、探测超时
- 陶瓦组件缺了会自动下载并校验 SHA256

### 个性化

| 项目       | 可选项                                            |
| ---------- | ------------------------------------------------- |
| 背景       | 默认 / 自定义颜色 / 图片 / 视频                   |
| 背景模糊   | 可调                                              |
| 面板效果   | 不透明度 · 模糊可调                               |
| 背景音乐   | 选本地音频、自动播放开关、音量                    |
| 桌面悬浮球 | 开 / 关，拖动吸边，悬停出快捷菜单                 |
| 主页显示   | 默认界面 / 网页（WebView2）                       |
| 恢复默认   | 一键还原全部外观设置                              |

悬浮球的用处：不唤起主窗口，直接从球上打开「选择版本」「版本设置」这类纯导航页。

### 设置 · 游戏

- **Java**：自动匹配（按游戏版本挑最合适的 JRE）/ 手动指定 / 重新扫描；本机没有够格的 Java 时，从 Adoptium 自动下载
- **内存**：自动 / 自定义分配
- **进程优先级**：低 · 低于正常 · 正常 · 高于正常 · 高 · 实时
- **窗口**：窗口大小、全屏、跟随启动器
- **启动参数**：可自定义追加

### 设置 · 其他

界面语言（简体中文 / English，切英文后日志也跟着翻译）、文件名格式、Mod 管理样式、社区资源入口。

### 更多

帮助 · 关于与鸣谢 · 反馈 · 更新 · 日志（含控制台输出）。

## 更新方式

只有两档，都基于 GitHub Release 的 zip 包：

| 选项                   | 行为                                                             |
| ---------------------- | ---------------------------------------------------------------- |
| 自动更新（保持最新）   | 启动后静默检查 → 下载 → 校验 SHA256 → 装完自动重启，全程不弹框   |
| 发现新版本时提醒我     | 启动后检查一次，有新版本弹框问「现在更新吗」，点确认才开始装     |

装更新前会先把旧 exe 备份成 `.bak`，新版本起不来可以手动改回来。

## 数据与文件

| 项目     | 位置                                              |
| -------- | ------------------------------------------------- |
| 程序     | `Basic Craft Launcher.exe`                        |
| 配置     | `bcl_config.json`（程序目录）                     |
| 账户     | `accounts.lg`（程序目录，DPAPI 加密）             |
| 账户缓存 | `account_cache.json`（程序目录）                  |
| 运行日志 | `%APPDATA%\BasicCraftLauncher\bcl.log`            |

配置里的 `UpdateMode`：`1` = 发现新版本时提醒，`2` = 自动更新。

## 从源代码运行

需要 **Windows 10 / 11** 与 **.NET 10 SDK**。

```bash
git clone https://github.com/a10044557744998-a11y/Basic-Craft-Launcher.git
cd Basic-Craft-Launcher
dotnet build "Basic Craft Launcher.csproj" -c Release
dotnet run --project "Basic Craft Launcher.csproj" -c Release
```

构建产物在 `bin\Release\net10.0-windows10.0.19041.0\`，把那个目录整个拷出来就是可以用的启动器。

也可以用 Visual Studio 打开 `Basic Craft Launcher.slnx` 直接调试。发布配置在 `Properties\PublishProfiles\`。

## 技术栈

| 部分     | 实现                                                                       |
| -------- | -------------------------------------------------------------------------- |
| 界面     | WPF + HandyControl，自定义标题栏、卡片式分区、页面转场                      |
| 启动核心 | 自研 `BclLauncher_Core`：版本链解析 → 库与资源补全 → 参数拼装 → 进程拉起    |
| 下载     | 官方清单 + BMCLAPI 镜像；资源站 CurseForge（`mod.mcimirror.top` 镜像）/ Modrinth |
| 认证     | 微软设备码 · Nide8 · Yggdrasil（authlib-injector）                          |
| 联机     | 陶瓦联机（Terracotta）                                                     |
| 更新     | GitHub Release 的 zip 包 + SHA256 校验 + 覆盖重启                          |
| 图标     | SVG（SharpVectors）+ 本地 PNG，运行时不联网取图                            |

## 致谢

| 谁 / 什么              | 为什么                                     |
| ---------------------- | ------------------------------------------ |
| Shiyuan                | 提供了 AI Token 和 Key                     |
| awa_Eric               | 提供了陶瓦联机文档                         |
| [陶瓦联机](https://github.com/burningtnt/Terracotta) | 提供了联机功能            |
| CurseForge · Modrinth  | 提供了下载资源                             |
| [BMCLAPI](https://bmclapi2.bangbang93.com) | 提供了国内下载镜像      |
| [Adoptium](https://adoptium.net) | 提供了 Java 运行时               |
| Font Awesome           | 提供了图标                                 |
| 豆包 · DeepSeek        | 参与代码编辑                               |
| Visual Studio          | 开发工具                                   |

界面与官网的设计取舍受到 [PCL-CE](https://github.com/PCL-Community/PCL-CE)、[HMCL](https://github.com/HMCL-dev/HMCL) 等启动器实践的启发，代码与实现均为独立完成。

## 许可证

本项目以 [GNU General Public License v3.0](LICENSE) 发布。

Basic Craft Launcher 是独立开发的第三方项目，与 Mojang Studios、Microsoft 没有从属或合作关系。Minecraft 是 Microsoft 的商标。

---

<p align="right"><sub>BCL · v1.0.1</sub></p>
