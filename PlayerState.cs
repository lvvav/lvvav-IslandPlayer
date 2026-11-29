using System.Collections.Generic;

namespace IslandPlayer
{
    // Что сохраняем между запусками: очередь, позицию, громкость и режимы.
    public class PlayerState
    {
        public List<string> Playlist { get; set; } = new List<string>();
        public int Index { get; set; } = -1;
        public double Volume { get; set; } = 0.8;
        public bool Shuffle { get; set; }
        public int Repeat { get; set; }
    }
}
