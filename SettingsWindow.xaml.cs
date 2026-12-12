using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EverythingSearch.Services;

namespace EverythingSearch
{
    public partial class SettingsWindow : Window
    {
        private readonly MainWindow _main;
        private readonly DispatcherTimer _sizeDebounce;
        private bool _loading = true;

        public SettingsWindow(MainWindow main)
        {
            InitializeComponent();

            _main = main;
            var settings = main.Settings;

            _sizeDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _sizeDebounce.Tick += (_, _) =>
            {
                _sizeDebounce.Stop();
                _main.ApplyScale();
                _main.SaveSettings();
            };

            SelectByTag(ThemeBox, settings.Theme);
            SelectByTag(PositionBox, settings.Position);
            SizeSlider.Value = settings.Size;

            HotkeyBox.Text = string.IsNullOrWhiteSpace(settings.Hotkey) ? "未设置（点击后按下组合键）" : settings.Hotkey;
            UpdateSizeLabel(settings.Size);
            AutoStartBox.IsChecked = AutoStartService.IsEnabled();
            settings.AutoStart = AutoStartBox.IsChecked == true;

            _loading = false;
        }

        private static void SelectByTag(ComboBox box, string tag)
        {
            foreach (var item in box.Items)
            {
                if (item is ComboBoxItem comboItem && string.Equals(comboItem.Tag as string, tag, StringComparison.Ordinal))
                {
                    box.SelectedItem = comboItem;
                    return;
                }
            }

            if (box.Items.Count > 0)
                box.SelectedIndex = 0;
        }

        private void UpdateSizeLabel(int value)
        {
            SizeLabel.Text = $"{400 + value * 4} px";
        }

        private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;

            if (ThemeBox.SelectedItem is ComboBoxItem item && item.Tag is string theme)
            {
                _main.Settings.Theme = theme;
                _main.ApplyTheme();
                _main.SaveSettings();
                StatusLabel.Text = "";
            }
        }

        private void OnSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            var value = (int)Math.Round(e.NewValue);
            UpdateSizeLabel(value);

            if (_loading)
                return;

            _main.Settings.Size = value;
            _sizeDebounce.Stop();
            _sizeDebounce.Start();
        }

        private void OnPositionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading)
                return;

            if (PositionBox.SelectedItem is ComboBoxItem item && item.Tag is string position)
            {
                // 手动拖过之后，重新选位置即视为复位。
                _main.SetPosition(position, clearManual: true);
                StatusLabel.Text = "";
            }
        }

        private void OnHotkeyBoxGotFocus(object sender, RoutedEventArgs e)
        {
            StatusLabel.Text = "";
        }

        private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.Back || key == Key.Delete)
            {
                ClearHotkey();
                return;
            }

            var spec = HotkeyHelper.FromKeyEvent(key, Keyboard.Modifiers);
            if (string.IsNullOrEmpty(spec))
            {
                StatusLabel.Text = "请按下包含主键的组合，例如 Ctrl+Alt+Space";
                return;
            }

            if (!_main.TryApplyHotkey(spec, out var error))
            {
                StatusLabel.Text = error;
                return;
            }

            _main.Settings.Hotkey = spec;
            _main.SaveSettings();

            HotkeyBox.Text = spec;
            StatusLabel.Text = "";
            HotkeyHint.Text = $"已生效：{spec}（旧热键已注销，无需重启）。";
        }

        private void OnClearHotkey(object sender, RoutedEventArgs e)
        {
            ClearHotkey();
        }

        private void ClearHotkey()
        {
            if (!_main.TryApplyHotkey("", out var error))
            {
                StatusLabel.Text = error;
                return;
            }

            _main.Settings.Hotkey = "";
            _main.SaveSettings();

            HotkeyBox.Text = "未设置（点击后按下组合键）";
            StatusLabel.Text = "";
            HotkeyHint.Text = "已清除全局热键，可用托盘图标或桌面快捷方式呼出。";
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnAutoStartChanged(object sender, RoutedEventArgs e)
        {
            if (_loading)
                return;

            var enabled = AutoStartBox.IsChecked == true;
            AutoStartService.SetEnabled(enabled);

            _main.Settings.AutoStart = enabled;
            _main.SaveSettings();

            StatusLabel.Text = "";
            HotkeyHint.Text = enabled
                ? "已写入 HKCU\\...\\Run：登录 Windows 后自动启动 Everything Pro。"
                : "默认不注册任何全局热键；需要时在上面的输入框里按下组合键（必须含 Ctrl / Alt / Shift / Win）。";
        }

        protected override void OnClosed(EventArgs e)
        {
            _sizeDebounce.Stop();
            base.OnClosed(e);
        }
    }
}
