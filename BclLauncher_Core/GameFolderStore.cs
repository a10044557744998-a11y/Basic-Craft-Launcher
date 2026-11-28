using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BclLauncher_Core
{
    /// <summary>
    /// 游戏文件夹（.minecraft）列表 + 当前选中项。
    ///
    /// 「选择版本」页左侧侧边栏就是这份列表：每项是一个 .minecraft 目录，
    /// 点哪个就列出哪个目录下的 versions；底部「添加 .minecraft 文件夹」把新目录加进来。
    ///
    /// 持久化位置：%APPDATA%\BasicCraftLauncher\bcl_game_folders.json
    /// （与其它配置（bcl_game.json / bcl_language.json）同目录，便于统一备份）
    /// </summary>
    public static class GameFolderStore
    {
        private sealed class Model
        {
            public List<string> Folders { get; set; } = new();
            public string Selected { get; set; } = "";

            /// <summary>
            /// 默认目录（启动器目录下的 .minecraft）是否已经并入过侧边栏。
            /// 只迁移一次：之后用户手动把这一项移除掉，也尊重用户的选择，不再加回来。
            /// </summary>
            public bool DefaultMigrated { get; set; } = false;
        }

        private static readonly object _lock = new object();
        private static Model? _model;

        private static string ConfigDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BasicCraftLauncher");

        public static string FilePath => Path.Combine(ConfigDir, "bcl_game_folders.json");

        private static Model Data
        {
            get
            {
                lock (_lock)
                {
                    if (_model == null) _model = LoadCore();
                    return _model;
                }
            }
        }

        /// <summary>当前选中的 .minecraft 目录（可能是空串：还没初始化）。</summary>
        public static string Selected
        {
            get { lock (_lock) { return Data.Selected ?? ""; } }
        }

        /// <summary>
        /// 保证默认目录（启动器目录下的 .minecraft）在列表里、且列表不为空，返回当前全部目录。
        /// 默认目录固定放在第一项（老配置升级时自动并入一次）。
        /// </summary>
        public static List<string> EnsureDefaults()
        {
            lock (_lock)
            {
                var m = Data;
                var def = GameDirs.LegacyMcDir();   // 会在启动器目录下建出 .minecraft
                bool dirty = false;

                if (!m.DefaultMigrated)
                {
                    if (!m.Folders.Any(f => string.Equals(f, def, StringComparison.OrdinalIgnoreCase)))
                        m.Folders.Insert(0, def);
                    m.DefaultMigrated = true;
                    dirty = true;
                }

                if (m.Folders.Count == 0)
                {
                    m.Folders.Add(def);
                    dirty = true;
                }

                if (string.IsNullOrWhiteSpace(m.Selected))
                {
                    m.Selected = m.Folders[0];
                    dirty = true;
                }

                if (dirty) SaveCore(m);
                return m.Folders.ToList();
            }
        }

        /// <summary>切换当前目录。</summary>
        public static void Select(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            lock (_lock)
            {
                var m = Data;
                m.Selected = path;
                SaveCore(m);
            }
        }

        /// <summary>添加目录（已存在则只切换过去）。返回是否为新加。</summary>
        public static bool Add(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            lock (_lock)
            {
                var m = Data;
                var exists = m.Folders.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
                if (!exists) m.Folders.Add(path);
                m.Selected = path;
                SaveCore(m);
                return !exists;
            }
        }

        /// <summary>移除目录（不允许移除最后一个）。返回是否移除成功。</summary>
        public static bool Remove(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            lock (_lock)
            {
                var m = Data;
                m.Folders.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
                if (m.Folders.Count == 0) m.Folders.Add(GameDirs.LegacyMcDir());
                if (string.Equals(m.Selected, path, StringComparison.OrdinalIgnoreCase))
                    m.Selected = m.Folders[0];
                SaveCore(m);
                return true;
            }
        }

        private static Model LoadCore()
        {
            var m = new Model();
            try
            {
                if (!File.Exists(FilePath)) return m;
                var parsed = JsonSerializer.Deserialize<Model>(File.ReadAllText(FilePath));
                if (parsed == null) return m;
                if (parsed.Folders != null)
                    m.Folders = parsed.Folders.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                m.Selected = parsed.Selected ?? "";
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"读取游戏文件夹配置失败：{ex.Message}");
            }
            return m;
        }

        private static void SaveCore(Model m)
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                File.WriteAllText(FilePath,
                    JsonSerializer.Serialize(m, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"保存游戏文件夹配置失败：{ex.Message}");
            }
        }
    }
}
