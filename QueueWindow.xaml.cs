using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IslandPlayer
{
    public partial class QueueWindow : Window
    {
        private readonly Action<int> _play;

        public QueueWindow(IList<string> playlist, int current, Action<int> play)
        {
            InitializeComponent();
            _play = play;

            for (int i = 0; i < playlist.Count; i++)
            {
                List.Items.Add(new ListBoxItem
                {
                    Content = (i + 1) + ". " + Path.GetFileNameWithoutExtension(playlist[i]),
                    Tag = i
                });
            }

            if (current >= 0 && current < List.Items.Count)
            {
                List.SelectedIndex = current;
            }
        }

        // Открываем под островом, по центру.
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (Owner != null)
            {
                Left = Owner.Left + (Owner.Width - Width) / 2;
                Top = Owner.Top + 60;
            }
            if (List.SelectedItem != null)
                List.ScrollIntoView(List.SelectedItem);
        }

        private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (List.SelectedItem is ListBoxItem item && item.Tag is int index)
                _play(index);
        }

        // Клик в другое место закрывает окно, как у острова.
        private void Window_Deactivated(object sender, EventArgs e) => Close();
    }
}
