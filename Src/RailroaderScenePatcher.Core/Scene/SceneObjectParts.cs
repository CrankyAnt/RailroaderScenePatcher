// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The child objects of the listed groups: which of them are parts, and which parts lie outside their group's group range.
    // The window calls a child object a part.
    public static class SceneObjectParts {
        public const string AmbiguousParts = "Child objects with the same name and parent share a path";
        public const string LodLevels = "LOD levels belong to the object with the LOD group";
        public const string AnimatedParts = "Child objects the game moves while running";
        public const string CullerOnlyChildren = "Child objects that only carry a simple culler";
        public const string CrossbuckModels = "A crossbuck's models belong to its entry.";

        // Splits out-of-range parts from a group into separate parts when mapPosition is supplied.
        public static IReadOnlyList<PartVerdict> Parts(
            IEnumerable<SceneObjectVerdict> verdicts,
            Func<IHierarchyNode, IReadOnlyList<double>> mapPosition = null) {
            if (verdicts == null) throw new ArgumentNullException(nameof(verdicts));
            var found = new List<PartVerdict>();
            foreach (var group in verdicts.Where(verdict => verdict.Disposition == GroupDisposition.Group)) {
                var parts = GroupParts(group);
                found.AddRange(mapPosition == null ? parts : SeparateOutOfRange(parts, mapPosition));
            }
            return found;
        }

        public static bool StaysInPlace(IHierarchyNode node) {
            for (var at = node; at != null; at = at.Parent) {
                var own = at.Components;
                if (own.Contains(SceneObjectRules.PadBuilder) || own.Contains("Track.TrackSpan")) return true;
            }
            return false;
        }

        // Hides culler-only wrappers inside a group while preserving top-level SimpleCuller roots (e.g., Sylva Culled).
        public static bool CullerOnlyChild(IHierarchyNode node) {
            if (node == null || SceneObjectRules.Present(node) || node.Children.Count == 0) return false;
            return node.Components.Contains(SceneObjectRules.SimpleCuller);
        }

        // Prepends the top scene object name before the relative part path.
        public static string PartName(string groupPath, string path) {
            var inGroup = groupPath != null && path != null && path.StartsWith(groupPath + "/", StringComparison.Ordinal);
            if (!inGroup) return path?.Substring(path.LastIndexOf('/') + 1);
            var group = groupPath.Substring(groupPath.LastIndexOf('/') + 1);
            var relative = path.Substring(groupPath.Length + 1).Replace("/", " / ");
            return $"{group} / {relative}";
        }

        static List<PartVerdict> GroupParts(SceneObjectVerdict group) {
            var parts = new List<PartVerdict>();
            if (group.Bridge == BridgeKind.Rail && BridgeStructure.Deck(group.Node)) AddDeckPieces(group, parts);
            else Walk(group.Node, group.Path, group.Path, group.Crossbuck ? CrossbuckModels : null, parts);
            return parts;
        }

        // Each piece of a rail bridge deck is a part, and its models are not. Deck pieces that share a name share a path, so
        // no target could single one out: excluded, as in Walk.
        static void AddDeckPieces(SceneObjectVerdict group, List<PartVerdict> parts) {
            var shared = SharedNames(group.Node);
            foreach (var child in group.Node.Children.Where(child => child.Serialized)) {
                var path = $"{group.Path}/{child.Name}";
                if (shared.Contains(child.Name)) {
                    parts.Add(new PartVerdict(child, path, group.Path, PartDisposition.NotListed, AmbiguousParts));
                    Walk(child, path, group.Path, AmbiguousParts, parts);
                    continue;
                }
                parts.Add(new PartVerdict(child, path, group.Path, PartDisposition.Part, null) { FormerBridgeGroup = true });
                Walk(child, path, group.Path, SceneObjectRefusals.BridgeModelRefusal, parts);
            }
        }

        // Listed parts that move with their group but lie outside its group range become separate parts.
        static List<PartVerdict> SeparateOutOfRange(List<PartVerdict> parts, Func<IHierarchyNode, IReadOnlyList<double>> mapPosition) {
            var moving = parts
                .Where(part => part.Disposition != PartDisposition.NotListed && !StaysInPlace(part.Node))
                .Select(part => part.Node)
                .ToArray();
            var members = GroupRange.GroupMembers(moving, mapPosition);
            var separated = new List<PartVerdict>();
            foreach (var part in parts) {
                var kept = part.Disposition == PartDisposition.NotListed || members.Contains(part.Node);
                separated.Add(kept ? part : part.WithoutGroup());
            }
            return separated;
        }

        // Stops recursion on ScopeExclusion/non-serialized/LOD/existing-family; propagates rule on animated/shared-path.
        static void Walk(IHierarchyNode parent, string parentPath, string groupPath, string rule, List<PartVerdict> found) {
            var shared = SharedNames(parent);
            foreach (var child in parent.Children) {
                var path = $"{parentPath}/{child.Name}";
                var step = rule != null ? PartStep.Inherited(rule) : StepOf(child, shared.Contains(child.Name));
                found.Add(new PartVerdict(child, path, groupPath, step.Disposition, step.Reason));
                if (step.Descends) Walk(child, path, groupPath, step.RuleBelow, found);
            }
        }

        static PartStep StepOf(IHierarchyNode child, bool sharedName) {
            var scope = SceneObjectRules.ScopeExclusion(child);
            if (scope != null) return PartStep.Stop(scope);
            if (!child.Serialized) return PartStep.Stop(SceneObjectRules.RuntimeObject);
            // Animated transforms move at runtime and would falsely mark the inventory stale if listed as parts.
            if (child.Animated || AnimatedTransforms.Animates(child.Components)) return PartStep.Inherited(AnimatedParts);
            if (sharedName) return PartStep.Inherited(AmbiguousParts);
            if (child.LodLevel) return PartStep.Stop(LodLevels);
            if (child.HasFamily) return PartStep.ExistingFamily;
            if (CullerOnlyChild(child)) return PartStep.Wrapper(CullerOnlyChildren);
            // Ground masks have no renderer/collider/light but still shape terrain when moved.
            var present = SceneObjectRules.Physical(child) || SceneObjectRules.HoldsGroundMask(child.Components);
            return present ? PartStep.Part : PartStep.Stop(SceneObjectRules.NoPhysicalPresence);
        }

        static HashSet<string> SharedNames(IHierarchyNode parent) {
            var shared = parent.Children
                .GroupBy(child => child.Name, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key);
            return new HashSet<string>(shared, StringComparer.Ordinal);
        }
    }

    // What the part walk decides for one child object, and how it walks on below it.
    internal readonly struct PartStep {
        PartStep(PartDisposition disposition, string reason, bool descends, string ruleBelow) {
            Disposition = disposition;
            Reason = reason;
            Descends = descends;
            RuleBelow = ruleBelow;
        }

        internal static readonly PartStep Part = new PartStep(PartDisposition.Part, null, true, null);
        internal static readonly PartStep ExistingFamily = new PartStep(PartDisposition.ExistingFamily, null, false, null);

        internal PartDisposition Disposition { get; }
        internal string Reason { get; }
        internal bool Descends { get; }
        // The rule every object below inherits, or null when each object below is judged on its own.
        internal string RuleBelow { get; }

        // Not listed, and nothing below is walked.
        internal static PartStep Stop(string reason) => new PartStep(PartDisposition.NotListed, reason, false, null);

        // Not listed, and every object below inherits the reason.
        internal static PartStep Inherited(string reason) => new PartStep(PartDisposition.NotListed, reason, true, reason);

        // Not listed, and the objects below are judged on their own.
        internal static PartStep Wrapper(string reason) => new PartStep(PartDisposition.NotListed, reason, true, null);
    }
}
