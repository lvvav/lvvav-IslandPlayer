using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Path = System.IO.Path;

namespace IslandPlayer
{
    public partial class MainWindow : Window
    {
        private enum RepeatMode { Off, All, One }

        private const int VisBars = 16;
        private const int MiniBars = 3;
        private const double BarMaxHeight = 24;

        // Горячие клавиши для медиаклавиш клавиатуры.
        private const int WM_HOTKEY = 0x0312;
        private const int HotkeyPlayPause = 1, HotkeyNext = 2, HotkeyPrev = 3, HotkeyStop = 4;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3, VK_MEDIA_NEXT = 0xB0, VK_MEDIA_PREV = 0xB1, VK_MEDIA_STOP = 0xB2;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private WaveOutEvent _out;
        private WaveStream _reader;
        private SampleChannel _sampleChannel;

        // Очередь и режимы
        private readonly List<string> _playlist = new List<string>();
        private int _index = -1;
        private bool _shuffle;
        private RepeatMode _repeat = RepeatMode.Off;
        private readonly Random _rng = new Random();
        private float _volume = 0.8f;
        private string _artist = "";

        private AppSettings _settings = AppSettings.Load();
        private bool _expandedState;

        // Пиковый уровень из аудиопотока (пишется из аудио-потока, читается в UI).
        private volatile float _level;
        private double _smooth;
        private int _tick;

        private readonly Rectangle[] _visBars = new Rectangle[VisBars];
        private readonly Rectangle[] _miniBars = new Rectangle[MiniBars];

        private readonly DispatcherTimer _progressTimer;
        private readonly DispatcherTimer _visTimer;
        private readonly DispatcherTimer _popTimer;

        public MainWindow()
        {
            InitializeComponent();
            MediaFoundationApi.Startup();
            SourceInitialized += (s, e) => RegisterMediaKeys();

            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            ApplySettings();
            LoadState();

            for (int i = 0; i < VisBars; i++)
            {
                _visBars[i] = CreateBar(4, 2);
                Visualizer.Children.Add(_visBars[i]);
            }
            for (int i = 0; i < MiniBars; i++)
            {
                _miniBars[i] = CreateBar(3, 1.5);
                CompactBars.Children.Add(_miniBars[i]);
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

        // ----- Настройки и тема -----

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var win = new SettingsWindow(_settings, this) { Owner = this };
            win.ShowDialog();
        }

        // Применяем настройки ко всему острову. Вызывается и при каждом изменении в окне настроек.
        public void ApplySettings()
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2 + _settings.OffsetX;
            Top = _settings.OffsetY;

            // Масштаб через LayoutTransform, поэтому весь контент масштабируется вместе с островом.
            Island.LayoutTransform = new ScaleTransform(_settings.IslandScale, _settings.IslandScale);
            Island.CornerRadius = new CornerRadius(_settings.CornerRadius);

            Color bg = AppSettings.TryColor(_settings.Background, out var parsedBg)
                ? parsedBg : Color.FromRgb(0x0A, 0x0A, 0x0C);
            Island.Background = new SolidColorBrush(Color.FromArgb(
                (byte)(_settings.IslandOpacity * 255), bg.R, bg.G, bg.B));

            Visualizer.Visibility = _settings.ShowVisualizer ? Visibility.Visible : Visibility.Collapsed;
            CompactBars.Visibility = _settings.ShowVisualizer ? Visibility.Visible : Visibility.Collapsed;
            CompactCover.Visibility = _settings.ShowCover ? Visibility.Visible : Visibility.Collapsed;
            BigCover.Visibility = _settings.ShowCover ? Visibility.Visible : Visibility.Collapsed;

            Resources["Accent"] = new SolidColorBrush(AccentFor(CompactCover.Source as BitmapSource));
        }

        // Акцент: либо из обложки, либо выбранный вручную.
        private Color AccentFor(BitmapSource cover)
        {
            if (_settings.UseCoverAccent && cover != null) return DominantColor(cover);
            return AppSettings.TryColor(_settings.Accent, out var c) ? c : Color.FromRgb(0x7A, 0xB8, 0xFF);
        }

        // Очистка очереди из окна настроек.
        public void ClearQueue()
        {
            Stop_Click(null, null);
            DisposePlayback();
            _playlist.Clear();
            _index = -1;
            _artist = "";
            TitleText.Text = "Island Player";
            BigTitle.Text = "Нет трека";
            ArtistText.Text = "";
            CompactCover.Source = null;
            BigCover.Source = null;
            Progress.Value = 0;
            PlayPauseBtn.Content = "▶";
            SaveState();
        }

        // ----- Очередь в отдельном окне и сохранение состояния -----

        private void Queue_Click(object sender, RoutedEventArgs e)
        {
            var win = new QueueWindow(_playlist, _index, PlayIndex) { Owner = this };
            win.Show();
        }

        private static string StatePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "IslandPlayer", "state.json");

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                var state = JsonSerializer.Deserialize<PlayerState>(File.ReadAllText(StatePath));
                if (state == null) return;

                // Удалённые с диска файлы просто пропускаем.
                foreach (var f in state.Playlist)
                    if (File.Exists(f) && IsAudio(f)) _playlist.Add(f);

                _index = _playlist.Count == 0 ? -1 : Math.Clamp(state.Index, 0, _playlist.Count - 1);
                _shuffle = state.Shuffle;
                _repeat = (RepeatMode)Math.Clamp(state.Repeat, 0, 2);
                VolumeSlider.Value = Math.Clamp(state.Volume, 0, 1);

                ShuffleBtn.Opacity = _shuffle ? 1 : 0.5;
                RepeatBtn.Content = _repeat == RepeatMode.One ? "↻1" : "↻";
                RepeatBtn.Opacity = _repeat == RepeatMode.Off ? 0.5 : 1;

                // Трек не запускаем сами: он начнётся по кнопке Play.
                if (_index >= 0)
                {
                    TitleText.Text = Path.GetFileNameWithoutExtension(_playlist[_index]);
                    BigTitle.Text = TitleText.Text;
                    UpdateCounter();
                }
            }
            catch
            {
                // Повреждённый файл состояния пропускаем: начинаем с пустой очереди.
            }
        }

        private void SaveState()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                var state = new PlayerState
                {
                    Playlist = _playlist,
                    Index = _index,
                    Volume = VolumeSlider.Value,
                    Shuffle = _shuffle,
                    Repeat = (int)_repeat
                };
                File.WriteAllText(StatePath, JsonSerializer.Serialize(state));
            }
            catch
            {
                // Не удалось сохранить: это не повод падать при закрытии.
            }
        }

        // ----- Медиаклавиши -----

        private void RegisterMediaKeys()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
            // Если клавишу уже занял другой плеер, регистрация просто не сработает.
            RegisterHotKey(hwnd, HotkeyPlayPause, 0, VK_MEDIA_PLAY_PAUSE);
            RegisterHotKey(hwnd, HotkeyNext, 0, VK_MEDIA_NEXT);
            RegisterHotKey(hwnd, HotkeyPrev, 0, VK_MEDIA_PREV);
            RegisterHotKey(hwnd, HotkeyStop, 0, VK_MEDIA_STOP);
        }

        private void UnregisterMediaKeys()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            UnregisterHotKey(hwnd, HotkeyPlayPause);
            UnregisterHotKey(hwnd, HotkeyNext);
            UnregisterHotKey(hwnd, HotkeyPrev);
            UnregisterHotKey(hwnd, HotkeyStop);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                switch (wParam.ToInt32())
                {
                    case HotkeyPlayPause: PlayPause_Click(null, null); break;
                    case HotkeyNext: Next(); break;
                    case HotkeyPrev: Prev(); break;
                    case HotkeyStop: Stop_Click(null, null); break;
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        // ----- «Остров» -----

        private void Island_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_settings.IslandMode == "hover") Expand(true);
        }

        private void Island_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_settings.IslandMode == "hover" && !_popTimer.IsEnabled) Expand(false);
        }

        // В режиме «По клику» остров раскрывается и сворачивается по клику.
        private void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_settings.IslandMode == "click") Expand(!_expandedState);
        }

        // Колёсико над островом меняет громкость.
        private void Island_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            VolumeSlider.Value = Math.Max(0, Math.Min(1, VolumeSlider.Value + (e.Delta > 0 ? 0.05 : -0.05)));
            e.Handled = true;
        }

        private void Expand(bool on)
        {
            _expandedState = on;
            var duration = TimeSpan.FromMilliseconds(_settings.AnimationMs);
            // BackEase даёт «пружинящее» раскрытие острова.
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };

            Island.BeginAnimation(WidthProperty,
                new DoubleAnimation(on ? 400 : 200, duration) { EasingFunction = ease });
            Island.BeginAnimation(HeightProperty,
                new DoubleAnimation(on ? 200 : 40, duration) { EasingFunction = ease });
            Expanded.BeginAnimation(OpacityProperty,
                new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 220 : 120)));
            Compact.BeginAnimation(OpacityProperty,
                new DoubleAnimation(on ? 0 : 1, TimeSpan.FromMilliseconds(on ? 120 : 220)));

            if (on) AnimateExpandedChildren();
        }

        private void PopIsland()
        {
            _popTimer.Interval = TimeSpan.FromSeconds(_settings.AutoCollapseSec);
            Expand(true);
            _popTimer.Stop();
            _popTimer.Start();
        }

        // Перетаскивание острова за название. После отпускания запоминаем новое место.
        private void Drag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragMove();
            _settings.OffsetX = Left - (SystemParameters.PrimaryScreenWidth - Width) / 2;
            _settings.OffsetY = Top;
            AppSettings.Save(_settings);
        }

        // ----- Анимации -----

        private Storyboard _pulse;
        private bool _pulseBegun;

        // Обложка «дышит», пока играет музыка.
        private void StartPulse()
        {
            if (_pulse == null)
            {
                _pulse = new Storyboard();
                foreach (string prop in new[] { "ScaleX", "ScaleY" })
                {
                    var anim = new DoubleAnimation(1, 1.07, TimeSpan.FromSeconds(1.4))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    Storyboard.SetTarget(anim, BigCover);
                    Storyboard.SetTargetProperty(anim, new PropertyPath("RenderTransform." + prop));
                    _pulse.Children.Add(anim);
                }
            }

            if (_pulseBegun)
            {
                _pulse.Resume(BigCover);
            }
            else
            {
                _pulse.Begin(BigCover, true);
                _pulseBegun = true;
            }
        }

        // Элемент выезжает справа и проявляется.
        private static void AnimateIn(FrameworkElement el)
        {
            var tt = new TranslateTransform(22, 0);
            el.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(420))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            el.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));
        }

        // Тень острова плавно перекрашивается в акцент обложки.
        private void GlowTo(Color color)
        {
            IslandShadow.BeginAnimation(DropShadowEffect.ColorProperty,
                new ColorAnimation(color, TimeSpan.FromMilliseconds(700))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        // Содержимое раскрытого острова появляется по очереди, сверху вниз.
        private void AnimateExpandedChildren()
        {
            int i = 0;
            foreach (UIElement child in Expanded.Children)
            {
                var tt = new TranslateTransform(0, 14);
                child.RenderTransform = tt;
                var delay = TimeSpan.FromMilliseconds(45 * i++);

                tt.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(0, TimeSpan.FromMilliseconds(380))
                    {
                        BeginTime = delay,
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                child.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = delay });
            }
        }

        // ----- Горячие клавиши в окне -----

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Space:
                    // Если фокус на кнопке, Space уже нажимает её, второй раз не переключаем.
                    if (!(e.OriginalSource is Button)) PlayPause_Click(null, null);
                    break;
                case Key.Right:
                    SeekBy(5);
                    break;
                case Key.Left:
                    SeekBy(-5);
                    break;
                case Key.Up:
                    VolumeSlider.Value = Math.Min(1, VolumeSlider.Value + 0.05);
                    break;
                case Key.Down:
                    VolumeSlider.Value = Math.Max(0, VolumeSlider.Value - 0.05);
                    break;
                case Key.N:
                    Next();
                    break;
                case Key.P:
                    Prev();
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        // Перемотка на заданное число секунд (отрицательное — назад).
        private void SeekBy(double seconds)
        {
            if (_reader == null || _reader.Length == 0) return;
            long delta = (long)(seconds * _reader.WaveFormat.AverageBytesPerSecond);
            long pos = Math.Max(0, Math.Min(_reader.Length, _reader.Position + delta));
            int align = _reader.WaveFormat.BlockAlign;
            _reader.Position = pos - pos % align;
            UpdateProgress();
        }

        // ----- Очередь: добавление файлов -----

        private const string AudioFilter = "Аудио|*.mp3;*.wav;*.m4a;*.aac;*.wma|Все файлы|*.*";

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Multiselect = true, Filter = AudioFilter };
            if (dlg.ShowDialog() == true)
                AddFiles(dlg.FileNames);
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
        }

        private void AddFiles(IEnumerable<string> files)
        {
            int start = _playlist.Count;
            foreach (var f in files)
                if (IsAudio(f)) _playlist.Add(f);

            if (_playlist.Count == start) return;
            // Если ничего не загружено, сразу играем первый добавленный трек.
            if (_out == null) PlayIndex(start);
            else UpdateCounter();
            SaveState();
        }

        private static bool IsAudio(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".mp3" || ext == ".wav" || ext == ".m4a" || ext == ".aac" || ext == ".wma";
        }

        // ----- Навигация по очереди -----

        private void PlayIndex(int i)
        {
            _index = i;
            Load(_playlist[i]);
            UpdateCounter();
        }

        private void Next()
        {
            if (_playlist.Count == 0) return;

            int next;
            if (_repeat == RepeatMode.One)
            {
                next = _index;
            }
            else if (_shuffle && _playlist.Count > 1)
            {
                do next = _rng.Next(_playlist.Count); while (next == _index);
            }
            else
            {
                next = _index + 1;
            }

            if (next >= _playlist.Count)
            {
                if (_repeat != RepeatMode.All)
                {
                    Stop_Click(null, null);
                    return;
                }
                next = 0;
            }
            PlayIndex(next);
        }

        private void Prev()
        {
            if (_playlist.Count == 0) return;

            // Если трек уже играет дольше 3 секунд, «назад» просто перематывает в начало.
            if (_reader != null && _reader.CurrentTime.TotalSeconds > 3)
            {
                _reader.Position = 0;
                return;
            }

            int prev = _index - 1;
            if (prev < 0)
                prev = _repeat == RepeatMode.All ? _playlist.Count - 1 : 0;
            PlayIndex(prev);
        }

        private void Next_Click(object sender, RoutedEventArgs e) => Next();
        private void Prev_Click(object sender, RoutedEventArgs e) => Prev();

        private void Shuffle_Click(object sender, RoutedEventArgs e)
        {
            _shuffle = !_shuffle;
            ShuffleBtn.Opacity = _shuffle ? 1 : 0.5;
        }

        private void Repeat_Click(object sender, RoutedEventArgs e)
        {
            _repeat = (RepeatMode)(((int)_repeat + 1) % 3);
            RepeatBtn.Content = _repeat == RepeatMode.One ? "↻1" : "↻";
            RepeatBtn.Opacity = _repeat == RepeatMode.Off ? 0.5 : 1;
        }

        private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _volume = (float)e.NewValue;
            if (_sampleChannel != null) _sampleChannel.Volume = _volume;
        }

        // ----- Загрузка трека -----

        private void Load(string path)
        {
            Stop_Click(null, null);
            DisposePlayback();

            string ext = Path.GetExtension(path).ToLowerInvariant();
            _reader = ext == ".mp3"
                ? (WaveStream)new Mp3FileReader(path)
                : new MediaFoundationReader(path);

            _sampleChannel = new SampleChannel(_reader) { Volume = _volume };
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

            _artist = artist;
            TitleText.Text = title;
            BigTitle.Text = title;
            CompactCover.Source = cover;
            BigCover.Source = cover;

            var accent = AccentFor(cover);
            Resources["Accent"] = new SolidColorBrush(accent);

            // Новый трек: текст въезжает, тень острова перекрашивается под обложку.
            AnimateIn(TitleText);
            AnimateIn(BigTitle);
            AnimateIn(ArtistText);
            GlowTo(accent);
        }

        private void UpdateCounter()
        {
            if (_index < 0) return;
            string prefix = string.IsNullOrEmpty(_artist) ? "" : _artist + "  ·  ";
            ArtistText.Text = prefix + (_index + 1) + "/" + _playlist.Count;
        }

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

        private static Color DominantColor(BitmapSource src)
        {
            var one = new TransformedBitmap(src, new ScaleTransform(1.0 / src.PixelWidth, 1.0 / src.PixelHeight));
            var bgra = new FormatConvertedBitmap(one, PixelFormats.Bgra32, null, 0);
            var px = new byte[4];
            bgra.CopyPixels(px, 4, 0);

            Color c = Color.FromRgb(px[2], px[1], px[0]);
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
            StartPulse();
            _progressTimer.Start();
            _visTimer.Start();
        }

        private void Pause()
        {
            if (_out == null) return;
            _out.Pause();
            if (_pulseBegun) _pulse.Pause(BigCover);
            PlayPauseBtn.Content = "▶";
            _progressTimer.Stop();
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            // Если трека ещё нет, но очередь не пуста, начинаем с первого.
            if (_out == null)
            {
                if (_playlist.Count > 0) PlayIndex(Math.Max(0, _index));
                return;
            }
            if (_out.PlaybackState == PlaybackState.Playing) Pause();
            else Play();
        }

        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            if (_out == null) return;
            _out.Stop();
            if (_pulseBegun)
            {
                _pulse.Stop(BigCover);
                _pulseBegun = false;
            }
            if (_reader != null) _reader.Position = 0;
            Progress.Value = 0;
            PlayPauseBtn.Content = "▶";
            _progressTimer.Stop();
        }

        // Трек доиграл: переходим дальше по очереди.
        private void OnPlaybackStopped()
        {
            if (_reader != null && _reader.Position >= _reader.Length)
                Next();
        }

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

        private void UpdateVisualizer()
        {
            bool playing = _out != null && _out.PlaybackState == PlaybackState.Playing;
            double target = playing ? Math.Min(1.0, _level * 1.6) : 0;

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
            SaveState();
            UnregisterMediaKeys();
            DisposePlayback();
            _popTimer.Stop();
            MediaFoundationApi.Shutdown();
        }
    }
}
