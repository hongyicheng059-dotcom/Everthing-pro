using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EverythingSearch.Models;
using EverythingSearch.Services;

namespace EverythingSearch
{
    public partial class MainWindow : Window
    {
        private const int HotKeyId = 0x5EED;
        private const int WmHotKey = 0x0312;
        private const uint ModNoRepeat = 0x4000;

        private const int GwlExStyle = -20;
        private const int WsExToolWindow = 0x00000080;

        private readonly EverythingClient _everything = new();
        private readonly AppSearchService _appSearch = new();
        private readonly DispatcherTimer _debounce;
        private readonly AppSettings _settings;

        private CancellationTokenSource? _searchCts;
        private IntPtr _handle;
        private bool _hotKeyRegistered;
        private string _currentHotkey = "";
        private bool _isLaunching;
        private bool _modalOpen;
        private DateTime _suppressHideUntil = DateTime.MinValue;
        // 刚由本窗口打开了结果：外部程序抢焦点导致的失焦不再隐藏窗口，直到用户重新激活本窗口。
        private bool _keepVisibleAfterLaunch;

        public MainWindow()
        {
            InitializeComponent();

            _settings = SettingsService.Load();

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
            _debounce.Tick += (_, _) =>
            {
                _debounce.Stop();
                _ = RunSearchAsync();
            };

            Loaded += OnLoaded;
            Closed += (_, _) => _everything.Dispose();
            Deactivated += OnDeactivated;
            Activated += (_, _) => _keepVisibleAfterLaunch = false;
            SizeChanged += (_, _) =>
            {
                if (IsVisible)
                    PositionWindow();
            };

            SettingsService.ApplyTheme(_settings.Theme);
            Width = 400 + _settings.Size * 4;

            // 程序被移动过时，把开机自启路径重新指向当前 exe。
            if (_settings.AutoStart)
                AutoStartService.SetEnabled(true);
        }

        public AppSettings Settings => _settings;

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Task.Run(() => _appSearch.Load());
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            _handle = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(_handle);
            source?.AddHook(WndProc);

            // 不出现在 Alt+Tab 里，只做托盘常驻。
            var exStyle = GetWindowLong(_handle, GwlExStyle);
            SetWindowLong(_handle, GwlExStyle, exStyle | WsExToolWindow);

            TryApplyHotkey(_settings.Hotkey, out _);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotKey && wParam.ToInt32() == HotKeyId)
            {
                ToggleWindow();
                handled = true;
            }

            return IntPtr.Zero;
        }

        /// <summary>后台驻留：只创建窗口句柄（顺带注册全局热键），不把窗口显示出来。</summary>
        public void PrepareHidden()
        {
            new WindowInteropHelper(this).EnsureHandle();
        }

        public void ShowAndFocus()
        {
            ResetSearch();
            PositionWindow();

            // 刚呼出的 2 秒内不响应失焦隐藏：启动/唤起时前台权限交接可能延迟，
            // 否则窗口会刚出现就被自己的 Deactivated 收掉。
            _suppressHideUntil = DateTime.UtcNow.AddSeconds(2);

            Show();
            Topmost = true; // 只在呼出时临时置顶，失焦后自动降级
            Activate();
            SetForegroundWindow(_handle);

            Dispatcher.BeginInvoke(
                DispatcherPriority.Input,
                new Action(() =>
                {
                    SearchBox.Focus();
                    Keyboard.Focus(SearchBox);
                    SearchBox.CaretIndex = SearchBox.Text.Length;
                })
            );
        }

        public void HideAndReset()
        {
            _searchCts?.Cancel();
            Hide();
            Topmost = false;
            ResetSearch();
        }

        public void AllowClose()
        {
            Close();
        }

        private void ToggleWindow()
        {
            if (IsVisible)
                HideAndReset();
            else
                ShowAndFocus();
        }

        private void ResetSearch()
        {
            SearchBox.Text = string.Empty;
            ResultsList.ItemsSource = null;
            ResultsPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = string.Empty;
            PlaceholderText.Visibility = Visibility.Visible;
        }

        /// <summary>点到别的应用（或桌面）时收起；但“本窗口刚打开结果”引发的失焦不算，保持窗口和输入原样。</summary>
        private void OnDeactivated(object? sender, EventArgs e)
        {
            Topmost = false;

            if (_modalOpen)
                return;

            if (_keepVisibleAfterLaunch)
                return;

            if (DateTime.UtcNow < _suppressHideUntil)
                return;

            // 只有“用户刚刚真的点了别处 / 按了 Alt+Tab”才收起。
            // 启动慢的程序抢焦点、第二个实例唤醒等程序化焦点变化不会伴随用户输入，
            // 早先按时间豁免会在这些场景里把搜索框误隐藏。
            if (IdleMilliseconds() > RealInputWindowMs)
                return;

            HideAndReset();
        }

        private const uint RealInputWindowMs = 1200;

        /// <summary>距离上一次系统级鼠标/键盘输入的毫秒数。</summary>
        private static uint IdleMilliseconds()
        {
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info))
                return uint.MaxValue;

            return unchecked((uint)Environment.TickCount - info.dwTime);
        }

        private void PositionWindow()
        {
            var workArea = SystemParameters.WorkArea;

            // 用户拖动过就优先用拖出来的坐标。
            if (_settings.ManualX is double manualX && _settings.ManualY is double manualY)
            {
                Left = Math.Clamp(manualX, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
                Top = Math.Clamp(manualY, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - 60));
                return;
            }

            Left = workArea.Left + (workArea.Width - Width) / 2.0;

            var height = ActualHeight > 10 ? ActualHeight : 80;
            Top = _settings.Position == "Bottom"
                ? workArea.Bottom - height - 60
                : workArea.Top + 100;
        }

        // ---------- 设置应用 ----------

        public void ApplyScale()
        {
            Width = 400 + _settings.Size * 4;
            PositionWindow();
        }

        public void ApplyTheme()
        {
            SettingsService.ApplyTheme(_settings.Theme);
        }

        public void SetPosition(string position, bool clearManual)
        {
            _settings.Position = position;

            if (clearManual)
            {
                _settings.ManualX = null;
                _settings.ManualY = null;
            }

            SettingsService.Save(_settings);
            PositionWindow();
        }

        public void SaveSettings()
        {
            SettingsService.Save(_settings);
        }

        /// <summary>动态换热键：先注销旧的，新的注册失败就回滚，绝不出现两边都没注册的情况。</summary>
        public bool TryApplyHotkey(string spec, out string error)
        {
            error = "";
            var previous = _currentHotkey;
            UnregisterHotkey();

            if (string.IsNullOrWhiteSpace(spec))
            {
                _currentHotkey = "";
                NotifyTrayHotkey();
                return true;
            }

            if (!HotkeyHelper.TryParse(spec, out var modifiers, out var virtualKey))
            {
                error = "无法识别的组合键格式";
                RestoreHotkey(previous);
                return false;
            }

            if (!RegisterHotKey(_handle, HotKeyId, modifiers | ModNoRepeat, virtualKey))
            {
                error = "该组合键已被其它程序占用";
                RestoreHotkey(previous);
                return false;
            }

            _hotKeyRegistered = true;
            _currentHotkey = HotkeyHelper.Format(modifiers, virtualKey);
            NotifyTrayHotkey();
            return true;
        }

        private void RestoreHotkey(string spec)
        {
            _currentHotkey = "";
            if (string.IsNullOrWhiteSpace(spec))
            {
                NotifyTrayHotkey();
                return;
            }

            if (HotkeyHelper.TryParse(spec, out var modifiers, out var virtualKey) &&
                RegisterHotKey(_handle, HotKeyId, modifiers | ModNoRepeat, virtualKey))
            {
                _hotKeyRegistered = true;
                _currentHotkey = spec;
            }

            NotifyTrayHotkey();
        }

        private void UnregisterHotkey()
        {
            if (_hotKeyRegistered && _handle != IntPtr.Zero)
                UnregisterHotKey(_handle, HotKeyId);

            _hotKeyRegistered = false;
        }

        private void NotifyTrayHotkey()
        {
            (Application.Current as App)?.UpdateTrayHotkey(_currentHotkey);
        }

        // ---------- 拖动 ----------

        private void OnDragHandleMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsInteractiveElement(e.OriginalSource as DependencyObject))
                return;

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                return; // 鼠标没按住时调用会抛，直接忽略
            }

            _settings.ManualX = Left;
            _settings.ManualY = Top;
            SettingsService.Save(_settings);
        }

        private static bool IsInteractiveElement(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is System.Windows.Controls.Primitives.TextBoxBase ||
                    source is System.Windows.Controls.ListBox ||
                    source is System.Windows.Controls.ListBoxItem ||
                    source is System.Windows.Controls.Primitives.ScrollBar)
                {
                    return true;
                }

                source = VisualTreeHelper.GetParent(source);
            }

            return false;
        }

        // ---------- 右键菜单 ----------

        private void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            OpenSettingsWindow();
        }

        public void OpenSettingsWindow()
        {
            _modalOpen = true;
            try
            {
                var window = new SettingsWindow(this) { Owner = this };
                window.ShowDialog();
            }
            finally
            {
                _modalOpen = false;
            }

            Activate();
            SearchBox.Focus();
        }

        private void OnExitApp(object sender, RoutedEventArgs e)
        {
            (Application.Current as App)?.ExitApp();
        }

        // ---------- 搜索 ----------

        private void OnSearchTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            PlaceholderText.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;

            _debounce.Stop();
            _debounce.Start();
        }

        private async Task RunSearchAsync()
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();

            var cts = new CancellationTokenSource();
            _searchCts = cts;

            var term = SearchBox.Text.Trim();
            if (term.Length == 0)
            {
                ResultsList.ItemsSource = null;
                ResultsPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = string.Empty;
                return;
            }

            var apps = _appSearch.Search(term, 8);

            List<string> files = new();
            var everythingOk = false;

            try
            {
                var result = await Task.Run(
                    () =>
                    {
                        var ok = _everything.TryQuery(term, 150, out var paths);
                        return (ok, paths);
                    },
                    cts.Token
                );

                everythingOk = result.ok;
                files = result.paths;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                everythingOk = false;
            }

            if (cts.IsCancellationRequested)
                return;

            var merged = CompositeItemsProvider.Merge(apps, files, 50);

            ResultsList.ItemsSource = merged;
            ResultsPanel.Visibility = merged.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (merged.Count > 0)
                ResultsList.SelectedIndex = 0;

            StatusText.Text = !everythingOk
                ? "Everything 未运行"
                : merged.Count == 0
                    ? "无匹配"
                    : $"{merged.Count} 项";

            // 结果出现后高度变化，重新贴回设定位置。
            PositionWindow();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 回车不再绑定“打开”：中文输入法下回车天然与上屏冲突，统一只用鼠标单击打开。
            switch (e.Key)
            {
                case Key.Escape:
                    HideAndReset();
                    e.Handled = true;
                    break;

                case Key.Down:
                    MoveSelection(1);
                    e.Handled = true;
                    break;

                case Key.Up:
                    MoveSelection(-1);
                    e.Handled = true;
                    break;
            }
        }

        private void MoveSelection(int delta)
        {
            var count = ResultsList.Items.Count;
            if (count == 0)
                return;

            var index = ResultsList.SelectedIndex + delta;
            ResultsList.SelectedIndex = Math.Clamp(index, 0, count - 1);
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        }

        /// <summary>单击结果直接打开（不再提供回车打开）。</summary>
        private void OnResultClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (e.OriginalSource is DependencyObject source && FindAncestorItem(source) is SearchItem item)
            {
                Open(item);
                e.Handled = true;
            }
        }

        private static SearchItem? FindAncestorItem(DependencyObject source)
        {
            var current = source;
            while (current != null)
            {
                if (current is System.Windows.Controls.ListBoxItem container &&
                    container.DataContext is SearchItem item)
                {
                    return item;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private void Open(SearchItem item)
        {
            if (_isLaunching)
                return;

            _isLaunching = true;
            _modalOpen = true; // 失败弹窗期间不要因为失焦把窗口收起来
            try
            {
                LaunchService.Launch(item.Target);
            }
            catch (Exception ex)
            {
                LaunchService.Log("open failed: " + item.Name + " -> " + item.Target + " | " + ex);
                StatusText.Text = "打开失败";
                MessageBox.Show(
                    this,
                    "无法打开：" + item.Name + Environment.NewLine +
                    item.Target + Environment.NewLine + Environment.NewLine +
                    ex.Message,
                    "Everything Pro",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning
                );
                return;
            }
            finally
            {
                _modalOpen = false;
                _isLaunching = false;
            }

            // 打开结果后窗口与输入框保持原样：无论目标程序是立刻还是几秒后才抢走焦点，
            // 都不隐藏、不清空、不改状态文字，只把置顶降级让位于用户正在用的窗口。
            _keepVisibleAfterLaunch = true;
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);

        protected override void OnClosed(EventArgs e)
        {
            UnregisterHotkey();
            _debounce.Stop();
            base.OnClosed(e);
        }
    }
}
