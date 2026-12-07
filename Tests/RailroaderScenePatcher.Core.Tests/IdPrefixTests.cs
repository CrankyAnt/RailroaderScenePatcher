// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class IdPrefixTests {
    internal static void Run() {
        try {
            OnlyAReplacedPrefixOfAGeneratedIdIsRecognised();
            TheRememberedPrefixIsStoredBesideTheOtherSettings();
            AnUnreadableSettingsFileKeepsThePrefixForTheSession();
            GeneratedIdsTakeTheRememberedPrefix();
            ASetReplacementIdTeachesThePrefix();
        } finally { IdPrefix.Remove(); }
        Console.WriteLine("PASS: a modder's own ID prefix replaces SP in every generated ID");
    }

    sealed class Settings : ISettingsStore {
        internal string Text; internal int Writes; internal bool FailRead, FailWrite;
        public string Read() { if (FailRead) throw new System.IO.IOException("locked"); return Text; }
        public void Write(string text) { if (FailWrite) throw new System.IO.IOException("read-only"); Text = text; Writes++; }
    }

    static string Stored(string text) => (string)JObject.Parse(text)[IdPrefix.Key];

    static void OnlyAReplacedPrefixOfAGeneratedIdIsRecognised() {
        foreach (var (generated, committed, prefix, refused) in new (string, string, string, bool)[] {
            ("SP_Mabc123", "CA_Mabc123", "CA", false),
            ("SP_Mabc123", "CA_Myard01", "CA", false),
            ("SP_Mabc123", "Ca7x_Mabc123", "Ca7x", false),
            ("SP_Mabc123", "CA__Mabc123", "CA", false),
            ("CA_Mabc123", "SP_Mabc123", "SP", false),
            ("Longer9_Mabc123", "X_Mabc123", "X", false),
            ("SP_Mabc123", "SP_Myard01", null, false),
            ("SP_Mabc123", "SP_Mabc123", null, false),
            ("CA_Mabc123", "CA_East", null, false),
            ("SP_Mabc123", "Yard East", null, false),
            ("SP_Mabc123", null, null, false),
            ("Mg6m", "CA_Mg6m", null, false),
            ("SP_MABC123", "CA_MABC123", null, false),
            ("SP_Mabc12", "CA_Mabc12", null, false),
            ("S-P_Mabc123", "CA_Mabc123", null, false),
            (null, "CA_Mabc123", null, false),
            ("SP_Mabc123", "C-A_Mabc123", null, true),
            ("SP_Mabc123", "CA B_Mabc123", null, true),
            ("SP_Mabc123", "_Mabc123", null, true),
            ("SP_Mabc123", "flare:x_Mabc123", null, true),
            ("SP_Mabc123", "\u00C9_Mabc123", null, true),
            ("SP_Mabc123", "Caf\u00E9_Mabc123", null, true),
            ("SP_Mabc123", "C\u0661_Mabc123", null, true),
            ("SP_Mabc123", "Zz09_Mabc123", "Zz09", false),
            ("\u00C9_Mabc123", "CA_Mabc123", null, false),
        }) {
            var found = IdPrefix.Recognize(generated, committed, out var problem);
            Assert(found == prefix && (problem != null) == refused, generated + " to " + committed + " gives prefix " + (found ?? "none") + ", problem " + (problem ?? "none"));
            if (refused) Assert(problem.Contains(IdPrefix.Of(committed) == "" ? "empty" : IdPrefix.Of(committed)), "Problem names the prefix: " + problem);
        }
    }

    static void TheRememberedPrefixIsStoredBesideTheOtherSettings() {
        var absent = new Settings();
        IdPrefix.Install(absent);
        Assert(IdPrefix.Current == IdPrefix.Default && absent.Writes == 0, "Absent settings use SP without writing");
        Assert(IdPrefix.Remember("CA") != null && IdPrefix.Current == "CA" && absent.Writes == 1 && Stored(absent.Text) == "CA", "Remembered prefix is stored");
        IdPrefix.Install(new Settings { Text = absent.Text });
        Assert(IdPrefix.Current == "CA", "Stored prefix applies after a restart");
        var back = new Settings { Text = absent.Text };
        IdPrefix.Install(back); IdPrefix.Remember("SP");
        IdPrefix.Install(new Settings { Text = back.Text });
        Assert(IdPrefix.Current == "SP" && back.Writes == 1, "Typing SP returns to the default after a restart");

        var others = new Settings { Text = "{\"someoneElse\":3,\"debugLogging\":true,\"nested\":{\"a\":[1,2]}}" };
        IdPrefix.Install(others); IdPrefix.Remember("CA");
        var written = JObject.Parse(others.Text);
        Assert((int)written["someoneElse"] == 3 && DebugOption.Read(others.Text) && (int)written["nested"]["a"][1] == 2 && Stored(others.Text) == "CA" && written.Count == 4, "Other settings stay unchanged");
        IdPrefix.Remember("SP");
        written = JObject.Parse(others.Text);
        Assert((int)written["someoneElse"] == 3 && DebugOption.Read(others.Text) && written.Count == 3, "Returning to SP leaves the other settings");
        var debug = new DebugOption(others, available: true); debug.Set(false);
        IdPrefix.Remember("XY");
        Assert(!DebugOption.Read(others.Text) && Stored(others.Text) == "XY", "Debug logging and the prefix share the file without overwriting each other");
        PatcherLog.DebugEnabled = false;

        foreach (var bad in new[] { "{broken", "[]", "{\"idPrefix\":3}", "{\"idPrefix\":\"C-A\"}", "{\"idPrefix\":\"\"}", "{\"idPrefix\":\"\u00C9\"}", "" }) {
            var log = RecordingLog.Capture(false, () => { IdPrefix.Install(new Settings { Text = bad }); Assert(IdPrefix.Current == IdPrefix.Default, "Invalid stored prefix uses SP: " + bad); });
            Assert(log.Lines.Count <= 1 && log.At(LogLevel.Error).Count() == 0, "At most one warning for an invalid stored prefix: " + bad);
        }
        IdPrefix.Install(new Settings { FailRead = true });
        Assert(IdPrefix.Current == IdPrefix.Default, "Unreadable settings use SP");
    }

    static void AnUnreadableSettingsFileKeepsThePrefixForTheSession() {
        foreach (var old in new[] {
            new Settings { Text = "{\"someoneElse\":3,\"idPrefix\":\"OLD\"}", FailRead = true },
            new Settings { Text = "{\"someoneElse\":3," }, new Settings { Text = "" }, new Settings { Text = "[]" },
            new Settings { Text = "{\"someoneElse\":3}", FailWrite = true } }) {
            IdPrefix.Install(old);
            var previous = old.Text; string notice = null;
            var log = RecordingLog.Capture(false, () => notice = IdPrefix.Remember("CA"));
            Assert(IdPrefix.Current == "CA" && old.Text == previous && old.Writes == 0 && log.At(LogLevel.Error).Count() == 1 && notice != null && notice.Contains("CA_"), "Failed save keeps the file and the prefix for this session: " + previous);
            old.FailRead = false; old.FailWrite = false; old.Text = "{\"someoneElse\":3,\"idPrefix\":\"C-A\"}";
            IdPrefix.Remember("CB");
            Assert(old.Writes == 1 && (int)JObject.Parse(old.Text)["someoneElse"] == 3 && Stored(old.Text) == "CB", "A later prefix repairs the readable file");
        }
    }

    static void GeneratedIdsTakeTheRememberedPrefix() {
        IdPrefix.Install(new Settings());
        IdPrefix.Remember("Ca7x");
        Assert(ReplacementMarkerIds.Generate(_ => 0, _ => null, out _) == "Ca7x_Maaaaaa", "Generated ID takes the remembered prefix");
        IdPrefix.Remember("SP");
        Assert(ReplacementMarkerIds.Generate(_ => 0, _ => null, out _) == "SP_Maaaaaa", "Generated ID takes SP again");
    }

    static void ASetReplacementIdTeachesThePrefix() {
        var settings = new Settings(); IdPrefix.Install(settings);
        var w = new MarkerIdTestWorld(); var yard = MarkerIdTestWorld.Marker(MarkerIdTestWorld.YardPath); var speed = MarkerIdTestWorld.Marker(MarkerIdTestWorld.SpeedPath);
        var generated = w.Session.MarkerIds.Generate(yard, _ => 1, out _);
        Assert(generated == "SP_Mbbbbbb", "Generate fills SP_Mbbbbbb");
        var refused = w.Session.MarkerIds.Set(yard, "C-A_Mbbbbbb", null);
        Assert(refused.Applied && IdPrefix.Current == "SP" && refused.Notice != null && refused.Notice.Contains("C-A") && settings.Writes == 0, "A prefix with other characters is not remembered and the window says why");
        Assert(w.Session.MarkerIds.Generate(yard, _ => 2, out _) == "SP_Mcccccc", "Generate again");
        var set = w.Session.MarkerIds.Set(yard, "CA_Mcccccc", null);
        Assert(set.Applied && IdPrefix.Current == "CA" && set.Notice != null && set.Notice.Contains("CA_") && Stored(settings.Text) == "CA", "A replaced prefix is remembered after the edit applies");
        Assert(w.Session.MarkerIds.Generate(speed, _ => 3, out _) == "CA_Mdddddd", "The next generated ID carries the prefix");

        var same = w.Session.MarkerIds.Set(speed, "CA_Mdddddd", null);
        Assert(same.Applied && same.Notice == null && IdPrefix.Current == "CA" && settings.Writes == 1, "Keeping the generated prefix stores nothing");

        IdPrefix.Remember("XY");
        var code = w.Session.MarkerIds.Set(speed, "CA_Myard01", null);
        Assert(code.Applied && code.Notice == null && IdPrefix.Current == "XY", "Changing only the code of a stored generated ID keeps the remembered prefix");
        var failed = w.Session.MarkerIds.Set(speed, "ZZ_Myard01 ", null);
        Assert(!failed.Applied && failed.Notice == null && IdPrefix.Current == "XY", "A refused edit remembers nothing");
        var back = w.Session.MarkerIds.Set(speed, "SP_Myard01", null);
        Assert(back.Applied && back.Notice != null && IdPrefix.Current == "SP" && Stored(settings.Text) == null, "Typing SP returns later generated IDs to SP");
        Assert(w.Session.MarkerIds.Generate(speed, _ => 4, out _) == "SP_Meeeeee", "The next generated ID carries SP");
    }
}
