// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core {
    // A component in an inspected hierarchy, or an object that refers to it.
    public sealed class HierarchyReference {
        public HierarchyReference(TargetIdentity target, string before = "", string after = "", string field = null, string componentState = null) {
            Target = target; Before = before; After = after; Field = field; ComponentState = componentState;
        }

        public TargetIdentity Target { get; }
        public string Before { get; }
        public string After { get; }
        public string Field { get; }
        // Empty for an ordinary component, null for a reference that keeps its own line.
        public string ComponentState { get; }
        internal JArray Fingerprint => new JArray(Target.Text, Before, After, Field, ComponentState);

        string RelativeTo(TargetIdentity root) {
            if (Target.Scene != root.Scene) return null;
            if (Target.Path == root.Path) return "";
            var prefix = root.Path + "/";
            return Target.Path.StartsWith(prefix, StringComparison.Ordinal) ? Target.Path.Substring(prefix.Length) : null;
        }

        string Render(ReferenceStatus status, string relative = null) => Before
            + (relative == null ? ReferenceReadout.Target(Target, status, Field) : ReferenceReadout.RelativeTarget(relative, Target.Component, status, Field))
            + After;

        public static IEnumerable<string> Describe(IReadOnlyList<HierarchyReference> references, TargetIdentity root, bool shortForm, bool stale) {
            var status = ReferenceReadout.Current(ReferenceStatus.Observed, stale);
            var grouped = new List<KeyValuePair<string, HierarchyReference>>();
            foreach (var reference in references) {
                var relative = shortForm ? reference.RelativeTo(root) : null;
                if (relative != null && reference.ComponentState != null) grouped.Add(new KeyValuePair<string, HierarchyReference>(relative, reference));
                else yield return reference.Render(status, relative);
            }
            foreach (var group in grouped.OrderBy(pair => pair.Key.Length == 0 ? 0 : 1).GroupBy(pair => pair.Key)) {
                var entries = group.Select(pair => {
                    var component = pair.Value.Target.Component;
                    return component.Substring(component.LastIndexOf('.') + 1) + pair.Value.ComponentState;
                });
                yield return ReferenceReadout.HierarchyObject(group.Key, status) + ": " + String.Join(", ", entries);
            }
        }
    }
}
