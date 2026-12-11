// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

static class IdPrefixTests {
    internal static void Run() {
        var enabled = PatcherLog.DebugEnabled;
        try {
            EachSettingKeepsTheSharedSettingsFile();
            DebugLoggingAndThePrefixShareTheFile();
            TheDebugOptionDrivesDebugMode();
        } finally { IdPrefix.Remove(); PatcherLog.DebugEnabled = enabled; }
        Console.WriteLine("PASS: each setting reads and rewrites only its own key of the shared settings file");
    }

    static readonly string[] UnreadableTexts = { "{broken", "[]", "" };
    static string Stored(string text) => (string)JObject.Parse(text)[IdPrefix.Key];

    sealed class Setting {
        internal string Name = "", Key = "";
        internal Action<SettingsFile> Load = _ => { };
        internal Action<bool> Set = _ => { };
        internal Func<bool> IsSet = () => false;
        internal Func<string, bool> StoredSet = _ => false;
        internal string[] InvalidValues = Array.Empty<string>();
    }

    static Setting[] Settings() {
        DebugOption? debug = null;
        return new[] {
            new Setting {
                Name = "debug logging", Key = DebugOption.Key,
                Load = file => debug = new DebugOption(file, available: true),
                Set = on => debug?.Set(on),
                IsSet = () => debug?.On == true,
                StoredSet = DebugOption.Read,
                InvalidValues = new[] { "{\"debugLogging\":\"yes\"}" },
            },
            new Setting {
                Name = "ID prefix", Key = IdPrefix.Key,
                Load = IdPrefix.Install,
                Set = on => IdPrefix.Remember(on ? "CA" : IdPrefix.Default),
                IsSet = () => IdPrefix.Current == "CA",
                StoredSet = text => Stored(text) == "CA",
                InvalidValues = new[] { "{\"idPrefix\":3}", "{\"idPrefix\":\"C-A\"}", "{\"idPrefix\":\"\"}", "{\"idPrefix\":\"\u00C9\"}" },
            },
        };
    }

    static void EachSettingKeepsTheSharedSettingsFile() {
        foreach (var setting in Settings()) {
            var name = setting.Name;
            var absent = new SettingsFile(); setting.Load(absent);
            Assert(!setting.IsSet() && absent.Writes == 0, name + ": absent settings use the default without writing");
            setting.Set(true);
            Assert(setting.IsSet() && absent.Writes == 1 && setting.StoredSet(absent.Text), name + ": a changed value is stored");
            var restarted = new SettingsFile { Text = absent.Text }; setting.Load(restarted);
            Assert(setting.IsSet(), name + ": the stored value applies after a restart");
            setting.Set(false); setting.Load(new SettingsFile { Text = restarted.Text });
            Assert(!setting.IsSet() && restarted.Writes == 1 && !setting.StoredSet(restarted.Text), name + ": returning to the default applies after a restart");

            var others = new SettingsFile { Text = "{\"someoneElse\":3,\"nested\":{\"a\":[1,2]}}" };
            setting.Load(others); setting.Set(true);
            var written = JObject.Parse(others.Text);
            Assert((int)written["someoneElse"] == 3 && (int)written["nested"]["a"][1] == 2 && setting.StoredSet(others.Text), name + ": other settings stay unchanged");

            foreach (var bad in UnreadableTexts.Concat(setting.InvalidValues)) {
                var log = RecordingLog.Capture(false, () => { setting.Load(new SettingsFile { Text = bad }); Assert(!setting.IsSet(), name + ": an invalid stored value uses the default: " + bad); });
                Assert(log.Lines.Count <= 1 && !log.At(LogLevel.Error).Any(), name + ": at most one warning for an invalid stored value: " + bad);
            }
            setting.Load(new SettingsFile { FailRead = true });
            Assert(!setting.IsSet(), name + ": unreadable settings use the default");

            foreach (var old in new[] {
                new SettingsFile { Text = "{\"someoneElse\":3,\"" + setting.Key + "\":\"C-A\"}", FailRead = true },
                new SettingsFile { Text = "{\"someoneElse\":3," }, new SettingsFile { Text = "" }, new SettingsFile { Text = "[]" },
                new SettingsFile { Text = "{\"someoneElse\":3}", FailWrite = true } }) {
                setting.Load(old);
                var previous = old.Text;
                var log = RecordingLog.Capture(false, () => setting.Set(true));
                Assert(setting.IsSet() && old.Text == previous && old.Writes == 0 && log.At(LogLevel.Error).Count() == 1, name + ": a failed save keeps the file and the value for this session: " + previous);
                old.FailRead = false; old.FailWrite = false; old.Text = "{\"someoneElse\":3,\"" + setting.Key + "\":\"C-A\"}";
                setting.Set(false);
                Assert(old.Writes == 1 && (int)JObject.Parse(old.Text)["someoneElse"] == 3 && !setting.StoredSet(old.Text), name + ": a later change repairs the readable file");
            }
        }
    }

    static void DebugLoggingAndThePrefixShareTheFile() {
        var shared = new SettingsFile { Text = "{\"someoneElse\":3,\"debugLogging\":true}" };
        IdPrefix.Install(shared); IdPrefix.Remember("CA");
        Assert(DebugOption.Read(shared.Text) && Stored(shared.Text) == "CA", "The prefix keeps debug logging");
        new DebugOption(shared, available: true).Set(false);
        IdPrefix.Remember("XY");
        Assert(!DebugOption.Read(shared.Text) && Stored(shared.Text) == "XY" && (int)JObject.Parse(shared.Text)["someoneElse"] == 3, "Debug logging and the prefix share the file without overwriting each other");
    }

    static void TheDebugOptionDrivesDebugMode() {
        var option = new DebugOption(new SettingsFile(), available: true);
        option.Set(true); Assert(PatcherLog.DebugEnabled, "Switching on enables debug mode");
        option.Set(false); Assert(!PatcherLog.DebugEnabled, "Switching off disables debug mode");
        var stored = new SettingsFile { Text = "{\"debugLogging\":true}" }; var unavailable = new DebugOption(stored, available: false);
        unavailable.Set(true);
        Assert(!unavailable.Available && !unavailable.On && !PatcherLog.DebugEnabled && stored.Writes == 0, "Unavailable hook forces player mode");
    }
}
