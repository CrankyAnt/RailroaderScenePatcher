// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    internal interface IOutlinerScene {
        // Changes when loaded scenes or map data change so places reload.
        string WorldKey { get; }
        IHierarchyNode Facts(SceneObservation entry);
        // Map x/z bounds center from world geometry, or null if unavailable.
        double[] Bounds(SceneObservation entry);
        // Non-inventory place sources (map data, map labels, unlisted Loc: boards) at their map positions in the unpatched state.
        IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes);
        // Map x/z offset from the placement in the unpatched state (now minus then), or null if unmoved/unknown.
        double[] Displacement(SceneObservation entry);
        // The evidence the classification read before patches, or null.
        ISceneEvidence Evidence { get; }
    }

    internal static class OutlinerGrouping {
        internal static bool ByPlace { get; set; }
        internal static bool LogPending { get; set; } = true;
        internal static IOutlinerScene Scene { get; set; }
        static readonly LogOnce warnings = new LogOnce();
        // One warning per failure kind so 1,900-object failures do not spam the log.
        internal static void WarnOnce(string kind, string message) => warnings.Warning(kind, "The scene object outliner is missing information: " + message + ". " + PatcherLog.ReportToAuthor);

        internal readonly struct ScenePath : IEquatable<ScenePath> {
            internal readonly string Scene, Path;
            internal ScenePath(string scene, string path) { Scene = scene; Path = path; }
            public bool Equals(ScenePath other) => Scene == other.Scene && Path == other.Path;
            public override bool Equals(object other) => other is ScenePath path && Equals(path);
            public override int GetHashCode() => ((Scene?.GetHashCode() ?? 0) * 397) ^ (Path?.GetHashCode() ?? 0);
            public override string ToString() => Scene + "\n" + Path;
        }
        sealed class Unit {
            internal OutlineNode Node;
            internal SceneObservation Row;
            internal List<Unit> Members = new List<Unit>();
            internal string Category, Kind, Place, CrossingPath, CrossingScene, CrossingPadMarkerId;
        }
        // Focus/frame proxy for controllerless crossings; PadMarkerId disambiguates crossings sharing one path.
        internal sealed class GroupNode { internal string Label; internal double[] Point; internal TargetIdentity Identity; internal SceneObservation Member; internal IReadOnlyList<SceneObservation> Members = Array.Empty<SceneObservation>(); }
        internal sealed class Result {
            internal IReadOnlyList<OutlineNode> Tops;
            internal SignGroups Signs;
            internal int Listed, Unplaced;
            internal List<HiddenRow> Hidden = new List<HiddenRow>();
            internal List<string> CatchAll = new List<string>();
            internal List<string> Violations = new List<string>();
            internal List<string> InspectionOnlyRows = new List<string>();
            internal List<string> Crossings = new List<string>();
            // Crossing nodes without an inventory row, keyed by CrossingNodeKey.
            internal Dictionary<string, GroupNode> GroupNodes = new Dictionary<string, GroupNode>(StringComparer.Ordinal);
            // Cached (category, kind, place) tuple per row for tooltips.
            internal Dictionary<SceneObservation, string[]> Shown = new Dictionary<SceneObservation, string[]>();
        }
        sealed class BuildContext {
            internal IReadOnlyList<SceneObservation> Rows, Entries;
            internal SignGroups Signs;
            internal string Search;
            internal bool Narrowed, PlaceView, Diagnostics;
            internal Func<SceneObservation, double[]> TrackPoint;
            internal readonly Result Result = new Result();
            internal readonly List<Unit> Units = new List<Unit>();
            internal readonly Dictionary<ScenePath, Unit> ByPath = new Dictionary<ScenePath, Unit>();
            internal readonly Dictionary<ScenePath, SceneObservation> RootEntries = new Dictionary<ScenePath, SceneObservation>();
            internal readonly HashSet<SceneObservation> Hidden = new HashSet<SceneObservation>();
            internal Unit Make(SceneObservation row, ScenePath at, bool context) {
                var label = row == null ? Last(at.Path) : OwnName(row);
                var kind = row == null ? SceneClassification.Class(SceneObjectCategories.Unclassified, null) : ClassOf(Signs, row);
                var unit = new Unit { Row = row, Category = kind.Category, Kind = kind.Kind,
                    Node = new OutlineNode { Key = at + (row?.Identity.PadMarkerId == null ? "" : "\n" + row.Identity.PadMarkerId), Label = label, Row = row, Context = context } };
                Units.Add(unit);
                if (!ByPath.ContainsKey(at)) ByPath[at] = unit;
                return unit;
            }
        }
        static IReadOnlyList<OutlineNode> lastTops;
        static HashSet<string> kindCategories = new HashSet<string>(StringComparer.Ordinal);
        static IReadOnlyList<SceneObservation> wholeFrom;
        static BuildContext wholeContext;
        static bool wholeDiagnostics;
        static IReadOnlyDictionary<string, string> crossingNames = new Dictionary<string, string>(StringComparer.Ordinal);

        static string Last(string path) => path.Substring(path.LastIndexOf('/') + 1);
        // A part of a dissolved group is named like any object of its own, without the group's name. The outliner build
        // computes the groups first, so the cached groups belong to the rows being named.
        static bool NamedAsPart(SceneObservation row) =>
            row.GroupPath != null && (signs == null || !signs.DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, row.GroupPath)));
        // Parts include their group prefix; mod-added objects use computed display names instead of raw hierarchy paths.
        internal static string RowName(SceneObservation row) => NamedAsPart(row) && !ModObjects.IsPath(row.Identity.Path) ? InventoryPresentationState.PartLabel(row) : OwnName(row);

        static string OwnName(SceneObservation row) => modObjectNames.TryGetValue(row, out var modName) ? modName
            : NamedAsPart(row) || row.GroupPath == null && row.PatcherOwnedSpan ? InventoryPresentationState.Name(row)
            : InventoryPresentationState.SharedPathNames.TryGetValue(row, out var numbered) ? numbered : Last(row.Identity.Path);

        static IReadOnlyDictionary<SceneObservation, string> modObjectNames = new Dictionary<SceneObservation, string>();
        internal static string InspectorName(SceneObservation entry, SceneInventory? inventory, Func<SceneObservation, double[]?> trackPoint) {
            var path = entry.Identity.Path;
            if (ModObjects.IsPath(path)) {
                Prepare(inventory?.Entries, trackPoint);
                if (modObjectNames.TryGetValue(entry, out var name)) return name;
            }
            if (IsCrossbuck(entry) && ModObjects.IsPath(Parent(path))) return Last(path);
            return entry.DisplayName;
        }
        internal static string InspectorPath(SceneObservation entry, SceneInventory? inventory, Func<SceneObservation, double[]?> trackPoint) {
            var path = entry.Identity.Path;
            var parent = Parent(path);
            if (!IsCrossbuck(entry) || !ModObjects.IsPath(parent)) return path;
            if (inventory != null) {
                Prepare(inventory.Entries, trackPoint);
                PrepareWhole(inventory.Entries, trackPoint);
                var key = CrossingNodeKey(entry.Identity.Scene, parent, entry.Identity.PadMarkerId);
                if (crossingNames.TryGetValue(key, out var crossing))
                    return Parent(parent) + "/" + crossing + "/" + Last(path);
            }
            return ModObjects.Plain(path);
        }
        static void NameModObjects(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?> trackPoint) {
            var names = new Dictionary<SceneObservation, string>();
            if (entries.Any(e => ModObjects.IsPath(e.Identity.Path))) {
                var hidden = SignGroupsFor(entries).Hidden;
                var groups = entries.Where(e => !hidden.Contains(e) && !SceneObjectRules.SpanWithoutRow(e))
                    .GroupBy(e => {
                        var kind = ClassOf(e);
                        // A crossing's kind spans its masts, bell and pads; copies number among their own family.
                        return (kind.Category, Kind: kind.Category == SceneObjectCategories.GradeCrossing ? e.Family : kind.Kind ?? e.Family);
                    })
                    .Where(kind => kind.Any(e => ModObjects.IsPath(e.Identity.Path)))
                    .SelectMany(kind => kind.GroupBy(e => PlaceOf(e, trackPoint)));
                foreach (var group in groups) {
                    // Map objects keep their own names and reserve the lowest sequence numbers.
                    var number = group.Count(e => !ModObjects.Within(e.Identity.Path));
                    foreach (var entry in group.Where(e => ModObjects.IsPath(e.Identity.Path))
                        .OrderBy(e => e.Identity.Scene, StringComparer.Ordinal).ThenBy(e => e.Identity.Path, ModObjects.PlacementOrder)) {
                        // Teleport-named spawn points keep their teleport label like map spawns.
                        var teleport = SpawnPoints.TeleportName(entry);
                        if (teleport != null) { names[entry] = teleport; continue; }
                        var source = Last(ModObjects.Plain(entry.Identity.Path));
                        names[entry] = InventoryPresentationState.Numbered(places.NameAt(source, group.Key), ++number);
                    }
                }
            }
            modObjectNames = names;
        }
        // Assign west-to-east sequence numbers (SharedPathSequence) using map positions in the unpatched state.
        static void NumberSharedPaths(IReadOnlyList<SceneObservation> entries) {
            var names = new Dictionary<SceneObservation, string>();
            foreach (var group in entries.Where(e => e.GroupPath == null).GroupBy(e => e.Identity.Scene + "|" + e.Identity.Path + "|" + e.Identity.Component).Where(g => g.Count() > 1)) {
                var rows = group.ToArray();
                var points = rows.Select(r => r.GamePosition != null && r.GamePosition.Count >= 2 ? new[] { r.GamePosition[0], r.GamePosition[1] }
                    : HasPosition(r) ? new[] { r.Position[0], r.Position[2] } : new[] { 0.0, 0.0 }).ToArray();
                var numbers = SharedPathSequence.Numbers(points, places);
                for (var i = 0; i < rows.Length; i++) names[rows[i]] = InventoryPresentationState.Numbered(Last(rows[i].Identity.Path), numbers[i]);
            }
            InventoryPresentationState.SharedPathNames = names;
        }
        static string Parent(string path) { var at = path.LastIndexOf('/'); return at < 0 ? null : path.Substring(0, at); }
        static string Round(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture);

        // Hide non-editable sign holders that have no parts of their own; editable holders keep their row.
        internal sealed class SignGroups {
            internal readonly HashSet<SceneObservation> Hidden = new HashSet<SceneObservation>();
            internal readonly HashSet<ScenePath> Movable = new HashSet<ScenePath>();
            // Groups that hold exactly one part in range and no geometry of their own outside their listed parts.
            internal readonly HashSet<SceneObservation> Dissolved = new HashSet<SceneObservation>();
            internal readonly Dictionary<ScenePath, SceneObservation> DissolvedAt = new Dictionary<ScenePath, SceneObservation>();
            // Listed top scene objects, the only groups a separate part can be split from.
            internal readonly Dictionary<ScenePath, SceneObservation> Tops = new Dictionary<ScenePath, SceneObservation>();
            // The map's parts by path, the sources a Duplicate copy of a part can stand for; null where two parts share a path.
            internal readonly Dictionary<ScenePath, SceneObservation> Parts = new Dictionary<ScenePath, SceneObservation>();
        }
        static IReadOnlyList<SceneObservation> signsFrom;
        static SignGroups signs = new SignGroups();
        static SignGroups SignGroupsFor(IReadOnlyList<SceneObservation> entries) {
            if (ReferenceEquals(signsFrom, entries)) return signs;
            var groups = new SignGroups();
            var markers = new List<SceneObservation>();
            var groupsWithParts = new HashSet<ScenePath>();
            for (var i = 0; i < entries.Count; i++) {
                var e = entries[i];
                if (e.FamilyId == FamilyId.TrackMarker) markers.Add(e);
                if (e.GroupPath != null) groupsWithParts.Add(new ScenePath(e.Identity.Scene, e.GroupPath));
            }
            if (markers.Count != 0) {
                for (var i = 0; i < entries.Count; i++) {
                    var group = entries[i];
                    if (group.FamilyId != FamilyId.SceneObject || group.GroupPath != null) continue;
                    var below = group.Identity.Path + "/";
                    var hasMarker = false;
                    for (var m = 0; m < markers.Count; m++) {
                        var marker = markers[m];
                        if (marker.Identity.Scene == group.Identity.Scene && marker.Identity.Path.StartsWith(below, StringComparison.Ordinal)) { hasMarker = true; break; }
                    }
                    if (!hasMarker) continue;
                    if (group.Identity.Structure == SceneObjects.Structure) {
                        groups.Movable.Add(new ScenePath(group.Identity.Scene, group.Identity.Path));
                        continue;
                    }
                    if (group.Identity.Structure != null) continue;
                    if (!groupsWithParts.Contains(new ScenePath(group.Identity.Scene, group.Identity.Path))) groups.Hidden.Add(group);
                }
            }
            foreach (var e in entries) {
                if ((e.GroupPath == null && !e.SeparatePart) || ModObjects.Within(e.Identity.Path)) continue;
                var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
                groups.Parts[at] = groups.Parts.ContainsKey(at) ? null : e;
            }
            DissolveOnePartGroups(entries, groups);
            signsFrom = entries;
            signs = groups;
            return groups;
        }
        // A top without geometry of its own that holds exactly one part in range is no group, whether the group range
        // split the others off or the game holds only that one part: the outliner lists the part as an object of its own,
        // beside any split-off parts. Geometry below the top that no listed part holds, such as an animated model under a
        // culler-only wrapper, is the top's own and keeps the group. A group with no part left keeps its row, so its own
        // modification stays visible and removable.
        static void DissolveOnePartGroups(IReadOnlyList<SceneObservation> entries, SignGroups groups) {
            var tops = groups.Tops;
            foreach (var e in entries)
                if (e.GroupPath == null && e.HolderPath == null && !e.SeparatePart && e.FamilyId == FamilyId.SceneObject) {
                    var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
                    if (!tops.ContainsKey(at)) tops[at] = e;
                }
            if (tops.Count == 0) return;
            var members = new Dictionary<ScenePath, int>();
            foreach (var e in entries) {
                // Separate parts are outside the range; their own membership root is recorded in SeparateFrom.
                if (e.SeparatePart) continue;
                var group = GroupPathOf(groups, e);
                if (group == null) continue;
                var key = new ScenePath(e.Identity.Scene, group);
                members.TryGetValue(key, out var count);
                members[key] = count + 1;
            }
            HashSet<ScenePath> listed = null;
            foreach (var member in members) {
                if (member.Value != 1 || !tops.TryGetValue(member.Key, out var top)) continue;
                if (listed == null) { listed = new HashSet<ScenePath>(); foreach (var e in entries) listed.Add(new ScenePath(e.Identity.Scene, e.Identity.Path)); }
                if (ReadFacts(top, node => HasOwnGeometry(node, member.Key, listed))) continue;
                groups.Dissolved.Add(top);
                groups.DissolvedAt[member.Key] = top;
            }
        }
        // The top's own node, or a serialized node below it outside every listed row's subtree, has presence.
        static bool HasOwnGeometry(IHierarchyNode top, ScenePath at, HashSet<ScenePath> listed) {
            if (top == null) return false;
            if (SceneObjectRules.Present(top)) return true;
            bool Below(IHierarchyNode node, string path) {
                foreach (var child in node.Children) {
                    var childPath = path + "/" + child.Name;
                    if (listed.Contains(new ScenePath(at.Scene, childPath))) continue;
                    if (child.Serialized && SceneObjectRules.Present(child) || Below(child, childPath)) return true;
                }
                return false;
            }
            return Below(top, at.Path);
        }
        // Track markers keep their own family/rules but group under their nearest movable sign group for navigation.
        // A part left in a dissolved group has no group: the player edits the part itself.
        internal static string? GroupPathOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
            entries == null || row == null ? row?.GroupPath : MemberGroupOf(SignGroupsFor(entries), row);
        // The game's group for edit rules (bridge kind, use, terrain), whatever the outliner shows.
        internal static string? GameGroupPathOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
            entries == null || row == null ? row?.GroupPath : GroupPathOf(SignGroupsFor(entries), row);
        // A separate part shows its group only when it was split from a listed group that still stands;
        // crossing equipment splits from a holder or controller, which is no group.
        internal static bool ShowsSeparateGroup(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) {
            if (entries == null || row?.SeparateFrom == null) return false;
            var groups = SignGroupsFor(entries); var at = new ScenePath(row.Identity.Scene, row.SeparateFrom);
            return groups.Tops.ContainsKey(at) && !groups.DissolvedAt.ContainsKey(at);
        }
        // A separate part split from a dissolved group is an object of its own; it has no group to show or select.
        internal static bool SplitFromDissolved(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
            entries != null && row?.SeparateFrom != null && SignGroupsFor(entries).DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, row.SeparateFrom));
        // A part of a dissolved group, or a part split from one, is an object of its own and reads like one everywhere.
        internal static bool StandsAlone(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
            row != null && (row.SeparatePart ? SplitFromDissolved(entries, row) : DissolvedGroupOf(entries, row) != null);
        // The paths of dissolved groups, for diagnostics that must agree with the outliner.
        internal static bool IsDissolvedPath(IReadOnlyList<SceneObservation> entries, string scene, string path) =>
            entries != null && scene != null && path != null && SignGroupsFor(entries).DissolvedAt.ContainsKey(new ScenePath(scene, path));
        // Dissolved groups are offered nowhere, neither in the outliner nor in the world.
        internal static bool IsDissolved(IReadOnlyList<SceneObservation> entries, SceneObservation row) =>
            entries != null && row != null && SignGroupsFor(entries).Dissolved.Contains(row);
        // The dissolved group whose part this row is; its modifications show on this row, the only one left for it.
        internal static SceneObservation? DissolvedGroupOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) {
            if (entries == null || row == null || row.SeparatePart) return null;
            var groups = SignGroupsFor(entries);
            var path = GroupPathOf(groups, row);
            return path != null && groups.DissolvedAt.TryGetValue(new ScenePath(row.Identity.Scene, path), out var group) ? group : null;
        }
        static string MemberGroupOf(SignGroups groups, SceneObservation row) {
            var path = GroupPathOf(groups, row);
            return path != null && groups != null && groups.DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, path)) ? null : path;
        }
        static string GroupPathOf(SignGroups groups, SceneObservation row) {
            if (groups == null || row?.FamilyId != FamilyId.TrackMarker || row.GroupPath != null || row.SeparatePart) return row?.GroupPath;
            for (var path = Parent(row.Identity.Path); path != null; path = Parent(path))
                if (groups.Movable.Contains(new ScenePath(row.Identity.Scene, path))) return path;
            return null;
        }
        // Track spans are hidden; runtime ops-data spans never enter the inventory.
        internal static int HiddenCount(IReadOnlyList<SceneObservation> entries) {
            if (entries == null) return 0;
            var groups = SignGroupsFor(entries);
            return groups.Hidden.Count + groups.Dissolved.Count(e => !groups.Hidden.Contains(e)) + entries.Count(SceneObjectRules.SpanWithoutRow);
        }
        internal static string Summary(Result result, IReadOnlyList<SceneObservation> entries) =>
            result.Listed.ToString(CultureInfo.InvariantCulture) + " of " + Math.Max(0, (entries?.Count ?? 0) - HiddenCount(entries)).ToString(CultureInfo.InvariantCulture) + " objects";

        static string cachedWorldKey;
        static bool placesBuiltWithEntries;
        static IReadOnlyList<SceneObservation> preparedEntries;
        static ScenePlaces places;
        static string placesLine;
        // Keyed by observation reference; edits replace observations so entries never go stale.
        static Dictionary<SceneObservation, ScenePlace> placeCache;
        static Dictionary<SceneObservation, double[]> measured, placed;
        static Dictionary<SceneObservation, SceneClass> classCache;
        static Dictionary<SceneObservation, string> searchTags;

        // Reset all world- and observation-level caches on refresh.
        internal static void InvalidatePlaces() {
            cachedWorldKey = null; placesBuiltWithEntries = false; preparedEntries = null;
            places = null; placeCache = null; measured = null; placed = null; classCache = null; searchTags = null; wholeFrom = null; wholeContext = null; wholeDiagnostics = false; signsFrom = null; signs = new SignGroups();
        }
        static bool HasPosition(SceneObservation e) => e.Position != null && e.Position.Count >= 3;
        static bool Finite(double x, double z) => !Double.IsNaN(x) && !Double.IsNaN(z) && !Double.IsInfinity(x) && !Double.IsInfinity(z);
        // Starter placements act at their resolved track point, not their transform.
        static bool UsesTrackPoint(FamilyId family) => FamilyDescriptors.ById(family)?.UsesTrackPoint == true;
        // Position fallback order: track point (when used) -> scene bounds -> observed transform position.
        static double[] Measure(SceneObservation e, Func<SceneObservation, double[]?> trackPoint) {
            if (e == null) return null;
            if (measured.TryGetValue(e, out var known)) return known;
            double[] result = null;
            if (trackPoint != null && UsesTrackPoint(e.FamilyId)) {
                try {
                    var point = trackPoint(e);
                    if (point != null && point.Length >= 2 && Finite(point[0], point[1])) result = new[] { point[0], point[1] };
                } catch (Exception ex) when (!(ex is OutOfMemoryException)) { WarnOnce("track point", "The patcher couldn't find an object's track position. To assign a place, the outliner will try its visible shape or its position: " + PatcherLog.Reason(ex, useBaseException: true)); }
            }
            if (result == null && Scene != null) {
                try { result = Scene.Bounds(e); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { WarnOnce("bounds", "The patcher couldn't read an object's shape. The outliner uses its position to assign a place: " + PatcherLog.Reason(ex, useBaseException: true)); }
            }
            if (result == null && HasPosition(e) && Finite(e.Position[0], e.Position[2])) result = new[] { e.Position[0], e.Position[2] };
            return measured[e] = result;
        }
        // The map position in the unpatched state, so moving an object does not reassign its original place source.
        static double[] Placed(SceneObservation e, Func<SceneObservation, double[]?> trackPoint) {
            if (e == null) return null;
            if (placed.TryGetValue(e, out var known)) return known;
            var at = Measure(e, trackPoint);
            double[] by = null;
            if (at != null && Scene != null) {
                try { by = Scene.Displacement(e); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { WarnOnce("displacement", "The patcher couldn't read an object's position before scene patches. The outliner uses its current position instead: " + PatcherLog.Reason(ex, useBaseException: true)); }
            }
            return placed[e] = at == null || by == null || by.Length < 2 || !Finite(by[0], by[1]) ? at : new[] { at[0] - by[0], at[1] - by[1] };
        }
        static T ReadFacts<T>(SceneObservation e, Func<IHierarchyNode, T> read) {
            try { return read(Scene?.Facts(e)); }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                WarnOnce("facts", "The patcher couldn't read the details it uses to classify an object: " + PatcherLog.Reason(ex, useBaseException: true));
                return read(null);
            }
        }
        static SceneClass ClassOf(SceneObservation e) {
            if (classCache.TryGetValue(e, out var known)) return known;
            return classCache[e] = ReadFacts(e, node => SceneObjectRules.ClassOf(e, node, Scene?.Evidence));
        }
        // The class a row is listed under. A separate part, split off by the group range or dragged out, and the one part
        // left in a dissolved group are objects of their own that keep their game group's category (SeparatePartClass).
        // It needs no place names, so it leaves the outliner's prepared names alone.
        internal static SceneClass ListedClass(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            return ClassOf(SignGroupsFor(entries ?? Array.Empty<SceneObservation>()), row);
        }
        static SceneClass ClassOf(SignGroups groups, SceneObservation e) {
            var own = ClassOf(e);
            if (groups == null || e == null || e.HolderPath != null) return own;
            SceneObservation complex = null;
            if (e.SeparatePart) {
                if (e.SeparateFrom == null) return own;
                var at = new ScenePath(e.Identity.Scene, e.SeparateFrom);
                groups.Tops.TryGetValue(at, out complex);
            } else {
                var path = GroupPathOf(groups, e);
                if (path == null) {
                    // A Duplicate copy of a part keeps its source's category and kind, also where the source keeps its group's. A source
                    // within its standing group has the group's category, and its own kind only where its own category is the same.
                    var source = SourcePart(groups, e);
                    if (source == null) return own;
                    var sourceGroup = GroupPathOf(groups, source);
                    if (sourceGroup != null && !groups.DissolvedAt.ContainsKey(new ScenePath(source.Identity.Scene, sourceGroup))
                        && groups.Tops.TryGetValue(new ScenePath(source.Identity.Scene, sourceGroup), out var standing) && standing != null)
                        return SceneObjectRules.SeparatePartClass(ClassOf(standing), own);
                    return ClassOf(groups, source);
                }
                if (!groups.DissolvedAt.TryGetValue(new ScenePath(e.Identity.Scene, path), out complex)) return own;
            }
            return complex == null ? own : SceneObjectRules.SeparatePartClass(ClassOf(complex), own);
        }
        // The map's part a mod object was duplicated from, through a chain of copies, or null.
        static SceneObservation SourcePart(SignGroups groups, SceneObservation copy) {
            if (groups.Parts.Count == 0 || !ModObjects.IsPath(copy.Identity.Path)) return null;
            var path = ReadFacts(copy, node => {
                if (node?.Source == null) return null;
                var names = new List<string>();
                for (var at = UnpatchedState.Of(node); at != null; at = at.Parent) names.Add(at.Name);
                names.Reverse();
                return String.Join("/", names);
            });
            return path != null && groups.Parts.TryGetValue(new ScenePath(copy.Identity.Scene, path), out var source) ? source : null;
        }
        static ScenePlace PlaceOf(SceneObservation e, Func<SceneObservation, double[]?> trackPoint) {
            if (e == null) return null;
            if (placeCache.TryGetValue(e, out var cached)) return cached;
            return placeCache[e] = places.Of(e.Identity.Path, Measure(e, trackPoint), Placed(e, trackPoint));
        }
        // Places are built once per loaded world; observation caches refresh only on new snapshots.
        static void Prepare(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?> trackPoint) {
            entries = entries ?? Array.Empty<SceneObservation>();
            if (places != null && ReferenceEquals(preparedEntries, entries)) return;
            string worldKey = null;
            try { worldKey = Scene?.WorldKey; }
            catch (Exception e) when (!(e is OutOfMemoryException)) { WarnOnce("world", "The patcher couldn't identify the loaded world: " + PatcherLog.Reason(e, useBaseException: true)); }
            var hasEntries = entries.Count > 0;
            if (places != null && cachedWorldKey == worldKey && (placesBuiltWithEntries || !hasEntries)) {
                preparedEntries = entries;
                NumberSharedPaths(entries);
                NameModObjects(entries, trackPoint);
                TrimObservationCaches(entries);
                return;
            }
            cachedWorldKey = worldKey; placesBuiltWithEntries = hasEntries; preparedEntries = entries;
            placeCache = new Dictionary<SceneObservation, ScenePlace>(); measured = new Dictionary<SceneObservation, double[]>(); placed = new Dictionary<SceneObservation, double[]>();
            classCache = new Dictionary<SceneObservation, SceneClass>(); searchTags = new Dictionary<SceneObservation, string>();
            var notes = new List<string>();
            var sources = new List<PlaceSource>();
            if (hasEntries && Scene != null) {
                try { sources.AddRange(Scene.PlaceSources(entries, notes)); }
                catch (Exception e) when (!(e is OutOfMemoryException)) { notes.Add("The patcher couldn't read the world's places: " + PatcherLog.Reason(e, useBaseException: true)); }
            }
            // Use map positions in the unpatched state so scene edits never shift place origins.
            var tops = entries.Where(e => e.GroupPath == null && e.HolderPath == null && !SceneObjectRules.SpanWithoutRow(e)).ToArray();
            var topPaths = new HashSet<string>(tops.Select(e => e.Identity.Path), StringComparer.Ordinal);
            foreach (var e in tops) sources.AddRange(ScenePlaces.SourcesOf(e.Identity.Path, Placed(e, trackPoint), topPaths));
            places = ScenePlaces.From(sources);
            NumberSharedPaths(entries);
            NameModObjects(entries, trackPoint);
            placesLine = String.Join(" | ", places.All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p =>
                p.Name + " [" + p.From + "] {" + String.Join("; ", p.Names) + "} " + String.Join(" ", p.Points.Select(at => "@" + Round(at[0]) + "," + Round(at[1]))) + (p.PointsFrom == null ? "" : " (" + p.PointsFrom + ")")))
                + (notes.Count == 0 ? "" : " Problems reading places: " + String.Join("; ", notes));
        }
        // Prune stale observation keys after edits replace entries beyond cache slack.
        static void TrimObservationCaches(IReadOnlyList<SceneObservation> entries) {
            if (measured.Count <= entries.Count * 2 + 500) return;
            var live = new HashSet<SceneObservation>(entries);
            foreach (var cache in new IDictionary[] { measured, placed, placeCache, classCache, searchTags }) {
                var stale = cache.Keys.Cast<SceneObservation>().Where(k => !live.Contains(k)).ToArray();
                foreach (var key in stale) cache.Remove(key);
            }
        }

        // Indexes category, kind, crossing name, and place aliases so search matches grouping metadata.
        static string GroupingSearchText(SceneObservation e, Func<SceneObservation, double[]?> trackPoint) {
            if (searchTags.TryGetValue(e, out var cached)) return cached;
            var found = e.GroupPath == null && e.HolderPath == null ? ClassOf(SignGroupsFor(preparedEntries), e) : null;
            var place = e.GroupPath == null && e.HolderPath == null ? PlaceOf(e, trackPoint) : null;
            var crossing = CanJoinCrossing(e) ? Last(Parent(e.Identity.Path) ?? "") : null;
            var text = String.Join(" ", new[] { found?.Category, found?.Kind, crossing }.Concat(place?.Names ?? new string[0]).Where(s => !String.IsNullOrEmpty(s)));
            return searchTags[e] = text;
        }
        // The row's shown name covers the numbers the outliner adds, such as a shared path's "(2)" and a copy's name.
        static bool MatchesGrouping(SceneObservation e, string search, Func<SceneObservation, double[]?> trackPoint) =>
            !String.IsNullOrEmpty(search) && (GroupingSearchText(e, trackPoint).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || RowName(e).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

        internal static IReadOnlyList<SceneObservation> Rows(SceneInventory? inventory, string search, OutlinerFilter filter, Func<SceneObservation, bool>? changed, Func<SceneObservation, double[]?> trackPoint) {
            if (inventory == null) return Array.Empty<SceneObservation>();
            Prepare(inventory.Entries, trackPoint);
            var hasSearch = !String.IsNullOrEmpty(search);
            var matched = hasSearch ? new HashSet<SceneObservation>(inventory.Search(search)) : null;
            return inventory.Entries.Where(entry => !SceneObjectRules.SpanWithoutRow(entry) && InventoryPresentationState.Passes(entry, filter, changed) && (!hasSearch || matched.Contains(entry) || MatchesGrouping(entry, search, trackPoint))).ToArray();
        }

        // Kind levels and copied-crossing names depend on the full inventory regardless of active filters.
        static void PrepareWhole(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?> trackPoint) {
            if (ReferenceEquals(wholeFrom, entries) && wholeContext != null && (!LogPending || wholeDiagnostics)) return;
            wholeTrackPoint = trackPoint; wholeCrossings = null; wholeListed = null;
            var diagnostics = LogPending;
            var whole = Shape(new BuildContext { Rows = entries, Entries = entries, Signs = SignGroupsFor(entries), Search = "", Diagnostics = diagnostics, TrackPoint = trackPoint });
            kindCategories = OutlineTree.KindCategories(whole.Units.Select(Entry));
            crossingNames = whole.Units.Where(u => ModObjects.IsPath(u.CrossingPath)).ToDictionary(u => u.Node.Key, u => u.Node.Label, StringComparer.Ordinal);
            wholeContext = whole;
            wholeDiagnostics = diagnostics;
            wholeFrom = entries;
        }

        // Builds the places and the whole outliner for a scan's entries before they replace the shown ones, one part per
        // step, so the first draw after the scan finds them built instead of building them in the frame that lays out the
        // window. The caches are keyed by the entries, so the draw of these entries reads the same results. A failure
        // clears the caches and leaves the work to that draw, which reports it.
        internal static IEnumerable<object> Prepared(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?> trackPoint) {
            if (entries == null || !Attempt(() => Prepare(entries, trackPoint))) yield break;
            yield return null;
            Attempt(() => PrepareWhole(entries, trackPoint));
            yield return null;
        }
        static bool Attempt(Action work) {
            try { work(); return true; }
            catch (Exception e) when (!(e is OutOfMemoryException)) { InvalidatePlaces(); return false; }
        }

        // The crossing a part is listed under: Row is its controller or its crossing object. A crossing without a
        // controller and without a row of its own is opened through its outliner node instead.
        internal sealed class CrossingHolder { internal string Label, Path, NodeKey; internal SceneObservation Row; internal GroupNode Node; }
        static Func<SceneObservation, double[]> wholeTrackPoint;
        static Dictionary<SceneObservation, CrossingHolder> wholeCrossings;
        // Reads the outliner of the whole inventory, so a search or filter never hides a part's crossing.
        // Detection spans have no row and so no way back of their own.
        internal static CrossingHolder? CrossingOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? part) {
            if (entries == null || part == null || part.GroupPath != null) return null;
            if (!ReferenceEquals(wholeFrom, entries) || wholeContext == null) {
                if (wholeTrackPoint == null) return null;
                Prepare(entries, wholeTrackPoint);
                PrepareWhole(entries, wholeTrackPoint);
            }
            if (wholeCrossings == null) {
                wholeCrossings = new Dictionary<SceneObservation, CrossingHolder>();
                foreach (var u in wholeContext.Units) {
                    if (u.Row?.FamilyId != FamilyId.CrossingController && u.CrossingPath == null) continue;
                    var holder = new CrossingHolder { Label = u.Node.Label, Path = u.CrossingPath ?? u.Row.Identity.Path, NodeKey = u.Node.Key, Row = u.Row, Node = u.Row == null ? GroupNodeOf(u) : null };
                    foreach (var child in u.Node.Children) if (child.Row != null && !ReferenceEquals(child.Row, u.Row)) wholeCrossings[child.Row] = holder;
                }
            }
            return wholeCrossings.TryGetValue(part, out var found) ? found : null;
        }
        static Dictionary<SceneObservation, string> wholeListed;
        // The category and kind under which the outliner of the whole inventory lists a row, as its tree shows them: a part
        // under its group's, a crossing's parts under Grade crossing, a kind only where the category has kind folders.
        // The units take ListedClass, so separate parts and copies agree with the tree. Null for a row the outliner doesn't list.
        internal static string? ListedLine(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) {
            if (entries == null || row == null) return null;
            if (!ReferenceEquals(wholeFrom, entries) || wholeContext == null) {
                if (wholeTrackPoint == null) return null;
                Prepare(entries, wholeTrackPoint);
                PrepareWhole(entries, wholeTrackPoint);
            }
            if (wholeListed == null) {
                wholeListed = new Dictionary<SceneObservation, string>();
                foreach (var u in wholeContext.Units) {
                    var kind = kindCategories.Contains(u.Category) ? u.Kind : null;
                    var line = kind == null ? u.Category : u.Category + " / " + kind;
                    void Walk(OutlineNode node) {
                        if (node.Row != null && !wholeListed.ContainsKey(node.Row)) wholeListed[node.Row] = line;
                        foreach (var child in node.Children) Walk(child);
                    }
                    Walk(u.Node);
                }
            }
            return wholeListed.TryGetValue(row, out var found) ? found : null;
        }
        static GroupNode GroupNodeOf(Unit u) => new GroupNode { Label = u.Node.Label, Point = Centre(u),
            Identity = u.CrossingScene == null ? null : CrossingObjectScene.Identity(u.CrossingScene, u.CrossingPath, u.CrossingPadMarkerId), Member = u.Members.Select(m => m.Row).FirstOrDefault(r => r != null), Members = u.Members.Select(m => m.Row).Where(r => r != null).ToArray() };

        internal static Result Build(IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation>? inventory, string search, bool narrowed, Func<SceneObservation, double[]?> trackPoint) {
            // Clear lastTops first so a failed build leaves no stale tree for FitLabels.
            lastTops = null;
            var entries = inventory ?? rows ?? Array.Empty<SceneObservation>();
            Prepare(entries, trackPoint);
            var signGroups = SignGroupsFor(entries);
            PrepareWhole(entries, trackPoint);
            var diagnostics = LogPending;
            var placeView = ByPlace;
            List<Unit> units;
            Result result;
            var whole = !narrowed && rows != null && wholeContext != null && (rows.Count == entries.Count || AllRowsBut(rows, entries));
            var withoutSpans = whole && rows.Count != entries.Count;
            if (whole) {
                units = wholeContext.Units;
                result = new Result();
                if (diagnostics) {
                    // Rows that leave out the track spans never held them, so their hidden list has no span lines.
                    result.Hidden.AddRange(withoutSpans ? wholeContext.Result.Hidden.Where(row => row.Reason != HiddenReason.TrackSpan) : wholeContext.Result.Hidden);
                    result.Crossings.AddRange(wholeContext.Result.Crossings);
                    result.InspectionOnlyRows.AddRange(wholeContext.Result.InspectionOnlyRows);
                }
            } else {
                var shaped = Shape(new BuildContext { Rows = rows ?? Array.Empty<SceneObservation>(), Entries = entries, Signs = signGroups, Search = search, Narrowed = narrowed, PlaceView = placeView, Diagnostics = diagnostics, TrackPoint = trackPoint }, crossingNames);
                units = shaped.Units;
                result = shaped.Result;
            }
            var shown = units.Select(Entry).ToArray();
            var tops = placeView ? OutlineTree.ByPlace(shown, kindCategories) : OutlineTree.ByCategory(shown, kindCategories);
            foreach (var u in units) {
                Remember(result, u.Node, u);
                if (u.Row == null && u.CrossingPath != null) result.GroupNodes[u.Node.Key] = GroupNodeOf(u);
            }
            result.Tops = lastTops = tops;
            result.Signs = signGroups;
            result.Listed = tops.Sum(t => t.Count);
            result.Unplaced = tops.Where(t => t.Placeless || (t.Level == OutlineLevel.Category && t.Label == SceneObjectCategories.Unclassified)).Sum(t => t.Count);
            if (diagnostics) {
                result.CatchAll.AddRange(units.Where(u => u.Place == null || u.Category == SceneObjectCategories.Unclassified).Select(Describe));
                result.Violations.AddRange(OutlineTree.Violations(tops, placeView, places.All.Select(p => p.Name)));
            }
            return result;
        }
        // True when the rows are every entry except the track spans, as Rows gives them with no search or filter: the whole
        // outliner already hides the spans, so it is the tree these rows build.
        static bool AllRowsBut(IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> entries) {
            var spans = 0;
            for (var i = 0; i < entries.Count; i++) if (SceneObjectRules.SpanWithoutRow(entries[i])) spans++;
            if (spans == 0 || rows.Count != entries.Count - spans) return false;
            for (var i = 0; i < rows.Count; i++) if (SceneObjectRules.SpanWithoutRow(rows[i])) return false;
            return true;
        }
        internal enum HiddenReason { SignHolder, OnePartGroup, TrackSpan }
        internal readonly struct HiddenRow {
            internal HiddenRow(HiddenReason reason, string path) { Reason = reason; Path = path; }
            internal HiddenReason Reason { get; }
            internal string Path { get; }
            public override string ToString() => (Reason == HiddenReason.SignHolder ? "sign holder " : Reason == HiddenReason.OnePartGroup ? "group with one part " : "track span ") + Path;
        }
        // Pipeline: hide containers/track spans -> build units -> group protected -> group unprotected -> assign places.
        static BuildContext Shape(BuildContext b, IReadOnlyDictionary<string, string> numberedCrossings = null) {
            HideContainersAndSpans(b);
            BuildUnits(b);
            GroupProtectedCrossings(b);
            GroupUnprotectedCrossings(b);
            PlaceUnits(b, numberedCrossings);
            return b;
        }
        static OutlineEntry Entry(Unit u) => new OutlineEntry(u.Node, u.Category, u.Kind, u.Place);
        static void Remember(Result result, OutlineNode node, Unit unit) {
            // Omit Kind when the category suppresses kind subfolders in the tree.
            if (node.Row != null) result.Shown[node.Row] = new[] { unit.Category, kindCategories.Contains(unit.Category) ? unit.Kind : null, unit.Place };
            foreach (var child in node.Children) Remember(result, child, unit);
        }
        // Focus target in map coordinates: mean position of crossing members.
        static double[] Centre(Unit u) {
            var at = u.Members.Select(m => m.Row).Where(r => r != null && HasPosition(r)).Select(r => r.Position).ToArray();
            return at.Length == 0 ? null : new[] { at.Average(p => p[0]), at.Average(p => p[1]), at.Average(p => p[2]) };
        }

        // Index all root entries before filtering so hidden parents can still be materialized as dimmed context.
        static void HideContainersAndSpans(BuildContext b) {
            var signContainers = b.Signs.Hidden;
            var dissolved = b.Signs.Dissolved;
            foreach (var r in b.Rows.Where(r => signContainers.Contains(r) || dissolved.Contains(r) || SceneObjectRules.SpanWithoutRow(r))) {
                b.Hidden.Add(r);
                if (b.Diagnostics) b.Result.Hidden.Add(new HiddenRow(signContainers.Contains(r) ? HiddenReason.SignHolder : dissolved.Contains(r) ? HiddenReason.OnePartGroup : HiddenReason.TrackSpan, r.Identity.Path));
            }
            foreach (var e in b.Entries) {
                var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
                if (e.GroupPath == null && e.HolderPath == null && !b.RootEntries.ContainsKey(at)) b.RootEntries[at] = e;
            }
        }
        // Promote unlisted holders of matching parts as dimmed context rows.
        static void BuildUnits(BuildContext b) {
            var parts = new List<(SceneObservation Row, string Holder)>();
            foreach (var row in b.Rows.Where(r => !b.Hidden.Contains(r))) {
                var holder = MemberGroupOf(b.Signs, row) ?? row.HolderPath;
                if (holder == null) b.Make(row, new ScenePath(row.Identity.Scene, row.Identity.Path), false).Node.Count = 1;
                else parts.Add((row, holder));
            }
            foreach (var (row, path) in parts) {
                var holderAt = new ScenePath(row.Identity.Scene, path);
                if (!b.ByPath.TryGetValue(holderAt, out var holder)) {
                    b.RootEntries.TryGetValue(holderAt, out var found);
                    holder = b.Make(found, holderAt, true);
                }
                var name = RowName(row);
                holder.Node.Children.Add(new OutlineNode { Key = new ScenePath(row.Identity.Scene, row.Identity.Path).ToString(), Label = name, Row = row, Count = 1 });
                holder.Node.Count++;
            }
            foreach (var u in b.Units) {
                // Mark non-matching parent as context when included only to hold matching parts.
                if (!u.Node.Context && u.Row != null && u.Node.Children.Count != 0 && u.Row.GroupPath == null && u.Row.HolderPath == null && u.Row.FamilyId.IsSceneObjectGroup()
                    && !u.Row.MatchesItself(b.Search) && !MatchesGrouping(u.Row, b.Search, b.TrackPoint)) { u.Node.Context = true; u.Node.Count--; }
                u.Node.Children.Sort((x, y) => { var by = OutlineTree.NaturalComparer.Instance.Compare(x.Label, y.Label); return by != 0 ? by : StringComparer.Ordinal.Compare(x.Row.Identity.Path, y.Row.Identity.Path); });
            }
        }
        static void PlaceUnits(BuildContext b, IReadOnlyDictionary<string, string> numberedCrossings) {
            var crossingPlaces = numberedCrossings == null ? new Dictionary<Unit, ScenePlace>() : null;
            foreach (var u in b.Units) {
                ScenePlace place;
                if (u.Row != null) place = PlaceOf(u.Row, b.TrackPoint);
                else {
                    var members = u.Members.Where(m => Measure(m.Row, b.TrackPoint) != null).ToArray();
                    double[] Mean(Func<SceneObservation, double[]> at) => members.Length == 0 ? null : new[] { members.Average(m => at(m.Row)[0]), members.Average(m => at(m.Row)[1]) };
                    place = places.Of(u.CrossingPath, Mean(r => Measure(r, b.TrackPoint)), Mean(r => Placed(r, b.TrackPoint)));
                }
                u.Place = place?.Name;
                if (u.CrossingPath != null) {
                    if (crossingPlaces != null) crossingPlaces[u] = place;
                    else if (numberedCrossings.TryGetValue(u.Node.Key, out var name)) u.Node.Label = name;
                }
                if (u.Category == SceneObjectCategories.GradeCrossing) u.Kind = SceneObjectRules.CrossingKind(u.Row?.Family);
                if (b.Diagnostics && u.Row?.InspectionOnly != null) b.Result.InspectionOnlyRows.Add(u.Node.Label + " (" + u.Row.Identity.Path + ") [" + u.Row.Family + "] under " + u.Category + ": " + u.Row.InspectionOnly);
            }
            // Copied unprotected crossings number after map crossings at the same place, in placement order.
            if (crossingPlaces == null) return;
            foreach (var group in crossingPlaces.Keys.GroupBy(u => u.Place ?? "")) {
                var number = group.Count(u => !ModObjects.Within(u.CrossingPath));
                foreach (var u in group.Where(u => ModObjects.IsPath(u.CrossingPath)).OrderBy(u => u.CrossingScene, StringComparer.Ordinal).ThenBy(u => u.CrossingPath, ModObjects.PlacementOrder))
                    u.Node.Label = InventoryPresentationState.Numbered(places.NameAt(Last(ModObjects.Plain(u.CrossingPath)), crossingPlaces[u]), ++number);
            }
        }
        static string Describe(Unit u) => u.Node.Label + " [" + (u.Row?.Family ?? "no row") + "] " + (u.Row?.Identity.Path ?? u.Node.Key.Replace("\n", " "));

        internal static string Tooltip(Result result, SceneObservation item, bool changed, FailureKind? failure) {
            string[] shown = null;
            result?.Shown.TryGetValue(item, out shown);
            var lines = new List<string> { OwnName(item) };
            lines.Add(item.Identity.Path);
            var groupPath = MemberGroupOf(result?.Signs, item);
            if (groupPath != null) lines.Add(InventoryPresentationState.PartOf(item, groupPath));
            else if (item.FamilyId == FamilyId.SceneObject) {
                // Groups under Rail bridges follow rail bridge edit rules.
                var railBridge = item.Bridge == BridgeKind.Rail || (shown?[1] ?? item.Kind) == SceneObjectCategories.RailBridges;
                lines.Add(InventoryPresentationState.GroupLine(InventoryPresentationState.TrackSide(ComplexKind.SceneObject, shown?[0] ?? item.Category, railBridge ? BridgeKind.Rail : item.Bridge)));
            }
            // A crossbuck is a group of its own and a part of its crossing, so it gets both lines.
            if (groupPath == null && CrossingOf(wholeFrom, item) is CrossingHolder crossing) lines.Add(InventoryPresentationState.PartOf(item, crossing.Label));
            if (shown != null) {
                lines.Add(shown[0] + (shown[1] == null ? "" : " / " + shown[1]));
                if (shown[2] != null) lines.Add("Place: " + shown[2]);
            }
            if (!item.Active) lines.Add("Inactive");
            if (item.InspectionOnly != null) lines.Add(InventoryPresentationState.InspectionOnlyLine(item.InspectionOnly));
            if (failure != null) lines.Add(InventoryPresentationState.FailureTooltipLine(failure.Value));
            else if (changed) lines.Add(ChangedLine);
            if (item.Problems.Count != 0) {
                lines.AddRange(item.Problems.Select(problem => "Problem: " + problem));
            }
            return String.Join("\n", lines).Replace("<", "\\u003c").Replace(">", "\\u003e");
        }
        internal const string ChangedLine = "This mod changes the object. See the Changes tab for details.";
        internal static string FolderTooltip(OutlineNode node) =>
            (node.Label + "\n" + node.Count.ToString(CultureInfo.InvariantCulture) + (node.Count == 1 ? " object" : " objects")).Replace("<", "\\u003c").Replace(">", "\\u003e");

        internal static IReadOnlyList<KeyValuePair<string, int>> FitLabels() {
            var labels = new List<KeyValuePair<string, int>>();
            void Walk(OutlineNode node, int depth) {
                labels.Add(new KeyValuePair<string, int>((node.Row == null ? "(" + node.Count.ToString(CultureInfo.InvariantCulture) + ") " : "") + (node.Label ?? ""), depth));
                foreach (var child in node.Children) Walk(child, depth + 1);
            }
            foreach (var top in lastTops ?? new OutlineNode[0]) Walk(top, 0);
            return labels;
        }

        static bool detailLogged;
        // Emit full places/crossings/exclusions breakdown on view switch or empty search.
        internal static void Log(Result result, int rowsShown, string search, string filter) {
            var tops = String.Join(", ", result.Tops.Select(t => t.Label + "=" + t.Count.ToString(CultureInfo.InvariantCulture)));
            PatcherLog.Debug("Built the outliner. View: " + (ByPlace ? "Place" : "Category") + ". Top-level folders: " + result.Tops.Count
                + ". Objects listed: " + result.Listed + ". Objects matching the search and filter: " + rowsShown + ". Objects with no row of their own: " + result.Hidden.Count + ". Objects under No place or Unclassified: " + result.Unplaced + ". Objects missing from the tree: " + (rowsShown - result.Hidden.Count - result.Listed)
                + ". Filter: " + filter + ". Search: '" + search + "'. Categories with kind subfolders: {" + String.Join(", ", kindCategories.OrderBy(k => k, StringComparer.Ordinal)) + "}. Top-level object counts: [" + tops + "]");
            PatcherLog.Debug("Outliner objects with no place or category: " + result.CatchAll.Count + " {" + String.Join(" | ", result.CatchAll) + "}. Problems in the outliner tree: " + result.Violations.Count + " {" + String.Join(" | ", result.Violations) + "}");
            if (detailLogged && !String.IsNullOrEmpty(search)) return;
            detailLogged = true;
            PatcherLog.Debug("Places found for the outliner: " + placesLine);
            PatcherLog.Debug("Crossings grouped in the outliner: " + result.Crossings.Count + " {" + String.Join(" | ", result.Crossings) + "}");
            PatcherLog.Debug("Objects listed for inspection only in the outliner: " + result.InspectionOnlyRows.Count + " {" + String.Join(" | ", result.InspectionOnlyRows) + "}");
            PatcherLog.Debug("Outliner exclusions, native containers and track spans: " + result.Hidden.Count + " {" + String.Join(" | ", result.Hidden) + "}");
        }

        sealed class UnprotectedCrossing {
            internal ScenePath Crossing;
            internal string PadMarkerId;
            internal readonly List<Unit> Members = new List<Unit>();
        }

        static bool IsCrossbuck(SceneObservation r) => SceneObjectRules.IsCrossbuck(r);
        static bool CanJoinCrossing(SceneObservation r) =>
            r != null && !r.SeparatePart && (r.FamilyId.IsCrossingEquipment() || IsCrossbuck(r));

        static string MarkerIdOf(SceneObservation row) => row.Identity.PadMarkerId ?? row.OriginalPadMarkerId ?? row.MarkerId;
        static int CrossingChildRank(SceneObservation row) =>
            row == null ? 99 : IsCrossbuck(row) ? 0 : FamilyDescriptors.ById(row.FamilyId)?.CrossingRank ?? 5;
        // Strip " at <crossing>" suffix when equipment is nested under a crossing node.
        static string CrossingMemberLabel(SceneObservation row, string label) =>
            row != null && !ModObjects.IsPath(row.Identity.Path) && (row.FamilyId == FamilyId.CrossingMast || row.FamilyId == FamilyId.CrossingBell || IsCrossbuck(row)) ? Last(row.Identity.Path) : label;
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

        static void GroupProtectedCrossings(BuildContext b) {
            var controllers = b.Entries.Where(e => e.FamilyId == FamilyId.CrossingController && e.HolderPath == null).ToArray();
            var controllersPerFolder = controllers.GroupBy(c => new ScenePath(c.Identity.Scene, Parent(c.Identity.Path))).ToDictionary(g => g.Key, g => g.Count());
            string OwnFolder(SceneObservation c) {
                var folder = Parent(c.Identity.Path);
                if (folder == null || controllersPerFolder[new ScenePath(c.Identity.Scene, folder)] != 1) return null;
                return ReadFacts(c, SceneObjectRules.CrossingMayShareHolder) ? folder : null;
            }
            var ownFolders = controllers.ToDictionary(c => c, OwnFolder);
            SceneObservation ControllerOf(SceneObservation r) {
                if (!CanJoinCrossing(r)) return null;
                var path = r.Identity.Path;
                // Prefer nearest ancestor controller; fall back to a sole controller in the same folder if permitted.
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
            foreach (var c in b.Units.Where(u => u.Row?.FamilyId == FamilyId.CrossingController && u.Node.Children.Count > 0)) {
                SortCrossingChildren(c.Node);
                // Disambiguate generic "Crossing"/"Grade Crossing" controller names using their parent folder name.
                var own = Last(c.Row.Identity.Path);
                if (ownFolders.TryGetValue(c.Row, out var folder) && folder != null && (own.Equals("Crossing", StringComparison.OrdinalIgnoreCase) || own.Equals("Grade Crossing", StringComparison.OrdinalIgnoreCase)))
                    c.Node.Label = Last(folder);
                if (b.Diagnostics) b.Result.Crossings.Add("protected " + c.Node.Label + " (" + c.Row.Identity.Path + "): " + String.Join(", ", c.Node.Children.Select(m => m.Row.Family + " " + m.Label)));
            }
        }

        internal static string CrossingNodeKey(string scene, string path, string padMarkerId) => "crossing\n" + scene + "\n" + path + "\n" + padMarkerId;
        // Group crossbucks/pads under their parent path (split by PadMarkerId when shared); clicking inspects the crossing object.
        static void GroupUnprotectedCrossings(BuildContext b) {
            var crossingObjects = new HashSet<ScenePath>();
            var sharedPadIds = new Dictionary<ScenePath, HashSet<string>>();
            foreach (var e in b.Entries.Where(e => IsCrossbuck(e) || e.FamilyId == FamilyId.CrossingPad)) {
                var parent = Parent(e.Identity.Path);
                if (parent == null) continue;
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
                if (r == null || r.SeparatePart || !(IsCrossbuck(r) || r.FamilyId == FamilyId.CrossingPad)) continue;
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
            var rows = b.Units.Where(u => u.Row?.FamilyId == FamilyId.CrossingObject).GroupBy(u => (new ScenePath(u.Row.Identity.Scene, u.Row.Identity.Path), u.Row.Identity.PadMarkerId)).ToDictionary(g => g.Key, g => g.First());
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
