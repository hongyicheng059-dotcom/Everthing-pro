using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EverythingSearch.Models;
using Microsoft.Win32;

namespace EverythingSearch.Services
{
    /// <summary>
    /// 软件轨：启动时把开始菜单、桌面、注册表 App Paths 里的应用条目读进内存，
    /// 之后每次输入只在内存里做匹配，速度基本只取决于字符串比较。
    /// </summary>
    public sealed class AppSearchService
    {
        private static readonly string[] ExcludedNameParts =
        {
            "卸载",
            "Uninstall",
            "Readme",
            "帮助",
            "Help",
            "更新",
            "Update",
        };

        private readonly List<AppEntry> _entries = new();
        private readonly object _gate = new();

        public int Count
        {
            get
            {
                lock (_gate)
                    return _entries.Count;
            }
        }

        public void Load()
        {
            var found = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var directory in GetShortcutDirectories())
            {
                try
                {
                    if (!Directory.Exists(directory))
                        continue;

                    foreach (var file in Directory.EnumerateFiles(directory, "*.lnk", SearchOption.AllDirectories))
                    {
                        var name = Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrWhiteSpace(name) || IsExcluded(name))
                            continue;

                        if (!found.ContainsKey(name))
                            found[name] = new AppEntry(name, file, false);
                    }
                }
                catch (Exception)
                {
                    // 权限不足或目录被删时直接跳过，不影响其它目录。
                }
            }

            foreach (var entry in ReadAppPaths())
            {
                if (!found.ContainsKey(entry.Name))
                    found[entry.Name] = entry;
            }

            lock (_gate)
            {
                _entries.Clear();
                _entries.AddRange(found.Values);
            }
        }

        public IReadOnlyList<SearchItem> Search(string term, int maxResults)
        {
            if (string.IsNullOrWhiteSpace(term))
                return Array.Empty<SearchItem>();

            var scored = new List<(int Score, AppEntry Entry)>();

            lock (_gate)
            {
                foreach (var entry in _entries)
                {
                    var score = Score(entry.Name, term);
                    if (score >= 0)
                        scored.Add((score, entry));
                }
            }

            return scored
                .OrderBy(x => x.Score)
                .ThenBy(x => x.Entry.Name.Length)
                .Take(maxResults)
                .Select(x => new SearchItem
                {
                    Name = x.Entry.Name,
                    Detail = x.Entry.IsStore ? "应用程序（Microsoft Store）" : "应用程序",
                    Target = x.Entry.Target,
                    Glyph = "\uE71D", // Segoe 图标：应用
                    IsApp = true,
                })
                .ToList();
        }

        private static int Score(string name, string term)
        {
            if (name.Equals(term, StringComparison.OrdinalIgnoreCase))
                return 0;

            if (name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                return 1;

            var index = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return -1;

            // 命中词首（例如 "code" 命中 "Visual Studio Code"）排在纯包含之前。
            return index > 0 && char.IsWhiteSpace(name[index - 1]) ? 2 : 3;
        }

        private static bool IsExcluded(string name)
        {
            foreach (var part in ExcludedNameParts)
            {
                if (name.Contains(part, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static IEnumerable<string> GetShortcutDirectories()
        {
            yield return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                "Programs"
            );
            yield return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs"
            );
            yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        }

        private static IEnumerable<AppEntry> ReadAppPaths()
        {
            var roots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths",
            };

            foreach (var root in roots)
            {
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                {
                    RegistryKey? key = null;
                    try
                    {
                        key = hive.OpenSubKey(root);
                        if (key == null)
                            continue;

                        foreach (var subKeyName in key.GetSubKeyNames())
                        {
                            RegistryKey? subKey = null;
                            try
                            {
                                subKey = key.OpenSubKey(subKeyName);
                                if (subKey?.GetValue(null) is not string target)
                                    continue;

                                if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
                                    continue;

                                var name = Path.GetFileNameWithoutExtension(subKeyName);
                                if (string.IsNullOrWhiteSpace(name) || IsExcluded(name))
                                    continue;

                                yield return new AppEntry(name, target, false);
                            }
                            finally
                            {
                                subKey?.Dispose();
                            }
                        }
                    }
                    finally
                    {
                        key?.Dispose();
                    }
                }
            }
        }

        private sealed record AppEntry(string Name, string Target, bool IsStore);
    }
}
