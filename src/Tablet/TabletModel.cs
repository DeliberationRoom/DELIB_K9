using System;
using System.Collections.Generic;

namespace DELIB_K9
{
    internal enum TabletScreen { Home, K9, K9Record, K9Create, Settings, App }
    internal enum TabletKind { Header, Info, Action, Cycle, Toggle }

    internal sealed class TabletItem
    {
        public string Text = "";
        public string Value = "";
        public string Chip = "";      // Cycle rows: the value without the "<  >" decoration
        public TabletKind Kind;
        public string Style = "";
        public Action Enter;
        public Action<int> Cycle;
        public bool Selectable { get { return Kind == TabletKind.Action || Kind == TabletKind.Cycle || Kind == TabletKind.Toggle; } }
    }

    internal sealed class TabletTile
    {
        public string Id;
        public string Title;
        public string Upper = "";     // precomputed so the render thread never allocates it
        public string Icon;
        public string Desc = "";
    }

    internal sealed class TabletCard
    {
        public bool Created;
        public string Name = "", Breed = "", Specialty = "", Status = "", Bonus = "";
        public string LevelText = "", XpText = "", BondText = "";
        public bool OnScene;
        public int Level, XpInto, XpSize, Bond;
        public long Xp;
        public List<KeyValuePair<string, int>> Stats = new List<KeyValuePair<string, int>>();
    }

    /// <summary>Immutable snapshot the fiber builds and the render thread draws.</summary>
    internal sealed class TabletView
    {
        public TabletScreen Screen;
        public string Title = "";
        public string Crumb = "";
        public string Officer = "";
        public string Clock = "--:--", Date = "";
        public string PillText = "";
        public int PillTone;          // 0 muted, 1 good, 2 warn, 3 bad
        public string StripWeather = "--", StripK9 = "None";
        public string CloseKey = "F18";
        public bool Adjust;           // selected row is a Left/Right cycler
        public int NavActive;         // 0 = Home, i + 1 = Tiles[i]
        public int NavFocus = -1;     // Home screen: the highlighted tile (+1); -1 elsewhere
        public List<TabletTile> Tiles = new List<TabletTile>();
        public List<TabletItem> Items = new List<TabletItem>();
        public int Selected;
        public int Scroll;
        public string Status = "";
        public TabletCard Card;
        public string BackLabel = "Home";   // app header button: "Home", or the parent app (e.g. "K9 Unit")
        public int HoverZone;               // mouse hover: 0 none, 1 header Home/back button, 2 home bar, 3 home K9 widget
        public int HomePage;                // home grid page when nothing is selected
        public float ResW = 1920f, ResH = 1080f;   // screen size read on the fiber (render thread never calls Game.Resolution)
    }
}
