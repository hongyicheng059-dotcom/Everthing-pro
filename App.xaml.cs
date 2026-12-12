using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace EverythingSearch
{
    public partial class App : Application
    {
        private const string MutexName = @"Local\EverythingSearch.SingleInstance";
        private const string ShowEventName = @"Local\EverythingSearch.Show";

        private Mutex? _mutex;
        private EventWaitHandle? _showSignal;
        private MainWindow? _mainWindow;
        private WinForms.NotifyIcon? _tray;
        private WinForms.ToolStripMenuItem? _showItem;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (e.Args.Length > 0 && string.Equals(e.Args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                RunSelfTest();
                Shutdown();
                return;
            }

            // 无人值守启动测试：--launch-test <关键词>
            if (e.Args.Length > 1 && string.Equals(e.Args[0], "--launch-test", StringComparison.OrdinalIgnoreCase))
            {
                RunLaunchTest(e.Args[1]);
                Shutdown();
                return;
            }

            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                // 已经有实例在托盘里：通知它把窗口呼出来，自己退出。
                SignalRunningInstance();
                Shutdown();
                return;
            }

            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

            DispatcherUnhandledException += OnDispatcherUnhandledException;

            // 桌面快捷方式丢失或指向旧路径时自动重建，双击它就能唤醒本实例。
            Services.ShortcutService.EnsureDesktopShortcut();

            _mainWindow = new MainWindow();
            CreateTrayIcon();

            // 双击 exe / 快捷方式启动：直接弹搜索框；开机自启（--silent）：只驻留托盘。
            var silent = e.Args.Any(arg =>
                string.Equals(arg, Services.AutoStartService.SilentSwitch, StringComparison.OrdinalIgnoreCase)
            );

            if (silent)
                _mainWindow.PrepareHidden();
            else
                _mainWindow.ShowAndFocus();

            StartShowListener();
        }

        /// <summary>第一个实例监听“显示窗口”信号，双击桌面快捷方式时靠它把窗口叫出来。</summary>
        private void StartShowListener()
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        _showSignal!.WaitOne();
                    }
                    catch
                    {
                        return;
                    }

                    Dispatcher.BeginInvoke(new Action(() => _mainWindow?.ShowOrBringToFront()));
                }
            })
            {
                IsBackground = true,
                Name = "everything-pro-show-listener",
            };

            thread.Start();
        }

        private static void SignalRunningInstance()
        {
            // 第一个实例先建互斥体、后建事件：双击快捷方式的时机若正好卡在这中间，
            // 一次 OpenExisting 会失败并静默退出。这里最多重试 3 秒再放弃。
            var deadline = DateTime.UtcNow.AddSeconds(3);

            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ShowEventName, out var handle))
                    {
                        using (handle)
                            handle.Set();

                        return;
                    }
                }
                catch
                {
                    // 老版本实例没有这个事件，继续重试到超时后安静退出。
                }

                Thread.Sleep(100);
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(
                e.Exception.ToString(),
                "Everything Pro - 未处理的错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
            e.Handled = true;
        }

        /// <summary>--selftest：不开窗口，直接把 Everything 查询与应用扫描结果写进临时文件，用于无人值守验收。</summary>
        private void RunSelfTest()
        {
            var target = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "everythingsearch-selftest.txt");
            var log = new System.Text.StringBuilder();

            void Write(string line)
            {
                log.AppendLine(line);
                System.IO.File.WriteAllText(target, log.ToString());
            }

            try
            {
                Write("stage=everything_start");
                var client = new Services.EverythingClient();
                var ok = client.TryQuery("test", 10, out var paths);
                Write($"everything_ok={ok}");
                Write($"everything_count={paths.Count}");
                foreach (var path in paths)
                    Write("  " + path);
                client.Dispose();
            }
            catch (Exception ex)
            {
                Write("everything_exception=" + ex);
            }

            try
            {
                Write("stage=apps_start");
                var apps = new Services.AppSearchService();
                apps.Load();
                Write($"app_count={apps.Count}");
                foreach (var app in apps.Search("edge", 5))
                    Write("  " + app.Name + " -> " + app.Target);
            }
            catch (Exception ex)
            {
                Write("app_exception=" + ex);
            }

            Write("stage=done");
        }

        /// <summary>
        /// --launch-test &lt;关键词&gt;：不走界面，直接复现“搜索 + 启动第一条”的完整路径，
        /// 先跑旧写法（裸 Process.Start），再跑新的 LaunchService，把结果和异常写进临时文件。
        /// </summary>
        private void RunLaunchTest(string term)
        {
            var file = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "everythingsearch-launchtest.txt"
            );
            var log = new System.Text.StringBuilder();

            void Write(string line)
            {
                log.AppendLine(line);
                System.IO.File.WriteAllText(file, log.ToString());
            }

            Write("term=" + term);

            try
            {
                var apps = new Services.AppSearchService();
                apps.Load();
                var appItems = apps.Search(term, 8);
                Write("app_hits=" + appItems.Count);
                foreach (var app in appItems.Take(5))
                    Write("  app: " + app.Name + " -> " + app.Target + " exists=" + System.IO.File.Exists(app.Target));

                List<string> files = new();
                var everythingOk = false;
                using (var client = new Services.EverythingClient())
                    everythingOk = client.TryQuery(term, 20, out files);

                Write("files_ok=" + everythingOk + " count=" + files.Count);
                foreach (var path in files.Take(5))
                    Write("  file: " + path);

                var merged = Services.CompositeItemsProvider.Merge(appItems, files, 50);
                Write("merged=" + merged.Count);
                if (merged.Count == 0)
                {
                    Write("no_item");
                    return;
                }

                var first = merged[0];
                Write("first=" + first.Name + " | " + first.Target);

                try
                {
                    System.Diagnostics.Process.Start(
                        new System.Diagnostics.ProcessStartInfo(first.Target) { UseShellExecute = true }
                    );
                    Write("legacy=ok");
                }
                catch (Exception ex)
                {
                    Write("legacy_ex=" + ex.GetType().FullName + ": " + ex.Message);
                }

                Thread.Sleep(800);

                try
                {
                    Services.LaunchService.Launch(first.Target);
                    Write("new=ok");
                }
                catch (Exception ex)
                {
                    Write("new_ex=" + ex.GetType().FullName + ": " + ex.Message);
                }
            }
            catch (Exception ex)
            {
                Write("fatal=" + ex);
            }

            Write("done");
        }

        private void CreateTrayIcon()
        {
            var menu = new WinForms.ContextMenuStrip();
            _showItem = new WinForms.ToolStripMenuItem("显示搜索框");
            _showItem.Click += (_, _) => _mainWindow?.ShowOrBringToFront();

            var settingsItem = new WinForms.ToolStripMenuItem("设置");
            settingsItem.Click += (_, _) =>
            {
                _mainWindow?.ShowOrBringToFront();
                _mainWindow?.OpenSettingsWindow();
            };

            var exitItem = new WinForms.ToolStripMenuItem("退出");
            exitItem.Click += (_, _) => ExitApp();

            menu.Items.Add(_showItem);
            menu.Items.Add(settingsItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _tray = new WinForms.NotifyIcon
            {
                Icon = LoadAppIcon(),
                Text = "Everything Pro",
                Visible = true,
                ContextMenuStrip = menu,
            };
            _tray.DoubleClick += (_, _) => _mainWindow?.ShowOrBringToFront();
        }

        /// <summary>热键变更后同步托盘菜单与提示文字。</summary>
        public void UpdateTrayHotkey(string hotkey)
        {
            if (_tray == null)
                return;

            var hasHotkey = !string.IsNullOrWhiteSpace(hotkey);
            if (_showItem != null)
                _showItem.Text = hasHotkey ? "显示搜索框\t" + hotkey : "显示搜索框";

            _tray.Text = hasHotkey ? "Everything Pro (" + hotkey + ")" : "Everything Pro";
        }

        private System.Drawing.Icon LoadAppIcon()
        {
            try
            {
                var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
                if (stream != null)
                    return new System.Drawing.Icon(stream);
            }
            catch
            {
                // Fall back to a system icon when the resource is unavailable.
            }

            return System.Drawing.SystemIcons.Application;
        }

        public void ExitApp()
        {
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }

            _mainWindow?.AllowClose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _tray?.Dispose();
            _mutex?.Dispose();
            base.OnExit(e);
        }
    }
}
