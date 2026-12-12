using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;

namespace EverythingSearch.Services
{
    /// <summary>热键字符串与 Win32 修饰符/虚拟键之间的互转。</summary>
    public static class HotkeyHelper
    {
        public const uint ModAlt = 0x0001;
        public const uint ModControl = 0x0002;
        public const uint ModShift = 0x0004;
        public const uint ModWin = 0x0008;

        public static bool TryParse(string? spec, out uint modifiers, out uint virtualKey)
        {
            modifiers = 0;
            virtualKey = 0;

            if (string.IsNullOrWhiteSpace(spec))
                return false;

            var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
                return false;

            for (var i = 0; i < parts.Length; i++)
            {
                var token = parts[i];
                var isLast = i == parts.Length - 1;

                if (!isLast)
                {
                    switch (token.ToUpperInvariant())
                    {
                        case "CTRL":
                        case "CONTROL":
                            modifiers |= ModControl;
                            break;
                        case "ALT":
                            modifiers |= ModAlt;
                            break;
                        case "SHIFT":
                            modifiers |= ModShift;
                            break;
                        case "WIN":
                        case "WINDOWS":
                            modifiers |= ModWin;
                            break;
                        default:
                            return false;
                    }
                }
                else
                {
                    if (!Enum.TryParse<Key>(token, true, out var key))
                        return false;

                    virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
                    if (virtualKey == 0)
                        return false;
                }
            }

            return modifiers != 0 && virtualKey != 0;
        }

        public static string Format(uint modifiers, uint virtualKey)
        {
            var builder = new StringBuilder();

            if ((modifiers & ModControl) != 0)
                builder.Append("Ctrl+");
            if ((modifiers & ModAlt) != 0)
                builder.Append("Alt+");
            if ((modifiers & ModShift) != 0)
                builder.Append("Shift+");
            if ((modifiers & ModWin) != 0)
                builder.Append("Win+");

            var key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
            builder.Append(key.ToString());
            return builder.ToString();
        }

        /// <summary>把一次按键事件转成 Ctrl+Alt+X 形式的字符串；纯修饰键返回 null。</summary>
        public static string? FromKeyEvent(Key key, ModifierKeys modifiers)
        {
            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin ||
                key == Key.System || key == Key.None)
            {
                return null;
            }

            var text = new StringBuilder();
            if ((modifiers & ModifierKeys.Control) != 0)
                text.Append("Ctrl+");
            if ((modifiers & ModifierKeys.Alt) != 0)
                text.Append("Alt+");
            if ((modifiers & ModifierKeys.Shift) != 0)
                text.Append("Shift+");
            if ((modifiers & ModifierKeys.Windows) != 0)
                text.Append("Win+");

            text.Append(key.ToString());
            return text.ToString();
        }
    }
}
