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
        internal const string GeneratedPad = "Generated pad mesh and culling sphere, rebuilt by native generation from the marker location";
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
