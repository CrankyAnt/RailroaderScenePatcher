// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Scene {
    // One top row of the outliner being built, with the folders it goes in: an object with its parts, or a crossing
    // with its members.
    internal sealed class OutlineUnit {
        internal OutlineNode Node;
        internal SceneObservation Row;
        internal List<OutlineUnit> Members = new List<OutlineUnit>();
        internal string Category;
        internal string Kind;
        internal string Place;
        // A crossing grouped from its parts: its path, and the pad marker id that tells crossings sharing one path apart.
        internal string CrossingScene;
        internal string CrossingPath;
        internal string CrossingPadMarkerId;

        internal OutlineEntry Entry() => new OutlineEntry { Node = Node, Category = Category, Kind = Kind, Place = Place };

        // The focus and frame proxy of a crossing grouped from its parts.
        internal OutlinerGrouping.GroupNode GroupNode() {
            var rows = MemberRows().ToArray();
            var identity = CrossingScene == null ? null : CrossingObjectScene.Identity(CrossingScene, CrossingPath, CrossingPadMarkerId);
            return new OutlinerGrouping.GroupNode {
                Label = Node.Label,
                Point = Centre(),
                Identity = identity,
                Member = rows.FirstOrDefault(),
                Members = rows,
            };
        }

        internal string Describe() {
            var family = Row?.Family ?? "no row";
            var path = Row?.Identity.Path ?? Node.Key.Replace("\n", " ");
            return $"{Node.Label} [{family}] {path}";
        }

        IEnumerable<SceneObservation> MemberRows() => Members.Select(member => member.Row).Where(row => row != null);

        // Focus target in map coordinates: mean position of crossing members.
        double[] Centre() {
            var at = MemberRows()
                .Where(OutlinerPlaces.HasPosition)
                .Select(row => row.Position)
                .ToArray();
            if (at.Length == 0) return null;
            return new[] { at.Average(p => p[0]), at.Average(p => p[1]), at.Average(p => p[2]) };
        }
    }
}
