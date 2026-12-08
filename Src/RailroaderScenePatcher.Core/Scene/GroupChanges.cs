// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // The modifications a row shows from its group: a dissolved group has no row, so its modifications show on the one
    // part left of it, and a listed group's change shows on the parts it moves.
    internal static class GroupChanges {
        // The targets whose modifications the row shows: its own, and its dissolved group's.
        internal static IReadOnlyList<TargetIdentity> ChangeTargets(IReadOnlyList<SceneObservation> entries, SceneObservation entry) {
            if (entry == null) return Array.Empty<TargetIdentity>();
            var group = ObjectGroups.DissolvedGroupOf(entries, entry);
            return group == null ? new[] { entry.Identity } : new[] { entry.Identity, group.Identity };
        }

        internal static bool IsChanged(PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry) {
            if (session == null || entry == null) return false;
            if (session.IsChanged(entry.Identity)) return true;
            return ObjectGroups.DissolvedGroupOf(entries, entry) is SceneObservation group && session.IsChanged(group.Identity);
        }

        internal static NotAppliedModification NotApplied(
            PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry) {
            if (session == null || entry == null) return null;
            var own = session.NotAppliedEntries.For(entry.Identity);
            if (own != null) return own;
            var group = ObjectGroups.DissolvedGroupOf(entries, entry);
            return group == null ? null : session.NotAppliedEntries.For(group.Identity);
        }

        // groupCenter: the entry's Placement tab shows its group center, so its own position line names the pivot.
        // A group's change on its part always names the pivot.
        internal static IReadOnlyList<string> ChangeLines(
            PatchEditingSession session, IReadOnlyList<SceneObservation> entries, SceneObservation entry, bool groupCenter = false) {
            if (session == null || entry == null) return Array.Empty<string>();
            var lines = session.Readout.Lines(entry.Identity)
                .Select(line => groupCenter ? CommandBand.NamedPivot(line) : line)
                .ToList();
            var group = ObjectGroups.DissolvedGroupOf(entries, entry) ?? ListedGroupOf(entries, entry);
            if (group == null) return lines;
            var name = HierarchyPaths.Last(group.Identity.Path);
            var groupLines = session.Readout.Lines(group.Identity)
                .Select(line => $"By the modification of the group {name}: {CommandBand.NamedPivot(line)}");
            lines.AddRange(groupLines);
            return lines;
        }

        internal static string RemovalResult(bool own, bool group, TargetIdentity dissolvedGroup) {
            var groupText = $"the modification of the group {HierarchyPaths.Last(dissolvedGroup.Path)}";
            if (own && group) return $"Removal completed: this object's modification and {groupText}.";
            return group ? $"Removal completed: {groupText}." : null;
        }

        // The listed group a part moves with. A separate part keeps its own map position, so its group's change doesn't move it.
        static SceneObservation ListedGroupOf(IReadOnlyList<SceneObservation> entries, SceneObservation part) {
            if (entries == null || part == null || part.SeparatePart) return null;
            var path = ObjectGroups.GroupPathOf(entries, part);
            if (path == null) return null;
            var found = entries
                .Where(e => e != null && e.GroupPath == null && !e.SeparatePart && SceneObjectRules.InFamilies(e.Family))
                .Where(e => e.Identity.Scene == part.Identity.Scene && e.Identity.Path == path)
                .Take(2)
                .ToArray();
            return found.Length == 1 ? found[0] : null;
        }
    }
}
