// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core;
using OutlineNode = RailroaderScenePatcher.InventoryPresentationState.OutlineNode;

namespace RailroaderScenePatcher {
    // The crossings of the outliner: one node per crossing under Grade crossing.
    internal static partial class OutlinerGrouping {
        const string ControllerFamily = SceneFamilies.CrossingController, MastFamily = SceneFamilies.CrossingMast, BellFamily = SceneFamilies.CrossingBell,
            PadFamily = SceneFamilies.CrossingPad, SpanFamily = SceneFamilies.TrackSpan, TrackMarkerFamily = SceneFamilies.TrackMarker;
        static readonly Regex CrossingWord = new Regex(@"crossing", RegexOptions.IgnoreCase);
        const string Scenery = "World/Large Scenery/";
        // World, World/Large Scenery and a place's own object directly below it stop every upward walk for a crossing.
        static bool IsPlaceLevel(string path) =>
            String.IsNullOrEmpty(path) || path == "World" || path == "World/Large Scenery"
            || path.StartsWith(Scenery, StringComparison.Ordinal) && path.IndexOf('/', Scenery.Length) < 0;
        static readonly HashSet<string> CrossingEquipmentFamilies = new HashSet<string>(StringComparer.Ordinal) {
            MastFamily, BellFamily, PadFamily, CommandBand.AddedEquipmentFamily, CommandBand.AddedBellFamily
        };

        // An unprotected crossing: the crossing object that holds its crossbucks and pads, and, where crossings share
        // that object's path (Old River Rd), the pad marker ID that tells them apart.
        sealed class UnprotectedCrossing {
            internal ScenePath Crossing;
            internal string PadMarkerId;
            internal readonly List<Unit> Members = new List<Unit>();
        }

        // A Loc: object, whatever family lists it: a track marker, or a location sign (a culler and a mask, no
        // track marker), as the base map's Loc: boards are.
        static bool IsLocObject(SceneObservation r) => Last(r.Identity.Path).StartsWith(SceneClassification.LocPrefix, StringComparison.Ordinal);
        static bool IsCrossbuck(SceneObservation r) => SceneObjectRules.InFamilies(r.Family) && r.GroupPath == null && r.Category == SceneObjectCategories.GradeCrossing;
        // A track marker of a crossing, such as Crossing Pad (1): no sign and no Loc: object.
        static bool IsCrossingTrackMarker(SceneObservation r) => r.Family == TrackMarkerFamily && !IsLocObject(r) && SceneClassification.ByName(Last(r.Identity.Path))?.Category != SceneObjectCategories.Sign;
        static bool CanJoinCrossing(SceneObservation r) =>
            r != null && (CrossingEquipmentFamilies.Contains(r.Family) || IsCrossbuck(r) || IsCrossingTrackMarker(r));

        // The marker ID of a crossing pad or track marker, or the pad marker ID that names a crossbuck.
        static string MarkerIdOf(SceneObservation row) => !String.IsNullOrEmpty(row.Identity.PadMarkerId) ? row.Identity.PadMarkerId : row.MarkerId;
        static int CrossingChildRank(SceneObservation row) {
            switch (row?.Family) {
                case null: return 99;
                case MastFamily: return 0;
                case CommandBand.AddedEquipmentFamily: return 1;
                case BellFamily: return 2;
                case CommandBand.AddedBellFamily: return 3;
                case PadFamily: return 4;
                case SpanFamily: return 6;
                default: return IsCrossbuck(row) ? 0 : 5;
            }
        }
        // Inside a crossing, crossbucks, masts and bells show their own game name, without the " at <crossing>" the flat
        // list adds to tell them apart.
        static string CrossingMemberLabel(SceneObservation row, string label) =>
            row != null && !ModObjects.IsPath(row.Identity.Path) && (row.Family == MastFamily || row.Family == BellFamily || IsCrossbuck(row)) ? Last(row.Identity.Path) : label;
        static int CompareCrossingChildren(OutlineNode a, OutlineNode b) {
            var byKind = CrossingChildRank(a.Row).CompareTo(CrossingChildRank(b.Row));
            if (byKind != 0) return byKind;
            var byName = StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
            return byName != 0 ? byName : StringComparer.Ordinal.Compare(a.Row?.Identity.Path ?? a.Key, b.Row?.Identity.Path ?? b.Key);
        }
        static void SortCrossingChildren(OutlineNode node) => node.Children.Sort(CompareCrossingChildren);
        internal static string[] CrossingPartLabels(IEnumerable<SceneObservation> parts) {
            var rows = parts.Select(part => new OutlineNode { Row = part, Label = CrossingMemberLabel(part, RowName(part)) }).ToArray();
            Array.Sort(rows, CompareCrossingChildren);
            return rows.Select(row => row.Label).ToArray();
        }
        static void Join(Unit holder, Unit member) {
            member.Node.Label = CrossingMemberLabel(member.Row, member.Node.Label);
            holder.Node.Children.Add(member.Node);
            holder.Node.Count += member.Node.Count;
        }

        // A protected crossing: the crossing controller is the clickable parent row. It holds its detection spans and the
        // members below it: masts, bells, pads, added lights, gates and bells, and crossing track markers. Its own
        // crossing folder, the folder directly above it when that folder says "crossing" and holds no other controller,
        // adds the members that stand directly in that folder. No folder further up absorbs anything.
        static void GroupProtectedCrossings(BuildContext b) {
            var controllers = b.Entries.Where(e => e.Family == ControllerFamily && e.HolderPath == null).ToArray();
            var controllersPerFolder = controllers.GroupBy(c => new ScenePath(c.Identity.Scene, Parent(c.Identity.Path))).ToDictionary(g => g.Key, g => g.Count());
            string OwnFolder(SceneObservation c) {
                var folder = Parent(c.Identity.Path);
                return !IsPlaceLevel(folder) && CrossingWord.IsMatch(Last(folder)) && controllersPerFolder[new ScenePath(c.Identity.Scene, folder)] == 1 ? folder : null;
            }
            var ownFolders = controllers.ToDictionary(c => c, OwnFolder);
            SceneObservation ControllerOf(SceneObservation r) {
                if (!CanJoinCrossing(r)) return null;
                var path = r.Identity.Path;
                // A controller above the object first, the nearest one; else the controller whose own folder holds it.
                return controllers.Where(c => c.Identity.Scene == r.Identity.Scene && path.StartsWith(c.Identity.Path + "/", StringComparison.Ordinal)).OrderByDescending(c => c.Identity.Path.Length).FirstOrDefault()
                    ?? controllers.FirstOrDefault(c => c.Identity.Scene == r.Identity.Scene && ownFolders[c] != null && Parent(path) == ownFolders[c]);
            }
            var joined = new HashSet<Unit>();
            foreach (var u in b.Units.ToArray()) {
                var controller = u.Row == null ? null : ControllerOf(u.Row);
                if (controller == null) continue;
                var key = new ScenePath(controller.Identity.Scene, controller.Identity.Path);
                if (!b.ByPath.TryGetValue(key, out var holder)) holder = b.Make(controller, key, true);
                Join(holder, u);
                joined.Add(u);
            }
            b.Units.RemoveAll(joined.Contains);
            foreach (var c in b.Units.Where(u => u.Row?.Family == ControllerFamily && u.Node.Children.Count > 0)) {
                SortCrossingChildren(c.Node);
                // A controller named only "Crossing" or "Grade Crossing" shows the name of its own crossing folder.
                var own = Last(c.Row.Identity.Path);
                if (ownFolders.TryGetValue(c.Row, out var folder) && folder != null && (own.Equals("Crossing", StringComparison.OrdinalIgnoreCase) || own.Equals("Grade Crossing", StringComparison.OrdinalIgnoreCase)))
                    c.Node.Label = Last(folder);
                if (b.Diagnostics) b.Result.Crossings.Add("protected " + c.Node.Label + " (" + c.Row.Identity.Path + "): " + String.Join(", ", c.Node.Children.Select(m => m.Row.Family + " " + m.Label)));
            }
        }

        // The key of the node of the crossing whose crossing object stands at the path.
        internal static string CrossingNodeKey(string scene, string path, string padMarkerId) => "crossing\n" + scene + "\n" + path + "\n" + padMarkerId;
        // An unprotected crossing: the crossing object that holds crossbucks or pads becomes a node named with its game
        // name, holding its crossbucks, pads and crossing track markers. Crossings that share one crossing path are told
        // apart by pad marker ID: each crossbuck names its pad's marker ID, and each pad and track marker carries its own.
        // A member in a shared crossing whose ID matches no crossbuck stays in a node of the shared path alone, logged.
        // The inventory entry of the crossing object, where it is listed, is the node's row: a click on the node inspects
        // the crossing object, which moves the crossing as a whole.
        static void GroupUnprotectedCrossings(BuildContext b) {
            var crossingObjects = new HashSet<ScenePath>();
            var sharedPadIds = new Dictionary<ScenePath, HashSet<string>>();
            foreach (var e in b.Entries.Where(e => IsCrossbuck(e) || e.Family == PadFamily)) {
                var parent = Parent(e.Identity.Path);
                if (IsPlaceLevel(parent)) continue;
                var crossing = new ScenePath(e.Identity.Scene, parent);
                crossingObjects.Add(crossing);
                if (IsCrossbuck(e) && !String.IsNullOrEmpty(e.Identity.PadMarkerId)) {
                    if (!sharedPadIds.TryGetValue(crossing, out var ids)) sharedPadIds[crossing] = ids = new HashSet<string>(StringComparer.Ordinal);
                    ids.Add(e.Identity.PadMarkerId);
                }
            }
            var crossings = new Dictionary<(ScenePath, string), UnprotectedCrossing>();
            foreach (var u in b.Units) {
                var r = u.Row;
                if (r == null || !(IsCrossbuck(r) || r.Family == PadFamily || IsCrossingTrackMarker(r))) continue;
                var crossing = new ScenePath(r.Identity.Scene, Parent(r.Identity.Path));
                if (!crossingObjects.Contains(crossing)) continue;
                string padMarkerId = null;
                if (sharedPadIds.TryGetValue(crossing, out var ids)) {
                    var id = MarkerIdOf(r);
                    if (id != null && ids.Contains(id)) padMarkerId = id;
                    else if (b.Diagnostics) b.Result.Crossings.Add("unmatched in shared crossing " + crossing.Path + ": " + r.Family + " " + Last(r.Identity.Path) + " (marker id " + (id ?? "none") + ")");
                }
                if (!crossings.TryGetValue((crossing, padMarkerId), out var found)) crossings[(crossing, padMarkerId)] = found = new UnprotectedCrossing { Crossing = crossing, PadMarkerId = padMarkerId };
                found.Members.Add(u);
            }
            var joined = new HashSet<Unit>();
            var rows = b.Units.Where(u => u.Row?.Family == CrossingObjectScene.Family).GroupBy(u => (new ScenePath(u.Row.Identity.Scene, u.Row.Identity.Path), u.Row.Identity.PadMarkerId)).ToDictionary(g => g.Key, g => g.First());
            foreach (var crossing in crossings.Values.Where(c => c.Members.Count >= 2)) {
                rows.TryGetValue((crossing.Crossing, crossing.PadMarkerId), out var own);
                var node = new OutlineNode { Key = CrossingNodeKey(crossing.Crossing.Scene, crossing.Crossing.Path, crossing.PadMarkerId), Label = Last(ModObjects.Plain(crossing.Crossing.Path)), Row = own?.Row };
                var unit = new Unit { Node = node, Row = own?.Row, Members = crossing.Members, CrossingPath = crossing.Crossing.Path, CrossingScene = crossing.Crossing.Scene, CrossingPadMarkerId = crossing.PadMarkerId };
                if (own != null) { node.Count += own.Node.Count; joined.Add(own); }
                foreach (var m in crossing.Members) { Join(unit, m); joined.Add(m); }
                SortCrossingChildren(node);
                unit.Category = SceneObjectCategories.GradeCrossing;
                b.Units.Add(unit);
                if (b.Diagnostics) b.Result.Crossings.Add("unprotected " + node.Label + " (" + crossing.Crossing.Path + (crossing.PadMarkerId == null ? "" : ", pad marker " + crossing.PadMarkerId) + "): "
                    + String.Join(", ", crossing.Members.Select(m => m.Row.Family + " " + m.Node.Label)));
            }
            b.Units.RemoveAll(joined.Contains);
        }
    }
}
