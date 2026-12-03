// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Tracks external edits to loaded scene patch files using semantic Saved equality; own Saves update baseline.
    internal sealed class SuppliedDefinitions {
        Dictionary<string, KeyValuePair<string, string>> baseline;
        internal bool Stale { get; private set; } = true;
        internal bool ShownOutdated { get; private set; }
        internal void Reset() { baseline = null; Stale = true; ShownOutdated = false; }
        internal void Read(IEnumerable<LoadedMod> scenePatchFiles) { baseline = Copy(scenePatchFiles); Stale = false; ShownOutdated = false; }
        internal void Shown() { ShownOutdated = false; }
        internal void Edited() { if (baseline != null) ShownOutdated = true; }
        internal void Compare(IEnumerable<LoadedMod> scenePatchFiles) {
            if (baseline == null) { Stale = true; return; }
            var current = Copy(scenePatchFiles);
            if (current.Count != baseline.Count) { Stale = true; return; }
            foreach (var mod in current) {
                if (!baseline.TryGetValue(mod.Key, out var known) || known.Value != mod.Value.Value || !ScenePatchFile.SameContent(known.Key, mod.Value.Key)) { Stale = true; return; }
                // Cache equivalent text form to avoid re-parsing on subsequent comparisons.
                if (!ReferenceEquals(known.Key, mod.Value.Key)) baseline[mod.Key] = mod.Value;
            }
        }
        internal void Unreadable() { Stale = true; }
        // Keep stale state after own Save since other external changes may remain.
        internal void Written(string mod, string text) {
            if (baseline == null || String.IsNullOrEmpty(mod)) return;
            if (text == null) baseline.Remove(mod);
            else baseline[mod] = new KeyValuePair<string, string>(text, null);
            Edited();
        }
        internal string SessionDetails(SceneInventory inventory, PatchEditingSession editing) {
            if (baseline == null) return "";
            var lines = new List<string>();
            var editedMod = editing != null && editing.Blocked == null ? editing.ModId : null;
            if (!String.IsNullOrEmpty(editedMod)) AddLines(lines, inventory, editedMod, editing.ScenePatchFileText, null);
            foreach (var mod in baseline)
                if (mod.Key != editedMod) AddLines(lines, inventory, mod.Key, mod.Value.Key, mod.Value.Value);
            return String.Join("\n", lines);
        }
        static void AddLines(List<string> lines, SceneInventory inventory, string mod, string json, string error) {
            if (error != null) { lines.Add(mod + ": " + error); return; }
            foreach (var item in inventory.InspectScenePatchFile(json)) {
                string summary = mod + "/" + (item.Id ?? "scene patch file") + ": matches " + item.MatchCount + (item.MatchCount == 1 ? " object" : " objects");
                string dependencies = item.Dependencies.Count == 0 ? null : "dependsOn=" + String.Join(", ", item.Dependencies);
                lines.Add(String.Join("; ", new[] { summary, dependencies }.Concat(item.Problems).Where(f => !String.IsNullOrEmpty(f))));
            }
        }
        static Dictionary<string, KeyValuePair<string, string>> Copy(IEnumerable<LoadedMod> scenePatchFiles) {
            var copy = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);
            foreach (var mod in scenePatchFiles) copy[mod.Source.Identifier] = new KeyValuePair<string, string>(mod.Json, mod.Error);
            return copy;
        }
    }
}
