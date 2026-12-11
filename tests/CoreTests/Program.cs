using System.IO;
using System;
using System.Collections.Generic;
using DELIB_K9.Core;

internal static class Program
{
    private static int _pass, _fail;

    private static void Check(bool ok, string name)
    {
        if (ok) _pass++; else { _fail++; Console.WriteLine("FAIL: " + name); }
    }

    private static bool Near(double a, double b, double eps = 1e-6) { return Math.Abs(a - b) <= eps; }

    private static int Main()
    {
        Leveling();
        SniffAndBite();
        Creation();
        CareerJson();
        Clock();
        SettingsJson();
        Registry();
        Json();
        TabletLayoutTests();
        HudLayoutTests();
        TabletHomeTests();
        CareerStoreTests();
        DelibHudLayoutSharedTests();
        ResolvePathTests();
        HudLayoutEditorTests();
        ScrollTests();
        Console.WriteLine("passed " + _pass + ", failed " + _fail);
        return _fail == 0 ? 0 : 1;
    }

    private static void Leveling()
    {
        Check(CareerRules.XpAtLevelStart(1) == 0, "L1 starts at 0");
        Check(CareerRules.XpAtLevelStart(2) == 300, "L2 at 300");
        Check(CareerRules.XpAtLevelStart(3) == 750, "L3 at 750");
        Check(CareerRules.LevelForXp(0) == 1, "0xp = L1");
        Check(CareerRules.LevelForXp(299) == 1, "299xp = L1");
        Check(CareerRules.LevelForXp(300) == 2, "300xp = L2");
        Check(CareerRules.LevelForXp(long.MaxValue / 2) == CareerRules.MaxLevel, "huge xp capped");
        Check(CareerRules.XpForNextLevel(CareerRules.MaxLevel) == 0, "no next at max");
        for (int l = 1; l < CareerRules.MaxLevel; l++)
            Check(CareerRules.LevelForXp(CareerRules.XpAtLevelStart(l + 1) - 1) == l, "boundary " + l);
        var c = new K9Career(); string err;
        Check(c.AddXp(500) == 0, "no xp before creation");
        c.TryCreate("Rex", "German Shepherd", Specialty.Bite, "", out err);
        Check(c.AddXp(299) == 0, "no level up at 299");
        Check(c.AddXp(1) == 2, "level up to 2 reported");
        Check(c.AddXp(-50) == 0 && c.Xp == 300, "negative xp ignored");
        c.AddXp(10000000);
        Check(c.Level == CareerRules.MaxLevel && c.Xp == CareerRules.XpAtLevelStart(CareerRules.MaxLevel), "xp capped at max");
        int into, size; c.LevelProgress(out into, out size);
        Check(into == 0 && size == 0, "max level progress 0/0");
        c.AddBond(500); Check(c.Bond == 100, "bond cap");
        c.AddBond(-500); Check(c.Bond == 0, "bond floor");
    }

    private static void SniffAndBite()
    {
        Check(Near(CareerRules.DetectionChance(1), 0.75), "detect 75% at L1");
        Check(Near(CareerRules.DetectionChance(CareerRules.MaxLevel), 1.0), "detect 100% at max");
        for (int l = 1; l < CareerRules.MaxLevel; l++)
            Check(CareerRules.DetectionChance(l + 1) > CareerRules.DetectionChance(l), "detect rises " + l);
        // No false positives, at any level and any roll.
        bool anyFalse = false;
        for (int l = 1; l <= CareerRules.MaxLevel; l++)
            for (double r = 0; r < 1; r += 0.01) anyFalse |= CareerRules.SniffAlerts(false, l, r);
        Check(!anyFalse, "never a false positive");
        Check(CareerRules.SniffAlerts(true, CareerRules.MaxLevel, 0.999), "max level always finds real drugs");
        Check(!CareerRules.SniffAlerts(true, 1, 0.80), "L1 can miss (roll .80 > .75)");
        Check(CareerRules.SniffAlerts(true, 1, 0.70), "L1 finds (roll .70)");
        Check(Near(CareerRules.SniffTimeFactor(1), 1.0) && Near(CareerRules.SniffTimeFactor(20), 0.6), "sniff speed 1.0 -> 0.6");
        Check(Near(CareerRules.MoveRate(1), 1.0) && Math.Abs(CareerRules.MoveRate(20) - 1.15f) < 1e-5, "move rate 1.0 -> 1.15");
        foreach (Specialty sp in new[] { Specialty.Bite, Specialty.Sniff })
            foreach (var kv in CareerRules.Stats(sp, 20, 100, 1000))
                Check(kv.Value >= 0 && kv.Value <= 100, "stat 0-100 " + sp + " " + kv.Key);
    }

    private static void Creation()
    {
        var c = new K9Career(); string err;
        Check(!c.TryCreate("", "German Shepherd", Specialty.Bite, "", out err), "empty name rejected");
        Check(!c.TryCreate("Rex", "Poodle", Specialty.Bite, "", out err), "unknown breed rejected");
        Check(c.TryCreate("  rex   the  dog!!123 ", "Belgian Malinois", Specialty.Sniff, "t", out err), "create ok");
        Check(c.Name == "Rex the dog", "name sanitized: '" + c.Name + "'");
        Check(!c.TryCreate("Max", "Husky", Specialty.Bite, "", out err) && c.Name == "Rex the dog" && c.Specialty == Specialty.Sniff, "identity locked");
        Check(CareerRules.SanitizeName("Abcdefghijklmnopqrstuvwxyz").Length == CareerRules.MaxNameLength, "name max length");
        Check(CareerRules.ModelForBreed("Labrador Retriever") == "a_c_retriever", "lab model");
    }

    private static void CareerJson()
    {
        var c = new K9Career(); string err;
        c.TryCreate("Rex", "German Shepherd", Specialty.Bite, "2026-12-10 02:00", out err);
        c.AddXp(1234); c.AddBond(12); c.Sniffs = 3; c.Finds = 2; c.SuspectsBitten = 4; c.Apprehensions = 3; c.Shifts = 5;
        c.Deployments = 6; c.Treats = 7; c.SecondsOnDuty = 3661; c.Tracks = 1;
        var back = K9Career.FromJson(JsonLite.ParseObject(JsonLite.Serialize(c.ToJson())));
        Check(back.Created && back.Name == "Rex" && back.Breed == "German Shepherd" && back.Specialty == Specialty.Bite, "identity roundtrip");
        Check(back.Xp == 1234 && back.Bond == 12 && back.Level == c.Level, "xp roundtrip");
        Check(back.Sniffs == 3 && back.Finds == 2 && back.SuspectsBitten == 4 && back.Apprehensions == 3 && back.Shifts == 5
              && back.Deployments == 6 && back.Treats == 7 && back.SecondsOnDuty == 3661 && back.Tracks == 1, "record roundtrip");
        var tampered = JsonLite.ParseObject("{\"created\":true,\"name\":\"\",\"breed\":\"German Shepherd\",\"xp\":-5}");
        var t = K9Career.FromJson(tampered);
        Check(!t.Created && t.Xp == 0, "bad file -> not created, xp >= 0");
        Check(!K9Career.FromJson(null).Created, "null -> empty");
        Check(CareerRules.FormatDuration(3661) == "1h 01m" && CareerRules.FormatDuration(59) == "0m", "duration format");
    }

    private static void Clock()
    {
        Check(ClockRules.IsDay(6) && ClockRules.IsDay(20) && !ClockRules.IsDay(21) && !ClockRules.IsDay(5) && !ClockRules.IsDay(0), "day/night hours");
        Check(Near(ClockRules.MsPerGameMinute(0, true, 2000), 2000), "default = game ms");
        Check(Near(ClockRules.MsPerGameMinute(ClockRules.RealTime, true, 2000), 60000), "real time = 60000");
        Check(Near(ClockRules.MsPerGameMinute(45, true, 2000), 45 * 60000.0 / 900), "45 min day");
        Check(Near(ClockRules.MsPerGameMinute(45, false, 2000), 45 * 60000.0 / 540), "45 min night");
        Check(!ClockRules.NeedsCustomClock(0, 0) && ClockRules.NeedsCustomClock(0, 60), "custom clock needed only when non-default");
        // A full day phase at a 12-minute preset advances 06:00 -> 21:00 in 12 real minutes.
        double t = ClockRules.Advance(6 * 3600, 12 * 60000, 12, 0, 2000);
        Check(Near(t, 21 * 3600, 0.01), "12-min day ends at 21:00 (got " + t + ")");
        // Night at 12 min: 21:00 -> 06:00 (crosses midnight).
        t = ClockRules.Advance(21 * 3600, 12 * 60000, 0, 12, 2000);
        Check(Near(t, 6 * 3600, 0.01), "12-min night ends at 06:00 (got " + t + ")");
        // Crossing a boundary switches rate: 20:59 with day real-time, night default 2000ms/min.
        t = ClockRules.Advance(20 * 3600 + 59 * 60, 60000 + 2000, ClockRules.RealTime, 0, 2000);
        Check(Near(t, 21 * 3600 + 60, 0.01), "rate switches at 21:00 (got " + t + ")");
        t = ClockRules.Advance(23 * 3600 + 59 * 60 + 59, 2000, 0, 0, 2000);
        Check(t >= 0 && t < 86400, "wraps midnight");
        Check(ClockRules.PresetLabel(0, true, 2000) == "Default (30 min)" && ClockRules.PresetLabel(0, false, 2000) == "Default (18 min)", "default labels");
        Check(ClockRules.PresetLabel(90, true, 2000) == "1 h 30 min" && ClockRules.PresetLabel(-1, true, 2000) == "Real-time", "labels");
        Check(ClockRules.DayPresets[0] == 12 && ClockRules.NightPresets[0] == 12, "fastest preset ~12 min");
        Check(ClockRules.NextPreset(ClockRules.DayPresets, 0, 1) == 45 && ClockRules.NextPreset(ClockRules.DayPresets, 12, -1) == ClockRules.RealTime, "preset cycling");
    }

    private static void SettingsJson()
    {
        var s = new TabletSettings { DayLengthPreset = 60, NightLengthPreset = ClockRules.RealTime, FreezeTime = true, LastWeather = "RAIN" };
        var b = TabletSettings.FromJson(JsonLite.ParseObject(JsonLite.Serialize(s.ToJson())));
        Check(b.DayLengthPreset == 60 && b.NightLengthPreset == -1 && b.FreezeTime && b.LastWeather == "RAIN", "settings roundtrip");
        var bad = TabletSettings.FromJson(JsonLite.ParseObject("{\"dayLengthMinutes\":7,\"nightLengthMinutes\":\"x\"}"));
        Check(bad.DayLengthPreset == 0 && bad.NightLengthPreset == 0, "invalid presets -> default");
    }

    private static void Registry()
    {
        var reg = new TabletRegistry();
        Func<List<Dictionary<string, string>>> rows = () => new List<Dictionary<string, string>>
        {
            new Dictionary<string, string> { { "text", "Status" }, { "detail", "On" }, { "style", "HEADER" } },
            new Dictionary<string, string> { { "text", "Do it" }, { "action", "go" } },
        };
        string last = null;
        Check(reg.RegisterApp("delib.bodycam", "Bodycam", "camera", rows, a => last = a), "register app");
        Check(!reg.RegisterApp("bad id!", "x", "", rows, null), "bad id rejected");
        Check(!reg.RegisterApp("k9", "x", "", rows, null) && !reg.RegisterToggle("settings", "x", () => true, v => { }), "reserved ids rejected");
        Check(!reg.RegisterApp("x", "x", "", null, null), "null rows rejected");
        Check(reg.RegisterApp("delib.bodycam", "Bodycam 2", "camera", rows, null) && reg.Apps().Count == 1 && reg.Apps()[0].Title == "Bodycam 2", "re-register replaces");
        string err;
        var got = TabletRegistry.SafeRows(reg.FindApp("delib.bodycam"), out err);
        Check(got.Count == 2 && got[0].Style == "header" && !got[0].Selectable && got[1].Selectable, "rows mapped");
        reg.RegisterApp("delib.bodycam", "Bodycam", "camera", rows, a => last = a);
        Check(TabletRegistry.SafeAction(reg.FindApp("delib.bodycam"), "go", out err) && last == "go", "action routed");
        bool state = false;
        Check(reg.RegisterToggle("delib.bodycam.real", "Real recording", () => state, v => state = v), "register toggle");
        var tg = reg.Toggles()[0];
        Check(TabletRegistry.SafeSet(tg, true) && TabletRegistry.SafeGet(tg) == true, "toggle set/get");
        reg.RegisterApp("broken", "Broken", "", () => { throw new InvalidOperationException(); }, null);
        var broken = reg.FindApp("broken");
        for (int i = 0; i < TabletRegistry.MaxFailures; i++) TabletRegistry.SafeRows(broken, out err);
        Check(broken.Disabled && err != null, "broken app disabled after repeated failures");
        var bt = new RegisteredToggle { Id = "t", Label = "t", Get = () => { throw new Exception(); }, Set = v => { } };
        Check(TabletRegistry.SafeGet(bt) == null, "toggle failure -> null");
        Check(reg.Unregister("delib.bodycam") && !reg.FindApp("delib.bodycam").HasValueSafe(), "unregister app");
        Check(reg.Unregister("delib.bodycam.real") && reg.Toggles().Count == 0, "unregister toggle");
        Check(!reg.Unregister("nothing"), "unregister unknown = false");
        for (int i = 0; i < 20; i++) reg.RegisterApp("app" + i, "A", "", rows, null);
        Check(reg.Apps().Count == TabletRegistry.MaxApps, "app cap");
    }

    private static bool HasValueSafe(this RegisteredApp a) { return a != null; }

    private static void Json()
    {
        var d = JsonLite.ParseObject("{ \"a\": \"x\\\"y\\u0041\", \"b\": [1, 2.5, true, null], \"c\": {} }");
        Check(JsonLite.GetString(d, "a", "") == "x\"yA", "json string escapes");
        var l = d["b"] as List<object>;
        Check(l != null && l.Count == 4 && (double)l[1] == 2.5 && (bool)l[2] && l[3] == null, "json array");
        bool threw = false;
        try { JsonLite.Parse("{\"a\":1,}"); } catch (FormatException) { threw = true; }
        Check(threw, "bad json throws");
        string s = JsonLite.Serialize(new Dictionary<string, object> { { "n", "Rex \"K9\"" }, { "x", 1.5 } });
        Check(JsonLite.GetString(JsonLite.ParseObject(s), "n", "") == "Rex \"K9\"", "serialize roundtrip");
    }

    private static void TabletLayoutTests()
    {
        // unit scales with the screen; the device stays inside ~86% at 1080p and 1440p
        float u1080 = TabletLayout.Unit(1920, 1080), u1440 = TabletLayout.Unit(2560, 1440);
        Check(u1440 > u1080 && Near(u1440 / u1080, 4f / 3f, 0.01), "unit scales 1440 vs 1080");
        Check((TabletLayout.ScreenW + TabletLayout.Bezel * 2) * u1080 <= 1920 * 0.87f, "fits 1080p width");
        Check((TabletLayout.ScreenH + TabletLayout.Bezel * 2) * u1440 <= 1440 * 0.87f, "fits 1440p height");
        Check(TabletLayout.Unit(10, 10) >= 0.5f, "unit floor");
        Check(TabletLayout.ListRows(TabletLayout.BodyH) == 12, "12 list rows in the body");
        Check(TabletLayout.ListRows(10) == 3, "list rows floor of 3");
        Check(TabletLayout.NavFirst(5, 9, 4) == 0, "nav: all fit");
        Check(TabletLayout.NavFirst(15, 9, 3) == 0, "nav: focus near top");
        Check(TabletLayout.NavFirst(15, 9, 12) == 4, "nav: focus below the window scrolls");
        Check(TabletLayout.NavFirst(15, 9, 99) == 6, "nav: clamped to the end");
        Check(TabletLayout.GridFirstRow(0, 4) == 0 && TabletLayout.GridFirstRow(9, 2) == 3, "grid first row");
        Check(Near(TabletLayout.Ease(0f), 0) && Near(TabletLayout.Ease(1f), 1) && TabletLayout.Ease(0.5f) > 0.5f, "ease out");
        Check(TabletLayout.QuantizeAlpha(0f, 6) == 0 && TabletLayout.QuantizeAlpha(1f, 6) == 255, "alpha ends");
        Check(TabletLayout.QuantizeAlpha(0.5f, 6) == 127 && TabletLayout.QuantizeAlpha(0.49f, 6) == 127, "alpha snaps to steps");
        float a = TabletLayout.Approach(0f, 10f, 16f, 55f);
        Check(a > 0f && a < 10f, "approach moves toward target");
        Check(Near(TabletLayout.Approach(9.999f, 10f, 16f, 55f), 10f), "approach snaps when close");
        Check(Near(TabletLayout.Approach(3f, 10f, 0f, 55f), 3f), "approach: no time, no move");
        Func<string, float> m = s => s.Length * 10f;
        Check(TabletLayout.FitText("short", 100f, m) == "short", "fit: fits as is");
        string f = TabletLayout.FitText("Bodycam: Real Recording (Rockstar Editor)", 150f, m);
        Check(f.EndsWith("...") && m(f) <= 150f && f.Length > 5, "fit: ellipsis within width");
        Check(TabletLayout.FitText("abcdef", 20f, m) == "...", "fit: only ellipsis fits");
        Check(TabletLayout.FitText("abc", 0f, m) == "", "fit: no width");
        Check(TabletLayout.CycleChip("<  Extra Sunny  >") == "Extra Sunny", "chip strips arrows");
        Check(TabletLayout.CycleChip("plain") == "plain" && TabletLayout.CycleChip(null) == "", "chip passthrough");
    }

    private static void HudLayoutTests()
    {
        Check(Near(HudLayout.Scale(1080f), 1f), "hud scale 1080p = 1");
        Check(Near(HudLayout.Scale(1440f), 1440f / 1080f), "hud scale 1440p");
        Check(Near(HudLayout.Scale(300f), 0.6f), "hud scale floor");
        float[] r = HudLayout.HintBar(1920f, 1080f, 500f, 18f, 1f);
        Check(r.Length == 6, "hint bar returns 6 values");
        Check(Near(r[0] + r[2] / 2f, 960f, 1.01), "hint bar centred");
        Check(r[1] + r[3] < 1080f - 40f, "hint bar clear of the bottom edge");
        Check(r[4] > r[0] && r[4] + 500f <= r[0] + r[2] + 0.01f, "hint text inside the bar");
        Check(r[5] >= r[1] && r[5] + 18f <= r[1] + r[3] + 0.51f, "hint text vertically inside");
        Check(Near(r[5] - r[1], (r[1] + r[3]) - (r[5] + 18f), 1.01), "hint text vertically centred");
        float[] wide = HudLayout.HintBar(800f, 600f, 5000f, 18f, 1f);
        Check(wide[0] >= 0f && wide[0] + wide[2] <= 800f, "over-long hint clamped to the screen");
        Check(Near(HudLayout.CenterTextY(100f, 40f, 20f), 110f), "centre text y");
        float[] p = HudLayout.LabelAbove(100f, 300f, 40f, 100f, 80f, 16f, 1920f, 1080f, 1f);
        Check(p[1] + p[3] <= 300f, "label above the box");
        Check(Near(p[0] + p[2] / 2f, 120f, 1.01), "label centred on the box");
        float[] edge = HudLayout.LabelAbove(1900f, 300f, 20f, 100f, 120f, 16f, 1920f, 1080f, 1f);
        Check(edge[0] + edge[2] <= 1916.01f, "label clamped at the right edge");
        float[] left = HudLayout.LabelAbove(-30f, 300f, 20f, 100f, 120f, 16f, 1920f, 1080f, 1f);
        Check(left[0] >= 4f, "label clamped at the left edge");
        float[] top = HudLayout.LabelAbove(500f, 2f, 40f, 100f, 80f, 16f, 1920f, 1080f, 1f);
        Check(top[1] >= 102f, "label flips below when no room above");
        Check(HudLayout.FadeIn(255, 0f, 140f) == 0, "fade-in starts hidden");
        Check(HudLayout.FadeIn(255, 140f, 140f) == 255, "fade-in done");
        int mid = HudLayout.FadeIn(255, 70f, 140f);
        Check(mid > 127 && mid < 255, "fade-in eases out");
        Check(HudLayout.FadeIn(200, 1000f, 140f) == 200, "fade-in keeps base alpha");
    }

    private static void TabletHomeTests()
    {
        // grid geometry
        Check(TabletLayout.PerPage == 15, "15 apps per home page");
        Check(TabletLayout.HomePages(0) == 1 && TabletLayout.HomePages(15) == 1 && TabletLayout.HomePages(16) == 2, "home pages");
        LRect c0 = TabletLayout.HomeCell(0), c6 = TabletLayout.HomeCell(6);
        Check(Near(c6.X, c0.X + TabletLayout.CellW) && Near(c6.Y, c0.Y + TabletLayout.CellH), "cell 6 is row 2, col 2");
        Check(Near(TabletLayout.HomeCell(15).X, c0.X) && Near(TabletLayout.HomeCell(15).Y, c0.Y), "page 2 starts at the first cell");
        LRect last = TabletLayout.HomeCell(14);
        Check(last.Right <= TabletLayout.ScreenW - 20f && last.Bottom <= 470f, "grid stays on screen above the dots");
        LRect ic = TabletLayout.HomeIcon(0), lab = TabletLayout.HomeLabel(0);
        Check(lab.Y >= ic.Bottom && lab.Bottom <= c0.Bottom, "label sits under the icon inside the cell");
        Check(Near(ic.X + ic.W / 2f, c0.X + c0.W / 2f), "icon centred in its cell");
        Check(TabletLayout.ClockWidget.Right < TabletLayout.GridX && TabletLayout.K9Widget.Right < TabletLayout.GridX, "widgets left of the grid");
        Check(TabletLayout.ClockWidget.Bottom < TabletLayout.K9Widget.Y, "widgets don't overlap");

        // hit-testing
        Check(TabletLayout.HomeHit(ic.X + 10f, ic.Y + 10f, 3, 0) == 0, "click on icon 0");
        LRect ic2 = TabletLayout.HomeIcon(2);
        Check(TabletLayout.HomeHit(ic2.X + ic2.W / 2f, ic2.Y + ic2.H / 2f, 3, 0) == 2, "click on icon 2");
        Check(TabletLayout.HomeHit(lab.X + lab.W / 2f, lab.Y + 5f, 3, 0) == 0, "click on a label opens the app");
        LRect ic3 = TabletLayout.HomeIcon(3);
        Check(TabletLayout.HomeHit(ic3.X + 5f, ic3.Y + 5f, 3, 0) == -1, "empty slot = nothing");
        Check(TabletLayout.HomeHit(c0.X + 1f, c0.Bottom - 2f, 3, 0) == -1, "cell corner gap = nothing");
        Check(TabletLayout.HomeHit(10f, 10f, 3, 0) == -1, "status bar = nothing");
        Check(TabletLayout.HomeHit(ic.X + 10f, ic.Y + 10f, 20, 1) == 15, "page 2 hit");
        Check(TabletLayout.HomeHit(ic.X + 10f, ic.Y + 10f, 0, 0) == -1, "no apps = nothing");

        // keyboard grid moves
        Check(TabletLayout.HomeMove(0, 3, 1, 0) == 1 && TabletLayout.HomeMove(2, 3, 1, 0) == 2, "right stops at the last app");
        Check(TabletLayout.HomeMove(4, 12, 1, 0) == 4, "right stops at the row end");
        Check(TabletLayout.HomeMove(1, 12, 0, 1) == 6 && TabletLayout.HomeMove(6, 12, 0, -1) == 1, "down / up a row");
        Check(TabletLayout.HomeMove(8, 12, 0, 1) == 11, "down into a short last row");
        Check(TabletLayout.HomeMove(0, 3, 0, 1) == 0, "down with one row stays");
        Check(TabletLayout.HomeMove(9, 3, 0, 0) == 2, "selection clamped");

        // pixel <-> logical
        float lx, ly;
        float u = TabletLayout.Unit(2560f, 1440f);
        float ox = (float)Math.Round((2560f - TabletLayout.ScreenW * u) / 2f), oy = (float)Math.Round((1440f - TabletLayout.ScreenH * u) / 2f);
        TabletLayout.ToLogical(2560f, 1440f, ox + 100f * u, oy + 50f * u, out lx, out ly);
        Check(Near(lx, 100f, 0.01) && Near(ly, 50f, 0.01), "pixel to logical round trip");
        TabletLayout.ToLogical(1920f, 1080f, 0f, 0f, out lx, out ly);
        Check(lx < 0f && ly < 0f, "screen corner is outside the tablet");

        // list hit-testing
        LRect area = TabletLayout.FullList;
        float top = area.Y + 8f;
        Check(TabletLayout.ListHit(area, 0, 20, area.X + 50f, top + 16f) == 0, "row 0");
        Check(TabletLayout.ListHit(area, 0, 20, area.X + 50f, top + TabletLayout.RowPitch * 3 + 16f) == 3, "row 3");
        Check(TabletLayout.ListHit(area, 4, 20, area.X + 50f, top + 16f) == 4, "scrolled list");
        Check(TabletLayout.ListHit(area, 0, 20, area.X + 50f, top + 1f) == -1, "gap above a row");
        Check(TabletLayout.ListHit(area, 0, 2, area.X + 50f, top + TabletLayout.RowPitch * 5 + 16f) == -1, "below the last item");
        Check(TabletLayout.ListHit(area, 0, 20, area.X - 5f, top + 16f) == -1, "outside the panel");
        Check(TabletLayout.ListHit(area, 99, 20, area.X + 50f, top + 16f) == 20 - TabletLayout.ListRows(area.H), "scroll clamped to the end");
        Check(TabletLayout.ListRows(TabletLayout.ContentH) == 12, "12 rows in the app content area");
        Check(TabletLayout.CycleHit(area, area.X + 30f) == 0, "cycle: label area = select");
        Check(TabletLayout.CycleHit(area, area.Right - 20f) == 1, "cycle: right end = next");
        Check(TabletLayout.CycleHit(area, area.X + area.W * 0.66f) == -1, "cycle: left of the value = previous");
        Check(TabletLayout.HomeButton.Bottom < 84f && TabletLayout.HomeBarHit.Y > TabletLayout.ContentY + TabletLayout.ContentH, "chrome hit areas clear of the content");

        // pixel-exact rounded corners
        Check(TabletLayout.RoundInset(0, 0) == 0 && TabletLayout.RoundInset(8, 8) == 0, "no inset outside the corner");
        int prev = int.MaxValue; bool mono = true;
        for (int row = 0; row < 16; row++) { int ins = TabletLayout.RoundInset(16, row); if (ins > prev) mono = false; prev = ins; }
        Check(mono, "corner inset shrinks row by row");
        Check(TabletLayout.RoundInset(16, 0) >= 8 && TabletLayout.RoundInset(16, 15) == 0, "corner inset ends");
        Check(TabletLayout.RoundInset(1, 0) <= 1 && TabletLayout.RoundInset(4, -3) == TabletLayout.RoundInset(4, 0), "tiny / negative rows safe");
        // concentric ring stays 1px wide at the midpoint: inner (r-1) inset at row k-1 ~= outer inset at row k
        bool even = true;
        for (int r0 = 6; r0 <= 40; r0++)
            for (int k = r0 / 2; k < r0; k++)
            {
                int width = 1 + TabletLayout.RoundInset(r0 - 1, k - 1) - TabletLayout.RoundInset(r0, k);
                if (width < 0 || width > 2) even = false;
            }
        Check(even, "concentric 1px ring stays 0-2px wide on the steep half (no stubs or gaps)");
    }

    private static void CareerStoreTests()
    {
        string root = Path.Combine(Path.GetTempPath(), "k9store_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // absolute path next to the plugin DLL
            string dll = Path.Combine(Path.Combine(Path.Combine(root, "game"), "plugins"), Path.Combine("LSPDFR", "DELIB_K9.dll"));
            string dd = CareerStore.ResolveDataDir(dll, null, "C:\\elsewhere");
            Check(Path.IsPathRooted(dd) && dd == Path.Combine(Path.GetDirectoryName(dll), "DELIB_K9"), "datadir next to plugin dll: " + dd);
            string fb = CareerStore.ResolveDataDir(null, Path.Combine(root, "game"), null);
            Check(Path.IsPathRooted(fb) && fb.EndsWith(Path.Combine("plugins", Path.Combine("LSPDFR", "DELIB_K9"))), "datadir fallback absolute");

            // virtual store mapping
            string vs = CareerStore.VirtualStorePath(@"C:\Program Files (x86)\Steam\x\K9Career.json", @"C:\Users\u\AppData\Local");
            Check(vs == Path.Combine(@"C:\Users\u\AppData\Local", Path.Combine("VirtualStore", @"Program Files (x86)\Steam\x\K9Career.json")), "virtualstore path: " + vs);
            Check(CareerStore.VirtualStorePath(@"D:\Games\K9Career.json", @"C:\LA") == null, "virtualstore only for Program Files");

            var dog = new K9Career(); string err;
            dog.TryCreate("Bruno", "Labrador Retriever", Specialty.Sniff, "2026-12-10 21:00", out err);
            dog.AddXp(800); dog.AddBond(20); dog.Finds = 4; dog.Shifts = 3; dog.SecondsOnDuty = 1234;
            string dogJson = JsonLite.Serialize(dog.ToJson());
            string emptyJson = JsonLite.Serialize(new K9Career().ToJson());

            // round trip through disk
            string d1 = Path.Combine(root, "a"); Directory.CreateDirectory(d1);
            string f1 = Path.Combine(d1, CareerStore.FileName);
            CareerStore.Write(f1, dogJson, true);
            var r = CareerStore.Load(d1, null);
            Check(r.Career.Created && r.Career.Name == "Bruno" && r.Career.Breed == "Labrador Retriever" && r.Career.Specialty == Specialty.Sniff
                  && r.Career.Xp == 800 && r.Career.Bond == 20 && r.Career.Finds == 4 && r.Career.Shifts == 3 && r.Career.SecondsOnDuty == 1234, "disk roundtrip");
            Check(!File.Exists(f1 + ".tmp"), "no temp file left");

            // backup keeps previous version
            dog.AddXp(100);
            CareerStore.Write(f1, JsonLite.Serialize(dog.ToJson()), true);
            Check(File.Exists(f1 + ".bak") && K9Career.FromJson(JsonLite.ParseObject(File.ReadAllText(f1 + ".bak"))).Xp == 800, "bak holds previous save");
            Check(CareerStore.Load(d1, null).Career.Xp == 900, "main holds newest save");

            // corrupt main -> backup
            File.WriteAllText(f1, "{ not json");
            r = CareerStore.Load(d1, null);
            Check(r.Career.Created && r.Career.Xp == 800 && r.FromBackup, "corrupt main falls back to bak");
            Check(Directory.GetFiles(d1, "K9Career.json.bad-*").Length == 1, "corrupt main kept as .bad");
            Check(CareerStore.Load(d1, null).Career.Xp == 800, "recovered career written back to main");

            // empty main, bak has dog -> bak
            File.WriteAllText(f1, emptyJson);
            r = CareerStore.Load(d1, null);
            Check(r.Career.Created && r.Career.Name == "Bruno" && r.FromBackup, "empty main recovers dog from bak");

            // backup never replaced by an empty career
            File.WriteAllText(f1, emptyJson);
            CareerStore.Write(f1, emptyJson, true);
            Check(CareerStore.FileHasCreatedDog(f1 + ".bak"), "bak with dog not replaced by empty career");

            // migration from legacy location
            string d2 = Path.Combine(root, "b"); Directory.CreateDirectory(d2);
            string legacy = Path.Combine(root, "legacy_K9Career.json");
            File.WriteAllText(legacy, dogJson);
            r = CareerStore.Load(d2, new[] { Path.Combine(root, "missing.json"), legacy });
            Check(r.Migrated && r.Career.Name == "Bruno" && r.Career.Xp == 800, "migrate created dog from legacy path");
            Check(CareerStore.FileHasCreatedDog(Path.Combine(d2, CareerStore.FileName)), "migrated dog saved to new location");

            // migration from VirtualStore when main is the empty default
            string d3 = Path.Combine(root, "c"); Directory.CreateDirectory(d3);
            File.WriteAllText(Path.Combine(d3, CareerStore.FileName), emptyJson);
            string vsFile = Path.Combine(root, "vs_K9Career.json");
            File.WriteAllText(vsFile, dogJson);
            r = CareerStore.Load(d3, new[] { vsFile });
            Check(r.Migrated && r.Career.Created && r.Career.Xp == 800, "migrate from VirtualStore over empty main");

            // main with a dog wins over legacy
            string other = Path.Combine(root, "other.json");
            var dog2 = new K9Career(); dog2.TryCreate("Other", "German Shepherd", Specialty.Bite, "", out err);
            File.WriteAllText(other, JsonLite.Serialize(dog2.ToJson()));
            r = CareerStore.Load(d3, new[] { other });
            Check(!r.Migrated && r.Career.Name == "Bruno", "existing dog not replaced by legacy");

            // nothing anywhere
            string d4 = Path.Combine(root, "d");
            r = CareerStore.Load(d4, new[] { Path.Combine(root, "nope.json") });
            Check(!r.Career.Created && r.Source == null, "no files -> fresh career");

            // legacy that is an empty career is not migrated
            string d5 = Path.Combine(root, "e");
            string legacyEmpty = Path.Combine(root, "legacy_empty.json");
            File.WriteAllText(legacyEmpty, emptyJson);
            r = CareerStore.Load(d5, new[] { legacyEmpty });
            Check(!r.Migrated && !r.Career.Created, "empty legacy not migrated");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void ScrollTests()
    {
        Check(TabletLayout.ListRows(TabletLayout.ContentH) == 12, "12 rows visible");
        Check(TabletLayout.MaxScroll(12, 12) == 0 && TabletLayout.MaxScroll(10, 12) == 0, "no scroll when all fits");
        Check(TabletLayout.MaxScroll(16, 12) == 4, "16 rows -> max scroll 4");
        Check(TabletLayout.ClampScroll(-3, 16, 12) == 0 && TabletLayout.ClampScroll(9, 16, 12) == 4 && TabletLayout.ClampScroll(2, 16, 12) == 2, "clamp scroll");
        Check(TabletLayout.ScrollBy(0, 1, 3, 16, 12) == 3, "wheel down one notch = 3 rows");
        Check(TabletLayout.ScrollBy(3, 1, 3, 16, 12) == 4, "wheel stops at the end");
        Check(TabletLayout.ScrollBy(4, -1, 3, 16, 12) == 1, "wheel up one notch");
        Check(TabletLayout.ScrollBy(1, -1, 3, 16, 12) == 0, "wheel stops at the top");
        Check(TabletLayout.ScrollBy(0, 1, 3, 8, 12) == 0, "wheel does nothing when list fits");
        // follow selection (keyboard)
        Check(TabletLayout.FollowSelection(0, 5, 16, 12, false) == 0, "selection inside view keeps scroll");
        Check(TabletLayout.FollowSelection(0, 12, 16, 12, false) == 1, "selection below view scrolls down");
        Check(TabletLayout.FollowSelection(3, 2, 16, 12, false) == 2, "selection above view scrolls up");
        Check(TabletLayout.FollowSelection(3, 3, 16, 12, true) == 2, "header above selection kept visible");
        Check(TabletLayout.FollowSelection(3, 3, 16, 12, false) == 3, "no header: stay");
        Check(TabletLayout.FollowSelection(10, 0, 16, 12, false) == 0, "follow clamps to range");
        // wheel delta to notches
        int acc = 0;
        Check(TabletLayout.WheelNotches(120, ref acc) == 1 && acc == 0, "120 = one notch up");
        Check(TabletLayout.WheelNotches(-120, ref acc) == -1, "-120 = one notch down");
        Check(TabletLayout.WheelNotches(240, ref acc) == 2, "240 = two notches");
        acc = 0;
        Check(TabletLayout.WheelNotches(40, ref acc) == 0 && TabletLayout.WheelNotches(40, ref acc) == 0 && TabletLayout.WheelNotches(40, ref acc) == 1 && acc == 0, "high-res wheel accumulates to a notch");
        acc = 0;
        Check(TabletLayout.WheelNotches(-60, ref acc) == 0 && TabletLayout.WheelNotches(-60, ref acc) == -1, "high-res wheel down");
        acc = 0;
        Check(TabletLayout.WheelNotches(1, ref acc) == 1 && TabletLayout.WheelNotches(-1, ref acc) == -1, "notch-unit deltas");
        Check(TabletLayout.WheelNotches(0, ref acc) == 0, "no delta = no notch");
        // hit-testing respects the wheel scroll offset
        LRect area = TabletLayout.FullList;
        float y0 = area.Y + 8f + 2f + 10f;
        Check(TabletLayout.ListHit(area, 0, 16, area.X + 40f, y0) == 0, "hit first row at scroll 0");
        Check(TabletLayout.ListHit(area, 3, 16, area.X + 40f, y0) == 3, "hit row 3 at scroll 3");
    }

    private static void DelibHudLayoutSharedTests()
    {
        // defaults: nothing in the top-left, each slot on screen and apart
        float W = 2560f, H = 1440f;
        float[] bs = DelibHudLayout.NominalSize(DelibHudLayout.Bodycam, W, H);
        float[] cs = DelibHudLayout.NominalSize(DelibHudLayout.Callout, W, H);
        float[] rs = DelibHudLayout.NominalSize(DelibHudLayout.Radar, W, H);
        float[] ms = DelibHudLayout.NominalSize(DelibHudLayout.Mdt, W, H);
        float[] b = DelibHudLayout.DefaultOrigin(DelibHudLayout.Bodycam, W, H, bs[0], bs[1]);
        float[] c = DelibHudLayout.DefaultOrigin(DelibHudLayout.Callout, W, H, cs[0], cs[1]);
        float[] r = DelibHudLayout.DefaultOrigin(DelibHudLayout.Radar, W, H, rs[0], rs[1]);
        float[] m = DelibHudLayout.DefaultOrigin(DelibHudLayout.Mdt, W, H, ms[0], ms[1]);
        float mg = DelibHudLayout.Margin(H);
        Check(Near(mg, 32f), "margin scales with height (24 @1080 -> 32 @1440)");
        Check(Near(b[0] + bs[0], W - mg) && Near(b[1], mg), "bodycam top-right with margin");
        Check(b[0] > W / 2f, "bodycam not in the top-left (GTA help box)");
        Check(c[1] >= b[1] + bs[1], "callout card stacked below the bodycam");
        Check(Near(c[0] + cs[0], W - mg), "callout right-aligned");
        Check(Near(r[0] + rs[0] / 2f, W / 2f, 1.01) && r[1] + rs[1] <= H - mg, "radar bottom-centre with margin");
        Check(Near(m[0] + ms[0], W - mg) && m[1] + ms[1] < H - mg + 0.01f, "mdt bottom-right not flush");
        Check(r[0] + rs[0] <= m[0] || r[1] + rs[1] <= m[1], "radar does not overlap the mdt");
        Check(c[1] + cs[1] <= m[1], "callout does not overlap the mdt");
        // 1080p too
        float[] b2 = DelibHudLayout.DefaultOrigin(DelibHudLayout.Bodycam, 1920f, 1080f, 345f, 107f);
        Check(Near(b2[0], 1920f - 24f - 345f) && Near(b2[1], 24f), "bodycam default at 1080p");

        // clamping
        float[] cl = DelibHudLayout.ClampPixels(5000f, -50f, 300f, 100f, 1920f, 1080f);
        Check(Near(cl[0], 1620f) && Near(cl[1], 0f), "clamp keeps box on screen");
        float[] big = DelibHudLayout.ClampPixels(10f, 10f, 3000f, 2000f, 1920f, 1080f);
        Check(Near(big[0], 0f) && Near(big[1], 0f), "oversized box pinned top-left");
        float[] nan = DelibHudLayout.ClampPixels(float.NaN, float.PositiveInfinity, 10f, 10f, 100f, 100f);
        Check(Near(nan[0], 0f) && Near(nan[1], 0f), "NaN position -> 0");

        // set / normalize / resolve
        var l = new DelibHudLayout();
        Check(!l.Set("unknown", 0.5f, 0.5f), "unknown mod rejected");
        Check(!l.Set(DelibHudLayout.Radar, float.NaN, 0.1f), "NaN rejected");
        Check(l.Set("RADAR", 1.7f, -0.2f), "set clamps");
        float nx, ny;
        Check(l.TryGet("radar", out nx, out ny) && Near(nx, 1f) && Near(ny, 0f), "clamped to [0,1], case-insensitive");
        float[] res = l.Resolve(DelibHudLayout.Radar, 1920f, 1080f, 300f, 100f);
        Check(Near(res[0], 1620f) && Near(res[1], 0f), "resolve keeps the overlay on screen");
        float[] n = DelibHudLayout.ToNormalized(960f, 540f, 100f, 50f, 1920f, 1080f);
        Check(Near(n[0], 0.5f) && Near(n[1], 0.5f), "normalize");
        l.Set(DelibHudLayout.Mdt, 0.25f, 0.75f);
        float[] mr = l.Resolve(DelibHudLayout.Mdt, 2560f, 1440f, 100f, 100f);
        Check(Near(mr[0], 640f) && Near(mr[1], 1080f), "resolve scales to any resolution");
        float[] dflt = l.Resolve(DelibHudLayout.Bodycam, W, H, bs[0], bs[1]);
        Check(Near(dflt[0], b[0]) && Near(dflt[1], b[1]), "missing entry -> default");
        Check(DelibHudLayout.ResolveOrDefault(null, DelibHudLayout.Bodycam, W, H, bs[0], bs[1])[1] == b[1], "null layout -> default");

        // json round trip + tolerance
        string json = l.ToJson();
        DelibHudLayout back = DelibHudLayout.Parse(json);
        Check(back.Schema == DelibHudLayout.SchemaVersion && back.Count == 2, "round trip count/schema: " + json);
        Check(back.TryGet(DelibHudLayout.Mdt, out nx, out ny) && Near(nx, 0.25f, 1e-4) && Near(ny, 0.75f, 1e-4), "round trip values");
        Check(json.Contains("\"schema\": 1") && json.Contains("\"mods\""), "json has schema + mods");
        Check(DelibHudLayout.Parse(null).Count == 0 && DelibHudLayout.Parse("").Count == 0, "empty -> no entries");
        Check(DelibHudLayout.Parse("{ not json").Count == 0, "garbage -> no entries");
        Check(DelibHudLayout.Parse("[1,2]").Count == 0, "array root -> no entries");
        DelibHudLayout odd = DelibHudLayout.Parse("{\"schema\":1,\"mods\":{\"bodycam\":{\"x\":0.1,\"y\":\"bad\"},\"callout\":{\"x\":2e-1,\"y\":0.3,\"extra\":[true,null]},\"zzz\":{\"x\":0.5,\"y\":0.5}}}");
        Check(odd.Count == 1 && odd.Has("callout") && !odd.Has("bodycam"), "bad values / unknown mods skipped");
        Check(new DelibHudLayout().ToJson().Contains("\"mods\": {}"), "empty layout json");

        // atomic file save / load + watcher
        string dir = Path.Combine(Path.GetTempPath(), "delib_hud_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = DelibHudLayout.PathNextTo(Path.Combine(dir, "DELIB_K9.dll"));
            Check(path == Path.Combine(dir, DelibHudLayout.FileName), "path next to the dll");
            Check(DelibHudLayout.Load(path).Count == 0, "missing file -> empty");
            var w = new DelibHudLayoutWatcher(path, 100);
            Check(w.Poll(1000), "first poll publishes (empty)");
            Check(!w.Poll(1050), "poll throttled");
            DelibHudLayout.SaveAtomic(path, l);
            Check(File.Exists(path) && !File.Exists(path + ".tmp"), "saved, no tmp left");
            Check(DelibHudLayout.Load(path).Count == 2, "load saved");
            Check(w.Poll(1200) && w.Current.Has(DelibHudLayout.Mdt), "watcher picks up the new file");
            Check(!w.Poll(1400), "unchanged file -> no reload");
            var l2 = new DelibHudLayout(); l2.Set(DelibHudLayout.Callout, 0.6f, 0.2f);
            DelibHudLayout.SaveAtomic(path, l2);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
            Check(w.Poll(1600) && w.Current.Has(DelibHudLayout.Callout) && !w.Current.Has(DelibHudLayout.Mdt), "replace over an existing file + reload");
            File.Delete(path);
            Check(w.Poll(1800) && w.Current.Count == 0, "deleted file -> defaults");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // size report
        DelibHudReport.Report(float.NaN, 5f);
        DelibHudReport.Report(320f, 140f);
        float[] sz = DelibHudReport.GetSize();
        Check(sz != null && Near(sz[0], 320f) && Near(sz[1], 140f), "size report");
    }

    private static void HudLayoutEditorTests()
    {
        var present = new HashSet<string> { "DELIB_Bodycam.dll", "PoliceComputer.dll", "DELIB_SpeedEnforcement.dll" };
        List<string> inst = HudLayoutEditor.InstalledMods(f => present.Contains(f));
        Check(inst.Count == 3 && inst.Contains("bodycam") && inst.Contains("mdt") && inst.Contains("radar") && !inst.Contains("callout"), "installed detection");
        Check(HudLayoutEditor.InstalledMods(null).Count == 0, "null exists -> none");
        Check(HudLayoutEditor.InstalledMods(f => { throw new IOException(); }).Count == 0, "throwing exists -> none");

        var saved = new DelibHudLayout();
        saved.Set(DelibHudLayout.Mdt, 0.1f, 0.1f);
        saved.Set(DelibHudLayout.Callout, 0.3f, 0.3f);   // not installed: must survive saves untouched
        var ed = new HudLayoutEditor(saved, inst, 1920f, 1080f, mod => mod == "radar" ? new[] { 340f, 200f } : null);
        Check(ed.Boxes.Count == 3, "only installed mods get boxes");
        HudEditBox radar = null, mdt = null, body = null;
        foreach (HudEditBox bx in ed.Boxes) { if (bx.Mod == "radar") radar = bx; if (bx.Mod == "mdt") mdt = bx; if (bx.Mod == "bodycam") body = bx; }
        Check(radar != null && Near(radar.W, 340f) && Near(radar.H, 200f), "reported size used");
        Check(mdt != null && Near(mdt.X, 192f) && Near(mdt.Y, 108f) && mdt.Custom, "saved position used");
        Check(body != null && !body.Custom && body.X > 960f, "default position for unsaved mod");

        Check(!ed.BeginDrag(5f, 1075f), "empty space does not drag");
        float rx0 = radar.X, ry0 = radar.Y;
        Check(ed.BeginDrag(rx0 + 10f, ry0 + 10f), "grab radar");
        Check(ed.DragTo(rx0 + 110f, ry0 - 90f), "drag moves");
        HudEditBox r2 = ed.Snapshot()[ed.DraggingIndex];
        Check(Near(r2.X, rx0 + 100f) && Near(r2.Y, ry0 - 100f), "grab offset kept");
        ed.DragTo(99999f, 99999f);
        r2 = ed.Snapshot()[ed.DraggingIndex];
        Check(Near(r2.X + r2.W, 1920f) && Near(r2.Y + r2.H, 1080f), "drag clamped to screen");
        ed.EndDrag();
        Check(ed.DraggingIndex == -1 && ed.Dirty, "drag end, dirty");

        DelibHudLayout outL = ed.ToLayout(saved);
        float nx, ny;
        Check(outL.TryGet("radar", out nx, out ny) && Near(nx, (1920f - 340f) / 1920f, 1e-4) && Near(ny, (1080f - 200f) / 1080f, 1e-4), "dragged box saved normalized");
        Check(outL.Has("mdt") && outL.Has("callout") && !outL.Has("bodycam"), "untouched + uninstalled entries kept, default stays default");

        ed.ResetDefaults();
        DelibHudLayout reset = ed.ToLayout(outL);
        Check(!reset.Has("radar") && !reset.Has("mdt") && !reset.Has("bodycam") && reset.Has("callout"), "reset removes installed entries only");
        foreach (HudEditBox bx in ed.Boxes)
        {
            float[] d = DelibHudLayout.DefaultOrigin(bx.Mod, 1920f, 1080f, bx.W, bx.H);
            Check(Near(bx.X, d[0]) && Near(bx.Y, d[1]), "reset box at default: " + bx.Mod);
        }

        // toolbar
        float[] tb = HudLayoutEditor.Toolbar(2560f, 1440f);
        Check(Near(tb[0] + tb[2] / 2f, 1280f, 1.01) && tb[1] > 0f && tb[1] < 40f, "toolbar top-centre");
        for (int i = 0; i < 3; i++)
        {
            float[] bb = HudLayoutEditor.ToolbarButton(i, 2560f, 1440f);
            Check(bb[0] >= tb[0] && bb[0] + bb[2] <= tb[0] + tb[2] + 0.5f && bb[1] + bb[3] <= tb[1] + tb[3] + 0.5f, "button inside toolbar " + i);
            Check(HudLayoutEditor.ToolbarHit(bb[0] + bb[2] / 2f, bb[1] + bb[3] / 2f, 2560f, 1440f) == i, "button hit " + i);
        }
        Check(HudLayoutEditor.ToolbarHit(5f, 1400f, 2560f, 1440f) == HudLayoutEditor.ToolbarNone, "miss toolbar");
        Check(HudLayoutEditor.InToolbar(tb[0] + 2f, tb[1] + 2f, 2560f, 1440f), "in toolbar");

        var none = new HudLayoutEditor(null, new List<string>(), 0f, float.NaN, null);
        Check(none.Boxes.Count == 0 && Near(none.ResW, 1920f) && Near(none.ResH, 1080f), "empty editor safe defaults");
    }
    // ---- plugin folder fallback (LSPDFR loads plugin DLLs from memory: Assembly.Location == "")
    static void ResolvePathTests()
    {
        string bd = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GameDir");
        string cd = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OtherDir");
        string plugins = "plugins" + System.IO.Path.DirectorySeparatorChar + "LSPDFR" + System.IO.Path.DirectorySeparatorChar;
        string loc = System.IO.Path.Combine(bd, plugins + "x.dll");
        string wantLoc = System.IO.Path.Combine(bd, plugins + DelibHudLayout.FileName);
        string wantBase = System.IO.Path.Combine(bd, plugins + DelibHudLayout.FileName);
        string wantCwd = System.IO.Path.Combine(cd, plugins + DelibHudLayout.FileName);
        Check(DelibHudLayout.ResolvePath(loc, bd, cd) == wantLoc, "resolve: assembly location wins");
        Check(DelibHudLayout.ResolvePath("", bd, cd) == wantBase, "resolve: empty location -> baseDirectory plugins LSPDFR");
        Check(DelibHudLayout.ResolvePath(null, bd, cd) == wantBase, "resolve: null location -> baseDirectory plugins LSPDFR");
        Check(DelibHudLayout.ResolvePath("", "", cd) == wantCwd, "resolve: empty location + base -> currentDirectory plugins LSPDFR");
        Check(DelibHudLayout.ResolvePath(null, null, cd) == wantCwd, "resolve: null location + base -> currentDirectory plugins LSPDFR");
        Check(DelibHudLayout.ResolvePath("", null, "") == null, "resolve: nothing -> null");
        Check(DelibHudLayout.ResolvePluginDir("", bd, cd) == System.IO.Path.GetDirectoryName(wantBase), "resolve dir: base fallback");
        // The test assembly runs from disk, so ResolvePathFor lands next to it; in game LSPDFR gives an empty
        // location and the base-directory fallback above applies.
        string liveLoc = typeof(DelibHudLayout).Assembly.Location;
        string live = DelibHudLayout.ResolvePathFor(typeof(DelibHudLayout).Assembly);
        string wantLive = string.IsNullOrEmpty(liveLoc) ? System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, plugins + DelibHudLayout.FileName) : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(liveLoc), DelibHudLayout.FileName);
        Check(live != null && System.IO.Path.IsPathRooted(live) && live == wantLive, "resolve live path: " + live);
    }
}
