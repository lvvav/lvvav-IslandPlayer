namespace IslandPlayer
{
    // Тема в отдельном файле: её можно экспортировать, отправить другу и импортировать обратно.
    public class ThemeData
    {
        public string Background { get; set; } = "#0A0A0C";
        public string Accent { get; set; } = "#7AB8FF";
        public bool UseCoverAccent { get; set; } = true;
        public double IslandOpacity { get; set; } = 0.95;
        public int CornerRadius { get; set; } = 22;

        public static ThemeData From(AppSettings s) => new ThemeData
        {
            Background = s.Background,
            Accent = s.Accent,
            UseCoverAccent = s.UseCoverAccent,
            IslandOpacity = s.IslandOpacity,
            CornerRadius = s.CornerRadius
        };

        // Проверяем и ограничиваем значения, прежде чем применять чужой файл.
        public bool ApplyTo(AppSettings s)
        {
            if (!AppSettings.TryColor(Background ?? "", out _)) return false;
            if (!AppSettings.TryColor(Accent ?? "", out _)) return false;

            s.Background = Background;
            s.Accent = Accent;
            s.UseCoverAccent = UseCoverAccent;
            s.IslandOpacity = System.Math.Clamp(IslandOpacity, 0.5, 1.0);
            s.CornerRadius = System.Math.Clamp(CornerRadius, 0, 40);
            return true;
        }
    }
}
