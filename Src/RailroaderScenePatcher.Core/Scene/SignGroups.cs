// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The groups of one inventory snapshot as the outliner shows them: the sign holders it hides, the groups track
    // markers join, the groups it dissolves and the parts a copy can stand for.
    internal sealed class SignGroups {
        // Non-editable sign holders that have no parts of their own; editable holders keep their row.
        internal readonly HashSet<SceneObservation> Hidden = new HashSet<SceneObservation>();
        internal readonly HashSet<ScenePath> Movable = new HashSet<ScenePath>();
        // Groups that hold exactly one part in range and no geometry of their own outside their listed parts.
        internal readonly HashSet<SceneObservation> Dissolved = new HashSet<SceneObservation>();
        internal readonly Dictionary<ScenePath, SceneObservation> DissolvedAt = new Dictionary<ScenePath, SceneObservation>();
        // Listed top scene objects, the only groups a separate part can be split from.
        internal readonly Dictionary<ScenePath, SceneObservation> Tops = new Dictionary<ScenePath, SceneObservation>();
        // The map's parts by path, the sources a Duplicate copy of a part can stand for; null where two parts share a path.
        internal readonly Dictionary<ScenePath, SceneObservation> Parts = new Dictionary<ScenePath, SceneObservation>();

        internal static SignGroups From(IReadOnlyList<SceneObservation> entries) {
            var groups = new SignGroups();
            groups.SortSignHolders(entries);
            groups.IndexParts(entries);
            groups.DissolveOnePartGroups(entries);
            return groups;
        }

        // The group the outliner lists the row in. A part left in a dissolved group has no group: the player edits the
        // part itself.
        internal string GroupPathOf(SceneObservation row) {
            var path = GameGroupPathOf(row);
            return path != null && DissolvedAt.ContainsKey(ScenePath.Of(row, path)) ? null : path;
        }

        // The game's group of the row, a dissolved one included. Track markers keep their own family and rules but
        // group under their nearest movable sign group for navigation.
        internal string GameGroupPathOf(SceneObservation row) {
            if (row?.FamilyId != FamilyId.TrackMarker || row.GroupPath != null || row.SeparatePart) return row?.GroupPath;
            for (var path = HierarchyPaths.Parent(row.Identity.Path); path != null; path = HierarchyPaths.Parent(path)) {
                if (Movable.Contains(ScenePath.Of(row, path))) return path;
            }
            return null;
        }

        // The dissolved group whose part this row is, or null.
        internal SceneObservation DissolvedGroupOf(SceneObservation row) {
            var path = GameGroupPathOf(row);
            if (path == null) return null;
            return DissolvedAt.TryGetValue(ScenePath.Of(row, path), out var group) ? group : null;
        }

        // Sign groups that hold track markers: a movable one becomes a group the markers join, and a non-editable one
        // without parts of its own is hidden.
        void SortSignHolders(IReadOnlyList<SceneObservation> entries) {
            var markers = new List<SceneObservation>();
            var groupsWithParts = new HashSet<ScenePath>();
            for (var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if (entry.FamilyId == FamilyId.TrackMarker) markers.Add(entry);
                if (entry.GroupPath != null) groupsWithParts.Add(ScenePath.Of(entry, entry.GroupPath));
            }
            if (markers.Count == 0) return;
            for (var i = 0; i < entries.Count; i++) {
                var group = entries[i];
                if (group.FamilyId != FamilyId.SceneObject || group.GroupPath != null) continue;
                if (!HoldsMarker(group, markers)) continue;
                var at = ScenePath.Of(group);
                if (group.Identity.Structure == SceneObjects.Structure) {
                    Movable.Add(at);
                    continue;
                }
                if (group.Identity.Structure != null) continue;
                if (!groupsWithParts.Contains(at)) Hidden.Add(group);
            }
        }

        static bool HoldsMarker(SceneObservation group, List<SceneObservation> markers) {
            var below = group.Identity.Path + "/";
            for (var i = 0; i < markers.Count; i++) {
                var marker = markers[i];
                var sameScene = marker.Identity.Scene == group.Identity.Scene;
                if (sameScene && marker.Identity.Path.StartsWith(below, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        void IndexParts(IReadOnlyList<SceneObservation> entries) {
            foreach (var entry in entries) {
                var isPart = entry.GroupPath != null || entry.SeparatePart;
                if (!isPart || ModObjects.Within(entry.Identity.Path)) continue;
                var at = ScenePath.Of(entry);
                Parts[at] = Parts.ContainsKey(at) ? null : entry;
            }
        }

        // A top without geometry of its own that holds exactly one part in range is no group, whether the group range
        // split the others off or the game holds only that one part: the outliner lists the part as an object of its own,
        // beside any split-off parts. Geometry below the top that no listed part holds, such as an animated model under a
        // culler-only wrapper, is the top's own and keeps the group. A group with no part left keeps its row, so its own
        // modification stays visible and removable.
        void DissolveOnePartGroups(IReadOnlyList<SceneObservation> entries) {
            IndexTops(entries);
            if (Tops.Count == 0) return;
            HashSet<ScenePath> listed = null;
            foreach (var member in CountMembers(entries)) {
                if (member.Value != 1 || !Tops.TryGetValue(member.Key, out var top)) continue;
                listed = listed ?? ListedPaths(entries);
                var at = member.Key;
                if (OutlinerSceneReads.Facts(top, node => HasOwnGeometry(node, at, listed))) continue;
                Dissolved.Add(top);
                DissolvedAt[at] = top;
            }
        }

        void IndexTops(IReadOnlyList<SceneObservation> entries) {
            foreach (var entry in entries) {
                var isTop = entry.GroupPath == null && entry.HolderPath == null && !entry.SeparatePart;
                if (!isTop || entry.FamilyId != FamilyId.SceneObject) continue;
                var at = ScenePath.Of(entry);
                if (!Tops.ContainsKey(at)) Tops[at] = entry;
            }
        }

        Dictionary<ScenePath, int> CountMembers(IReadOnlyList<SceneObservation> entries) {
            var members = new Dictionary<ScenePath, int>();
            foreach (var entry in entries) {
                // Separate parts are outside the range; their own membership root is recorded in SeparateFrom.
                if (entry.SeparatePart) continue;
                var group = GameGroupPathOf(entry);
                if (group == null) continue;
                var key = ScenePath.Of(entry, group);
                members.TryGetValue(key, out var count);
                members[key] = count + 1;
            }
            return members;
        }

        static HashSet<ScenePath> ListedPaths(IReadOnlyList<SceneObservation> entries) {
            var listed = new HashSet<ScenePath>();
            foreach (var entry in entries) listed.Add(ScenePath.Of(entry));
            return listed;
        }

        // The top's own node, or a serialized node below it outside every listed row's subtree, has presence.
        static bool HasOwnGeometry(IHierarchyNode top, ScenePath at, HashSet<ScenePath> listed) {
            if (top == null) return false;
            if (SceneObjectRules.Present(top)) return true;
            return HasGeometryBelow(top, at, listed);
        }

        static bool HasGeometryBelow(IHierarchyNode node, ScenePath at, HashSet<ScenePath> listed) {
            foreach (var child in node.Children) {
                var childAt = new ScenePath(at.Scene, at.Path + "/" + child.Name);
                if (listed.Contains(childAt)) continue;
                var present = child.Serialized && SceneObjectRules.Present(child);
                if (present || HasGeometryBelow(child, childAt, listed)) return true;
            }
            return false;
        }
    }
}
