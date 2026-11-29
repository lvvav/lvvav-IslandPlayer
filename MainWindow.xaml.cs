using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace IslandPlayer
{
    public partial class MainWindow : Window
    {
        private WaveOutEvent _out;
        private WaveStream _reader;

        // Таймер работает только во время воспроизведения и обновляет прогресс раз в 250 мс.
        private readonly DispatcherTimer _timer;

        public MainWindow()
        {
            InitializeComponent();

            // Media Foundation есть в Windows 10 1809 и новее; нужен для M4A/AAC/WMA.
            MediaFoundationApi.Startup();

            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (s, e) => UpdateProgress();
        }

        // ----- Анимация «острова» -----

        private void Island_MouseEnter(object sender, MouseEventArgs e) => Expand(true);
        private void Island_MouseLeave(object sender, MouseEventArgs e) => Expand(false);

        private void Expand(bool on)
        {
            var duration = TimeSpan.FromMilliseconds(260);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            Island.BeginAnimation(WidthProperty,
                new DoubleAnimation(on ? 380 : 200, duration) { EasingFunction = ease });
            Island.BeginAnimation(HeightProperty,
                new DoubleAnimation(on ? 120 : 40, duration) { EasingFunction = ease });
            Expanded.BeginAnimation(OpacityProperty,
                new DoubleAnimation(on ? 1 : 0, duration));
        }

        private void Drag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            DragMove();
        }

        // ----- Воспроизведение -----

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

            // Mp3FileReader легче, чем Media Foundation, поэтому для MP3 берём его.
            _reader = ext == ".mp3"
                ? (WaveStream)new Mp3FileReader(path)
                : new MediaFoundationReader(path);

            _out = new WaveOutEvent { DesiredLatency = 120 };
            _out.PlaybackStopped += (s, e) => OnPlaybackStopped();
            _out.Init(_reader);

            TitleText.Text = Path.GetFileNameWithoutExtension(path);
            Play();
        }

        private void Play()
        {
            if (_out == null) return;
            _out.Play();
            PlayPauseBtn.Content = "❚❚";
            _timer.Start();
        }

        private void Pause()
        {
            if (_out == null) return;
            _out.Pause();
            PlayPauseBtn.Content = "▶";
            _timer.Stop();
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
            _timer.Stop();
        }

        private void OnPlaybackStopped()
        {
            // Событие приходит из другого потока, поэтому возвращаемся в UI-поток.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_reader != null && _reader.Position >= _reader.Length)
                    Stop_Click(null, null);
            }));
        }

        private void UpdateProgress()
        {
            if (_reader == null || _reader.Length == 0) return;
            Progress.Value = _reader.Position * 100.0 / _reader.Length;
        }

        // ----- Освобождение ресурсов (важно для низкого расхода памяти) -----

        private void DisposePlayback()
        {
            _timer.Stop();
            _out?.Dispose();
            _out = null;
            _reader?.Dispose();
            _reader = null;
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            DisposePlayback();
            MediaFoundationApi.Shutdown();
        }
    }
}
