// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class IdPrefixTests
{
    internal static void Run()
    {
        var enabled = PatcherLog.DebugEnabled;
        try
        {
            EachSettingKeepsTheSharedSettingsFile();
            DebugLoggingAndThePrefixShareTheFile();
            TheDebugOptionDrivesDebugMode();
            UnsavedValuesLastForTheGameSession();
            AFailedWriteKeepsTheSettingsFile();
        }
        finally
        {
            IdPrefix.Remove();
            PatcherLog.DebugEnabled = enabled;
        }
        Console.WriteLine("PASS: each setting reads and rewrites only its own key of the shared settings file");
    }

    static readonly string[] UnreadableTexts = { "{broken", "[]", "" };

    static string? Stored(string text) => (string?)JObject.Parse(text)[IdPrefix.Key];

    static bool StoredOn(string text) =>
        JObject.Parse(text)[DebugOption.Key] is JValue { Type: JTokenType.Boolean } value && (bool)value;

    static bool StoredOff(string text) =>
        JObject.Parse(text)[DebugOption.Key] is JValue { Type: JTokenType.Boolean } value && !(bool)value;

    sealed class Setting
    {
        internal string Name = "",
            Key = "",
            SetJson = "true";
        internal Action<SettingsFile, SettingsSession> LoadIn = (_, _) => { };
        internal Action<SettingsFile> Load => file => LoadIn(file, new SettingsSession());
        internal Func<bool> SaveFailed = () => false;
        internal Action<bool> Set = _ => { };
        internal Func<bool> IsSet = () => false;
        internal Func<bool> IsDefault = () => false;
        internal Func<string, bool> StoredDefault = _ => false;
        internal Func<string, bool> StoredSet = _ => false;
        internal string[] InvalidValues = Array.Empty<string>();
    }

    static Setting[] Settings()
    {
        DebugOption? debug = null;
        SelectKeyOption? selectKey = null;
        const string otherKey = "<Keyboard>/k";
        return new[]
        {
            new Setting
            {
                Name = "debug logging",
                Key = DebugOption.Key,
                LoadIn = (file, session) => debug = new DebugOption(new ModSettings(file, session), available: true),
                SaveFailed = () => debug?.SaveFailed == true,
                Set = on => debug?.Set(on),
                IsSet = () => debug?.On == true,
                IsDefault = () => debug?.On == false,
                StoredDefault = StoredOff,
                StoredSet = StoredOn,
                InvalidValues = new[] { "{\"debugLogging\":\"yes\"}" },
            },
            new Setting
            {
                Name = "ID prefix",
                Key = IdPrefix.Key,
                SetJson = "\"CA\"",
                LoadIn = (file, session) => IdPrefix.Install(new ModSettings(file, session)),
                SaveFailed = () => IdPrefix.SaveFailed,
                Set = on => IdPrefix.Remember(on ? "CA" : IdPrefix.Default),
                IsSet = () => IdPrefix.Current == "CA",
                IsDefault = () => IdPrefix.Current == "SP",
                StoredDefault = text => JObject.Parse(text)[IdPrefix.Key] == null,
                StoredSet = text => Stored(text) == "CA",
                InvalidValues = new[]
                {
                    "{\"idPrefix\":3}",
                    "{\"idPrefix\":\"C-A\"}",
                    "{\"idPrefix\":\"\"}",
                    "{\"idPrefix\":\"\u00C9\"}",
                },
            },
            new Setting
            {
                Name = "key for Select in world",
                Key = SelectKeyOption.Key,
                SetJson = "\"" + otherKey + "\"",
                LoadIn = (file, session) =>
                    selectKey = new SelectKeyOption(new ModSettings(file, session), path => path == otherKey),
                SaveFailed = () => selectKey?.SaveFailed == true,
                Set = on => selectKey?.Set(on ? otherKey : SelectKeyOption.Default),
                IsSet = () => selectKey?.Path == otherKey,
                IsDefault = () => selectKey?.Path == "<Keyboard>/leftAlt",
                StoredDefault = text => JObject.Parse(text)[SelectKeyOption.Key] == null,
                StoredSet = text => (string?)JObject.Parse(text)[SelectKeyOption.Key] == otherKey,
                InvalidValues = new[]
                {
                    "{\"selectInWorldKey\":3}",
                    "{\"selectInWorldKey\":null}",
                    "{\"selectInWorldKey\":\"\"}",
                    "{\"selectInWorldKey\":\"<Keyboard>/unknown\"}",
                },
            },
        };
    }

    static void EachSettingKeepsTheSharedSettingsFile()
    {
        foreach (var setting in Settings())
        {
            var name = setting.Name;
            var absent = new SettingsFile();
            setting.Load(absent);
            Assert(
                setting.IsDefault() && absent.Writes == 0,
                name + ": absent settings use the default without writing"
            );
            setting.Set(true);
            Assert(
                setting.IsSet() && absent.Writes == 1 && setting.StoredSet(NotNull(absent.Text)),
                name + ": a changed value is stored"
            );
            var restarted = new SettingsFile { Text = absent.Text };
            setting.Load(restarted);
            Assert(setting.IsSet(), name + ": the stored value applies after a restart");
            setting.Set(false);
            setting.Load(new SettingsFile { Text = restarted.Text });
            Assert(
                setting.IsDefault() && restarted.Writes == 1 && setting.StoredDefault(NotNull(restarted.Text)),
                name + ": returning to the default applies after a restart"
            );

            var others = new SettingsFile { Text = "{\"someoneElse\":3,\"nested\":{\"a\":[1,2]}}" };
            setting.Load(others);
            setting.Set(true);
            var written = JObject.Parse(others.Text);
            Assert(
                (int)NotNull(written["someoneElse"]) == 3
                    && (int)NotNull(NotNull(NotNull(written["nested"])["a"])[1]) == 2
                    && setting.StoredSet(others.Text),
                name + ": other settings stay unchanged"
            );

            foreach (var bad in UnreadableTexts.Concat(setting.InvalidValues))
            {
                var log = RecordingLog.Capture(false, () =>
                {
                    setting.Load(new SettingsFile { Text = bad });
                    Assert(setting.IsDefault(), name + ": an invalid stored value uses the default: " + bad);
                });
                Assert(
                    log.Lines.Count <= 1 && !log.At(LogLevel.Error).Any(),
                    name + ": at most one warning for an invalid stored value: " + bad
                );
            }
            setting.Load(new SettingsFile { FailRead = true });
            Assert(setting.IsDefault(), name + ": unreadable settings use the default");

            foreach (
                var old in new[]
                {
                    new SettingsFile { Text = "{\"someoneElse\":3,\"" + setting.Key + "\":\"C-A\"}", FailRead = true },
                    new SettingsFile { Text = "{\"someoneElse\":3," },
                    new SettingsFile { Text = "" },
                    new SettingsFile { Text = "[]" },
                    new SettingsFile { Text = "{\"someoneElse\":3}", FailWrite = true },
                }
            )
            {
                setting.Load(old);
                var previous = old.Text;
                var log = RecordingLog.Capture(false, () => setting.Set(true));
                Assert(
                    setting.IsSet() && old.Text == previous && old.Writes == 0 && log.At(LogLevel.Error).Count() == 1,
                    name + ": a failed save keeps the file and the value for this session: " + previous
                );
                old.FailRead = false;
                old.FailWrite = false;
                old.Text = "{\"someoneElse\":3,\"" + setting.Key + "\":\"C-A\"}";
                setting.Set(false);
                Assert(
                    old.Writes == 1
                        && (int)NotNull(JObject.Parse(old.Text)["someoneElse"]) == 3
                        && setting.StoredDefault(old.Text),
                    name + ": a later change repairs the readable file"
                );
            }
        }
    }

    static void DebugLoggingAndThePrefixShareTheFile()
    {
        var shared = new SettingsFile { Text = "{\"someoneElse\":3,\"debugLogging\":true}" };
        var settings = new ModSettings(shared, new SettingsSession());
        var debug = new DebugOption(settings, available: true);
        IdPrefix.Install(settings);
        IdPrefix.Remember("CA");
        Assert(StoredOn(shared.Text) && Stored(shared.Text) == "CA", "The prefix keeps debug logging");
        debug.Set(false);
        Assert(StoredOff(shared.Text) && Stored(shared.Text) == "CA", "Debug logging keeps the prefix");
        IdPrefix.Remember("XY");
        Assert(StoredOff(shared.Text) && Stored(shared.Text) == "XY", "A new prefix keeps debug logging off");
        debug.Set(true);
        Assert(StoredOn(shared.Text) && Stored(shared.Text) == "XY", "Debug logging on keeps the new prefix");
        IdPrefix.Remember(IdPrefix.Default);
        Assert(
            StoredOn(shared.Text)
                && JObject.Parse(shared.Text)[IdPrefix.Key] == null
                && IdPrefix.Current == "SP"
                && (int)NotNull(JObject.Parse(shared.Text)["someoneElse"]) == 3,
            "Resetting the prefix removes only its key"
        );
    }

    static void AFailedWriteKeepsTheSettingsFile()
    {
        const string before = "{\"someoneElse\":3}";
        var name = ModSettings.FileName;
        foreach (
            var (problem, files) in new[]
            {
                ("the write stops midway", new FaultyFiles { FailWrite = name }),
                ("the file stays in use", new FaultyFiles { FailReplace = name }),
                ("the file is read-only", new FaultyFiles { FailReplace = name, RefuseReplace = true }),
            }
        )
        {
            var folder = Directory.CreateTempSubdirectory("scene-patcher-settings-").FullName;
            try
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, before);
                var session = new SettingsSession();
                DebugOption Load() =>
                    new(new ModSettings(new DiskSettings(path, files, _ => { }), session), available: true);
                var option = Load();
                RecordingLog.Capture(false, () => option.Set(true));
                Assert(
                    option.On
                        && option.SaveFailed
                        && File.ReadAllText(path) == before
                        && Directory.GetFiles(folder).Length == 1,
                    "The old file stays when " + problem
                );
                files.FailWrite = files.FailReplace = null;
                option.Set(true);
                Assert(
                    !option.SaveFailed
                        && StoredOn(File.ReadAllText(path))
                        && (int)NotNull(JObject.Parse(File.ReadAllText(path))["someoneElse"]) == 3
                        && Directory.GetFiles(folder).Length == 1
                        && Load().On,
                    "A later save works after " + problem
                );
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }

    static void TheDebugOptionDrivesDebugMode()
    {
        var option = new DebugOption(new ModSettings(new SettingsFile(), new SettingsSession()), available: true);
        option.Set(true);
        Assert(PatcherLog.DebugEnabled, "Switching on enables debug mode");
        option.Set(false);
        Assert(!PatcherLog.DebugEnabled, "Switching off disables debug mode");
        var stored = new SettingsFile { Text = "{\"debugLogging\":true}" };
        var unavailable = new DebugOption(new ModSettings(stored, new SettingsSession()), available: false);
        unavailable.Set(true);
        Assert(
            !unavailable.Available && !unavailable.On && !PatcherLog.DebugEnabled && stored.Writes == 0,
            "Unavailable hook forces player mode"
        );
    }

    static void UnsavedValuesLastForTheGameSession()
    {
        foreach (var setting in Settings())
        foreach (
            var (problem, file) in new (string, SettingsFile)[]
            {
                ("unreadable file", new SettingsFile { Text = "{\"someoneElse\":3}", FailRead = true }),
                ("invalid JSON", new SettingsFile { Text = "{broken" }),
                ("read-only file", new SettingsFile { Text = "{\"someoneElse\":3}", FailWrite = true }),
            }
        )
        {
            var name = setting.Name + ", " + problem;
            var session = new SettingsSession();
            setting.LoadIn(file, session);
            RecordingLog.Capture(false, () => setting.Set(true));
            Assert(
                setting.IsSet() && setting.SaveFailed(),
                name + ": the unsaved value applies and the save failure is known"
            );
            for (var reload = 1; reload <= 3; reload++)
            {
                IdPrefix.Remove();
                setting.LoadIn(file, session);
                Assert(
                    setting.IsSet() && setting.SaveFailed(),
                    name + ": the unsaved value and its save failure survive mod reload " + reload
                );
            }
            setting.LoadIn(file, new SettingsSession());
            Assert(setting.IsDefault() && !setting.SaveFailed(), name + ": a new game session starts from the file");

            file.FailRead = false;
            file.FailWrite = false;
            file.Text = "{\"someoneElse\":3}";
            setting.LoadIn(file, session);
            setting.Set(false);
            Assert(
                file.Writes == 1 && setting.StoredDefault(NotNull(file.Text)) && !setting.SaveFailed(),
                name + ": a later successful save ends the session-only value"
            );
            file.Text = "{\"someoneElse\":3,\"" + setting.Key + "\":" + setting.SetJson + "}";
            setting.LoadIn(file, session);
            Assert(setting.IsSet() && !setting.SaveFailed(), name + ": after a successful save the file decides again");
        }
    }
}
