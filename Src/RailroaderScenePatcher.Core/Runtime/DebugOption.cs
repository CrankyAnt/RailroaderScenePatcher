// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;

namespace RailroaderScenePatcher.Core.Runtime {
    // Off by default; unavailable when the Preferences hook is incompatible (log stays in player mode).
    public sealed class DebugOption {
        public const string Key = "debugLogging";
        readonly ISettingsStore store;
        public DebugOption(ISettingsStore store, bool available) {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            Available = available;
            string text = null;
            try { text = store.Read(); }
            catch (Exception e) {
                var message = $"The patcher couldn't read {ModSettings.FileName}. Debug logging is off.";
                PatcherLog.Warning(message + " " + PatcherLog.ReportToAuthor, e);
            }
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
            catch (Exception e) {
                var state = on ? "on" : "off";
                var message = $"The patcher couldn't save {ModSettings.FileName}. Debug logging is {state} for this session only.";
                PatcherLog.Error(message + " " + PatcherLog.ReportToAuthor, e);
            }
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
            if (warn) {
                PatcherLog.Warning($"The patcher couldn't read {Key} in {ModSettings.FileName} because the file isn't valid JSON or "
                    + $"this setting isn't true or false. Debug logging is off. {PatcherLog.ReportToAuthor}");
            }
            return false;
        }
        public static string With(string text, bool on) {
            var settings = text == null ? new JObject() : JObject.Parse(text);
            settings[Key] = on;
            return settings.ToString(Formatting.Indented);
        }
    }
}
