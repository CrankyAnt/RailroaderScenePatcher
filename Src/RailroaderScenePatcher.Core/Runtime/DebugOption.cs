// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;

namespace RailroaderScenePatcher.Core.Runtime {
    // Read returns null while the settings file does not exist.
    public interface ISettingsStore {
        string Read();
        void Write(string text);
    }

    // Off by default; unavailable when the Preferences hook is incompatible (log stays in player mode).
    public sealed class DebugOption {
        public const string FileName = "settings.json";
        public const string Key = "debugLogging";
        readonly ISettingsStore store;
        public DebugOption(ISettingsStore store, bool available) {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            Available = available;
            string text = null;
            try { text = store.Read(); }
            catch (Exception e) { PatcherLog.Warning("The patcher couldn't read " + FileName + "; debug logging is off. " + PatcherLog.ReportToAuthor, e); }
            stored = text != null && Read(text, true);
            Apply();
        }
        public bool Available { get; }
        bool stored;
        public bool On => Available && stored;
        public void Set(bool on) {
            if (!Available) return;
            stored = on;
            Apply();
            // Stays active for this session even when writing settings fails.
            try { store.Write(With(store.Read(), on)); }
            catch (Exception e) { PatcherLog.Error("The patcher couldn't save " + FileName + "; debug logging is " + (on ? "on" : "off") + " for this session only. " + PatcherLog.ReportToAuthor, e); }
        }
        void Apply() { PatcherLog.DebugEnabled = On; }
        public static bool Read(string text) => Read(text, false);
        static bool Read(string text, bool warn) {
            if (String.IsNullOrWhiteSpace(text)) return false;
            try {
                var value = JObject.Parse(text)[Key];
                if (value == null) return false;
                if (value.Type == JTokenType.Boolean) return (bool)value;
            } catch (JsonException) { }
            if (warn) PatcherLog.Warning("The patcher couldn't read " + Key + " in " + FileName + " because the file isn't valid JSON or the value isn't true or false; debug logging is off. " + PatcherLog.ReportToAuthor);
            return false;
        }
        public static string With(string text, bool on) {
            var settings = text == null ? new JObject() : JObject.Parse(text);
            settings[Key] = on;
            return settings.ToString(Formatting.Indented);
        }
    }
}
