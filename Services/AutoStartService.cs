using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace EverythingSearch.Services
{
    /// <summary>通过 HKCU\...\Run 注册表项实现开机自启。</summary>
    public static class AutoStartService
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Everything Pro";

        /// <summary>开机自启时带这个参数启动：只驻留托盘，不主动弹搜索框。</summary>
        public const string SilentSwitch = "--silent";

        public static string CurrentExePath
        {
            get
            {
                // 单文件发布时 Environment.ProcessPath 就是 exe 自身；用不了再退回 MainModule。
                var path = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(path) &&
                    !string.Equals(Path.GetFileNameWithoutExtension(path), "dotnet", StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }

                try
                {
                    var module = Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(module))
                        return module;
                }
                catch
                {
                    // 取不到就退回程序集位置。
                }

                return Path.Combine(AppContext.BaseDirectory, "EverythingSearch.exe");
            }
        }

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
                var value = key?.GetValue(ValueName) as string;
                return !string.IsNullOrWhiteSpace(value);
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
                if (key == null)
                    return;

                if (enabled)
                {
                    // 带 --silent：登录后只驻留托盘，不弹搜索框；用户双击 exe 时才弹窗。
                    key.SetValue(
                        ValueName,
                        "\"" + CurrentExePath + "\" " + SilentSwitch,
                        RegistryValueKind.String
                    );
                }
                else
                {
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                }
            }
            catch
            {
                // 注册表被策略锁住时静默失败，不影响程序本身。
            }
        }
    }
}
