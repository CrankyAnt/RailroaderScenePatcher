// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // Shapes a build's rows into outliner units: hide containers and track spans -> build units -> group protected
    // crossings -> group unprotected crossings -> assign places.
    internal static class OutlineShaping {
        // How the hidden list names a track span, so a build without spans can leave their lines out.
        internal const string HiddenSpan = "track span ";

        // numberedCrossings: the whole outliner's names for copied crossings; null when this build is the whole
        // outliner and numbers them itself.
        internal static void Shape(OutlineBuild build, IReadOnlyDictionary<string, string> numberedCrossings) {
            HideContainersAndSpans(build);
            BuildUnits(build);
            CrossingGrouping.GroupProtected(build);
            CrossingGrouping.GroupUnprotected(build);
            PlaceUnits(build, numberedCrossings);
        }

        // Index all root entries before filtering so hidden parents can still be materialized as dimmed context.
        static void HideContainersAndSpans(OutlineBuild build) {
            foreach (var row in build.Rows) {
                var reason = HiddenReason(build.Signs, row);
                if (reason == null) continue;
                build.Hidden.Add(row);
                if (build.Diagnostics) build.Result.Hidden.Add(reason + row.Identity.Path);
            }
            foreach (var entry in build.Entries) {
                var at = ScenePath.Of(entry);
                var isRoot = entry.GroupPath == null && entry.HolderPath == null;
                if (isRoot && !build.RootEntries.ContainsKey(at)) build.RootEntries[at] = entry;
            }
        }

        // Why the outliner lists no row for the row, or null when it lists one.
        static string HiddenReason(SignGroups signs, SceneObservation row) {
            if (signs.Hidden.Contains(row)) return "sign holder ";
            if (signs.Dissolved.Contains(row)) return "group with one part ";
            return TrackSpanListing.SpanWithoutRow(row) ? HiddenSpan : null;
        }

        // Promote unlisted holders of matching parts as dimmed context rows.
        static void BuildUnits(OutlineBuild build) {
            var parts = new List<(SceneObservation Row, string Holder)>();
            foreach (var row in build.Rows) {
                if (build.Hidden.Contains(row)) continue;
                var holder = build.Signs.GroupPathOf(row) ?? row.HolderPath;
                if (holder != null) {
                    parts.Add((row, holder));
                    continue;
                }
                var unit = build.Make(row, ScenePath.Of(row), false);
                unit.Node.Count = 1;
            }
            foreach (var (row, holder) in parts) AddPart(build, row, holder);
            foreach (var unit in build.Units) {
                if (IsContextOnly(build, unit)) {
                    unit.Node.Context = true;
                    unit.Node.Count--;
                }
                unit.Node.Children.Sort(CompareParts);
            }
        }

        static void AddPart(OutlineBuild build, SceneObservation part, string holderPath) {
            var holderAt = ScenePath.Of(part, holderPath);
            if (!build.ByPath.TryGetValue(holderAt, out var holder)) {
                build.RootEntries.TryGetValue(holderAt, out var found);
                holder = build.Make(found, holderAt, true);
            }
            var key = ScenePath.Of(part).ToString();
            holder.Node.Children.Add(new OutlineNode { Key = key, Label = OutlinerNames.RowName(part), Row = part, Count = 1 });
            holder.Node.Count++;
        }

        // Mark non-matching parent as context when included only to hold matching parts.
        static bool IsContextOnly(OutlineBuild build, OutlineUnit unit) {
            var row = unit.Row;
            if (unit.Node.Context || row == null || unit.Node.Children.Count == 0) return false;
            var isTopGroup = row.GroupPath == null && row.HolderPath == null && row.FamilyId.IsSceneObjectGroup();
            if (!isTopGroup) return false;
            return !row.MatchesItself(build.Search) && !OutlinerSearch.Matches(row, build.Search, build.TrackPoint);
        }

        static int CompareParts(OutlineNode x, OutlineNode y) {
            var byLabel = NaturalComparer.Instance.Compare(x.Label, y.Label);
            return byLabel != 0 ? byLabel : StringComparer.Ordinal.Compare(x.Row.Identity.Path, y.Row.Identity.Path);
        }

        static void PlaceUnits(OutlineBuild build, IReadOnlyDictionary<string, string> numberedCrossings) {
            var crossingPlaces = numberedCrossings == null ? new Dictionary<OutlineUnit, ScenePlace>() : null;
            foreach (var unit in build.Units) {
                var place = PlaceOf(unit, build.TrackPoint);
                unit.Place = place?.Name;
                if (unit.CrossingPath != null) {
                    if (crossingPlaces != null) crossingPlaces[unit] = place;
                    else if (numberedCrossings.TryGetValue(unit.Node.Key, out var name)) unit.Node.Label = name;
                }
                if (unit.Category == SceneObjectCategories.GradeCrossing) unit.Kind = CrossingStructure.CrossingKind(unit.Row?.Family);
                if (build.Diagnostics && unit.Row?.InspectionOnly != null) build.Result.InspectionOnlyRows.Add(InspectionOnlyLine(unit));
            }
            if (crossingPlaces != null) NumberCopiedCrossings(crossingPlaces);
        }

        // A unit with a row stands at the row's place; a crossing without one at the mean position of its members.
        static ScenePlace PlaceOf(OutlineUnit unit, Func<SceneObservation, double[]> trackPoint) {
            if (unit.Row != null) return OutlinerPlaces.PlaceOf(unit.Row, trackPoint);
            var members = unit.Members
                .Select(member => member.Row)
                .Where(row => OutlinerPlaces.Measure(row, trackPoint) != null)
                .ToArray();
            var at = Mean(members, row => OutlinerPlaces.Measure(row, trackPoint));
            var placedAt = Mean(members, row => OutlinerPlaces.Placed(row, trackPoint));
            return OutlinerPlaces.Places.Of(unit.CrossingPath, at, placedAt);
        }

        static double[] Mean(SceneObservation[] rows, Func<SceneObservation, double[]> at) {
            if (rows.Length == 0) return null;
            return new[] { rows.Average(row => at(row)[0]), rows.Average(row => at(row)[1]) };
        }

        static string InspectionOnlyLine(OutlineUnit unit) {
            var row = unit.Row;
            return $"{unit.Node.Label} ({row.Identity.Path}) [{row.Family}] under {unit.Category}: {row.InspectionOnly}";
        }

        // Copied unprotected crossings number after map crossings at the same place, in placement order.
        static void NumberCopiedCrossings(Dictionary<OutlineUnit, ScenePlace> crossingPlaces) {
            foreach (var atPlace in crossingPlaces.Keys.GroupBy(unit => unit.Place ?? "")) {
                var number = atPlace.Count(unit => !ModObjects.Within(unit.CrossingPath));
                var copies = atPlace
                    .Where(unit => ModObjects.IsPath(unit.CrossingPath))
                    .OrderBy(unit => unit.CrossingScene, StringComparer.Ordinal)
                    .ThenBy(unit => unit.CrossingPath, ModObjects.PlacementOrder);
                foreach (var copy in copies) {
                    number++;
                    var source = HierarchyPaths.Last(ModObjects.Plain(copy.CrossingPath));
                    var named = OutlinerPlaces.Places.NameAt(source, crossingPlaces[copy]);
                    copy.Node.Label = InventoryPresentationState.Numbered(named, number);
                }
            }
        }
    }
}
