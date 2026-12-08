// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // Groups crossing parts into crossings in an outliner build: under their controller where they have one, and under
    // their crossing object where they don't.
    internal static class CrossingGrouping {
        // The outliner key of a crossing grouped from its parts.
        internal static string NodeKey(string scene, string path, string padMarkerId) => $"crossing\n{scene}\n{path}\n{padMarkerId}";

        // Joins crossing equipment under its controller.
        internal static void GroupProtected(OutlineBuild build) {
            var controllers = new Controllers(build.Entries);
            var joined = new HashSet<OutlineUnit>();
            foreach (var unit in build.Units.ToArray()) {
                var controller = unit.Row == null ? null : controllers.Of(unit.Row);
                if (controller == null) continue;
                var key = ScenePath.Of(controller);
                if (!build.ByPath.TryGetValue(key, out var holder)) holder = build.Make(controller, key, true);
                CrossingMembers.Join(holder, unit);
                joined.Add(unit);
            }
            build.Units.RemoveAll(joined.Contains);
            var crossings = build.Units.Where(unit => unit.Row?.FamilyId == FamilyId.CrossingController && unit.Node.Children.Count > 0);
            foreach (var crossing in crossings) {
                CrossingMembers.Sort(crossing.Node);
                // Disambiguate generic "Crossing"/"Grade Crossing" controller names using their parent folder name.
                var folder = controllers.OwnFolder(crossing.Row);
                if (folder != null && HasGenericName(crossing.Row)) crossing.Node.Label = HierarchyPaths.Last(folder);
                if (build.Diagnostics) build.Result.Crossings.Add(ProtectedLine(crossing));
            }
        }

        // Group crossbucks/pads under their parent path (split by PadMarkerId when shared); clicking inspects the crossing object.
        internal static void GroupUnprotected(OutlineBuild build) {
            var crossings = Unprotected(build, CrossingObjects.From(build.Entries));
            var rows = build.Units
                .Where(unit => unit.Row?.FamilyId == FamilyId.CrossingObject)
                .GroupBy(unit => (ScenePath.Of(unit.Row), unit.Row.Identity.PadMarkerId))
                .ToDictionary(group => group.Key, group => group.First());
            var joined = new HashSet<OutlineUnit>();
            foreach (var crossing in crossings.Values.Where(c => c.Members.Count >= 2)) {
                rows.TryGetValue((crossing.Crossing, crossing.PadMarkerId), out var own);
                var unit = Holder(crossing, own, joined);
                build.Units.Add(unit);
                if (build.Diagnostics) build.Result.Crossings.Add(UnprotectedLine(crossing, unit.Node.Label));
            }
            build.Units.RemoveAll(joined.Contains);
        }

        static bool HasGenericName(SceneObservation controller) {
            var own = HierarchyPaths.Last(controller.Identity.Path);
            var crossing = own.Equals("Crossing", StringComparison.OrdinalIgnoreCase);
            return crossing || own.Equals("Grade Crossing", StringComparison.OrdinalIgnoreCase);
        }

        static string ProtectedLine(OutlineUnit crossing) {
            var members = String.Join(", ", crossing.Node.Children.Select(member => $"{member.Row.Family} {member.Label}"));
            return $"protected {crossing.Node.Label} ({crossing.Row.Identity.Path}): {members}";
        }

        // The crossbucks and pads of each crossing object, keyed by the crossing and the pad marker id that tells it apart.
        static Dictionary<(ScenePath, string), UnprotectedCrossing> Unprotected(OutlineBuild build, CrossingObjects objects) {
            var crossings = new Dictionary<(ScenePath, string), UnprotectedCrossing>();
            foreach (var unit in build.Units) {
                var row = unit.Row;
                if (row == null || row.SeparatePart || !IsCrossbuckOrPad(row)) continue;
                var crossing = ScenePath.Of(row, HierarchyPaths.Parent(row.Identity.Path));
                if (!objects.Paths.Contains(crossing)) continue;
                var padMarkerId = SharedPadMarkerIdOf(build, objects, crossing, row);
                var key = (crossing, padMarkerId);
                if (!crossings.TryGetValue(key, out var found)) {
                    found = new UnprotectedCrossing { Crossing = crossing, PadMarkerId = padMarkerId };
                    crossings[key] = found;
                }
                found.Members.Add(unit);
            }
            return crossings;
        }

        // The pad marker id that tells the row's crossing apart from others on its path; null for a crossing of its own.
        static string SharedPadMarkerIdOf(OutlineBuild build, CrossingObjects objects, ScenePath crossing, SceneObservation row) {
            if (!objects.SharedPadIds.TryGetValue(crossing, out var ids)) return null;
            var id = CrossingMembers.MarkerIdOf(row);
            if (id != null && ids.Contains(id)) return id;
            if (build.Diagnostics) build.Result.Crossings.Add(UnmatchedLine(crossing, row, id));
            return null;
        }

        static string UnmatchedLine(ScenePath crossing, SceneObservation row, string id) {
            var name = HierarchyPaths.Last(row.Identity.Path);
            return $"unmatched in shared crossing {crossing.Path}: {row.Family} {name} (marker id {id ?? "none"})";
        }

        // The crossing's unit, holding its own crossing object's row where it has one and its members.
        static OutlineUnit Holder(UnprotectedCrossing crossing, OutlineUnit own, HashSet<OutlineUnit> joined) {
            var at = crossing.Crossing;
            var node = new OutlineNode {
                Key = NodeKey(at.Scene, at.Path, crossing.PadMarkerId),
                Label = HierarchyPaths.Last(ModObjects.Plain(at.Path)),
                Row = own?.Row,
            };
            var unit = new OutlineUnit {
                Node = node,
                Row = own?.Row,
                Members = crossing.Members,
                CrossingPath = at.Path,
                CrossingScene = at.Scene,
                CrossingPadMarkerId = crossing.PadMarkerId,
            };
            if (own != null) {
                node.Count += own.Node.Count;
                joined.Add(own);
            }
            foreach (var member in crossing.Members) {
                CrossingMembers.Join(unit, member);
                joined.Add(member);
            }
            CrossingMembers.Sort(node);
            unit.Category = SceneObjectCategories.GradeCrossing;
            return unit;
        }

        static string UnprotectedLine(UnprotectedCrossing crossing, string label) {
            var pad = crossing.PadMarkerId == null ? "" : $", pad marker {crossing.PadMarkerId}";
            var members = String.Join(", ", crossing.Members.Select(member => $"{member.Row.Family} {member.Node.Label}"));
            return $"unprotected {label} ({crossing.Crossing.Path}{pad}): {members}";
        }

        static bool IsCrossbuckOrPad(SceneObservation row) => CrossbuckIdentity.IsCrossbuck(row) || row.FamilyId == FamilyId.CrossingPad;

        // The crossing controllers of a snapshot, and the folder each has to itself.
        sealed class Controllers {
            readonly SceneObservation[] all;
            readonly Dictionary<SceneObservation, string> ownFolders;

            internal Controllers(IReadOnlyList<SceneObservation> entries) {
                all = entries.Where(e => e.FamilyId == FamilyId.CrossingController && e.HolderPath == null).ToArray();
                var perFolder = all
                    .GroupBy(controller => ScenePath.Of(controller, HierarchyPaths.Parent(controller.Identity.Path)))
                    .ToDictionary(group => group.Key, group => group.Count());
                ownFolders = all.ToDictionary(controller => controller, controller => OwnFolder(controller, perFolder));
            }

            // The folder the controller has to itself where crossing parts beside it join it, or null.
            internal string OwnFolder(SceneObservation controller) => ownFolders.TryGetValue(controller, out var folder) ? folder : null;

            // Prefer nearest ancestor controller; fall back to a sole controller in the same folder if permitted.
            internal SceneObservation Of(SceneObservation row) {
                if (!CrossingMembers.CanJoin(row)) return null;
                var scene = row.Identity.Scene;
                var path = row.Identity.Path;
                var above = all
                    .Where(c => c.Identity.Scene == scene && path.StartsWith(c.Identity.Path + "/", StringComparison.Ordinal))
                    .OrderByDescending(c => c.Identity.Path.Length)
                    .FirstOrDefault();
                var folder = HierarchyPaths.Parent(path);
                return above ?? all.FirstOrDefault(c => c.Identity.Scene == scene && ownFolders[c] != null && folder == ownFolders[c]);
            }

            static string OwnFolder(SceneObservation controller, Dictionary<ScenePath, int> perFolder) {
                var folder = HierarchyPaths.Parent(controller.Identity.Path);
                if (folder == null || perFolder[ScenePath.Of(controller, folder)] != 1) return null;
                return OutlinerSceneReads.Facts(controller, CrossingStructure.CrossingMayShareHolder) ? folder : null;
            }
        }

        // The crossing objects of a snapshot: the parents of crossbucks and pads, with the pad marker ids of the
        // crossbucks that tell crossings sharing one path apart.
        sealed class CrossingObjects {
            internal readonly HashSet<ScenePath> Paths = new HashSet<ScenePath>();
            internal readonly Dictionary<ScenePath, HashSet<string>> SharedPadIds = new Dictionary<ScenePath, HashSet<string>>();

            internal static CrossingObjects From(IReadOnlyList<SceneObservation> entries) {
                var found = new CrossingObjects();
                foreach (var entry in entries) found.Add(entry);
                return found;
            }

            void Add(SceneObservation entry) {
                var crossbuck = CrossbuckIdentity.IsCrossbuck(entry);
                if (!crossbuck && entry.FamilyId != FamilyId.CrossingPad) return;
                var parent = HierarchyPaths.Parent(entry.Identity.Path);
                if (parent == null) return;
                var crossing = ScenePath.Of(entry, parent);
                Paths.Add(crossing);
                var padMarkerId = entry.Identity.PadMarkerId;
                if (!crossbuck || String.IsNullOrEmpty(padMarkerId)) return;
                if (!SharedPadIds.TryGetValue(crossing, out var ids)) {
                    ids = new HashSet<string>(StringComparer.Ordinal);
                    SharedPadIds[crossing] = ids;
                }
                ids.Add(padMarkerId);
            }
        }

        sealed class UnprotectedCrossing {
            internal ScenePath Crossing;
            internal string PadMarkerId;
            internal readonly List<OutlineUnit> Members = new List<OutlineUnit>();
        }
    }

    // The parts of a crossing in the outliner: which rows join a crossing, the label each takes under it and their order.
    internal static class CrossingMembers {
        internal static bool CanJoin(SceneObservation row) =>
            row != null && !row.SeparatePart && (row.FamilyId.IsCrossingEquipment() || CrossbuckIdentity.IsCrossbuck(row));

        internal static string MarkerIdOf(SceneObservation row) => row.Identity.PadMarkerId ?? row.OriginalPadMarkerId ?? row.MarkerId;

        // The labels of a crossing's parts in the order the outliner lists them.
        internal static string[] PartLabels(IEnumerable<SceneObservation> parts) {
            var rows = parts
                .Select(part => new OutlineNode { Row = part, Label = LabelUnder(part, OutlinerNames.RowName(part)) })
                .ToArray();
            Array.Sort(rows, Compare);
            return rows.Select(row => row.Label).ToArray();
        }

        internal static void Join(OutlineUnit holder, OutlineUnit member) {
            member.Node.Label = LabelUnder(member.Row, member.Node.Label);
            holder.Node.Children.Add(member.Node);
            holder.Node.Count += member.Node.Count;
        }

        internal static void Sort(OutlineNode crossing) => crossing.Children.Sort(Compare);

        // Strip " at <crossing>" suffix when equipment is nested under a crossing node.
        static string LabelUnder(SceneObservation row, string label) {
            if (row == null || ModObjects.IsPath(row.Identity.Path)) return label;
            var family = row.FamilyId;
            var namedByPath = family == FamilyId.CrossingMast || family == FamilyId.CrossingBell || CrossbuckIdentity.IsCrossbuck(row);
            return namedByPath ? HierarchyPaths.Last(row.Identity.Path) : label;
        }

        static int Compare(OutlineNode a, OutlineNode b) {
            var byKind = Rank(a.Row).CompareTo(Rank(b.Row));
            if (byKind != 0) return byKind;
            var byName = StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
            if (byName != 0) return byName;
            return StringComparer.Ordinal.Compare(a.Row?.Identity.Path ?? a.Key, b.Row?.Identity.Path ?? b.Key);
        }

        static int Rank(SceneObservation row) {
            if (row == null) return 99;
            if (CrossbuckIdentity.IsCrossbuck(row)) return 0;
            return FamilyDescriptors.ById(row.FamilyId)?.CrossingRank ?? 5;
        }
    }
}
