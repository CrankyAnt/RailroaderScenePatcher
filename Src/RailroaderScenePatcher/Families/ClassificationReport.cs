// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Explains the classification of each scene object and part: the debug summary and the checks of a load attempt.
    internal static class ClassificationReport {
        const string DissolvedGroupReport =
            "The outliner gives this group's parts their own rows because the group has one part in range and no geometry of its own";
        const string DissolvedPartReport =
            "This part has its own outliner row because its group has one part in range and no geometry of its own. "
            + "It still moves with the object above it";
        const string NoGroupReport = "No group row in the outliner. The patcher offers no group edits for this object";
        const string DissolvedFamilyPrefix =
            "This object is listed under its own family because its group has one part in range and no geometry of its own. "
            + "It still moves with the object above it. Object family: ";
        const string PartFamilyPrefix =
            "Moves with its group. Listed for inspection and supported edits through its own object family instead of as a part. "
            + "Gets its own outliner row, except for native track spans, which have no row. Object family: ";
        const string GroupFamilyPrefix =
            "Listed for inspection and supported edits through its existing object family instead of as a group. "
            + "Gets its own outliner row, except for native track spans, which have no row. Object family: ";

        // One line per scene object and part, keyed by scene and path. dissolved(scene, path) names the groups the
        // outliner dissolves, so the summary agrees with the outliner.
        internal static IEnumerable<KeyValuePair<string, string>> Lines(Func<string, string, bool> dissolved) {
            var groups = SceneVerdicts.Verdicts()
                .Where(p => p.Key != null)
                .Select(p => Line(p.Key, p.Value.Path, GroupText(p.Key, p.Value, dissolved)));
            var parts = SceneVerdicts.PartVerdicts()
                .Where(p => p.Key != null)
                .Select(p => Line(p.Key, p.Value.Path, PartText(p.Key, p.Value, dissolved)));
            return groups.Concat(parts);
        }

        // Why each scene object or part that the outliner doesn't list is left out, or null for a listed one.
        internal static IEnumerable<string> Checks() {
            var groups = SceneVerdicts.Verdicts().Values.Select(GroupCheck);
            var parts = SceneVerdicts.PartVerdicts()
                .Where(p => p.Key != null)
                .Select(p => PartCheck(p.Value));
            return groups.Concat(parts).ToArray();
        }

        static KeyValuePair<string, string> Line(GameObject go, string path, string text) =>
            new KeyValuePair<string, string>($"{go.scene.name}/{path}", text);

        static string GroupText(GameObject go, SceneObjectVerdict verdict, Func<string, string, bool> dissolved) =>
            GroupListing(go, verdict, dissolved) + Reason(verdict.Reason) + CategoryText(verdict);

        static string GroupListing(GameObject go, SceneObjectVerdict verdict, Func<string, string, bool> dissolved) {
            switch (verdict.Disposition) {
                case GroupDisposition.Group:
                    return dissolved(go.scene.name, verdict.Path) ? DissolvedGroupReport : "Listed as a group";
                case GroupDisposition.InspectionOnly:
                    return "Listed for inspection only";
                case GroupDisposition.ExistingFamily:
                    return ExistingFamilyReport(go, GroupFamilyPrefix);
                default:
                    return NoGroupReport;
            }
        }

        static string CategoryText(SceneObjectVerdict verdict) {
            if (verdict.Category == null) return "";
            var kind = verdict.Kind == null ? "" : $" / {verdict.Kind}";
            return $". Category: {verdict.Category}{kind}";
        }

        static string PartText(GameObject go, PartVerdict part, Func<string, string, bool> dissolved) =>
            PartListing(go, part, dissolved) + Reason(part.Reason);

        static string PartListing(GameObject go, PartVerdict part, Func<string, string, bool> dissolved) {
            if (part.Disposition == PartDisposition.NotListed) return "Not listed as a part";
            if (DissolvedRoot(go, dissolved)) {
                var ownFamily = part.Disposition == PartDisposition.ExistingFamily;
                return ownFamily ? ExistingFamilyReport(go, DissolvedFamilyPrefix) : DissolvedPartReport;
            }
            return part.Disposition == PartDisposition.Part ? "Listed as a part" : ExistingFamilyReport(go, PartFamilyPrefix);
        }

        static bool DissolvedRoot(GameObject part, Func<string, string, bool> dissolved) =>
            GroupMembership.RootOf(part) is GameObject root && dissolved(root.scene.name, SceneHierarchy.PathOf(root.transform));

        static string ExistingFamilyReport(GameObject go, string prefix) {
            var families = go.GetComponents<Component>()
                .Where(c => c != null && !(c is Transform))
                .Select(NativeSceneObjects.FamilyOf)
                .Where(f => f != null)
                .Distinct()
                .OrderBy(f => f, StringComparer.Ordinal);
            return prefix + String.Join(", ", families);
        }

        static string Reason(string reason) => reason == null ? "" : $". Reason: {reason.TrimEnd('.')}";

        static string GroupCheck(SceneObjectVerdict verdict) {
            var listed = verdict.Disposition == GroupDisposition.Group
                || verdict.Disposition == GroupDisposition.InspectionOnly
                || verdict.Disposition == GroupDisposition.ExistingFamily;
            return listed ? null : verdict.Reason ?? verdict.Disposition.ToString();
        }

        static string PartCheck(PartVerdict part) =>
            part.Disposition == PartDisposition.NotListed ? part.Reason ?? part.Disposition.ToString() : null;
    }
}
