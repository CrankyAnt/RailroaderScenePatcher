// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // The ID prefix starts every generated marker ID. Replacing it in a generated ID teaches Scene Patcher the modder's own
    // prefix, which the mod's settings file keeps beside the other settings.
    public static class IdPrefix {
        public const string Default = "SP", Key = "idPrefix";
        public const char Separator = '_';
        static ISettingsStore store;
        public static string Current { get; private set; } = Default;

        public static void Install(ISettingsStore settings) {
            store = settings;
            Current = Default;
            string text = null;
            try { text = settings?.Read(); }
            catch (Exception e) {
                PatcherLog.Warning($"The patcher couldn't read {ModSettings.FileName}; generated IDs start with {Default}{Separator}. "
                    + PatcherLog.ReportToAuthor, e);
            }
            if (text != null) Current = Read(text, true);
        }
        public static void Remove() { store = null; Current = Default; }

        // The part before the first underscore; null when the ID has no underscore.
        public static string Of(string id) {
            var at = id?.IndexOf(Separator) ?? -1;
            return at < 0 ? null : id.Substring(0, at);
        }
        // ASCII letters and digits only, like the base-game map's own marker IDs.
        public static bool IsValid(string prefix) =>
            !String.IsNullOrEmpty(prefix) && prefix.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'));
        const string Allowed = "only unaccented letters (A-Z and a-z) and digits (0-9)";
        // A generated ID is a valid prefix, the separator and the base-game style code that ReplacementMarkerIds.Generate draws.
        public static bool IsGenerated(string id) {
            var prefix = Of(id);
            if (!IsValid(prefix)) return false;
            var code = id.Substring(prefix.Length + 1);
            return code.Length == ReplacementMarkerIds.GeneratedCodeLetter.Length + ReplacementMarkerIds.GeneratedDraws
                && code.StartsWith(ReplacementMarkerIds.GeneratedCodeLetter, StringComparison.Ordinal)
                && code.Substring(ReplacementMarkerIds.GeneratedCodeLetter.Length)
                    .All(c => ReplacementMarkerIds.GeneratedCharacters.IndexOf(c) >= 0);
        }

        // Returns the prefix to remember when committed replaces the prefix of the generated ID it came from. A changed code
        // alone, an ID without an underscore, or a source that is not a generated ID teach nothing. A replaced prefix with other
        // characters than unaccented letters and digits is not remembered, and problem says why.
        public static string Recognize(string generated, string committed, out string problem) {
            problem = null;
            if (!IsGenerated(generated) || committed == null || committed == generated) return null;
            var prefix = Of(committed);
            if (prefix == null || prefix == Of(generated)) return null;
            if (IsValid(prefix)) return prefix;
            problem = "Scene Patcher couldn't save " + (prefix.Length == 0 ? "the empty ID prefix" : "the ID prefix " + prefix)
                + " because an ID prefix can contain " + Allowed + ". " + LaterIds;
            return null;
        }

        static string LaterIds => "Scene Patcher will generate IDs starting with " + Current + Separator + ".";

        // Returns the window notice for an applied marker ID edit, or null when it taught nothing.
        internal static string Learn(string generated, string committed) {
            var prefix = Recognize(generated, committed, out var problem);
            return prefix == null ? problem : Remember(prefix);
        }

        // Applies the prefix for this session even when the settings file can't be saved.
        public static string Remember(string prefix) {
            if (!IsValid(prefix)) throw new ArgumentException("An ID prefix can contain " + Allowed, nameof(prefix));
            Current = prefix;
            if (store == null) return LaterIds;
            try { store.Write(With(store.Read(), prefix)); }
            catch (Exception e) {
                PatcherLog.Error($"The patcher couldn't save the ID prefix in {ModSettings.FileName}; generated IDs start with "
                    + $"{prefix}{Separator} for this session only. {PatcherLog.ReportToAuthor}", e);
                return $"Scene Patcher couldn't save the ID prefix, so generated IDs start with {prefix}{Separator} "
                    + "only until you close the game.";
            }
            return LaterIds;
        }

        public static string Read(string text) => Read(text, false);
        static string Read(string text, bool warn) {
            if (String.IsNullOrWhiteSpace(text)) return Default;
            try {
                var value = JObject.Parse(text)[Key];
                if (value == null) return Default;
                if (value.Type == JTokenType.String && IsValid((string)value)) return (string)value;
            } catch (JsonException) { }
            if (warn) {
                PatcherLog.Warning($"The patcher couldn't read {Key} in {ModSettings.FileName} because the file isn't valid JSON "
                    + $"or the value isn't unaccented letters and digits; generated IDs start with {Default}{Separator}. "
                    + PatcherLog.ReportToAuthor);
            }
            return Default;
        }
        // The default prefix is the absence of the key; every other setting stays as it is.
        public static string With(string text, string prefix) {
            var settings = text == null ? new JObject() : JObject.Parse(text);
            if (prefix == Default) settings.Remove(Key); else settings[Key] = prefix;
            return settings.ToString(Formatting.Indented);
        }
    }
}
