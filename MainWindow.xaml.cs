using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace IslandPlayer
{
    public partial class MainWindow : Window
    {
        private const int VisBars = 16;
        private const int MiniBars = 3;
        private const double BarMaxHeight = 24;

        private WaveOutEvent _out;
        private WaveStream _reader;
        private SampleChannel _sampleChannel;

        // Пиковый уровень из аудиопотока (пишется из аудио-потока, читается в UI).
        private volatile float _level;
        private double _smooth;   // сглаженная громкость для анимации
        private int _tick;

        private readonly Rectangle[] _visBars = new Rectangle[VisBars];
        private readonly Rectangle[] _miniBars = new Rectangle[MiniBars];

        private readonly DispatcherTimer _progressTimer;  // раз в 250 мс, только при воспроизведении
        private readonly DispatcherTimer _visTimer;       // 50 мс, пока есть что анимировать
        private readonly DispatcherTimer _popTimer;       // на время показа нового трека

        public MainWindow()
        {
            InitializeComponent();
            MediaFoundationApi.Startup();

            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;

            for (int i = 0; i < VisBars; i++)
            {
                var bar = CreateBar(4, 2);
                _visBars[i] = bar;
                Visualizer.Children.Add(bar);
            }
            for (int i = 0; i < MiniBars; i++)
            {
                var bar = CreateBar(3, 1.5);
                _miniBars[i] = bar;
                CompactBars.Children.Add(bar);
            }

            _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _progressTimer.Tick += (s, e) => UpdateProgress();

            _visTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _visTimer.Tick += (s, e) => UpdateVisualizer();

            _popTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _popTimer.Tick += (s, e) =>
            {
                _popTimer.Stop();
                if (!Island.IsMouseOver) Expand(false);
            };
        }

        private static Rectangle CreateBar(double width, double radius)
        {
            var r = new Rectangle
            {
                Width = width,
                Height = 3,
                RadiusX = radius,
                RadiusY = radius,
                Margin = new Thickness(1, 0, 1, 0),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            r.SetResourceReference(Shape.FillProperty, "Accent");
            return r;
        }

        // ----- «Остров»: раскрытие и «всплытие» при смене трека -----

        private void Island_MouseEnter(object sender, MouseEventArgs e) => Expand(true);

        private void Island_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!_popTimer.IsEnabled) Expand(false);
        }

        private void Expand(bool on)
        {
            var duration = TimeSpan.FromMilliseconds(280);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            Island.BeginAnimation(WidthProperty,
                new DoubleAnimation(on ? 400 : 200, duration) { EasingFunction = ease });
            Island.BeginAnimation(HeightProperty,
                new DoubleAnimation(on ? 170 : 40, duration) { EasingFunction = ease });
            Expanded.BeginAnimation(OpacityProperty,
                new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 220 : 120)));
            Compact.BeginAnimation(OpacityProperty,
                new DoubleAnimation(on ? 0 : 1, TimeSpan.FromMilliseconds(on ? 120 : 220)));
        }

        // Остров на пару секунд разворачивается, показывая новый трек.
        private void PopIsland()
        {
            Expand(true);
            _popTimer.Stop();
            _popTimer.Start();
        }

        private void Drag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

        // ----- Открытие и метаданные -----

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Аудио|*.mp3;*.wav;*.m4a;*.aac;*.wma|Все файлы|*.*"
            };
            if (dlg.ShowDialog() == true)
                Load(dlg.FileName);
        }

        private void Load(string path)
        {
            Stop_Click(null, null);
            DisposePlayback();

            string ext = Path.GetExtension(path).ToLowerInvariant();
            _reader = ext == ".mp3"
                ? (WaveStream)new Mp3FileReader(path)
                : new MediaFoundationReader(path);

            // Звук идёт через SampleChannel, чтобы измерять уровень для визуализатора.
            _sampleChannel = new SampleChannel(_reader);
            _sampleChannel.PreVolumeMeter += (s, e) =>
            {
                float max = 0;
                foreach (var v in e.MaxSampleValues)
                    if (v > max) max = v;
                _level = max;
            };

            _out = new WaveOutEvent { DesiredLatency = 120 };
            _out.PlaybackStopped += (s, e) => Dispatcher.BeginInvoke(new Action(OnPlaybackStopped));
            _out.Init(new SampleToWaveProvider(_sampleChannel));

            ApplyMetadata(path);
            Play();
            PopIsland();
        }

        private void ApplyMetadata(string path)
        {
            string title = Path.GetFileNameWithoutExtension(path);
            string artist = "";
            BitmapSource cover = null;

            try
            {
                using (var file = TagLib.File.Create(path))
                {
                    var tag = file.Tag;
                    if (!string.IsNullOrWhiteSpace(tag.Title)) title = tag.Title;
                    artist = tag.FirstPerformer ?? "";
                    if (tag.Pictures.Length > 0)
                        cover = LoadCover(tag.Pictures[0].Data.Data);
                }
            }
            catch
            {
                // Нет тегов или формат не поддерживается: используем имя файла.
            }

            TitleText.Text = title;
            BigTitle.Text = title;
            ArtistText.Text = artist;
            CompactCover.Source = cover;
            BigCover.Source = cover;

            var accent = cover != null ? DominantColor(cover) : Color.FromRgb(0x7A, 0xB8, 0xFF);
            Resources["Accent"] = new SolidColorBrush(accent);
        }

        // Уменьшаем обложку до 160 px и декодируем сразу, чтобы не держать большие картинки в памяти.
        private static BitmapSource LoadCover(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 160;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }

        // Средний цвет обложки, осветлённый для читаемости на тёмном фоне.
        private static Color DominantColor(BitmapSource src)
        {
            var one = new TransformedBitmap(src, new ScaleTransform(1.0 / src.PixelWidth, 1.0 / src.PixelHeight));
            var bgra = new FormatConvertedBitmap(one, PixelFormats.Bgra32, null, 0);
            var px = new byte[4];
            bgra.CopyPixels(px, 4, 0);

            Color c = Color.FromRgb(px[2], px[1], px[0]);
            // Смешиваем с белым, чтобы акцент был ярче на чёрном фоне.
            return Color.FromRgb(
                (byte)(c.R + (255 - c.R) * 0.35),
                (byte)(c.G + (255 - c.G) * 0.35),
                (byte)(c.B + (255 - c.B) * 0.35));
        }

        // ----- Воспроизведение -----

        private void Play()
        {
            if (_out == null) return;
            _out.Play();
            PlayPauseBtn.Content = "❚❚";
            _progressTimer.Start();
            _visTimer.Start();
        }

        private void Pause()
        {
            if (_out == null) return;
            _out.Pause();
            PlayPauseBtn.Content = "▶";
            _progressTimer.Stop();
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_out == null) return;
            if (_out.PlaybackState == PlaybackState.Playing) Pause();
            else Play();
        }

        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            if (_out == null) return;
            _out.Stop();
            if (_reader != null) _reader.Position = 0;
            Progress.Value = 0;
            PlayPauseBtn.Content = "▶";
            _progressTimer.Stop();
        }

        private void OnPlaybackStopped()
        {
            if (_reader != null && _reader.Position >= _reader.Length)
                Stop_Click(null, null);
        }

        // Перемотка кликом по полосе прогресса.
        private void Progress_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_reader == null || _reader.Length == 0) return;
            double ratio = e.GetPosition(Progress).X / Progress.ActualWidth;
            ratio = Math.Max(0, Math.Min(1, ratio));

            long pos = (long)(ratio * _reader.Length);
            int align = _reader.WaveFormat.BlockAlign;
            _reader.Position = pos - pos % align;
            UpdateProgress();
        }

        private void UpdateProgress()
        {
            if (_reader == null || _reader.Length == 0) return;
            Progress.Value = _reader.Position * 100.0 / _reader.Length;
        }

        // Визуализатор: столбики следуют за громкостью, без лишних перерисовок в простое.
        private void UpdateVisualizer()
        {
            bool playing = _out != null && _out.PlaybackState == PlaybackState.Playing;
            double target = playing ? Math.Min(1.0, _level * 1.6) : 0;

            // Быстрый подъём, медленный спад.
            _smooth += (target - _smooth) * (target > _smooth ? 0.6 : 0.12);
            _tick++;

            for (int i = 0; i < VisBars; i++)
            {
                double wobble = 0.55 + 0.45 * Math.Sin(_tick * 0.35 + i * 0.7);
                _visBars[i].Height = Math.Max(3, _smooth * wobble * BarMaxHeight);
            }
            for (int i = 0; i < MiniBars; i++)
            {
                double wobble = 0.6 + 0.4 * Math.Sin(_tick * 0.45 + i * 1.3);
                _miniBars[i].Height = Math.Max(3, _smooth * wobble * 13);
            }

            if (!playing && _smooth < 0.01)
            {
                _smooth = 0;
                _visTimer.Stop();
            }
        }

        // ----- Освобождение ресурсов -----

        private void DisposePlayback()
        {
            _progressTimer.Stop();
            _visTimer.Stop();
            _out?.Dispose();
            _out = null;
            _reader?.Dispose();
            _reader = null;
            _sampleChannel = null;
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            DisposePlayback();
            _popTimer.Stop();
            MediaFoundationApi.Shutdown();
        }
    }
}
