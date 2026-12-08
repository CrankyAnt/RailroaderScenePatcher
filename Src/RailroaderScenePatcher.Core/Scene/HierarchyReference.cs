// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // A reference from an object to another object in the scene hierarchy, shown as one readout line.
    public sealed class HierarchyReference {
        public HierarchyReference(
            TargetIdentity target, string before = "", string after = "", string field = null, string componentState = null) {
            Target = target;
            Before = before;
            After = after;
            Field = field;
            ComponentState = componentState;
        }

        public TargetIdentity Target { get; }
        public string Before { get; }
        public string After { get; }
        public string Field { get; }
        // Empty for an ordinary component; null for a reference that keeps its own line.
        public string ComponentState { get; }

        internal JArray Fingerprint => new JArray(Target.Text, Before, After, Field, ComponentState);

        internal bool SameFingerprint(HierarchyReference other) =>
            other != null
            && TargetIdentity.SameText(Target, other.Target)
            && Before == other.Before
            && After == other.After
            && Field == other.Field
            && ComponentState == other.ComponentState;

        // In the short form, references below root that carry a component state share one line per object.
        public static IEnumerable<string> Describe(
            IReadOnlyList<HierarchyReference> references, TargetIdentity root, bool shortForm, bool stale) {
            var status = ReferenceReadout.Current(ReferenceStatus.Observed, stale);
            var grouped = new List<(string Relative, HierarchyReference Reference)>();
            foreach (var reference in references) {
                var relative = shortForm ? reference.RelativeTo(root) : null;
                if (relative != null && reference.ComponentState != null) grouped.Add((relative, reference));
                else yield return reference.Render(status, relative);
            }
            var byObject = grouped
                .OrderBy(pair => pair.Relative.Length == 0 ? 0 : 1)
                .GroupBy(pair => pair.Relative);
            foreach (var group in byObject) {
                var states = group.Select(pair => pair.Reference.ComponentLine());
                yield return $"{ReferenceReadout.HierarchyObject(group.Key, status)}: {String.Join(", ", states)}";
            }
        }

        string RelativeTo(TargetIdentity root) {
            if (Target.Scene != root.Scene) return null;
            if (Target.Path == root.Path) return "";
            var prefix = root.Path + "/";
            return Target.Path.StartsWith(prefix, StringComparison.Ordinal) ? Target.Path.Substring(prefix.Length) : null;
        }

        string Render(ReferenceStatus status, string relative) {
            var shownTarget = relative == null
                ? ReferenceReadout.Target(Target, status, Field)
                : ReferenceReadout.RelativeTarget(relative, Target.Component, status, Field);
            return Before + shownTarget + After;
        }

        // The component's short type name followed by its state.
        string ComponentLine() {
            var component = Target.Component;
            return component.Substring(component.LastIndexOf('.') + 1) + ComponentState;
        }
    }
}
