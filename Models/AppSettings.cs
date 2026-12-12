using System.Collections.Generic;

namespace EverythingSearch.Models
{
    /// <summary>用户配置，持久化到 %APPDATA%\EverythingSearch\settings.json。</summary>
    public sealed class AppSettings
    {
        public string Theme { get; set; } = "Dark";

        /// <summary>0-100，映射到窗口宽度 400-800。</summary>
        public int Size { get; set; } = 50;

        /// <summary>Top / Bottom。</summary>
        public string Position { get; set; } = "Top";

        /// <summary>形如 Ctrl+Alt+Space，空字符串表示不注册全局热键。</summary>
        public string Hotkey { get; set; } = "";

        /// <summary>用户拖动后的位置；为空则按 Position 自动摆放。</summary>
        public double? ManualX { get; set; }

        public double? ManualY { get; set; }

        /// <summary>是否随 Windows 启动（写 HKCU Run 项）。</summary>
        public bool AutoStart { get; set; }
    }
}
