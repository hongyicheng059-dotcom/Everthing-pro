namespace EverythingSearch.Models
{
    /// <summary>一条可被打开的结果，软件与文件共用同一模型。</summary>
    public sealed class SearchItem
    {
        public required string Name { get; init; }

        /// <summary>副标题：软件显示“应用程序”，文件显示所在目录。</summary>
        public required string Detail { get; init; }

        /// <summary>用于启动的完整路径（文件 / 快捷方式 / exe）。</summary>
        public required string Target { get; init; }

        public required string Glyph { get; init; }

        public bool IsApp { get; init; }

        /// <summary>软件名全拼（如 微信 → weixin），仅软件条目有值，用于拼音搜索。</summary>
        public string PinyinFull { get; init; } = string.Empty;

        /// <summary>软件名拼音首字母（如 微信 → wx），仅软件条目有值，用于拼音搜索。</summary>
        public string PinyinInitials { get; init; } = string.Empty;
    }
}
