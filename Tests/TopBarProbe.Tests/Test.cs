// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// Offline checks for the Unity-free core of the GameTest top-bar probe. Runs under nl-NL to catch culture bugs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameTestTopBar;
using Newtonsoft.Json.Linq;

static class Test {
    static int failed;
    static void Assert(bool ok, string label, string detail = "") { if (!ok) failed++; Console.WriteLine((ok ? "PASS " : "FAIL ") + label + (detail.Length > 0 ? "  [" + detail + "]" : "")); }
    static UiRect R(string n, double x, double w, bool probe = false, bool active = true) => new UiRect(n, x, 1000, x + w, 1040, active, probe);

    static int Main(string[] args) {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("nl-NL");

        // A right-aligned strip: native buttons 40 px wide, 4 px apart; the probes appended to the right.
        var native = new List<UiRect> { R("Company", 1600, 40), R("Roster", 1644, 40), R("Clock", 1688, 120) };
        var sideBySide = native.Concat(new[] { R("GameTest TopBarProbe A", 1812, 40, true), R("GameTest TopBarProbe B", 1856, 40, true) }).ToList();
        var v = StripMath.Verdict(sideBySide);
        Assert((bool)v["ok"] && !(bool)v["probeCoversNative"] && !(bool)v["probeButtonsOverlapEachOther"] && ((JArray)v["overlaps"]).Count == 0, "laid-out probes next to native buttons: ok");
        var order = StripMath.LeftToRight(sideBySide);
        Assert(string.Join(",", order.Select(o => (string)o["name"])) == "Company,Roster,Clock,GameTest TopBarProbe A,GameTest TopBarProbe B" && order[0]["gapPx"].Type == JTokenType.Null && (double)order[1]["gapPx"] == 4 && (double)order[3]["gapPx"] == 4, "left-to-right order with gaps");

        // No layout group: clones keep the template's position and land on top of it and of each other.
        var stacked = native.Concat(new[] { R("GameTest TopBarProbe A", 1600, 40, true), R("GameTest TopBarProbe B", 1600, 40, true) }).ToList();
        v = StripMath.Verdict(stacked);
        Assert(!(bool)v["ok"] && (bool)v["probeCoversNative"] && (bool)v["probeButtonsOverlapEachOther"] && ((JArray)v["overlaps"]).Count == 3, "stacked clones cover the native button and each other", v["overlaps"].ToString(Newtonsoft.Json.Formatting.None));
        Assert(Math.Abs((double)v["overlaps"][0]["areaPx"] - 1600) < 1e-9, "overlap area in square pixels");

        // Touching edges and inactive buttons are not overlaps; a zero-size probe is not a visible button.
        var touching = new List<UiRect> { R("Company", 1600, 40), R("GameTest TopBarProbe A", 1640, 40, true) };
        Assert((bool)StripMath.Verdict(touching)["ok"], "touching edges do not count as overlap");
        var hidden = new List<UiRect> { R("Tutorial", 1600, 40, active: false), R("GameTest TopBarProbe A", 1600, 40, true) };
        Assert((bool)StripMath.Verdict(hidden)["ok"], "an inactive native button under a probe is not covered");
        var empty = new List<UiRect> { R("Company", 1600, 40), new UiRect("GameTest TopBarProbe A", 1700, 1000, 1700, 1000, true, true) };
        v = StripMath.Verdict(empty);
        Assert(!(bool)v["ok"] && !(bool)v["probeButtonsHaveArea"], "a probe with no area is reported as not visible");
        Assert(!(bool)StripMath.Verdict(native)["ok"] && !(bool)StripMath.Verdict(native)["probeButtonsHaveArea"], "without probes the verdict is not ok");
        var nativeOverlap = new List<UiRect> { R("Company", 1600, 40), R("Badge", 1630, 20), R("GameTest TopBarProbe A", 1700, 40, true) };
        v = StripMath.Verdict(nativeOverlap);
        Assert((bool)v["ok"] && (bool)v["nativeOverlapsAlready"], "native overlaps are reported separately and do not fail the probe");

        // Template and strip choice.
        Assert(StripMath.ChooseTemplate(new List<(string, bool)> { ("Tutorial", false), ("Company", true), ("Roster", true) }) == 1, "template: first active button");
        Assert(StripMath.ChooseTemplate(new List<(string, bool)> { ("Tutorial", false) }) == 0 && StripMath.ChooseTemplate(new List<(string, bool)>()) == -1, "template: inactive fallback, none when empty");
        Assert(StripMath.ChooseStrip(new List<(string, int)> { ("Area/Clock", 1), ("Area/Buttons", 9), ("Area/Other", 9) }) == 1 && StripMath.ChooseStrip(new List<(string, int)>()) == -1, "strip: the parent with most buttons, first on ties");

        // Clone filter: UI building blocks stay, native scripts go.
        foreach (var keep in new[] { "UnityEngine.RectTransform", "UnityEngine.UI.Button", "UnityEngine.UI.Image", "TMPro.TextMeshProUGUI", "UI.Tooltips.UITooltipProvider", "UnityEngine.CanvasRenderer" }) Assert(CloneFilter.Keep(keep), "clone keeps " + keep);
        foreach (var drop in new[] { "UI.TopRightArea", "UnityEngine.EventSystems.EventTrigger", "UI.EngineRoster.RosterBadge", "UnityEngine.Animator", null }) Assert(!CloneFilter.Keep(drop), "clone drops " + (drop ?? "null"));

        // Fade summary.
        var fade = new FadeLog();
        for (int i = 0; i <= 30; i++) { double t = i * 0.5; fade.Add(t, t < 5 ? 1 : t < 5.25 ? 0.5 : 0, true, true); }
        var s = fade.Summary();
        Assert((double)s["fadedAfterSeconds"] == 5.5 && (double)s["minAlpha"] == 0 && (double)s["maxAlpha"] == 1 && (bool)s["clickableWhileFaded"] && (int)s["samples"] == 31, "fade: faded after 5.5 s and still clickable", s["fadedAfterSeconds"] + " " + s["clickableWhileFaded"]);
        var blocked = new FadeLog(); blocked.Add(0, 1, true, true); blocked.Add(6, 0, false, false);
        Assert(!(bool)blocked.Summary()["clickableWhileFaded"], "fade: a group that stops blocking raycasts is not clickable while faded");
        var always = new FadeLog(); always.Add(0, 1, true, true); always.Add(10, 1, true, true);
        Assert(always.Summary()["fadedAfterSeconds"].Type == JTokenType.Null && always.Summary()["clickableWhileFaded"].Type == JTokenType.Null, "fade: clock always shown never fades");
        Assert(new FadeLog().Summary()["minAlpha"].Type == JTokenType.Null, "fade: no samples gives nulls");

        // Regression from the first game run: the strip's background Image (ignoreLayout, no Button) spans the whole strip;
        // it must not make "probe covers native" true. Rectangles as logged in TopBarProbe-2.json (afterLayoutSettled).
        UiRect D(string n, double a, double b, double c, double d, bool active = true, bool probe = false, bool button = true) => new UiRect(n, a, b, c, d, active, probe, button);
        var real = new List<UiRect> {
            D("Image", 2040, 1398, 2572, 1456, button: false), D("Tutorial Button", 2046, 1404, 2078, 1436, active: false), D("Console Button", 2046, 1404, 2078, 1436),
            D("Company Button", 2082, 1404, 2114, 1436), D("Timetable Button", 2154, 1404, 2186, 1436, active: false), D("Switch List Button", 2118, 1404, 2150, 1436),
            D("Engine Roster Button", 2154, 1404, 2186, 1436), D("Purchase Button", 2190, 1404, 2222, 1436), D("Preferences Button", 2226, 1404, 2258, 1436),
            D("Guide Button", 2262, 1404, 2294, 1436), D("Balance", 2298, 1404, 2388, 1436), D("Clock", 2392, 1404, 2480, 1436),
            D("GameTest TopBarProbe A", 2484, 1404, 2516, 1436, probe: true), D("GameTest TopBarProbe B", 2520, 1404, 2552, 1436, probe: true) };
        v = StripMath.Verdict(real);
        Assert((bool)v["ok"] && !(bool)v["probeCoversNative"] && !(bool)v["nativeOverlapsAlready"] && (string)v["decorations"][0] == "Image" && ((JArray)v["overlaps"]).Count == 0, "the strip background is a decoration: the first run's rectangles give ok, no covering", v["overlaps"].ToString(Newtonsoft.Json.Formatting.None));
        Assert(!StripMath.LeftToRight(real).Any(o => (string)o["name"] == "Image"), "decorations are left out of the button order");
        var hiddenProbes = real.Select(r => r.Probe ? new UiRect(r.Name, r.XMin, r.YMin, r.XMax, r.YMax, false, true) : r).ToList();
        v = StripMath.Verdict(hiddenProbes);
        Assert((bool)v["probeButtonsHidden"] && !(bool)v["ok"] && !(bool)v["probeCoversNative"], "hidden probes (play mode) are reported as hidden");

        // Insert index among the native icons (sibling order of the real strip).
        var children = new List<(string, bool, bool)> { ("Image", false, false), ("Tutorial Button", true, false), ("Console Button", true, false), ("Company Button", true, false), ("Timetable Button", true, false), ("Switch List Button", true, false), ("Engine Roster Button", true, false), ("Purchase Button", true, false), ("Preferences Button", true, false), ("Guide Button", true, false), ("Balance", true, true), ("Clock", true, true) };
        Assert(StripMath.ChooseInsertIndex(children, "icons-end") == 10, "icons-end: after Guide, before Balance (not after the clock)");
        Assert(StripMath.ChooseInsertIndex(children, "icons-start") == 1 && StripMath.ChooseInsertIndex(children, "append") == 12, "icons-start before the first icon; append after everything");
        var withA = children.Take(10).Concat(new[] { ("GameTest TopBarProbe A", true, false) }).Concat(children.Skip(10)).ToList();
        Assert(StripMath.ChooseInsertIndex(withA, "icons-end") == 11, "a second mod's button lands after the first, still before Balance");
        Assert(StripMath.ChooseInsertIndex(new List<(string, bool, bool)> { ("Balance", true, true), ("Clock", true, true) }, "icons-end") == 0, "no icons: insert before the first text button");
        Assert(StripMath.ChooseInsertIndex(new List<(string, bool, bool)> { ("Image", false, false) }, "icons-end") == 1, "no buttons at all: append");
        bool threw = false; try { StripMath.ChooseInsertIndex(children, "middle"); } catch (ArgumentException) { threw = true; }
        Assert(threw, "unknown placement is rejected");

        // Editor-only visibility from the three native signals.
        Assert(EditorVisibility.Visible("Editor", true, true), "visible in the map editor");
        Assert(!EditorVisibility.Visible("Standard", false, false) && !EditorVisibility.Visible("Standard", true, true), "hidden in normal play (sandbox or company game)");
        Assert(!EditorVisibility.Visible("Editor", true, false) && !EditorVisibility.Visible("Editor", false, true), "hidden while any signal says not editor");
        Assert(!EditorVisibility.Visible(null, null, null) && !EditorVisibility.Visible("Editor", null, true), "unavailable signals count as not editor");
        Assert(EditorVisibility.Describe("Editor", true, null) == "sceneMode=Editor editTarget=active mapEditorController=unavailable", "signal description", EditorVisibility.Describe("Editor", true, null));

        // PNG file names from button names.
        Assert(FileNames.Safe("Engine Roster Button") == "Engine-Roster-Button" && FileNames.Safe("Clock-Full") == "Clock-Full" && FileNames.Safe("../x:y") == "x-y" && FileNames.Safe("") == "unnamed" && FileNames.Safe(new string('a', 80)).Length == 64 && FileNames.Safe("Café") == "Caf", "safe PNG file names");

        // Culture-independent formatting.
        Assert(Format.Rect(R("A", 1600.5, 40)) == "A [1600.5,1000,1640.5,1040]" && Format.Num(0.25) == "0.25", "formatting uses '.' under nl-NL", Format.Rect(R("A", 1600.5, 40)));
        Assert((string)R("A", 1, 2).ToJson()["rect"].ToString(Newtonsoft.Json.Formatting.None) == "[1.0,1000.0,3.0,1040.0]", "rect JSON");

        Console.WriteLine(failed == 0 ? "ALL PASS" : failed + " FAILED");
        return failed;
    }
}
