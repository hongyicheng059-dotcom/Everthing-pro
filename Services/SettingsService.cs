using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using EverythingSearch.Models;

namespace EverythingSearch.Services
{
    /// <summary>读写 settings.json，并把主题画刷替换进应用资源。</summary>
    public static class SettingsService
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        public static string DirectoryPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EverythingSearch");

        public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new AppSettings();

                var json = File.ReadAllText(FilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
                return Normalize(settings);
            }
            catch
            {
                // 配置损坏不能让程序起不来。
                return new AppSettings();
            }
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
            }
            catch
            {
                // 写不进去就只在内存里生效，不打断用户使用。
            }
        }

        private static AppSettings Normalize(AppSettings settings)
        {
            if (settings.Theme != "Light" && settings.Theme != "Dark")
                settings.Theme = "Dark";

            if (settings.Position != "Top" && settings.Position != "Bottom")
                settings.Position = "Top";

            settings.Size = Math.Clamp(settings.Size, 0, 100);
            settings.Hotkey ??= "";
            return settings;
        }

        /// <summary>把主题颜色写进 Application.Resources，XAML 里用 DynamicResource 的控件会立即刷新。</summary>
        public static void ApplyTheme(string theme)
        {
            var app = Application.Current;
            if (app == null)
                return;

            var light = theme == "Light";

            Set(app, "PanelBackground", light ? "#F7FFFFFF" : "#F2171719");
            Set(app, "PanelBorder", light ? "#22000000" : "#2BFFFFFF");
            Set(app, "TextPrimary", light ? "#FF1B1F24" : "#FFF3F5F7");
            Set(app, "TextSecondary", light ? "#FF6B7280" : "#FF8A94A3");
            Set(app, "SelectionBackground", light ? "#FFD5E6F8" : "#FF2D4F73");
        }

        private static void Set(Application app, string key, string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            app.Resources[key] = brush;
        }
    }
}
