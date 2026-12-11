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
}
