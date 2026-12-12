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

        public static string CurrentExePath
        {
            get
            {
                try
                {
                    var path = Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path))
                        return path;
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
                    key.SetValue(ValueName, "\"" + CurrentExePath + "\"", RegistryValueKind.String);
                else
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            catch
            {
                // 注册表被策略锁住时静默失败，不影响程序本身。
            }
        }
    }
}
