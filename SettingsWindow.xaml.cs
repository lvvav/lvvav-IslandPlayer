using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IslandPlayer
{
    public partial class SettingsWindow : Window
    {
        private readonly AppSettings _s;
        private readonly MainWindow _main;
        private bool _init = true;   // пока заполняем контролы, не применяем изменения

        private static readonly string[] Swatches =
        {
            "#7AB8FF", "#B57AFF", "#FF7AB8", "#7AFFC4",
            "#FFD27A", "#FF7A7A", "#5CE1E6", "#EEEEEE"
        };

        private static readonly Dictionary<string, (string Bg, string Accent, double Opacity, int Radius)> Presets =
            new Dictionary<string, (string, string, double, int)>
            {
                ["Тёмная"]   = ("#0A0A0C", "#7AB8FF", 0.95, 22),
                ["Полночь"]  = ("#05070F", "#5CE1E6", 0.90, 26),
                ["Графит"]   = ("#1C1C1F", "#EEEEEE", 0.92, 18),
                ["Неон"]     = ("#080410", "#FF7AB8", 0.85, 30),
            };

        public SettingsWindow(AppSettings settings, MainWindow main)
        {
            InitializeComponent();
            _s = settings;
            _main = main;

            BuildSwatches();
            LoadControlsFromSettings();
            SettingsPathText.Text = "Файл: " + AppSettings.FilePath;
            _init = false;
        }

        // Заполняем контролы из настроек, не вызывая обратного применения.
        private void LoadControlsFromSettings()
        {
            _init = true;

            ModeBox.SelectedIndex = _s.IslandMode == "click" ? 1 : 0;
            ScaleSlider.Value = _s.IslandScale;
            AnimSlider.Value = _s.AnimationMs;
            OffYSlider.Value = _s.OffsetY;
            OffXSlider.Value = _s.OffsetX;
            PopSlider.Value = _s.AutoCollapseSec;
            ShowVisBox.IsChecked = _s.ShowVisualizer;
            ShowCoverBox.IsChecked = _s.ShowCover;

            OpacitySlider.Value = _s.IslandOpacity;
            RadiusSlider.Value = _s.CornerRadius;
            UseCoverBox.IsChecked = _s.UseCoverAccent;
            AccentBox.Text = _s.Accent;
            BgBox.Text = _s.Background;

            _init = false;
            UpdateLabels();
        }

        private void UpdateLabels()
        {
            ScaleText.Text = ScaleSlider.Value.ToString("0.00") + "×";
            AnimText.Text = AnimSlider.Value.ToString("0") + " мс";
            OffYText.Text = OffYSlider.Value.ToString("0") + " px";
            OffXText.Text = OffXSlider.Value.ToString("0") + " px";
            PopText.Text = PopSlider.Value.ToString("0") + " с";
            OpacityText.Text = (int)(OpacitySlider.Value * 100) + "%";
            RadiusText.Text = RadiusSlider.Value.ToString("0") + " px";
        }

        // Читаем все контролы разделов «Остров» и «Тема» и сразу применяем.
        private void Commit()
        {
            if (_init) return;

            _s.IslandMode = ModeBox.SelectedIndex == 1 ? "click" : "hover";
            _s.IslandScale = ScaleSlider.Value;
            _s.AnimationMs = (int)AnimSlider.Value;
            _s.OffsetY = OffYSlider.Value;
            _s.OffsetX = OffXSlider.Value;
            _s.AutoCollapseSec = (int)PopSlider.Value;
            _s.ShowVisualizer = ShowVisBox.IsChecked == true;
            _s.ShowCover = ShowCoverBox.IsChecked == true;
            _s.UseCoverAccent = UseCoverBox.IsChecked == true;
            _s.IslandOpacity = OpacitySlider.Value;
            _s.CornerRadius = (int)RadiusSlider.Value;

            UpdateLabels();
            _main?.ApplySettings();
        }

        private void Commit_Value(object sender, RoutedPropertyChangedEventArgs<double> e) => Commit();
        private void Commit_Click(object sender, RoutedEventArgs e) => Commit();
        private void Commit_Selection(object sender, SelectionChangedEventArgs e) => Commit();

        // ----- Тема -----

        private void BuildSwatches()
        {
            foreach (var hex in Swatches)
            {
                AppSettings.TryColor(hex, out var color);
                var swatch = new Button
                {
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(0, 0, 6, 0),
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand,
                    Tag = hex,
                    Background = new SolidColorBrush(color)
                };
                swatch.Click += Swatch_Click;
                SwatchPanel.Children.Add(swatch);
            }
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            string name = (string)((Button)sender).Tag;
            if (!Presets.TryGetValue(name, out var p)) return;

            _s.Background = p.Bg;
            _s.Accent = p.Accent;
            _s.IslandOpacity = p.Opacity;
            _s.CornerRadius = p.Radius;
            _s.UseCoverAccent = false;

            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private void Swatch_Click(object sender, RoutedEventArgs e)
        {
            _s.Accent = (string)((Button)sender).Tag;
            _s.UseCoverAccent = false;

            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private void ApplyAccent_Click(object sender, RoutedEventArgs e)
        {
            if (!AppSettings.TryColor(AccentBox.Text.Trim(), out var color))
            {
                MessageBox.Show("Неверный цвет. Пример: #7AB8FF", "Island Player");
                return;
            }
            _s.Accent = ToHex(color);
            _s.UseCoverAccent = false;

            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private void ApplyBg_Click(object sender, RoutedEventArgs e)
        {
            if (!AppSettings.TryColor(BgBox.Text.Trim(), out var color))
            {
                MessageBox.Show("Неверный цвет. Пример: #0A0A0C", "Island Player");
                return;
            }
            _s.Background = ToHex(color);

            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        // ----- Разделы и служебные кнопки -----

        private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PageIsland == null) return;

            var pages = new[] { PageIsland, PageTheme, PagePlay, PageAbout };
            int idx = Nav.SelectedIndex;
            for (int i = 0; i < pages.Length; i++)
                pages[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ClearQueue_Click(object sender, RoutedEventArgs e)
        {
            _main?.ClearQueue();
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(AppSettings.FolderPath);
            Process.Start("explorer.exe", AppSettings.FolderPath);
        }

        private void ResetPos_Click(object sender, RoutedEventArgs e)
        {
            _s.OffsetX = 0;
            _s.OffsetY = 0;
            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Тема Island Player|*.iptheme.json|Все файлы|*.*",
                FileName = "my-theme.iptheme.json"
            };
            if (dlg.ShowDialog() != true) return;

            File.WriteAllText(dlg.FileName, System.Text.Json.JsonSerializer.Serialize(
                ThemeData.From(_s),
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Тема Island Player|*.iptheme.json|Все файлы|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            ThemeData theme = null;
            try
            {
                theme = System.Text.Json.JsonSerializer.Deserialize<ThemeData>(File.ReadAllText(dlg.FileName));
            }
            catch
            {
                // Файл не читается как JSON: обработаем ниже.
            }

            if (theme == null || !theme.ApplyTo(_s))
            {
                MessageBox.Show("Не удалось открыть тему. Файл повреждён или это не тема Island Player.",
                    "Island Player");
                return;
            }

            LoadControlsFromSettings();
            _main?.ApplySettings();
        }

        private void Done_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            AppSettings.Save(_s);
        }
    }
}
