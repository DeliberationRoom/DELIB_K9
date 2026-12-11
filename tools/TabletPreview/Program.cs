using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using DELIB_K9;
using DELIB_K9.Core;

/// <summary>Renders the real TabletRenderer (same layout code as the game) onto PNGs with GDI+. Run: dotnet run -- outDir</summary>
internal sealed class GdiGfx : ITabletGfx
{
    private readonly Graphics _g;
    private readonly Dictionary<string, Font> _fonts = new Dictionary<string, Font>();
    internal int OverflowCount;
    internal GdiGfx(Graphics g)
    {
        _g = g;
        _g.SmoothingMode = SmoothingMode.AntiAlias;
        _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
    }
    private Font F(bool strong, float size)
    {
        string k = (strong ? "S" : "N") + size;
        Font f;
        if (!_fonts.TryGetValue(k, out f)) { f = new Font(strong ? "Segoe UI Semibold" : "Segoe UI", size, GraphicsUnit.Pixel); _fonts[k] = f; }
        return f;
    }
    public void Rect(float x, float y, float w, float h, Color c) { using (var b = new SolidBrush(c)) _g.FillRectangle(b, x, y, w, h); }
    public void RoundRect(float x, float y, float w, float h, Color c, float r, int corners)
    {
        if (r < 1f || corners == 0) { Rect(x, y, w, h, c); return; }
        float d = Math.Min(r, Math.Min(w, h) / 2f) * 2f;
        using (var p = new GraphicsPath())
        using (var b = new SolidBrush(c))
        {
            if ((corners & 1) != 0) p.AddArc(x, y, d, d, 180, 90); else p.AddLine(x, y, x, y);
            if ((corners & 2) != 0) p.AddArc(x + w - d, y, d, d, 270, 90); else p.AddLine(x + w, y, x + w, y);
            if ((corners & 4) != 0) p.AddArc(x + w - d, y + h - d, d, d, 0, 90); else p.AddLine(x + w, y + h, x + w, y + h);
            if ((corners & 8) != 0) p.AddArc(x, y + h - d, d, d, 90, 90); else p.AddLine(x, y + h, x, y + h);
            p.CloseFigure();
            _g.FillPath(b, p);
        }
    }
    public void Text(string s, bool strong, float size, float x, float y, Color c)
    {
        using (var b = new SolidBrush(c)) _g.DrawString(s, F(strong, size), b, x, y, StringFormat.GenericTypographic);
    }
    public float Measure(string s, bool strong, float size) { return _g.MeasureString(s, F(strong, size), PointF.Empty, StringFormat.GenericTypographic).Width; }
    public void Symbol(TabletSymbol sym, float x, float y, float size, Color c)
    {
        using (var bmp = new Bitmap(TabletSymbols.BitmapSize, TabletSymbols.BitmapSize, PixelFormat.Format32bppArgb))
        {
            TabletSymbols.PaintTo(bmp, sym, c);
            var old = _g.InterpolationMode; _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _g.DrawImage(bmp, x, y, size, size);
            _g.InterpolationMode = old;
        }
    }
}

internal static class Program
{
    private static TabletItem H(string t, string v = "") { return new TabletItem { Text = t, Value = v, Kind = TabletKind.Header }; }
    private static TabletItem I(string t, string v = "", string st = "") { return new TabletItem { Text = t, Value = v, Kind = TabletKind.Info, Style = st }; }
    private static TabletItem A(string t, string v = "", string st = "") { return new TabletItem { Text = t, Value = v, Kind = TabletKind.Action, Style = st, Enter = () => { } }; }
    private static TabletItem C(string t, string v) { return new TabletItem { Text = t, Value = "<  " + v + "  >", Chip = v, Kind = TabletKind.Cycle }; }
    private static TabletItem T(string t, string v) { return new TabletItem { Text = t, Value = v, Kind = TabletKind.Toggle }; }

    private static TabletCard Card()
    {
        var c = new TabletCard { Created = true, Name = "Rex", Breed = "German Shepherd", Specialty = "Sniff", Status = "On scene", OnScene = true, Level = 5, XpInto = 180, XpSize = 450, Xp = 1730, Bond = 42,
            Bonus = "Level 5: sniff 30% faster, detection +15%", LevelText = "LEVEL 5", XpText = "XP 180 / 450", BondText = "BOND 42" };
        c.Stats.Add(new KeyValuePair<string, int>("Speed", 62)); c.Stats.Add(new KeyValuePair<string, int>("Detection", 78));
        c.Stats.Add(new KeyValuePair<string, int>("Obedience", 55)); c.Stats.Add(new KeyValuePair<string, int>("Tracking", 34));
        c.Stats.Add(new KeyValuePair<string, int>("Stamina", 70));
        return c;
    }

    private static List<TabletTile> Tiles()
    {
        return new List<TabletTile>
        {
            new TabletTile { Id = "k9", Title = "K9 Unit", Upper = "K9 UNIT", Icon = "paw", Desc = "Partner, controls and service record" },
            new TabletTile { Id = "settings", Title = "Settings", Upper = "SETTINGS", Icon = "gear", Desc = "Weather, time and mod toggles" },
            new TabletTile { Id = "delib.bodycam", Title = "Bodycam", Upper = "BODYCAM", Icon = "camera", Desc = "DELIB mod app" },
            new TabletTile { Id = "delib.speed", Title = "Speed Enforcement", Upper = "SPEED ENFORCEMENT", Icon = "radar", Desc = "DELIB mod app" },
            new TabletTile { Id = "delib.pc", Title = "Police Computer Extras With A Very Long Name", Upper = "POLICE COMPUTER EXTRAS WITH A VERY LONG NAME", Icon = "computer", Desc = "DELIB mod app" },
            new TabletTile { Id = "x", Title = "Mystery", Upper = "MYSTERY", Icon = "unknown", Desc = "DELIB mod app" },
        };
    }

    private static TabletView Base(TabletScreen s, string title, string crumb)
    {
        return new TabletView { Screen = s, Title = title, Crumb = crumb, Officer = "Ofc. H. Gardner, Patrol Division", Clock = "21:47", Date = "12/10/26",
            PillText = "K9 ON SCENE", PillTone = 1, StripWeather = "Extra Sunny", StripK9 = "Rex", Tiles = Tiles(), Card = Card() };
    }

    private static void Save(string dir, string name, TabletView v, int w, int h) { Save(dir, name, v, w, h, -1f, -1f); }

    /// <summary>cx, cy: cursor position in logical tablet units (negative = no cursor).</summary>
    private static void Save(string dir, string name, TabletView v, int w, int h, float cx, float cy)
    {
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            // Fake game scene so the backdrop dim and bezel read like in game.
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(255, 70, 92, 112), Color.FromArgb(255, 30, 36, 44), 90f)) g.FillRectangle(br, 0, 0, w, h);
            using (var br = new SolidBrush(Color.FromArgb(255, 44, 48, 52))) g.FillRectangle(br, 0, h * 0.62f, w, h * 0.38f);
            using (var br = new SolidBrush(Color.FromArgb(255, 26, 30, 36))) { g.FillRectangle(br, w * 0.05f, h * 0.25f, w * 0.12f, h * 0.4f); g.FillRectangle(br, w * 0.8f, h * 0.18f, w * 0.1f, h * 0.47f); }
            var gfx = new GdiGfx(g);
            float u = TabletLayout.Unit(w, h);
            float ox = (float)Math.Round((w - TabletLayout.ScreenW * u) / 2f), oy = (float)Math.Round((h - TabletLayout.ScreenH * u) / 2f);
            new TabletRenderer().Draw(gfx, v, w, h, 1f, Environment.TickCount, ox + cx * u, oy + cy * u, cx >= 0f);
            Directory.CreateDirectory(dir);
            bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        }
    }

    /// <summary>HUD Layout editor over a fake scene: all four mods installed at their defaults, radar being dragged.</summary>
    private static void SaveHudEdit(string dir, string name, int w, int h)
    {
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(255, 70, 92, 112), Color.FromArgb(255, 30, 36, 44), 90f)) g.FillRectangle(br, 0, 0, w, h);
            using (var br = new SolidBrush(Color.FromArgb(255, 44, 48, 52))) g.FillRectangle(br, 0, h * 0.62f, w, h * 0.38f);
            var gfx = new GdiGfx(g);
            var installed = new List<string> { "bodycam", "callout", "radar", "mdt" };
            var ed = new HudLayoutEditor(new DelibHudLayout(), installed, w, h, null);
            float[] rs = DelibHudLayout.NominalSize("radar", w, h);
            float[] ro = DelibHudLayout.DefaultOrigin("radar", w, h, rs[0], rs[1]);
            ed.BeginDrag(ro[0] + 20f, ro[1] + 20f);
            ed.DragTo(ro[0] - 380f, ro[1] - 160f);
            var v = new HudEditView { ResW = w, ResH = h, Boxes = ed.Snapshot(), Drag = ed.DraggingIndex, Hover = ed.DraggingIndex, Dirty = ed.Dirty,
                ToolbarHover = HudLayoutEditor.ToolbarSave, CursorOn = true, CursorX = ro[0] - 360f, CursorY = ro[1] - 140f };
            new HudEditRenderer().Draw(gfx, v);
            Directory.CreateDirectory(dir);
            bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        }
    }

    private static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : "out";
        int w = 2560, h = 1440;

        TabletView home = Base(TabletScreen.Home, "Home", "HOME");
        home.NavActive = 0; home.NavFocus = 1; home.Selected = 0;
        LRect hic = TabletLayout.HomeIcon(0);

        TabletView k9 = Base(TabletScreen.K9, "K9 unit", "K9 UNIT");
        k9.NavActive = 1;
        k9.Items = new List<TabletItem> {
            H("DOG CONTROLS", "Follow"), A("Follow"), A("Stay"), A("Load into nearest vehicle"), A("Sniff nearest"), A("Sniff what I'm looking at"), A("Recall"), A("Stand down (remove)"),
            H("CARE"), A("Give Treat", "+10 XP, +2 bond", "gold"), H("CAREER"), A("Service Record"), };
        k9.Selected = 3; k9.Scroll = 0; k9.Adjust = false;

        TabletView set = Base(TabletScreen.Settings, "Settings", "SETTINGS");
        set.NavActive = 2; set.PillText = "WORLD CONTROL"; set.PillTone = 0; set.Adjust = true;
        set.Items = new List<TabletItem> {
            H("WEATHER", "last set: Extra Sunny"), C("Weather", "Extra Sunny"),
            H("TIME", "21:47"), C("Hour", "21"), C("Minute", "45"), A("Set Time", "21:45"), C("Preset", "Evening 18:00"), T("Freeze Time", "OFF"),
            H("DAY / NIGHT LENGTH", "real time per phase"), C("Day Length (06:00-21:00)", "Default (48 min)"),
            H("OTHER MODS"), T("Bodycam: Real Recording (Rockstar Editor) With An Extra Long Label To Test", "ON"), T("Speed enforcement overlay", "--") };
        set.Selected = 4;
        set.Status = "Weather: Extra Sunny (smooth 15 s change)";

        TabletView app = Base(TabletScreen.App, "Bodycam", "BODYCAM");
        app.NavActive = 3; app.PillText = "MOD APP"; app.PillTone = 0;
        app.Items = new List<TabletItem> {
            H("STATUS", "Recording"), I("Camera", "ON", "good"), I("Recording since", "21:31:07"), A("Stop recording", "", "bad"), A("Toggle bodycam"),
            H("LOG"), I("21:44  Stop: 2014 Vapid Stanier (plate 22ABC123) a very long log line that should be cut"), I("21:40", "Taser deployed"), I("21:32", "Recording started"), I("20:58", "Shift start") };
        app.Selected = 3;

        TabletView rec = Base(TabletScreen.K9Record, "Service record", "K9 UNIT  /  SERVICE RECORD");
        rec.NavActive = 1;
        rec.Items = new List<TabletItem> { H("SERVICE RECORD", "Rex"), I("Total sniffs", "128"), I("Narcotics finds", "31"), I("Suspects bitten / held", "7"), I("Apprehensions", "5"), I("Tracks", "12"), I("Shifts", "9"),
            I("Deployments", "23"), I("Treats", "40"), I("Time on duty (deployed)", "3h 21m"), H("PROFILE"), I("Breed / specialty", "German Shepherd / Sniff"), I("Level bonus", "Level 5: sniff 30% faster"), I("Bond", "42 / 100"), A("Back") };
        rec.Selected = 14; rec.Scroll = 3; rec.BackLabel = "K9 Unit";

        TabletView cr = Base(TabletScreen.K9Create, "New K9 partner", "K9 UNIT  /  NEW K9");
        cr.NavActive = 1; cr.Card = new TabletCard(); cr.PillText = "NO K9 YET"; cr.PillTone = 2; cr.StripK9 = "None"; cr.Adjust = true;
        cr.Items = new List<TabletItem> { H("CREATE YOUR K9", "permanent"), A("Name", "Enter to type"), C("Breed", "Belgian Malinois"), C("Specialty", "Bite"),
            I("Bite: Send / takedowns. Levels raise run speed only.", "", "muted"), I("GTA has no Malinois model; it uses the shepherd model.", "", "muted"), A("Create & Lock", "", "gold"), A("Cancel") };
        cr.Selected = 2; cr.BackLabel = "K9 Unit";

        Save(dir, "tablet_home.png", home, w, h, hic.X + 40f, hic.Y + 34f);
        LRect sl = TabletLayout.SideList;
        Save(dir, "tablet_k9.png", k9, w, h, sl.X + 200f, sl.Y + 8f + TabletLayout.RowPitch * 3 + 14f);
        TabletView homeHover = Base(TabletScreen.Home, "Home", "HOME");
        homeHover.NavFocus = -1; homeHover.HoverZone = 3;
        Save(dir, "tablet_home_widget_hover.png", homeHover, w, h, TabletLayout.K9Widget.X + 150f, TabletLayout.K9Widget.Y + 120f);
        TabletView k9Back = Base(TabletScreen.K9, "K9 unit", "K9 UNIT");
        k9Back.Items = k9.Items; k9Back.Selected = 1; k9Back.HoverZone = 1;
        Save(dir, "tablet_k9_homebutton_hover.png", k9Back, w, h, TabletLayout.HomeButton.X + 50f, TabletLayout.HomeButton.Y + 14f);
        Save(dir, "tablet_settings.png", set, w, h);
        Save(dir, "tablet_app_bodycam.png", app, w, h);
        Save(dir, "tablet_record.png", rec, w, h);
        Save(dir, "tablet_create.png", cr, w, h);
        Save(dir, "tablet_home_1080p.png", home, 1920, 1080);
        Save(dir, "tablet_settings_1080p.png", set, 1920, 1080);
        SaveHudEdit(dir, "hud_layout_editor.png", w, h);
        SaveHudEdit(dir, "hud_layout_editor_1080p.png", 1920, 1080);

        // contact sheet 2x3 of 1280x720 thumbs
        string[] names = { "tablet_home.png", "tablet_k9.png", "tablet_settings.png", "tablet_app_bodycam.png", "tablet_record.png", "tablet_create.png" };
        using (var sheet = new Bitmap(2560, 2160))
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < names.Length; i++)
                using (var img = Image.FromFile(Path.Combine(dir, names[i])))
                    g.DrawImage(img, (i % 2) * 1280, (i / 2) * 720, 1280, 720);
            sheet.Save(Path.Combine(dir, "tablet_ui.png"), ImageFormat.Png);
        }
        Console.WriteLine("ok " + dir);
        return 0;
    }
}
