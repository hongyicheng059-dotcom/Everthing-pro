using System;
using System.Diagnostics;
using System.IO;

namespace EverythingSearch.Services
{
    /// <summary>
    /// 统一的结果启动逻辑：绝对不静默失败，任何异常都写日志并向上抛。
    /// 直接 ShellExecute 失败时，退回 explorer.exe 打开（它能处理 .lnk、UWP、库和文件关联）。
    /// </summary>
    public static class LaunchService
    {
        private static readonly object Gate = new();

        public static string LogPath
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "EverythingSearch"
                );
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, "launch.log");
            }
        }

        public static void Log(string message)
        {
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(
                        LogPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine
                    );
                }
            }
            catch
            {
                // 日志本身失败不影响启动流程。
            }

            Debug.WriteLine("[launch] " + message);
        }

        /// <summary>启动一个文件 / 快捷方式 / 目录。失败时抛出带目标路径的异常。</summary>
        public static void Launch(string target)
        {
            var path = (target ?? string.Empty).Trim().Trim('"');
            if (path.Length == 0)
                throw new ArgumentException("目标路径为空");

            Log("attempt: " + path);

            try
            {
                StartDirect(path);
                Log("ok(direct)");
                return;
            }
            catch (Exception ex)
            {
                Log("direct failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            try
            {
                StartViaExplorer(path);
                Log("ok(explorer)");
                return;
            }
            catch (Exception ex)
            {
                Log("explorer failed: " + ex.GetType().Name + ": " + ex.Message);
                throw new InvalidOperationException(
                    "无法启动：" + path + " (" + ex.Message + ")",
                    ex
                );
            }
        }

        private static void StartDirect(string path)
        {
            if (Directory.Exists(path))
            {
                StartViaExplorer(path);
                return;
            }

            if (!File.Exists(path))
                throw new FileNotFoundException("找不到目标：" + path, path);

            var psi = new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty,
            };

            using var process = Process.Start(psi);
        }

        private static void StartViaExplorer(string path)
        {
            var psi = new ProcessStartInfo("explorer.exe", "\"" + path + "\"")
            {
                UseShellExecute = true,
            };

            using var process = Process.Start(psi);
        }
    }
}
