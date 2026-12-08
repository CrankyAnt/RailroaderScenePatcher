// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

sealed class RecordingLog : ILogOutput {
    internal readonly List<KeyValuePair<LogLevel, string>> Lines = new List<KeyValuePair<LogLevel, string>>();
    public void Write(LogLevel level, string text) { Lines.Add(new KeyValuePair<LogLevel, string>(level, text)); }
    internal IEnumerable<string> At(LogLevel level) => Lines.Where(l => l.Key == level).Select(l => l.Value);
    internal IEnumerable<string> PlayerLines => Lines.Where(l => l.Key != LogLevel.Debug).Select(l => l.Key + " " + l.Value);
    internal static RecordingLog Capture(bool debug, Action run) {
        var log = new RecordingLog();
        var output = PatcherLog.Output; var enabled = PatcherLog.DebugEnabled;
        PatcherLog.Output = log; PatcherLog.DebugEnabled = debug;
        try { run(); } finally { PatcherLog.Output = output; PatcherLog.DebugEnabled = enabled; }
        return log;
    }
}

static class LogModeTests {
    const string Patcher = "crankyant/scene-patcher >=0.5.0";

    internal static void Run() {
        Modes();
        DebugTextIsBuiltOnlyWithDebugOn();
        Once();
        OnChange();
        ExceptionDetail();
        AbsolutePaths();
        ScenePatchFiles();
        UndeliveredRows();
        DebugOptionSetting();
        EditResults();
        LinesOfOneLoad();
        EditingFaults();
        Console.WriteLine("PASS: log modes");
    }

    static string Info(string name, params string[] required) =>
        "{\"name\":\"" + name + "\",\"version\":\"1.0\",\"dependencies\":{\"required\":[" + String.Join(",", required.Select(r => "\"" + r + "\"")) + "]}}";
    static string Move(string id, string path, double x, string extra = "") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",0,0],\"rotation\":[0,0,0,1]},\"dependsOn\":[]" + extra + "}";

    static void ScenePatchFiles() {
        var scene = new Scene { Origin = 0 }; scene.Objects["here"] = new List<object> { new Box() };
        var mods = new[] {
            LoadedMod.Read("a/applied", Info("Applied", Patcher), Doc(Move("m", "here", 5))),
            LoadedMod.Read("b/undeclared", Info("Undeclared", "other/mod >=1.0"), Doc(Move("m", "here", 5))),
            LoadedMod.Read("c/other-map", Info("Other map", Patcher), DocFor("elsewhere", Move("m", "here", 5))),
            LoadedMod.Read("d/missing-target", Info("Missing target", Patcher), Doc(Move("m", "missing", 5))),
            LoadedMod.Read("e/unreadable", Info("Unreadable", Patcher), "{broken"),
            LoadedMod.Read("f/format", Info("Format", Patcher), Doc(Move("m", "here", 5)).Replace("\"formatVersion\":1", "\"formatVersion\":2")),
            LoadedMod.Read("g/metadata", "{broken", Doc(Move("m", "here", 5))),
            LoadedMod.Read("h/unsupported", Info("Unsupported", Patcher), Doc(Move("m", "here", 5, ",\"future\":true") + "," + Move("n", "here", 6))),
        };
        var maps = scene.MapIds.ToArray();
        string[] Player(bool debug, out RecordingLog log) {
            var rows = new TestDiagnostics();
            log = RecordingLog.Capture(debug, () => { foreach (var file in new PatchRuntime(new PatchEngine(scene), rows, "0.6.0", "game").ApplyLoaded(mods, null)) file.WriteLog(1, maps); });
            Assert(rows.Failures.Select(f => f.ModIdentifier).OrderBy(i => i).SequenceEqual(new[] { "c/other-map", "d/missing-target" }), "Log window receives map skip and missing target");
            return log.PlayerLines.ToArray();
        }
        var off = Player(false, out var offLog);
        string Line(string id) => off.SingleOrDefault(l => l.Contains("[" + id + "]"));
        Assert(!offLog.At(LogLevel.Debug).Any() && off.Length == 5 && Line("a/applied") == null && Line("c/other-map") == null && Line("d/missing-target") == null, "Only files without Log window rows get player warnings");
        foreach (var warned in new[] { "b/undeclared", "e/unreadable", "f/format", "g/metadata", "h/unsupported" })
            Assert(Line(warned) != null && Line(warned).StartsWith("Warning ", StringComparison.Ordinal), warned + " gets player warning");
        var on = Player(true, out var onLog);
        var debug = onLog.At(LogLevel.Debug).Where(l => !l.StartsWith(PatchEngine.AttemptTrace, StringComparison.Ordinal)).ToArray();
        Assert(on.SequenceEqual(off) && debug.Length == mods.Length && debug.All(l => l.StartsWith("load attempt 1, map map", StringComparison.Ordinal)), "Debug on keeps player lines and adds one outcome line per file");
    }

    static void Write() { PatcherLog.Debug("load step"); PatcherLog.Warning("a warning"); PatcherLog.Error("an error"); }

    static void Modes() {
        var off = RecordingLog.Capture(false, Write);
        Assert(off.Lines.Count == 2 && !off.At(LogLevel.Debug).Any() && off.At(LogLevel.Warning).Single() == "a warning" && off.At(LogLevel.Error).Single() == "an error", "Debug off filters debug");
        var on = RecordingLog.Capture(true, Write);
        Assert(on.PlayerLines.SequenceEqual(off.PlayerLines) && on.At(LogLevel.Debug).SequenceEqual(new[] { "load step" }), "Debug on adds debug lines");
        Assert(RecordingLog.Capture(false, () => { PatcherLog.Output = null; Write(); }).Lines.Count == 0, "Null output writes nothing");
    }

    static void DebugTextIsBuiltOnlyWithDebugOn() {
        var built = 0;
        RecordingLog.Capture(false, () => PatcherLog.Debug(() => { built++; return "costly"; }));
        var on = RecordingLog.Capture(true, () => PatcherLog.Debug(() => { built++; return "costly"; }));
        Assert(built == 1 && on.At(LogLevel.Debug).Single() == "costly" && RecordingLog.Capture(true, () => PatcherLog.Debug(() => throw new InvalidOperationException("broken"))).Lines.Count == 0, "Lazy debug builder gating and exception safety");
    }

    static void Once() {
        var once = new LogOnce();
        var log = RecordingLog.Capture(false, () => {
            for (var frame = 0; frame < 3; frame++) once.Warning("culling/a/broken", "Object a: broken");
            once.Warning("culling/b/broken", "Object b: broken"); once.Clear(); once.Warning("culling/a/broken", "Object a: broken");
        });
        Assert(log.At(LogLevel.Warning).SequenceEqual(new[] { "Object a: broken", "Object b: broken", "Object a: broken" }), "LogOnce deduplicates per key until Clear");
    }

    static void OnChange() {
        var change = new LogOnChange(); var built = 0;
        Func<string> same = () => { built++; return "Frame check for Heap. Distance: 12 m"; };
        Assert(RecordingLog.Capture(false, () => change.Debug("heap", same)).Lines.Count == 0 && built == 0, "Debug off skips LogOnChange builder");
        var log = RecordingLog.Capture(true, () => {
            for (var frame = 0; frame < 3; frame++) change.Debug("heap", same);
            change.Debug("dock", () => "Frame check for Dock. Distance: 30 m");
            change.Debug("heap", () => "Frame check for Heap. Distance: 40 m");
            change.Debug("heap", () => "Frame check for Heap. Distance: 40 m");
            change.Clear(); change.Debug("heap", () => "Frame check for Heap. Distance: 40 m");
        });
        Assert(log.At(LogLevel.Debug).SequenceEqual(new[] { "Frame check for Heap. Distance: 12 m", "Frame check for Dock. Distance: 30 m", "Frame check for Heap. Distance: 40 m", "Frame check for Heap. Distance: 40 m" }), "LogOnChange writes only on change until Clear");

        var shared = new LogOnChange(); const string path = "World/Roads Bryson/Old River Rd/Crossing Unprotected/Crossing Pad";
        var sharedLog = RecordingLog.Capture(true, () => {
            for (var frame = 0; frame < 26; frame++)
                foreach (var pad in new[] { 101, 202, 303 })
                    shared.Debug(LogOnChange.ObjectKey(path, "Crossing pad", pad), () => "Frame check for Crossing pad " + pad);
        });
        Assert(sharedLog.At(LogLevel.Debug).SequenceEqual(new[] { "Frame check for Crossing pad 101", "Frame check for Crossing pad 202", "Frame check for Crossing pad 303" }), "Shared path keys isolate per object");
    }

    sealed class CountedFailure : InvalidOperationException {
        internal int DetailReads;
        internal CountedFailure() : base("outer", new System.IO.IOException("disk full")) { }
        public override string ToString() { DetailReads++; return base.ToString(); }
    }

    static void ExceptionDetail() {
        var failure = new CountedFailure();
        var off = RecordingLog.Capture(false, () => PatcherLog.Error("Save failed", failure));
        Assert(off.Lines.Count == 1 && off.At(LogLevel.Error).Single() == "Save failed: disk full" && failure.DetailReads == 0, "Player mode omits exception detail");
        var on = RecordingLog.Capture(true, () => PatcherLog.Error("Save failed", failure));
        Assert(on.At(LogLevel.Error).Single() == "Save failed: disk full" && on.At(LogLevel.Debug).Single().Contains(nameof(CountedFailure)) && failure.DetailReads == 1, "Debug mode appends exception detail once");
        Assert(RecordingLog.Capture(false, () => PatcherLog.Debug("Failed", failure)).Lines.Count == 0, "Debug failure silent with debug off");
        var debugOn = RecordingLog.Capture(true, () => PatcherLog.Debug("Failed", failure)).At(LogLevel.Debug).ToArray();
        Assert(debugOn.Length == 2 && debugOn[0] == "Failed: disk full" && debugOn[1].StartsWith(PatcherLog.ExceptionDetail, StringComparison.Ordinal) && debugOn[1].Contains(nameof(CountedFailure)), "Debug failure writes summary and detail");

        var report = RecordingLog.Capture(true, () => PatcherLog.Warning("Tab failed. Report this to the Scene Patcher author.", failure));
        var detail = report.At(LogLevel.Debug).Single();
        Assert(report.At(LogLevel.Warning).Single().Contains("disk full") && detail.StartsWith(PatcherLog.ExceptionDetail, StringComparison.Ordinal) && detail.IndexOf('\n') < 0 && detail.IndexOf('\r') < 0 && detail.Contains(" | "), "Exception detail is single physical line");
        var joined = RecordingLog.Capture(true, () => { PatcherLog.Debug("first\r\nsecond\nthird"); PatcherLog.Warning("one\ntwo"); });
        Assert(joined.Lines.Select(l => l.Value).SequenceEqual(new[] { "first | second | third", "one | two" }), "Line breaks collapse to single physical lines");
    }

    static void AbsolutePaths() {
        var log = RecordingLog.Capture(true, () => {
            PatcherLog.HideRoot(@"C:\Users\Player\Documents\My Games\Railroader", "");
            PatcherLog.Warning(@"Could not find file 'C:\Users\Player\Documents\My Games\Railroader\Mods\Signs\Data\scene-patches.json'.");
            PatcherLog.Warning(@"Access to the path 'D:\Games\Other place\settings.json' is denied.");
            PatcherLog.Warning(@"Read failed at /home/player/.steam/Railroader/Mods/Signs/Info.json: denied");
            PatcherLog.Warning(@"Object World/Signs/Loc: Sylva Int kept its place");
            PatcherLog.Debug(@"stack at C:\build\src\EntryPoint.cs:line 12");
            PatcherLog.HideRoot(null, null);
        });
        var lines = log.Lines.Select(l => l.Value).ToArray();
        Assert(lines[0] == @"Could not find file 'Mods\Signs\Data\scene-patches.json'.", "Known root stripped: " + lines[0]);
        Assert(lines[1] == @"Access to the path 'settings.json' is denied.", "Drive path stripped: " + lines[1]);
        Assert(lines[2] == @"Read failed at Info.json: denied", "Unix home path stripped: " + lines[2]);
        Assert(lines[3] == @"Object World/Signs/Loc: Sylva Int kept its place", "Scene path preserved");
        Assert(lines[4] == @"stack at EntryPoint.cs:line 12", "Debug stack path stripped: " + lines[4]);

        var more = RecordingLog.Capture(false, () => {
            PatcherLog.HideRoot(@"C:\Users\O'Neil", "~");
            PatcherLog.Warning(@"Could not find file 'C:\Users\O'Neil\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'.");
            PatcherLog.HideRoot(null, null);
            PatcherLog.Warning(@"Could not find file 'C:\Users\O'Neil\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'.");
            PatcherLog.Warning(@"Read failed at 'D:\Games (old)\R&R, copy #2\Mods\Info.json'.");
            PatcherLog.Warning(@"Access to the path '\\server\share\Railroader\Mods\settings.json' is denied.");
            PatcherLog.Warning(@"Read failed at /Users/o'neil/Library/Application Support/Railroader/Player.log");
            PatcherLog.Warning(@"The mod's Info.json doesn't list it; object World/Signs/Loc: Sylva Int's sign stays.");
        });
        var other = more.Lines.Select(l => l.Value).ToArray();
        Assert(other[0] == @"Could not find file '~\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'.", "Known root with apostrophe: " + other[0]);
        Assert(other[1] == @"Could not find file 'Player.log'.", "Unknown LocalLow path stripped: " + other[1]);
        Assert(other[2] == @"Read failed at 'Info.json'.", "Punctuated folder stripped: " + other[2]);
        Assert(other[3] == @"Access to the path 'settings.json' is denied.", "UNC path stripped: " + other[3]);
        Assert(other[4] == @"Read failed at Player.log", "macOS home path stripped: " + other[4]);
        Assert(other[5] == @"The mod's Info.json doesn't list it; object World/Signs/Loc: Sylva Int's sign stays.", "Apostrophe prose preserved");
    }

    static void EditingFaults() {
        foreach (EditingFailure site in Enum.GetValues(typeof(EditingFailure))) {
            var fault = new EditingFault();
            var log = RecordingLog.Capture(false, () => { fault.Fail(site, "x"); fault.Fail(site, "x"); });
            Assert(log.Lines.Count == 1 && log.Lines[0].Key == LogLevel.Error && (fault.Text == null) == (site == EditingFailure.HistoryError), site + " fault logging and visibility");
        }
        var refused = new EditingFault();
        Assert(RecordingLog.Capture(false, () => refused.Refuse("unreadable")).Lines.Count == 0 && refused.Text == "unreadable" && RecordingLog.Capture(true, () => refused.Refuse("unreadable")).Lines.Count == 0, "Refusal sets window text without log");
        refused.Clear(); Assert(refused.Text == null, "Clear empties window text");
    }

    sealed class Window : INativeRowOutput {
        internal bool Ready = true, Fail;
        internal readonly List<string> Rows = new List<string>();
        bool INativeRowOutput.Ready => Ready;
        public void Warning(string originator, string message, string key) { if (Fail) throw new InvalidOperationException("collector gone"); Rows.Add("Warning " + originator + ": " + message); }
        public void Notice(string originator, string message, string key) { if (Fail) throw new InvalidOperationException("collector gone"); Rows.Add("Notice " + originator + ": " + message); }
    }

    static void UndeliveredRows() {
        var window = new Window(); var rows = new NativeRows(window);
        var delivered = RecordingLog.Capture(true, () => { rows.Warning("w1", "mod/a", "First problem."); rows.Notice("n1", "World/Depot", "Possible incompatibility."); rows.Warning("w1", "mod/a", "First problem."); });
        Assert(window.Rows.SequenceEqual(new[] { "Warning mod/a: First problem.", "Notice World/Depot: Possible incompatibility." }) && !delivered.PlayerLines.Any(), "Delivered rows deduplicate without player lines");

        foreach (var _ in new[] { 0, 1 }) {
            window = new Window { Ready = false }; rows = new NativeRows(window);
            var w = RecordingLog.Capture(false, () => { rows.Warning("w", "mod/b", "Held problem."); rows.Notice("n", "World/Depot", "Held notice."); rows.Abandon(); rows.Abandon(); window.Ready = true; rows.Flush(); }).At(LogLevel.Warning).ToArray();
            Assert(w.Length == 2 && w[0].Contains("mod/b") && w[0].Contains("Held problem.") && w[1].Contains("World/Depot") && w[1].Contains("Held notice.") && window.Rows.Count == 0, "Undelivered rows fall back once");
        }

        window = new Window(); rows = new NativeRows(window);
        var fWarnings = RecordingLog.Capture(false, () => { window.Fail = true; rows.Warning("w1", "mod/c", "One."); rows.Warning("w2", "mod/c", "Two."); rows.Abandon(); }).At(LogLevel.Warning).ToArray();
        var failedDebug = RecordingLog.Capture(true, () => new NativeRows(window).Warning("w", "mod/c", "Three.")).At(LogLevel.Debug).ToArray();
        Assert(fWarnings.Length == 2 && fWarnings[0].Contains("One.") && fWarnings[1].Contains("Two.") && failedDebug.Any(l => l.Contains("collector gone")) && failedDebug.Any(l => l.Contains("mod/c") && l.Contains("w")), "Failing window falls back and logs debug details");

        var repairWindow = new Window();
        RecordingLog.Capture(true, () => new NativeRows(repairWindow).Warning("g", "mod/d", "The bridge differs. " + WindowGuidance.ReloadBeforeEditing));
        Assert(repairWindow.Rows.Single().Contains("mod/d") && repairWindow.Rows.Single().Contains(WindowGuidance.ReloadBeforeEditing), "Log window row keeps repair step");

        LoadAttempt.Reset();
        try {
            window = new Window { Ready = false }; rows = new NativeRows(window);
            LoadAttempt.Begin("rr/bushnell-whittier"); rows.Warning("h", "mod/e", "The bridge differs. " + WindowGuidance.ReloadBeforeEditing); LoadAttempt.Begin("rr/bushnell-whittier");
            var held = RecordingLog.Capture(false, () => rows.Abandon()).At(LogLevel.Warning).Single();
            Assert(held.Contains("load attempt 1, map rr/bushnell-whittier") && held.Contains("mod/e") && held.Contains("The bridge differs."), "Undelivered row keeps original attempt number");
        } finally { LoadAttempt.Reset(); }
    }

    static void LinesOfOneLoad() {
        LoadAttempt.Reset();
        try {
            var log = RecordingLog.Capture(true, () => {
                PatcherLog.Debug("Before any load."); LoadAttempt.Begin("map"); PatcherLog.Warning("A warning.");
                PatcherLog.Debug(LoadedScenePatchFile.AttemptLabel(1, new[] { "map" }) + ": a labelled line."); PatcherLog.Debug(PatchEngine.AttemptTrace + "{}");
                LoadAttempt.End(); PatcherLog.Debug("After the load."); LoadAttempt.Resume(); PatcherLog.Debug("Another callback."); LoadAttempt.End();
            });
            Assert(log.Lines.Select(l => l.Value).SequenceEqual(new[] { "Before any load.", "load attempt 1, map map: A warning.", "load attempt 1, map map: a labelled line.", PatchEngine.AttemptTrace + "{}", "After the load.", "load attempt 1, map map: Another callback." }), "Attempt prefixing and AttemptTrace exemption");

            var opened = 0; var binding = new LocalWorldBinding<object>(() => new object(), _ => { }, _ => PatcherLog.Debug("Reconciled."), () => { opened++; LoadAttempt.Begin("map"); });
            var reentry = RecordingLog.Capture(true, () => { binding.Enter("world", 1); binding.Enter("world", 1); binding.EndAttempt(); binding.Enter("world", 2); });
            Assert(opened == 2 && LoadAttempt.Number == 3 && reentry.Lines.Single().Value == "load attempt 3, map map: Reconciled.", "Opened attempts advance load number");
        } finally { LoadAttempt.Reset(); }
    }

    sealed class Store : ISettingsStore {
        internal string Text; internal int Writes; internal bool FailRead;
        public string Read() { if (FailRead) throw new System.IO.IOException("locked"); return Text; }
        public void Write(string text) { Text = text; Writes++; }
    }

    static void DebugOptionSetting() {
        var enabled = PatcherLog.DebugEnabled;
        try {
            var absent = new Store(); var option = new DebugOption(absent, available: true);
            Assert(!option.On && !PatcherLog.DebugEnabled && absent.Writes == 0, "Absent settings defaults off");
            option.Set(true); Assert(option.On && PatcherLog.DebugEnabled && absent.Writes == 1 && DebugOption.Read(absent.Text), "Switching on persists");
            var restarted = new DebugOption(new Store { Text = absent.Text }, available: true);
            Assert(restarted.On && PatcherLog.DebugEnabled, "Stored value reloads");
            restarted.Set(false); Assert(!restarted.On && !PatcherLog.DebugEnabled, "Switching off disables debug");

            var other = new Store { Text = "{\"someoneElse\":3,\"debugLogging\":false}" };
            new DebugOption(other, available: true).Set(true);
            Assert(other.Text.Contains("someoneElse") && DebugOption.Read(other.Text), "Other settings keys preserved");

            foreach (var bad in new[] { "{broken", "[]", "{\"debugLogging\":\"yes\"}", "" }) {
                var log = RecordingLog.Capture(false, () => Assert(!new DebugOption(new Store { Text = bad }, available: true).On, "Invalid settings defaults off: " + bad));
                Assert(log.Lines.Count == 0 || log.At(LogLevel.Warning).Count() == 1, "At most one warning for invalid settings");
            }
            Assert(!new DebugOption(new Store { FailRead = true }, available: true).On, "Unreadable settings defaults off");

            foreach (var old in new[] { new Store { Text = "{\"someoneElse\":3,\"debugLogging\":false}", FailRead = true }, new Store { Text = "{\"someoneElse\":3," }, new Store { Text = "" }, new Store { Text = "[]" } }) {
                var previous = old.Text; var retry = new DebugOption(old, available: true);
                var log = RecordingLog.Capture(false, () => retry.Set(true));
                Assert(retry.On && old.Text == previous && old.Writes == 0 && log.At(LogLevel.Error).Count() == 1, "Failed read keeps file and applies for session");
                old.FailRead = false; old.Text = "{\"someoneElse\":3,\"debugLogging\":\"invalid\"}"; retry.Set(false);
                Assert(old.Writes == 1 && (int)Newtonsoft.Json.Linq.JObject.Parse(old.Text)["someoneElse"] == 3 && !DebugOption.Read(old.Text), "Subsequent toggle repairs readable settings");
            }

            var stored = new Store { Text = "{\"debugLogging\":true}" }; var unavailable = new DebugOption(stored, available: false);
            unavailable.Set(true);
            Assert(!unavailable.Available && !unavailable.On && !PatcherLog.DebugEnabled && stored.Writes == 0 && RecordingLog.Capture(PatcherLog.DebugEnabled, Write).Lines.Count == 2, "Unavailable hook forces player mode");
        } finally { PatcherLog.DebugEnabled = enabled; }
    }

    static void EditResults() {
        var described = 0;
        void Edit(EditFeedback feedback) { feedback.Report("Placement", "Placement completed.", StatusTone.Plain); feedback.Follow("Terrain output", "Terrain output completed.", StatusTone.Plain); feedback.Refuse("Track binding", "Track binding", "The segment doesn't exist."); }
        EditFeedback Feedback() => new EditFeedback { Describe = text => { described++; return "[x] " + text; } };
        var offFeedback = Feedback();
        Assert(RecordingLog.Capture(false, () => Edit(offFeedback)).Lines.Count == 0 && described == 0 && offFeedback.Messages.Count != 0, "Debug off writes no edit log");
        var on = RecordingLog.Capture(true, () => Edit(Feedback()));
        Assert(on.Lines.All(l => l.Key == LogLevel.Debug) && on.Lines.Count == 3 && on.Lines[0].Value == "[x] Placement completed.", "Debug on logs edit results");

        var subject = new EditFeedback(); subject.FilePlaces.Add("Save");
        subject.Describe = text => subject.LogLine(text, "World/Roads Sylva/Grade Crossing - Allen", "[crankyant/maptest] scene patch file");
        var named = RecordingLog.Capture(true, () => { subject.Refuse("Save", "Save", "An import is open."); subject.Report("Placement", "Placement completed.", StatusTone.Plain); }).Lines.Select(l => l.Value).ToArray();
        Assert(named.Length == 2 && named[0].Contains("[Save]") && named[0].Contains("[crankyant/maptest]") && named[1].Contains("[Placement]") && named[1].Contains("World/Roads Sylva/Grade Crossing - Allen"), "File vs object subject naming");
    }
}
