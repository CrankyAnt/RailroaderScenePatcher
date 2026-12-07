// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // The groups of the inventory snapshot as the outliner shows them, for every view that must agree with it. The
    // groups are built on the first query for a snapshot and kept until the next snapshot or a reset.
    internal static class ObjectGroups {
        static IReadOnlyList<SceneObservation> builtFrom;
        static SignGroups latest = new SignGroups();

        // The groups built last. The outliner build computes the groups before it names the rows, so they belong to the
        // rows it names.
        internal static SignGroups Latest => latest;

        internal static void Reset() {
            builtFrom = null;
            latest = new SignGroups();
        }

        internal static SignGroups For(IReadOnlyList<SceneObservation> entries) {
            if (ReferenceEquals(builtFrom, entries)) return latest;
            var groups = SignGroups.From(entries);
            builtFrom = entries;
            latest = groups;
            return groups;
        }

        // The group the outliner lists the row in; see SignGroups.GroupPathOf.
        internal static string GroupPathOf(IReadOnlyList<SceneObservation> entries, SceneObservation row) =>
            entries == null || row == null ? row?.GroupPath : For(entries).GroupPathOf(row);

        // The game's group for edit rules (bridge kind, use, terrain), whatever the outliner shows.
        internal static string GameGroupPathOf(IReadOnlyList<SceneObservation> entries, SceneObservation row) =>
            entries == null || row == null ? row?.GroupPath : For(entries).GameGroupPathOf(row);

        // A separate part shows its group only when it was split from a listed group that still stands;
        // crossing equipment splits from a holder or controller, which is no group.
        internal static bool ShowsSeparateGroup(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            if (entries == null || row?.SeparateFrom == null) return false;
            var groups = For(entries);
            var at = ScenePath.Of(row, row.SeparateFrom);
            return groups.Tops.ContainsKey(at) && !groups.DissolvedAt.ContainsKey(at);
        }

        // A separate part split from a dissolved group is an object of its own; it has no group to show or select.
        internal static bool SplitFromDissolved(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            if (entries == null || row?.SeparateFrom == null) return false;
            return For(entries).DissolvedAt.ContainsKey(ScenePath.Of(row, row.SeparateFrom));
        }

        // A part of a dissolved group, or a part split from one, is an object of its own and reads like one everywhere.
        internal static bool StandsAlone(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            if (row == null) return false;
            return row.SeparatePart ? SplitFromDissolved(entries, row) : DissolvedGroupOf(entries, row) != null;
        }

        // The paths of dissolved groups, for diagnostics that must agree with the outliner.
        internal static bool IsDissolvedPath(IReadOnlyList<SceneObservation> entries, string scene, string path) {
            if (entries == null || scene == null || path == null) return false;
            return For(entries).DissolvedAt.ContainsKey(new ScenePath(scene, path));
        }

        // Dissolved groups are offered nowhere, neither in the outliner nor in the world.
        internal static bool IsDissolved(IReadOnlyList<SceneObservation> entries, SceneObservation row) =>
            entries != null && row != null && For(entries).Dissolved.Contains(row);

        // The dissolved group whose part this row is; its modifications show on this row, the only one left for it.
        internal static SceneObservation DissolvedGroupOf(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            if (entries == null || row == null || row.SeparatePart) return null;
            return For(entries).DissolvedGroupOf(row);
        }

        // The game's group of a part, for edit rules; a dissolved group still counts here.
        internal static SceneObservation GroupOf(SceneInventory inventory, SceneObservation part) =>
            GroupAt(inventory, part, GameGroupPathOf(inventory?.Entries, part));

        // The group Select group inspects: a member's listed group, or the listed group a separate part was split from.
        internal static SceneObservation SelectableGroupOf(SceneInventory inventory, SceneObservation part) {
            var entries = inventory?.Entries;
            if (part?.SeparatePart == true) return SplitFromDissolved(entries, part) ? null : GroupAt(inventory, part, part.SeparateFrom);
            return GroupPathOf(entries, part) == null ? null : GroupOf(inventory, part);
        }

        // The entries the outliner lists no row for: hidden sign holders, dissolved groups and track spans. Runtime
        // ops-data spans never enter the inventory.
        internal static int HiddenCount(IReadOnlyList<SceneObservation> entries) {
            if (entries == null) return 0;
            var groups = For(entries);
            var dissolvedNotHidden = groups.Dissolved.Count(group => !groups.Hidden.Contains(group));
            var spans = entries.Count(TrackSpanListing.SpanWithoutRow);
            return groups.Hidden.Count + dissolvedNotHidden + spans;
        }

        // The one listed group at the path in the part's scene, or null when there is none or more than one.
        static SceneObservation GroupAt(SceneInventory inventory, SceneObservation part, string path) {
            if (inventory == null || path == null) return null;
            var found = inventory.Entries
                .Where(entry => entry.GroupPath == null && SceneObjectRules.InFamilies(entry.Family))
                .Where(entry => entry.Identity.Scene == part.Identity.Scene && entry.Identity.Path == path)
                .Take(2)
                .ToArray();
            return found.Length == 1 ? found[0] : null;
        }
    }
}
