using System;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace IslandPlayer
{
    // Настройки острова и темы. Хранятся в %AppData%\IslandPlayer\settings.json.
    public class AppSettings
    {
        // Остров
        public string IslandMode { get; set; } = "hover";      // hover | click
        public double IslandScale { get; set; } = 1.0;         // 0.8 .. 1.5
        public int AnimationMs { get; set; } = 280;            // 100 .. 600
        public double OffsetX { get; set; } = 0;               // сдвиг окна по горизонтали
        public double OffsetY { get; set; } = 0;               // отступ от верха экрана
        public int AutoCollapseSec { get; set; } = 3;          // сколько показывать новый трек
        public bool ShowVisualizer { get; set; } = true;
        public bool ShowCover { get; set; } = true;

        // Тема
        public double IslandOpacity { get; set; } = 0.95;      // непрозрачность фона
        public string Background { get; set; } = "#0A0A0C";
        public string Accent { get; set; } = "#7AB8FF";
        public bool UseCoverAccent { get; set; } = true;
        public int CornerRadius { get; set; } = 22;

        public static string FolderPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IslandPlayer");

        public static string FilePath => Path.Combine(FolderPath, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
            catch
            {
                // Повреждённый файл: используем значения по умолчанию.
            }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings,
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Не получилось сохранить: не падаем.
            }
        }

        public static bool TryColor(string hex, out Color color)
        {
            try
            {
                color = (Color)ColorConverter.ConvertFromString(hex);
                return true;
            }
            catch
            {
                color = default;
                return false;
            }
        }
    }
}
