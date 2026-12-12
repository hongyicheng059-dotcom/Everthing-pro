using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace EverythingSearch.Services
{
    /// <summary>
    /// 桌面快捷方式自愈：缺失或指向的不是当前 exe 时重建，
    /// 保证双击“Everything Pro”总能启动（或唤醒）本程序。
    /// </summary>
    public static class ShortcutService
    {
        private const string LinkName = "Everything Pro.lnk";

        public static void EnsureDesktopShortcut()
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    return;

                // 调试时用 "dotnet xxx.dll" 启动，此时进程路径是 dotnet.exe，不能拿来建快捷方式。
                if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
                    return;

                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(desktop))
                    return;

                var linkPath = Path.Combine(desktop, LinkName);

                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                    return;

                object? shell = null;
                object? shortcut = null;
                try
                {
                    shell = Activator.CreateInstance(shellType);
                    if (shell == null)
                        return;

                    shortcut = shellType.InvokeMember(
                        "CreateShortcut",
                        BindingFlags.InvokeMethod,
                        null,
                        shell,
                        new object[] { linkPath }
                    );
                    if (shortcut == null)
                        return;

                    var currentTarget = GetProperty(shortcut, "TargetPath") as string;
                    if (File.Exists(linkPath) &&
                        string.Equals(currentTarget, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    SetProperty(shortcut, "TargetPath", exe);
                    SetProperty(shortcut, "WorkingDirectory", Path.GetDirectoryName(exe) ?? string.Empty);
                    SetProperty(shortcut, "IconLocation", exe + ",0");
                    SetProperty(shortcut, "Description", "Everything Pro");
                    Invoke(shortcut, "Save");
                }
                finally
                {
                    if (shortcut != null)
                        Marshal.FinalReleaseComObject(shortcut);

                    if (shell != null)
                        Marshal.FinalReleaseComObject(shell);
                }
            }
            catch
            {
                // 快捷方式只是便捷入口，创建失败不影响主程序。
            }
        }

        private static object? GetProperty(object target, string name)
        {
            return target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }

        private static void SetProperty(object target, string name, object value)
        {
            target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });
        }

        private static void Invoke(object target, string name)
        {
            target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, null);
        }
    }
}
