// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The names the outliner gives rows beyond their hierarchy names: numbers for objects that share one path, and
    // names at their place for mod objects. Each prepared snapshot names its objects again; a reset keeps the names of
    // the last snapshot until the next one replaces them.
    internal static class OutlinerNames {
        static IReadOnlyDictionary<SceneObservation, string> modObjectNames = new Dictionary<SceneObservation, string>();

        // Display-only sequence names for shared-path objects; does not mutate underlying observation identities.
        internal static IReadOnlyDictionary<SceneObservation, string> SharedPathNames { get; private set; } =
            new Dictionary<SceneObservation, string>();

        // Names the snapshot's objects at the places prepared for it.
        internal static void Prepare(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            SharedPathNames = NumberSharedPaths(entries);
            modObjectNames = NameModObjects(entries, trackPoint);
        }

        // Parts include their group prefix; mod-added objects use computed display names instead of raw hierarchy paths.
        internal static string RowName(SceneObservation row) {
            var asPart = NamedAsPart(row) && !ModObjects.IsPath(row.Identity.Path);
            return asPart ? InventoryPresentationState.PartLabel(row) : OwnName(row);
        }

        // The row's name without its group: a mod object's computed name, a part's or a crossing coverage object's
        // name, a shared path's numbered name, or the last segment of its path.
        internal static string OwnName(SceneObservation row) {
            if (modObjectNames.TryGetValue(row, out var modName)) return modName;
            if (NamedAsPart(row) || IsCoverageObject(row)) return InventoryPresentationState.Name(row);
            return SharedPathNames.TryGetValue(row, out var numbered) ? numbered : HierarchyPaths.Last(row.Identity.Path);
        }

        internal static string InspectorName(
            SceneObservation entry, SceneInventory inventory, Func<SceneObservation, double[]> trackPoint) {
            var path = entry.Identity.Path;
            if (ModObjects.IsPath(path)) {
                OutlinerPlaces.Prepare(inventory?.Entries, trackPoint);
                if (modObjectNames.TryGetValue(entry, out var name)) return name;
            }
            var crossbuckOfCopy = CrossbuckIdentity.IsCrossbuck(entry) && ModObjects.IsPath(HierarchyPaths.Parent(path));
            return crossbuckOfCopy ? HierarchyPaths.Last(path) : entry.DisplayName;
        }

        // A crossbuck of a copied crossing shows the path through the crossing's outliner name.
        internal static string InspectorPath(
            SceneObservation entry, SceneInventory inventory, Func<SceneObservation, double[]> trackPoint) {
            var path = entry.Identity.Path;
            var parent = HierarchyPaths.Parent(path);
            if (!CrossbuckIdentity.IsCrossbuck(entry) || !ModObjects.IsPath(parent)) return path;
            if (inventory != null) {
                OutlinerPlaces.Prepare(inventory.Entries, trackPoint);
                WholeOutline.Prepare(inventory.Entries, trackPoint);
                var key = CrossingGrouping.NodeKey(entry.Identity.Scene, parent, entry.Identity.PadMarkerId);
                if (WholeOutline.CrossingNames.TryGetValue(key, out var crossing)) {
                    return $"{HierarchyPaths.Parent(parent)}/{crossing}/{HierarchyPaths.Last(path)}";
                }
            }
            return ModObjects.Plain(path);
        }

        // A part of a dissolved group is named like any object of its own, without the group's name. The outliner build
        // computes the groups first, so the latest groups belong to the rows being named.
        static bool NamedAsPart(SceneObservation row) =>
            row.GroupPath != null && !ObjectGroups.Latest.DissolvedAt.ContainsKey(ScenePath.Of(row, row.GroupPath));

        static bool IsCoverageObject(SceneObservation row) =>
            row.GroupPath == null && row.Identity.Path.StartsWith(InventoryPresentationState.CoverageRoot, StringComparison.Ordinal);

        // Assign west-to-east sequence numbers (SharedPathSequence) using map positions in the unpatched state.
        static Dictionary<SceneObservation, string> NumberSharedPaths(IReadOnlyList<SceneObservation> entries) {
            var names = new Dictionary<SceneObservation, string>();
            var shared = entries
                .Where(e => e.GroupPath == null)
                .GroupBy(e => e.Identity.Scene + "|" + e.Identity.Path + "|" + e.Identity.Component)
                .Where(group => group.Count() > 1);
            foreach (var group in shared) {
                var rows = group.ToArray();
                var points = rows.Select(MapPoint).ToArray();
                var numbers = SharedPathSequence.Numbers(points, OutlinerPlaces.Places);
                for (var i = 0; i < rows.Length; i++) {
                    names[rows[i]] = InventoryPresentationState.Numbered(HierarchyPaths.Last(rows[i].Identity.Path), numbers[i]);
                }
            }
            return names;
        }

        static double[] MapPoint(SceneObservation row) {
            if (row.GamePosition != null && row.GamePosition.Count >= 2) return new[] { row.GamePosition[0], row.GamePosition[1] };
            return OutlinerPlaces.HasPosition(row) ? new[] { row.Position[0], row.Position[2] } : new[] { 0.0, 0.0 };
        }

        // Mod objects take their source's name at their place, numbered after the map objects of their kind there.
        static Dictionary<SceneObservation, string> NameModObjects(
            IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            var names = new Dictionary<SceneObservation, string>();
            if (!entries.Any(IsModObject)) return names;
            foreach (var atPlace in KindsAtPlaces(entries, trackPoint)) {
                // Map objects keep their own names and reserve the lowest sequence numbers.
                var number = atPlace.Count(e => !ModObjects.Within(e.Identity.Path));
                var copies = atPlace
                    .Where(IsModObject)
                    .OrderBy(e => e.Identity.Scene, StringComparer.Ordinal)
                    .ThenBy(e => e.Identity.Path, ModObjects.PlacementOrder);
                foreach (var copy in copies) {
                    // Teleport-named spawn points keep their teleport label like map spawns.
                    var teleport = SpawnPoints.TeleportName(copy);
                    if (teleport != null) {
                        names[copy] = teleport;
                        continue;
                    }
                    number++;
                    var source = HierarchyPaths.Last(ModObjects.Plain(copy.Identity.Path));
                    var named = OutlinerPlaces.Places.NameAt(source, atPlace.Key);
                    names[copy] = InventoryPresentationState.Numbered(named, number);
                }
            }
            return names;
        }

        // The listed objects of each kind that holds a mod object, grouped by place.
        static IEnumerable<IGrouping<ScenePlace, SceneObservation>> KindsAtPlaces(
            IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            var hidden = ObjectGroups.For(entries).Hidden;
            return entries
                .Where(e => !hidden.Contains(e) && !TrackSpanListing.SpanWithoutRow(e))
                .GroupBy(NamingKind)
                .Where(kind => kind.Any(IsModObject))
                .SelectMany(kind => kind.GroupBy(e => OutlinerPlaces.PlaceOf(e, trackPoint)));
        }

        // A crossing's kind spans its masts, bell and pads; copies number among their own family.
        static (string Category, string Kind) NamingKind(SceneObservation row) {
            var found = ListedClasses.Own(row);
            var crossing = found.Category == SceneObjectCategories.GradeCrossing;
            return (found.Category, crossing ? row.Family : found.Kind ?? row.Family);
        }

        static bool IsModObject(SceneObservation row) => ModObjects.IsPath(row.Identity.Path);
    }
}
