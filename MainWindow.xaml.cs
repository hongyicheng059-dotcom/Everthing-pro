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
        // 按下鼠标前就已经选中的项：只有“点已选中的项”才打开，第一次点击只负责选中。
        private SearchItem? _selectedOnMouseDown;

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
            BringToFront();
        }

        /// <summary>把窗口临时置顶拉到最前，随后立刻恢复普通层级，避免变成永远压着别的软件。</summary>
        public void BringToFront()
        {
            PositionWindow();

            if (!IsVisible)
                Show();

            Topmost = true;
            Activate();
            SetForegroundWindow(_handle);
            Topmost = false;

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

        /// <summary>已显示就只拉到最前（保留输入内容），没显示才重新显示。</summary>
        public void ShowOrBringToFront()
        {
            if (IsVisible)
                BringToFront();
            else
                ShowAndFocus();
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
            if (!IsVisible)
            {
                ShowAndFocus();
                return;
            }

            // 窗口常驻显示：被别的软件盖住时，热键应该把它拉到最前；只有它当前就在最前才收起。
            if (IsActive)
                HideAndReset();
            else
                BringToFront();
        }

        private void ResetSearch()
        {
            SearchBox.Text = string.Empty;
            ResultsList.ItemsSource = null;
            ResultsPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = string.Empty;
            PlaceholderText.Visibility = Visibility.Visible;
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
            var window = new SettingsWindow(this) { Owner = this };
            window.ShowDialog();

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

            // 默认不预选任何一项：第一次单击只负责选中，第二次单击才打开。
            ResultsList.SelectedItem = null;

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
            // 回车不绑定“打开”（中文输入法下回车与上屏冲突）：打开只靠鼠标再次点击已选中项。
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

        /// <summary>按下时记下当时已选中的项，用来区分“首次点击选中”和“再次点击打开”。</summary>
        private void OnResultsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _selectedOnMouseDown = ResultsList.SelectedItem as SearchItem;
        }

        /// <summary>像资源管理器一样：第一次点击只选中，再次点击同一项才打开（不再提供回车打开）。</summary>
        private void OnResultClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (e.OriginalSource is DependencyObject source && FindAncestorItem(source) is SearchItem item)
            {
                // 点下去那一刻该项已经处于选中状态，才算“再次点击”。
                if (ReferenceEquals(item, _selectedOnMouseDown))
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
                _isLaunching = false;
            }

            // 只有成功打开才重置界面：收起结果列表、清空输入、焦点回到输入框，窗口本身保持显示。
            ResetAfterOpen();
        }

        /// <summary>成功打开目标项后的界面重置：不隐藏窗口，只收起列表并清空搜索词。</summary>
        private void ResetAfterOpen()
        {
            _searchCts?.Cancel();

            ResultsList.ItemsSource = null;
            ResultsPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = string.Empty;

            SearchBox.Text = string.Empty;
            PlaceholderText.Visibility = Visibility.Visible;

            // 打开目标后把窗口拉回前台并聚焦输入框，方便直接输入下一次搜索。
            Activate();
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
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

        protected override void OnClosed(EventArgs e)
        {
            UnregisterHotkey();
            _debounce.Stop();
            base.OnClosed(e);
        }
    }
}
