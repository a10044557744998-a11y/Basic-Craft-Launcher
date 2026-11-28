<div align="center">

# <img width="128" height="128" alt="launcher_icon" src="https://github.com/user-attachments/assets/aafe6376-5c85-4a48-bb34-ca8d2893c0d9" />
 Basic Craft Launcher

**把「下载版本、装 Mod、开游戏、和朋友联机」串成一条线的 Minecraft 启动器**

`v1.0.1` · `Windows 10 / 11` · `C# + WPF` · `.NET 10`

**网站**

`bcl.qingserver.top`

</div>

---

## 一句话

> 界面干净、操作直接：主页点一下就能进游戏，需要折腾的东西（版本、Java、Mod、联机）都收在各自的页签里，不堆在一屏上。

### 速览

| 项目 | 内容 |
|---|---|
| 名称 | Basic Craft Launcher（BCL） |
| 当前版本 | v1.0.1 |
| 运行平台 | Windows 10 / 11（x64） |
| 技术栈 | C# · WPF · .NET 10 |
| 界面语言 | 简体中文 / English（日志同步翻译） |

---

## 界面一览

主页只做三件事：

- **启动游戏**：选中版本后一键启动，内存、Java、窗口参数按版本配置自动套用。
- **选择版本**：左侧是 `.minecraft` 目录侧栏，点哪个目录就列哪个目录下的版本；底部「添加 .minecraft 文件夹」把新目录收进来。
- **版本设置**：独立的版本设置页，配置按版本分别保存。

### 游戏设置页

<img width="1020" height="660" alt="01-设置游戏" src="https://github.com/user-attachments/assets/25b529fc-4c03-49ba-aad6-87292c66b444" />


启动选项一屏看全：默认版本隔离、游戏窗口标题、自定义信息、启动器可见性、进程优先级、窗口大小；下面是 Java 设置与内存分配。

### 个性化页

<img width="1020" height="660" alt="02-个性化" src="https://github.com/user-attachments/assets/4a1e8e84-3b7e-489f-b780-de6a6ea6d8af" />


### 联机页（陶瓦联机）

<img width="1020" height="660" alt="03-联机" src="https://github.com/user-attachments/assets/c604e4c5-63da-45cf-847e-b0cf3e723433" />


- **创建房间 / 加入房间**两条路，底层是陶瓦（Terracotta）。
- 可调：自动检测、启动时复用已运行的陶瓦实例、退出启动器时关闭陶瓦、核心路径、探测超时。
- 页面底部注明「陶瓦联机提供支持」。

### 更新页

<img width="1020" height="660" alt="04-更新" src="https://github.com/user-attachments/assets/205f840b-3516-41cb-b765-7d4f7d99706d" />


### 鸣谢页

<img width="1020" height="660" alt="05-鸣谢" src="https://github.com/user-attachments/assets/daae3a1b-03e3-40ed-949f-8597efbd6d6e" />

---

## 功能清单

### 下载

| 分区 | 内容 |
|---|---|
| 游戏 | 官方版本清单（Mojang，内置 BMCLAPI 镜像加速），Forge 等加载器安装 |
| Mod · 整合包 · 资源包 · 光影 · 世界 · 数据包 | 按分类浏览下载，资源来自 CurseForge 与 Modrinth |
| 收藏夹 | 自建分类收藏，支持打开与删除 |

- 详情页给图标、加载器标签和简介，再按「游戏版本 → 模组版本」下拉选具体版本下载。
- 资源声明了前置依赖时，详情页会提示缺哪些前置。

### 账户

| 类型 | 说明 |
|---|---|
| 离线 | 起个名字直接进游戏 |
| 微软正版 | 设备码登录 |
| 统一通行证 | Nide8 |
| 第三方认证 | Yggdrasil（自填认证服务器地址） |

### 个性化

| 项目 | 可选项 |
|---|---|
| 背景 | 默认 / 自定义颜色 / 图片 / 视频 |
| 背景模糊 | 可调 |
| 面板效果 | 不透明度 · 模糊可调 |
| 背景音乐 | 选本地音频、自动播放开关、音量 |
| 桌面悬浮球 | 开 / 关（拖动吸附屏幕边缘，悬停出快捷菜单） |
| 主页显示 | 默认界面 / 网页 |
| 恢复默认 | 一键还原全部外观设置 |

悬浮球的用处：不唤起主窗口，直接从球上打开「选择版本」「版本设置」这类纯导航页。

### 设置 · 游戏

- **Java**：自动匹配（按游戏版本挑最合适的）/ 手动指定 / 重新扫描；本机没有够格的 Java 时，从 Adoptium 自动下载对应 JRE。
- **内存**：自动 / 自定义分配，可选「启动游戏前进行内存优化」。
- **版本隔离**：默认开启。
- **进程优先级**：低 / 低于正常 / 正常 / 高于正常 / 高 / 实时。
- **窗口**：窗口大小、全屏、跟随启动器。
- **启动参数**：可自定义追加。

### 设置 · 其他

- **界面语言**：简体中文 / English，切英文后日志也会跟着翻译。
- **文件名格式**、**Mod 管理样式**、**社区资源**入口。

### 更多

帮助 · 关于与鸣谢 · 反馈 · 更新 · 日志（含控制台输出）

---

## 更新方式

只有两档，都基于 GitHub Release 的 zip 包：

| 选项 | 行为 |
|---|---|
| 自动更新（保持最新） | 启动后静默检查 → 下载 → 装完自动重启，全程不弹框 |
| 发现新版本时提醒我 | 启动后检查一次，有新版本弹框问「现在更新吗」，你点确认才开始装 |

区别只有一件事：**发现新版本之后，装还是不装。**

---

## 数据与文件

| 项目 | 位置 |
|---|---|
| 程序 | `Basic Craft Launcher.exe` |
| 配置 | `bcl_config.json` |
| 运行日志 | `%APPDATA%\BasicCraftLauncher\bcl.log` |
| 崩溃日志 | `%APPDATA%\BasicCraftLauncher\crash.log` |

配置里的 `UpdateMode`：`1` = 发现新版本时提醒，`2` = 自动更新。

---

## 技术栈

| 部分 | 实现 |
|---|---|
| 界面 | WPF，自定义标题栏、卡片式分区、页面转场 |
| 启动核心 | 自研 `BclLauncher_Core`：版本链解析 → 库与资源补全 → 参数拼装 → 进程拉起 |
| 下载 | 官方清单 + BMCLAPI 镜像；资源站 CurseForge / Modrinth |
| 联机 | 陶瓦联机（burningtnt/Terracotta） |
| 更新 | GitHub Release 的 zip 包 + 覆盖重启 |
| 图标 | SVG（SharpVectors）+ 本地 PNG 资源，运行时不联网取图 |

---

## 特别鸣谢

| 谁 | 为什么 |
|---|---|
| Shiyuan | 提供了 AI Token 和 Key |
| awa_Eric | 提供了陶瓦联机文档 |
| CurseForge · Modrinth | 提供了下载资源 |
| 陶瓦联机 | 提供了联机功能 |
| 豆包 · DeepSeek | 参与代码编辑 |
| Font Awesome | 提供了图标 |
| Visual Studio | 开发工具 |

---

<p align="right"><sub>BCL · v1.0.1</sub></p>
