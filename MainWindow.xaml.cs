using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using EverythingSearch.Models;
using EverythingSearch.Services;

namespace EverythingSearch
{
    public partial class MainWindow : Window
    {
        private const int HotKeyId = 0x5EED;
        private const int WmHotKey = 0x0312;
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModNoRepeat = 0x4000;
        private const uint VkSpace = 0x20;

        private const int GwlExStyle = -20;
        private const int WsExToolWindow = 0x00000080;

        private readonly EverythingClient _everything = new();
        private readonly AppSearchService _appSearch = new();
        private readonly DispatcherTimer _debounce;

        private CancellationTokenSource? _searchCts;
        private IntPtr _handle;
        private bool _hotKeyRegistered;

        public MainWindow()
        {
            InitializeComponent();

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
            _debounce.Tick += (_, _) =>
            {
                _debounce.Stop();
                _ = RunSearchAsync();
            };

            Loaded += OnLoaded;
            Closed += (_, _) => _everything.Dispose();
        }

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

            _hotKeyRegistered = RegisterHotKey(_handle, HotKeyId, ModAlt | ModNoRepeat, VkSpace);
            var hotKeyLabel = "Alt+Space";

            if (!_hotKeyRegistered)
            {
                // Alt+Space 可能已被 PowerToys Run 之类的程序占用，退回 Ctrl+Alt+Space。
                _hotKeyRegistered = RegisterHotKey(_handle, HotKeyId, ModControl | ModAlt | ModNoRepeat, VkSpace);
                hotKeyLabel = "Ctrl+Alt+Space";
            }

            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "everythingsearch-hotkey.txt"),
                    $"registered={_hotKeyRegistered} hotkey={hotKeyLabel} lastError={Marshal.GetLastWin32Error()}"
                );
            }
            catch
            {
                // 诊断日志写不进去不影响主流程。
            }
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

        public void ShowAndFocus()
        {
            ResetSearch();
            PositionWindow();

            Show();
            Topmost = true;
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
            ResetSearch();
        }

        public void AllowClose()
        {
            Close();
        }

        private void ToggleWindow()
        {
            // 窗口不再因失焦自动隐藏，所以这里只看是否可见：可见就收起，不可见就呼出。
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

        private void PositionWindow()
        {
            var workArea = SystemParameters.WorkArea;

            Left = workArea.Left + (workArea.Width - Width) / 2.0;
            Top = workArea.Top + 100;
        }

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

            // 结果出现后高度变化，重新贴回顶部居中位置。
            PositionWindow();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    HideAndReset();
                    e.Handled = true;
                    break;

                case Key.Enter:
                    OpenSelected();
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

        private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OpenSelected();
        }

        private void OpenSelected()
        {
            if (ResultsList.SelectedItem is SearchItem item)
            {
                Open(item);
                return;
            }

            if (ResultsList.Items.Count > 0 && ResultsList.Items[0] is SearchItem first)
                Open(first);
        }

        private void Open(SearchItem item)
        {
            try
            {
                Process.Start(new ProcessStartInfo(item.Target) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusText.Text = "打开失败：" + ex.Message;
                return;
            }

            HideAndReset();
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
            if (_hotKeyRegistered && _handle != IntPtr.Zero)
                UnregisterHotKey(_handle, HotKeyId);

            _debounce.Stop();
            base.OnClosed(e);
        }
    }
}
