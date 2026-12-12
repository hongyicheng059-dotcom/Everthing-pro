using System;
using System.Collections.Generic;
using EverythingSearch.Models;

namespace EverythingSearch.Services
{
    /// <summary>
    /// 双轨合并：软件结果永远排在前（命中更"意图明确"），文件结果按 Everything 的排序接在后面，
    /// 按路径去重后截断到上限。
    /// </summary>
    public static class CompositeItemsProvider
    {
        public static List<SearchItem> Merge(
            IReadOnlyList<SearchItem> apps,
            IReadOnlyList<string> files,
            int maxResults
        )
        {
            var merged = new List<SearchItem>(maxResults);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var app in apps)
            {
                if (merged.Count >= maxResults)
                    return merged;

                if (seen.Add(app.Target))
                    merged.Add(app);
            }

            foreach (var file in files)
            {
                if (merged.Count >= maxResults)
                    break;

                if (string.IsNullOrWhiteSpace(file) || !seen.Add(file))
                    continue;

                merged.Add(
                    new SearchItem
                    {
                        Name = System.IO.Path.GetFileName(file),
                        Detail = System.IO.Path.GetDirectoryName(file) ?? file,
                        Target = file,
                        Glyph = "\uE8A5", // Segoe 图标：文件
                        IsApp = false,
                    }
                );
            }

            return merged;
        }
    }
}
