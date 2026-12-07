// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Tells which group a part belongs to and whether it stands separate from it, from the classification and the
    // membership a patch records.
    internal static class GroupMembership {
        // Record the map membership of the unpatched state separately from patch overrides so removing a patch restores it.
        sealed class Membership {
            internal Membership(bool separate) { Separate = separate; }
            internal readonly bool Separate;
        }

        static readonly ConditionalWeakTable<GameObject, Membership> membershipOverrides =
            new ConditionalWeakTable<GameObject, Membership>();

        internal static GameObject RootOf(GameObject part) {
            if (part == null) return null;
            SceneVerdicts.Verdicts();
            return SceneVerdicts.Classified.MembershipRoots.TryGetValue(part, out var root) ? root : null;
        }

        internal static IEnumerable<GameObject> RangeParts(GameObject root) => SceneVerdicts.Classified.RangeParts[root];

        internal static bool? Recorded(GameObject part) =>
            part != null && membershipOverrides.TryGetValue(part, out var recorded) ? recorded.Separate : (bool?)null;

        internal static void Record(GameObject part, bool? separate) {
            membershipOverrides.Remove(part);
            if (separate.HasValue) membershipOverrides.Add(part, new Membership(separate.Value));
        }

        static bool? SeparateBranch(GameObject go) {
            var verdict = SceneVerdicts.PartVerdictOf(go);
            var recorded = Recorded(go);
            if (recorded.HasValue) return recorded;
            if (ListedPart(verdict)) return verdict.Separate;
            return CrossingSeparate(go);
        }

        // Fast variant for callers that have already ensured Verdicts() on this frame.
        internal static bool? OwnSeparateBranchNoRefresh(GameObject go) {
            if (go == null) return null;
            var recorded = Recorded(go);
            if (recorded.HasValue) return recorded;
            var listed = SceneVerdicts.Classified.Parts.TryGetValue(go, out var verdict) && ListedPart(verdict);
            if (listed) return verdict.Separate;
            return CrossingSeparate(go);
        }

        static bool ListedPart(PartVerdict verdict) => verdict != null && verdict.Disposition != PartDisposition.NotListed;

        static bool? CrossingSeparate(GameObject go) =>
            SceneVerdicts.Classified.CrossingMembership.TryGetValue(go, out var member) ? !member : (bool?)null;

        internal static bool IsSeparate(GameObject go) {
            if (go == null) return false;
            var recorded = Recorded(go);
            if (recorded.HasValue) return recorded.Value;
            return SceneVerdicts.PartVerdictOf(go)?.Separate == true || CrossingSeparate(go) == true;
        }

        internal static bool SeparateFrom(Transform root, Transform part) => GroupChecks.SeparateFromGroup(Chain(root, part));

        static IEnumerable<bool?> Chain(Transform root, Transform part) {
            for (var t = part; t != null && t != root; t = t.parent) yield return SeparateBranch(t.gameObject);
        }
    }
}
