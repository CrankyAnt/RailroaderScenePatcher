// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    internal sealed class HierarchyComponent {
        internal HierarchyComponent(string label, bool? enabled, bool generated, IEnumerable<string> incoming = null) {
            Label = label; Enabled = enabled; Generated = generated; Incoming = incoming ?? new string[0];
        }
        internal string Label { get; }
        internal bool? Enabled { get; }
        internal bool Generated { get; }
        internal IEnumerable<string> Incoming { get; }
    }
    // Crossing pad generated meshes rebuild/cull at runtime, so one summary line replaces per-component output in the fingerprint.
    internal static class HierarchyDependencies {
        // Pad mesh builders destroy all container children on rebuild, so even scene-saved children there are runtime output.
        internal static bool IsOutput(bool createdAtRuntime, bool belowOutputContainer) => createdAtRuntime || belowOutputContainer;
        // Excludes the container itself; includes descendants of crossing pad mesh containers at or below the inspected object.
        internal static bool BelowContainer<T>(T node, IEnumerable<T> containers, Func<T, T> parent) where T : class {
            var held = (containers ?? Enumerable.Empty<T>()).Where(c => c != null).ToArray();
            if (node == null || held.Length == 0 || held.Contains(node)) return false;
            for (var up = parent(node); up != null; up = parent(up)) if (held.Contains(up)) return true;
            return false;
        }
        // Added at runtime the first time crossing equipment animates near the camera; excluded from observation fingerprints.
        internal static bool IsRuntimeComponent(string typeName) => typeName == "Helpers.Animation.PlayableGraphAnimatorAdapter";
        internal static T[] AuthoredComponents<T>(IEnumerable<T> components, Func<T, string> typeName) =>
            components.Where(component => !IsRuntimeComponent(typeName(component))).ToArray();
        internal const string GeneratedPad = "Generated pad mesh and culling sphere, rebuilt by native generation from the marker location";
        // Groups in-hierarchy component lines by relative object path, keeping external/reference lines first in order.
        internal static IReadOnlyList<string> ShortForm(string scene, string path, IEnumerable<string> lines) {
            var all = (lines ?? Enumerable.Empty<string>()).ToArray();
            if (String.IsNullOrEmpty(scene) || String.IsNullOrEmpty(path)) return all;
            var root = scene + "/" + path;
            var kept = new List<string>();
            var objects = new List<string>();
            var components = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var line in all) {
                var label = FindComponentLabel(line, root);
                if (label == null) { kept.Add(line); continue; }
                var found = label.Value;
                var before = line.Substring(0, found.Start); var after = line.Substring(found.End);
                var entry = ComponentEntry(before, after, ShortType(found.Type));
                if (entry == null) { kept.Add(before + (found.RelativePath.Length == 0 ? "this object" : found.RelativePath) + " [" + found.Type + "]" + after); continue; }
                if (!components.TryGetValue(found.RelativePath, out var list)) { components[found.RelativePath] = list = new List<string>(); objects.Add(found.RelativePath); }
                list.Add(entry);
            }
            var ordered = objects.Where(o => o.Length == 0).Concat(objects.Where(o => o.Length != 0));
            return kept.Concat(ordered.Select(o => (o.Length == 0 ? "This object" : o) + ": " + String.Join(", ", components[o]))).ToArray();
        }
        struct ComponentLabel {
            internal int Start, End;
            internal string RelativePath, Type;
        }
        // Boundary check ensures sibling prefixes like "Crossing (1)" do not match "Crossing".
        static ComponentLabel? FindComponentLabel(string line, string root) {
            if (line == null) return null;
            for (var at = line.IndexOf(root, StringComparison.Ordinal); at >= 0; at = line.IndexOf(root, at + 1, StringComparison.Ordinal)) {
                var rest = at + root.Length;
                if (rest >= line.Length || (line[rest] != ' ' && line[rest] != '/')) continue;
                var open = line.IndexOf(" [", rest, StringComparison.Ordinal);
                var close = open < 0 ? -1 : line.IndexOf(']', open);
                if (close < 0) continue;
                var relative = line.Substring(rest, open - rest);
                if (relative.Length != 0 && relative[0] != '/') continue;
                return new ComponentLabel { Start = at, End = close + 1, RelativePath = relative.TrimStart('/'), Type = line.Substring(open + 2, close - open - 2) };
            }
            return null;
        }
        static string ShortType(string type) { var dot = type.LastIndexOf('.'); return dot < 0 ? type : type.Substring(dot + 1); }
        // Formats component/runtime lines for short display; returns null for reference lines that keep their own line.
        static string ComponentEntry(string before, string after, string type) {
            var state = after == "; enabled=True" || after == " enabled=True" ? " enabled" : after == "; enabled=False" || after == " enabled=False" ? " disabled" : null;
            if (before == "Component " && (after.Length == 0 || (state != null && after[0] == ';'))) return type + (state ?? "");
            if (before.Length == 0 && state != null && after[0] == ' ') return type + state;
            if (after.Length != 0) return null;
            if (before == "Runtime object ") return type + " (runtime object)";
            if (before == "Runtime component ") return type + " (runtime component)";
            if (before == "Generated pad object ") return type + " (generated pad object)";
            return null;
        }
        internal static IEnumerable<string> Describe(bool crossingPad, IEnumerable<HierarchyComponent> components) {
            if (crossingPad) yield return GeneratedPad;
            foreach (var component in components) {
                if (crossingPad && component.Generated) continue;
                yield return "Component " + component.Label + (component.Enabled.HasValue ? "; enabled=" + (component.Enabled.Value ? "True" : "False") : "");
                foreach (var reference in component.Incoming) yield return reference;
            }
        }
    }
}
