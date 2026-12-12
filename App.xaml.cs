using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace EverythingSearch
{
    public partial class App : Application
    {
        private const string MutexName = @"Local\EverythingSearch.SingleInstance";

        private Mutex? _mutex;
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

            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;

            _mainWindow = new MainWindow();
            CreateTrayIcon();
            _mainWindow.ShowAndFocus();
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

        private void CreateTrayIcon()
        {
            var menu = new WinForms.ContextMenuStrip();
            _showItem = new WinForms.ToolStripMenuItem("显示搜索框");
            _showItem.Click += (_, _) => _mainWindow?.ShowAndFocus();

            var settingsItem = new WinForms.ToolStripMenuItem("设置");
            settingsItem.Click += (_, _) =>
            {
                _mainWindow?.ShowAndFocus();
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
            _tray.DoubleClick += (_, _) => _mainWindow?.ShowAndFocus();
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
