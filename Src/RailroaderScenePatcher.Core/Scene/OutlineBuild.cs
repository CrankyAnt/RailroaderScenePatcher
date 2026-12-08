// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One outliner build: the rows to list, the snapshot they come from, and the units and diagnostics built so far.
    internal sealed class OutlineBuild {
        internal readonly IReadOnlyList<SceneObservation> Rows;
        internal readonly IReadOnlyList<SceneObservation> Entries;
        internal readonly SignGroups Signs;
        internal readonly string Search;
        internal readonly bool Diagnostics;
        internal readonly Func<SceneObservation, double[]> TrackPoint;
        internal readonly OutlinerGrouping.Result Result = new OutlinerGrouping.Result();
        internal readonly List<OutlineUnit> Units = new List<OutlineUnit>();
        internal readonly Dictionary<ScenePath, OutlineUnit> ByPath = new Dictionary<ScenePath, OutlineUnit>();
        internal readonly Dictionary<ScenePath, SceneObservation> RootEntries = new Dictionary<ScenePath, SceneObservation>();
        internal readonly HashSet<SceneObservation> Hidden = new HashSet<SceneObservation>();

        internal OutlineBuild(
            IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> entries, SignGroups signs, string search,
            bool diagnostics, Func<SceneObservation, double[]> trackPoint) {
            Rows = rows;
            Entries = entries;
            Signs = signs;
            Search = search;
            Diagnostics = diagnostics;
            TrackPoint = trackPoint;
        }

        // Adds a unit for the row at the path; a holder without a row of its own is named after its path.
        internal OutlineUnit Make(SceneObservation row, ScenePath at, bool context) {
            var label = row == null ? HierarchyPaths.Last(at.Path) : OutlinerNames.OwnName(row);
            var listed = row == null ? SceneClassification.Class(SceneObjectCategories.Unclassified, null) : ListedClasses.Of(Signs, row);
            var padMarkerId = row?.Identity.PadMarkerId;
            var key = padMarkerId == null ? at.ToString() : $"{at}\n{padMarkerId}";
            var node = new OutlineNode { Key = key, Label = label, Row = row, Context = context };
            var unit = new OutlineUnit { Row = row, Category = listed.Category, Kind = listed.Kind, Node = node };
            Units.Add(unit);
            if (!ByPath.ContainsKey(at)) ByPath[at] = unit;
            return unit;
        }
    }
}
