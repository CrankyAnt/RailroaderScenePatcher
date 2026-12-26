// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

internal interface IOutlinerScene
{
    string? WorldKey { get; }
    IHierarchyNode? Facts(SceneObservation entry);
    double[]? Bounds(SceneObservation entry);
    IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes);
    double[]? Displacement(SceneObservation entry);
    ISceneEvidence? Evidence { get; }
}

internal static class OutlinerGrouping
{
    internal static bool ByPlace { get; set; }
    internal static bool LogPending { get; set; } = true;
    internal static IOutlinerScene? Scene { get; set; }
    static readonly LogOnce warnings = new();

    static void WarnOnce(string kind, string message) =>
        warnings.Warning(
            kind,
            "The scene object outliner is missing information: " + message + ". " + PatcherLog.ReportToAuthor
        );

    internal readonly struct ScenePath : IEquatable<ScenePath>
    {
        internal readonly string Scene,
            Path;

        internal ScenePath(string scene, string path)
        {
            Scene = scene;
            Path = path;
        }

        public bool Equals(ScenePath other) => Scene == other.Scene && Path == other.Path;

        public override bool Equals(object? other) => other is ScenePath path && Equals(path);

        public override int GetHashCode() => (Scene.GetHashCode() * 397) ^ Path.GetHashCode();

        public override string ToString() => Scene + "\n" + Path;
    }

    sealed class Unit(string key, string label, SceneObservation? row, bool context, SceneClass kind)
    {
        internal readonly string Key = key;
        internal readonly OutlineNode Node = new()
        {
            Key = key,
            Label = label,
            Row = row,
            Context = context,
        };
        internal readonly SceneObservation? Row = row;
        internal readonly SceneCategory Category = kind.Category;
        internal readonly BridgeKind Bridge = kind.Bridge;
        internal SceneKind? Kind = kind.Kind;
        internal string? Place;
        internal IReadOnlyList<Unit> Members = Array.Empty<Unit>();
        internal ScenePath? Crossing;
        internal string? CrossingPadMarkerId;
    }

    internal sealed class GroupNode(
        string label,
        double[]? point,
        TargetIdentity identity,
        IReadOnlyList<SceneObservation> members
    )
    {
        internal string Label { get; } = label;
        internal double[]? Point { get; } = point;
        internal TargetIdentity Identity { get; } = identity;
        internal IReadOnlyList<SceneObservation> Members { get; } = members;
        internal SceneObservation? Member => Members.Count == 0 ? null : Members[0];
    }

    internal readonly struct ShownGrouping(SceneCategory category, SceneKind? kind, string? place, BridgeKind bridge)
    {
        internal SceneCategory Category { get; } = category;
        internal BridgeKind Bridge { get; } = bridge;
        internal SceneKind? Kind { get; } = kind;
        internal string? Place { get; } = place;
    }

    internal sealed class Result
    {
        internal IReadOnlyList<OutlineNode> Tops = Array.Empty<OutlineNode>();
        internal GroupIndex? GroupIndex;
        internal int Listed,
            Unplaced;
        internal readonly List<HiddenRow> Hidden = new();
        internal readonly List<string> CatchAll = new();
        internal readonly List<string> Violations = new();
        internal readonly List<string> InspectionOnlyRows = new();
        internal readonly List<string> Crossings = new();
        internal readonly Dictionary<string, GroupNode> GroupNodes = new(StringComparer.Ordinal);
        internal readonly Dictionary<SceneObservation, ShownGrouping> Shown = new();
    }

    sealed class BuildContext(
        IReadOnlyList<SceneObservation> rows,
        IReadOnlyList<SceneObservation> entries,
        GroupIndex groupIndex,
        string search,
        Func<SceneObservation, double[]?>? trackPoint,
        bool diagnostics
    )
    {
        internal readonly IReadOnlyList<SceneObservation> Rows = rows,
            Entries = entries;
        internal readonly GroupIndex GroupIndex = groupIndex;
        internal readonly string Search = search;
        internal readonly bool Diagnostics = diagnostics;
        internal readonly Func<SceneObservation, double[]?>? TrackPoint = trackPoint;
        internal readonly Result Result = new();
        internal readonly List<Unit> Units = new();
        internal readonly Dictionary<ScenePath, Unit> ByPath = new();
        internal readonly Dictionary<ScenePath, SceneObservation> RootEntries = new();
        internal readonly HashSet<SceneObservation> Hidden = new();

        internal Unit Make(SceneObservation? row, ScenePath at, bool context)
        {
            var label = row == null ? ModObjects.NameOf(at.Path) : OwnName(row);
            var kind =
                row == null ? SceneClassification.Class(SceneCategory.Unclassified, null) : ClassOf(GroupIndex, row);
            var padSuffix = row?.Identity.PadMarkerId == null ? "" : "\n" + row.Identity.PadMarkerId;
            var unit = new Unit(at + padSuffix, label, row, context, kind);
            Units.Add(unit);
            if (!ByPath.ContainsKey(at))
                ByPath[at] = unit;
            return unit;
        }
    }

    static IReadOnlyList<OutlineNode>? lastTops;
    static HashSet<SceneCategory> kindCategories = new();
    static IReadOnlyList<SceneObservation>? wholeFrom;
    static BuildContext? wholeContext;
    static bool wholeDiagnostics;
    static Dictionary<string, string> crossingNames = new(StringComparer.Ordinal);

    static bool NamedAsPart(SceneObservation row) =>
        row.GroupPath != null && !groupIndex.DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, row.GroupPath));

    internal static string RowName(SceneObservation row) =>
        NamedAsPart(row) && !ModObjects.IsRootPath(row.Identity.Path)
            ? InventoryPresentationState.PartLabel(row)
            : OwnName(row);

    static string OwnName(SceneObservation row) =>
        modObjectNames.TryGetValue(row, out var modName) ? modName
        : NamedAsPart(row) || row.GroupPath == null && row.PatcherOwnedSpan ? InventoryPresentationState.Name(row)
        : InventoryPresentationState.SharedPathNames.TryGetValue(row, out var numbered) ? numbered
        : ModObjects.NameOf(row.Identity.Path);

    static Dictionary<SceneObservation, string> modObjectNames = new();

    internal static string InspectorName(
        SceneObservation entry,
        SceneInventory? inventory,
        Func<SceneObservation, double[]?>? trackPoint
    )
    {
        var path = entry.Identity.Path;
        if (ModObjects.IsRootPath(path))
        {
            Prepare(inventory?.Entries, trackPoint);
            if (modObjectNames.TryGetValue(entry, out var name))
                return name;
        }
        if (SceneObjectRules.IsCrossbuck(entry) && ModObjects.IsRootPath(ModObjects.ParentOf(path)))
            return ModObjects.NameOf(path);
        return entry.DisplayName;
    }

    internal static string InspectorPath(
        SceneObservation entry,
        SceneInventory? inventory,
        Func<SceneObservation, double[]?>? trackPoint
    )
    {
        var path = entry.Identity.Path;
        var parent = ModObjects.ParentOf(path);
        if (!SceneObjectRules.IsCrossbuck(entry) || !ModObjects.IsRootPath(parent))
            return path;
        if (inventory != null)
        {
            Prepare(inventory.Entries, trackPoint);
            PrepareWhole(inventory.Entries, trackPoint);
            var key = CrossingNodeKey(entry.Identity.Scene, parent, entry.Identity.PadMarkerId);
            if (crossingNames.TryGetValue(key, out var crossing))
                return ModObjects.ParentOf(parent) + "/" + crossing + "/" + ModObjects.NameOf(path);
        }
        return ModObjects.Plain(path);
    }

    static void NameRows(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?>? trackPoint)
    {
        NumberSharedPaths(entries);
        NameModObjects(entries, trackPoint);
    }

    static void NameModObjects(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?>? trackPoint)
    {
        var names = new Dictionary<SceneObservation, string>();
        if (entries.Any(e => ModObjects.IsRootPath(e.Identity.Path)))
        {
            var hidden = GroupIndexFor(entries).Hidden;
            var groups = entries
                .Where(e => !hidden.Contains(e) && !SceneObjectRules.SpanWithoutRow(e))
                .GroupBy(e =>
                {
                    var kind = ClassOf(e);
                    var byFamily = kind.Category == SceneCategory.GradeCrossing || kind.Kind == null;
                    return (
                        kind.Category,
                        Kind: byFamily ? null : kind.Kind,
                        Family: byFamily ? e.FamilyId : FamilyId.None
                    );
                })
                .Where(kind => kind.Any(e => ModObjects.IsRootPath(e.Identity.Path)))
                .SelectMany(kind => kind.GroupBy(e => PlaceOf(e, trackPoint)));
            foreach (var group in groups)
            {
                var number = group.Count(e => !ModObjects.Within(e.Identity.Path));
                foreach (
                    var entry in group
                        .Where(e => ModObjects.IsRootPath(e.Identity.Path))
                        .OrderBy(e => e.Identity.Scene, StringComparer.Ordinal)
                        .ThenBy(e => e.Identity.Path, ModObjects.PlacementOrder)
                )
                {
                    var teleport = SpawnPoints.TeleportName(entry);
                    if (teleport != null)
                    {
                        names[entry] = teleport;
                        continue;
                    }
                    var source = ModObjects.NameOf(ModObjects.Plain(entry.Identity.Path));
                    names[entry] = InventoryPresentationState.Numbered(places.NameAt(source, group.Key), ++number);
                }
            }
        }
        modObjectNames = names;
    }

    static void NumberSharedPaths(IReadOnlyList<SceneObservation> entries)
    {
        var names = new Dictionary<SceneObservation, string>();
        foreach (
            var group in entries
                .Where(e => e.GroupPath == null)
                .GroupBy(e => e.Identity.Scene + "|" + e.Identity.Path + "|" + e.Identity.Component)
                .Where(g => g.Count() > 1)
        )
        {
            var rows = group.ToArray();
            var points = rows.Select(r =>
                    r.GamePosition != null && r.GamePosition.Count >= 2 ? new[] { r.GamePosition[0], r.GamePosition[1] }
                    : HasPosition(r) ? new[] { r.Position[0], r.Position[2] }
                    : MapOrigin
                )
                .ToArray();
            var numbers = SharedPathSequence.Numbers(points, places);
            for (var i = 0; i < rows.Length; i++)
                names[rows[i]] = InventoryPresentationState.Numbered(
                    ModObjects.NameOf(rows[i].Identity.Path),
                    numbers[i]
                );
        }
        InventoryPresentationState.SharedPathNames = names;
    }

    static readonly double[] MapOrigin = { 0.0, 0.0 };

    static string Round(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture);

    internal sealed class GroupIndex
    {
        internal readonly HashSet<SceneObservation> Hidden = new();
        internal readonly HashSet<ScenePath> Movable = new();
        internal readonly HashSet<SceneObservation> Dissolved = new();
        internal readonly Dictionary<ScenePath, SceneObservation> DissolvedAt = new();
        internal readonly Dictionary<ScenePath, SceneObservation> Tops = new();
        internal readonly Dictionary<ScenePath, SceneObservation?> Parts = new();
    }

    static IReadOnlyList<SceneObservation>? groupIndexFrom;
    static GroupIndex groupIndex = new();

    static GroupIndex GroupIndexFor(IReadOnlyList<SceneObservation> entries)
    {
        if (ReferenceEquals(groupIndexFrom, entries))
            return groupIndex;
        var groups = new GroupIndex();
        var markers = new List<SceneObservation>();
        var groupsWithParts = new HashSet<ScenePath>();
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.FamilyId == FamilyId.TrackMarker)
                markers.Add(e);
            if (e.GroupPath != null)
                groupsWithParts.Add(new ScenePath(e.Identity.Scene, e.GroupPath));
        }
        if (markers.Count != 0)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var group = entries[i];
                if (group.FamilyId != FamilyId.SceneObject || group.GroupPath != null)
                    continue;
                var below = group.Identity.Path + "/";
                var hasMarker = false;
                for (var m = 0; m < markers.Count; m++)
                {
                    var marker = markers[m];
                    if (
                        marker.Identity.Scene == group.Identity.Scene
                        && marker.Identity.Path.StartsWith(below, StringComparison.Ordinal)
                    )
                    {
                        hasMarker = true;
                        break;
                    }
                }
                if (!hasMarker)
                    continue;
                if (group.Identity.Structure == SceneObjects.Structure)
                {
                    groups.Movable.Add(new ScenePath(group.Identity.Scene, group.Identity.Path));
                    continue;
                }
                if (group.Identity.Structure != null)
                    continue;
                if (!groupsWithParts.Contains(new ScenePath(group.Identity.Scene, group.Identity.Path)))
                    groups.Hidden.Add(group);
            }
        }
        foreach (var e in entries)
        {
            if ((e.GroupPath == null && !e.SeparatePart) || ModObjects.Within(e.Identity.Path))
                continue;
            var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
            groups.Parts[at] = groups.Parts.ContainsKey(at) ? null : e;
        }
        DissolveOnePartGroups(entries, groups);
        groupIndexFrom = entries;
        groupIndex = groups;
        return groups;
    }

    static void DissolveOnePartGroups(IReadOnlyList<SceneObservation> entries, GroupIndex groups)
    {
        var tops = groups.Tops;
        foreach (var e in entries)
            if (e.GroupPath == null && e.HolderPath == null && !e.SeparatePart && e.FamilyId == FamilyId.SceneObject)
            {
                var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
                if (!tops.ContainsKey(at))
                    tops[at] = e;
            }
        if (tops.Count == 0)
            return;
        var members = new Dictionary<ScenePath, int>();
        foreach (var e in entries)
        {
            if (e.SeparatePart)
                continue;
            var group = GroupPathOf(groups, e);
            if (group == null)
                continue;
            var key = new ScenePath(e.Identity.Scene, group);
            members.TryGetValue(key, out var count);
            members[key] = count + 1;
        }
        HashSet<ScenePath>? listed = null;
        foreach (var member in members)
        {
            if (member.Value != 1 || !tops.TryGetValue(member.Key, out var top))
                continue;
            var listedPaths = listed ??= new HashSet<ScenePath>(
                entries.Select(e => new ScenePath(e.Identity.Scene, e.Identity.Path))
            );
            if (ReadFacts(top, node => HasOwnGeometry(node, member.Key, listedPaths)))
                continue;
            groups.Dissolved.Add(top);
            groups.DissolvedAt[member.Key] = top;
        }
    }

    static bool HasOwnGeometry(IHierarchyNode? top, ScenePath at, HashSet<ScenePath> listed)
    {
        if (top == null)
            return false;
        if (SceneObjectRules.Present(top))
            return true;
        bool GeometryBelowUnlisted(IHierarchyNode node, string path)
        {
            foreach (var child in node.Children)
            {
                var childPath = path + "/" + child.Name;
                if (listed.Contains(new ScenePath(at.Scene, childPath)))
                    continue;
                if (child.Serialized && SceneObjectRules.Present(child) || GeometryBelowUnlisted(child, childPath))
                    return true;
            }
            return false;
        }
        return GeometryBelowUnlisted(top, at.Path);
    }

    internal static string? GroupPathOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
        entries == null || row == null ? row?.GroupPath : MemberGroupOf(GroupIndexFor(entries), row);

    internal static string? GameGroupPathOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
        entries == null || row == null ? row?.GroupPath : GroupPathOf(GroupIndexFor(entries), row);

    internal static bool ShowsSeparateGroup(IReadOnlyList<SceneObservation>? entries, SceneObservation? row)
    {
        if (entries == null || row?.SeparateFrom == null)
            return false;
        var groups = GroupIndexFor(entries);
        var at = new ScenePath(row.Identity.Scene, row.SeparateFrom);
        return groups.Tops.ContainsKey(at) && !groups.DissolvedAt.ContainsKey(at);
    }

    internal static bool SplitFromDissolved(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
        entries != null
        && row?.SeparateFrom != null
        && GroupIndexFor(entries).DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, row.SeparateFrom));

    internal static bool StandsAlone(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
        row != null && (row.SeparatePart ? SplitFromDissolved(entries, row) : DissolvedGroupOf(entries, row) != null);

    internal static bool IsDissolvedPath(IReadOnlyList<SceneObservation>? entries, string scene, string path) =>
        entries != null && GroupIndexFor(entries).DissolvedAt.ContainsKey(new ScenePath(scene, path));

    internal static bool IsDissolved(IReadOnlyList<SceneObservation>? entries, SceneObservation? row) =>
        entries != null && row != null && GroupIndexFor(entries).Dissolved.Contains(row);

    internal static SceneObservation? DissolvedGroupOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? row)
    {
        if (entries == null || row == null || row.SeparatePart)
            return null;
        var groups = GroupIndexFor(entries);
        var path = GroupPathOf(groups, row);
        return path != null && groups.DissolvedAt.TryGetValue(new ScenePath(row.Identity.Scene, path), out var group)
            ? group
            : null;
    }

    static string? MemberGroupOf(GroupIndex? groups, SceneObservation row)
    {
        if (groups == null)
            return row.GroupPath;
        var path = GroupPathOf(groups, row);
        return path != null && groups.DissolvedAt.ContainsKey(new ScenePath(row.Identity.Scene, path)) ? null : path;
    }

    static string? GroupPathOf(GroupIndex groups, SceneObservation row)
    {
        if (row.FamilyId != FamilyId.TrackMarker || row.GroupPath != null || row.SeparatePart)
            return row.GroupPath;
        for (var path = ModObjects.ParentOf(row.Identity.Path); path != null; path = ModObjects.ParentOf(path))
            if (groups.Movable.Contains(new ScenePath(row.Identity.Scene, path)))
                return path;
        return null;
    }

    internal static int HiddenCount(IReadOnlyList<SceneObservation>? entries)
    {
        if (entries == null)
            return 0;
        var groups = GroupIndexFor(entries);
        return groups.Hidden.Count
            + groups.Dissolved.Count(e => !groups.Hidden.Contains(e))
            + entries.Count(SceneObjectRules.SpanWithoutRow);
    }

    internal static string Summary(Result result, IReadOnlyList<SceneObservation>? entries) =>
        result.Listed.ToString(CultureInfo.InvariantCulture)
        + " of "
        + Math.Max(0, (entries?.Count ?? 0) - HiddenCount(entries)).ToString(CultureInfo.InvariantCulture)
        + " objects";

    static string? cachedWorldKey;
    static bool placesBuilt,
        placesBuiltWithEntries;
    static IReadOnlyList<SceneObservation>? preparedEntries;
    static ScenePlaces places = NoPlaces();
    static string placesLine = "";
    static Dictionary<SceneObservation, ScenePlace?> placeCache = new();
    static Dictionary<SceneObservation, double[]?> measured = new(),
        placed = new();
    static Dictionary<SceneObservation, SceneClass> classCache = new();
    static Dictionary<SceneObservation, string> searchTags = new();

    static ScenePlaces NoPlaces() => ScenePlaces.From(Array.Empty<PlaceSource>());

    internal static void InvalidatePlaces()
    {
        cachedWorldKey = null;
        placesBuilt = false;
        placesBuiltWithEntries = false;
        preparedEntries = null;
        places = NoPlaces();
        placeCache = new();
        measured = new();
        placed = new();
        classCache = new();
        searchTags = new();
        wholeFrom = null;
        wholeContext = null;
        wholeDiagnostics = false;
        groupIndexFrom = null;
        groupIndex = new GroupIndex();
    }

    internal static void WorldUnloaded()
    {
        InvalidatePlaces();
        lastTops = null;
        modObjectNames = new();
        crossingNames = new(StringComparer.Ordinal);
        wholeTrackPoint = null;
        wholeCrossings = null;
        wholeListed = null;
        wholeNames = null;
        InventoryPresentationState.SharedPathNames = new Dictionary<SceneObservation, string>();
    }

    static bool HasPosition(SceneObservation e) => e.Position != null && e.Position.Count >= 3;

    static bool Finite(double x, double z) =>
        !Double.IsNaN(x) && !Double.IsNaN(z) && !Double.IsInfinity(x) && !Double.IsInfinity(z);

    static bool UsesTrackPoint(FamilyId family) => FamilyDescriptors.ById(family)?.UsesTrackPoint == true;

    static double[]? Measure(SceneObservation? e, Func<SceneObservation, double[]?>? trackPoint)
    {
        if (e == null)
            return null;
        if (measured.TryGetValue(e, out var known))
            return known;
        double[]? result = null;
        if (trackPoint != null && UsesTrackPoint(e.FamilyId))
        {
            try
            {
                var point = trackPoint(e);
                if (point != null && point.Length >= 2 && Finite(point[0], point[1]))
                    result = new[] { point[0], point[1] };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                WarnOnce(
                    "track point",
                    "The patcher couldn't find an object's track position. To assign a place, the outliner will try its visible shape or its position: "
                        + PatcherLog.Reason(ex, useBaseException: true)
                );
            }
        }
        if (result == null && Scene != null)
        {
            try
            {
                result = Scene.Bounds(e);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                WarnOnce(
                    "bounds",
                    "The patcher couldn't read an object's shape. The outliner uses its position to assign a place: "
                        + PatcherLog.Reason(ex, useBaseException: true)
                );
            }
        }
        if (result == null && HasPosition(e) && Finite(e.Position[0], e.Position[2]))
            result = new[] { e.Position[0], e.Position[2] };
        return measured[e] = result;
    }

    static double[]? PlacedBeforePatches(SceneObservation? e, Func<SceneObservation, double[]?>? trackPoint)
    {
        if (e == null)
            return null;
        if (placed.TryGetValue(e, out var known))
            return known;
        var at = Measure(e, trackPoint);
        double[]? by = null;
        if (at != null && Scene != null)
        {
            try
            {
                by = Scene.Displacement(e);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                WarnOnce(
                    "displacement",
                    "The patcher couldn't read an object's position before scene patches were applied. The outliner uses its current position instead: "
                        + PatcherLog.Reason(ex, useBaseException: true)
                );
            }
        }
        return placed[e] =
            at == null || by == null || by.Length < 2 || !Finite(by[0], by[1])
                ? at
                : new[] { at[0] - by[0], at[1] - by[1] };
    }

    static T ReadFacts<T>(SceneObservation e, Func<IHierarchyNode?, T> read)
    {
        try
        {
            return read(Scene?.Facts(e));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            WarnOnce(
                "facts",
                "The patcher couldn't read the details it uses to classify an object: "
                    + PatcherLog.Reason(ex, useBaseException: true)
            );
            return read(null);
        }
    }

    static SceneClass ClassOf(SceneObservation e)
    {
        if (classCache.TryGetValue(e, out var known))
            return known;
        return classCache[e] = ReadFacts(e, node => SceneObjectRules.ClassOf(e, node, Scene?.Evidence));
    }

    internal static SceneClass ListedClass(IReadOnlyList<SceneObservation>? entries, SceneObservation row) =>
        ClassOf(GroupIndexFor(entries ?? Array.Empty<SceneObservation>()), row);

    static SceneClass ClassOf(GroupIndex groups, SceneObservation e)
    {
        var own = ClassOf(e);
        if (e.HolderPath != null)
            return own;
        SceneObservation? complex;
        if (e.SeparatePart)
        {
            if (e.SeparateFrom == null)
                return own;
            groups.Tops.TryGetValue(new ScenePath(e.Identity.Scene, e.SeparateFrom), out complex);
        }
        else
        {
            var path = GroupPathOf(groups, e);
            if (path == null)
            {
                var source = SourcePart(groups, e);
                if (source == null)
                    return own;
                var sourceGroup = GroupPathOf(groups, source);
                if (
                    sourceGroup != null
                    && !groups.DissolvedAt.ContainsKey(new ScenePath(source.Identity.Scene, sourceGroup))
                    && groups.Tops.TryGetValue(new ScenePath(source.Identity.Scene, sourceGroup), out var standing)
                )
                    return PartClass(ClassOf(standing), own);
                return ClassOf(groups, source);
            }
            if (!groups.DissolvedAt.TryGetValue(new ScenePath(e.Identity.Scene, path), out complex))
                return own;
        }
        return complex == null ? own : PartClass(ClassOf(complex), own);
    }

    static SceneClass PartClass(SceneClass group, SceneClass own) =>
        SceneObjectRules.SeparatePartClass(group, own) ?? own;

    static SceneObservation? SourcePart(GroupIndex groups, SceneObservation copy)
    {
        if (groups.Parts.Count == 0 || !ModObjects.IsRootPath(copy.Identity.Path))
            return null;
        var path = ReadFacts<string?>(copy, node =>
        {
            if (node?.Source == null)
                return null;
            var names = new List<string>();
            for (IHierarchyNode? at = UnpatchedState.Of(node); at != null; at = at.Parent)
                names.Add(at.Name);
            names.Reverse();
            return String.Join("/", names);
        });
        return path != null && groups.Parts.TryGetValue(new ScenePath(copy.Identity.Scene, path), out var source)
            ? source
            : null;
    }

    static ScenePlace? PlaceOf(SceneObservation e, Func<SceneObservation, double[]?>? trackPoint)
    {
        if (placeCache.TryGetValue(e, out var cached))
            return cached;
        return placeCache[e] = places.Of(e.Identity.Path, Measure(e, trackPoint), PlacedBeforePatches(e, trackPoint));
    }

    static void Prepare(IReadOnlyList<SceneObservation>? entries, Func<SceneObservation, double[]?>? trackPoint)
    {
        entries ??= Array.Empty<SceneObservation>();
        if (placesBuilt && ReferenceEquals(preparedEntries, entries))
            return;
        string? worldKey = null;
        try
        {
            worldKey = Scene?.WorldKey;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            WarnOnce(
                "world",
                "The patcher couldn't identify the loaded world: " + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        var hasEntries = entries.Count > 0;
        if (placesBuilt && cachedWorldKey == worldKey && (placesBuiltWithEntries || !hasEntries))
        {
            preparedEntries = entries;
            NameRows(entries, trackPoint);
            TrimObservationCaches(entries);
            return;
        }
        cachedWorldKey = worldKey;
        placesBuiltWithEntries = hasEntries;
        preparedEntries = entries;
        placeCache = new();
        measured = new();
        placed = new();
        classCache = new();
        searchTags = new();
        var notes = new List<string>();
        var sources = new List<PlaceSource>();
        if (hasEntries && Scene != null)
        {
            try
            {
                sources.AddRange(Scene.PlaceSources(entries, notes));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                notes.Add(
                    "The patcher couldn't read the world's places: " + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
        var tops = entries
            .Where(e => e.GroupPath == null && e.HolderPath == null && !SceneObjectRules.SpanWithoutRow(e))
            .ToArray();
        var topPaths = new HashSet<string>(tops.Select(e => e.Identity.Path), StringComparer.Ordinal);
        foreach (var e in tops)
            sources.AddRange(ScenePlaces.SourcesOf(e.Identity.Path, PlacedBeforePatches(e, trackPoint), topPaths));
        places = ScenePlaces.From(sources);
        placesBuilt = true;
        NameRows(entries, trackPoint);
        placesLine =
            String.Join(
                " | ",
                places
                    .All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(p =>
                        p.Name
                        + " ["
                        + p.From
                        + "] {"
                        + String.Join("; ", p.Names)
                        + "} "
                        + String.Join(" ", p.Points.Select(at => "@" + Round(at[0]) + "," + Round(at[1])))
                        + (p.PointsFrom == null ? "" : " (" + p.PointsFrom + ")")
                    )
            ) + (notes.Count == 0 ? "" : " Problems reading places: " + String.Join("; ", notes));
    }

    static void TrimObservationCaches(IReadOnlyList<SceneObservation> entries)
    {
        if (measured.Count <= entries.Count * 2 + 500)
            return;
        var live = new HashSet<SceneObservation>(entries);
        foreach (var cache in new IDictionary[] { measured, placed, placeCache, classCache, searchTags })
        {
            var stale = cache.Keys.Cast<SceneObservation>().Where(k => !live.Contains(k)).ToArray();
            foreach (var key in stale)
                cache.Remove(key);
        }
    }

    static string GroupingSearchText(
        SceneObservation e,
        IReadOnlyList<SceneObservation> entries,
        Func<SceneObservation, double[]?>? trackPoint
    )
    {
        if (searchTags.TryGetValue(e, out var cached))
            return cached;
        var top = e.GroupPath == null && e.HolderPath == null;
        var found = top ? ClassOf(GroupIndexFor(entries), e) : null;
        var place = top ? PlaceOf(e, trackPoint) : null;
        var crossing = CanJoinCrossing(e) ? ModObjects.NameOf(ModObjects.ParentOf(e.Identity.Path) ?? "") : null;
        var text = String.Join(
            " ",
            new[] { found?.CategoryName, found?.Kind is { } known ? SceneObjectKinds.Name(known) : null, crossing }
                .Concat(place?.Names ?? Array.Empty<string>())
                .Where(s => !String.IsNullOrEmpty(s))
        );
        return searchTags[e] = text;
    }

    static bool MatchesGrouping(
        SceneObservation e,
        string search,
        IReadOnlyList<SceneObservation> entries,
        Func<SceneObservation, double[]?>? trackPoint
    ) =>
        !String.IsNullOrEmpty(search)
        && (
            GroupingSearchText(e, entries, trackPoint).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
            || RowName(e).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
        );

    internal static IReadOnlyList<SceneObservation> Rows(
        SceneInventory? inventory,
        string search,
        OutlinerFilter filter,
        Func<SceneObservation, bool>? changed,
        Func<SceneObservation, double[]?>? trackPoint,
        Func<SceneObservation, IReadOnlyList<InspectionProblem>>? problems = null
    )
    {
        if (inventory == null)
            return Array.Empty<SceneObservation>();
        var entries = inventory.Entries;
        Prepare(entries, trackPoint);
        var matched = String.IsNullOrEmpty(search) ? null : new HashSet<SceneObservation>(inventory.Search(search));
        return entries
            .Where(entry =>
                !SceneObjectRules.SpanWithoutRow(entry)
                && InventoryPresentationState.Passes(entry, filter, changed, problems)
                && (matched == null || matched.Contains(entry) || MatchesGrouping(entry, search, entries, trackPoint))
            )
            .ToArray();
    }

    static void PrepareWhole(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]?>? trackPoint)
    {
        if (ReferenceEquals(wholeFrom, entries) && wholeContext != null && (!LogPending || wholeDiagnostics))
            return;
        wholeTrackPoint = trackPoint;
        wholeCrossings = null;
        wholeListed = null;
        wholeNames = null;
        var diagnostics = LogPending;
        var whole = Shape(new BuildContext(entries, entries, GroupIndexFor(entries), "", trackPoint, diagnostics));
        kindCategories = OutlineTree.KindCategories(whole.Units.Select(Entry));
        crossingNames = whole
            .Units.Where(u => u.Crossing is { } crossing && ModObjects.IsRootPath(crossing.Path))
            .ToDictionary(u => u.Key, u => u.Node.Label, StringComparer.Ordinal);
        wholeContext = whole;
        wholeDiagnostics = diagnostics;
        wholeFrom = entries;
    }

    static readonly object PreparedStep = new();

    internal static IEnumerable<object> Prepared(
        IReadOnlyList<SceneObservation>? entries,
        Func<SceneObservation, double[]?>? trackPoint
    )
    {
        if (entries == null || !Attempt(() => Prepare(entries, trackPoint)))
            yield break;
        yield return PreparedStep;
        Attempt(() => PrepareWhole(entries, trackPoint));
        yield return PreparedStep;
    }

    static bool Attempt(Action work)
    {
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            InvalidatePlaces();
            return false;
        }
    }

    internal sealed class CrossingHolder(
        string label,
        string path,
        string nodeKey,
        SceneObservation? row,
        GroupNode? node
    )
    {
        internal string Label { get; } = label;
        internal string Path { get; } = path;
        internal string NodeKey { get; } = nodeKey;
        internal SceneObservation? Row { get; } = row;
        internal GroupNode? Node { get; } = node;
    }

    static Func<SceneObservation, double[]?>? wholeTrackPoint;
    static Dictionary<SceneObservation, CrossingHolder>? wholeCrossings;
    static Dictionary<SceneObservation, string>? wholeListed;
    static Dictionary<SceneObservation, (string Name, string? Place)>? wholeNames;
    static bool wholeNamesByPlace;

    static BuildContext? WholeOutlinerOf(IReadOnlyList<SceneObservation> entries)
    {
        if (ReferenceEquals(wholeFrom, entries) && wholeContext != null)
            return wholeContext;
        if (wholeTrackPoint == null)
            return null;
        Prepare(entries, wholeTrackPoint);
        PrepareWhole(entries, wholeTrackPoint);
        return wholeContext;
    }

    internal static CrossingHolder? CrossingOf(IReadOnlyList<SceneObservation>? entries, SceneObservation? part)
    {
        if (entries == null || part == null || part.GroupPath != null || WholeOutlinerOf(entries) is not { } whole)
            return null;
        var crossings = wholeCrossings ??= CrossingHolders(whole);
        return crossings.TryGetValue(part, out var found) ? found : null;
    }

    static Dictionary<SceneObservation, CrossingHolder> CrossingHolders(BuildContext whole)
    {
        var holders = new Dictionary<SceneObservation, CrossingHolder>();
        foreach (var u in whole.Units)
        {
            string path;
            if (u.Crossing is { } crossing)
                path = crossing.Path;
            else if (u.Row is { FamilyId: FamilyId.CrossingController } controller)
                path = controller.Identity.Path;
            else
                continue;
            var holder = new CrossingHolder(u.Node.Label, path, u.Key, u.Row, u.Row == null ? GroupNodeOf(u) : null);
            foreach (var child in u.Node.Children)
                if (child.Row != null && !ReferenceEquals(child.Row, u.Row))
                    holders[child.Row] = holder;
        }
        return holders;
    }

    internal static string? ListedLine(IReadOnlyList<SceneObservation>? entries, SceneObservation? row)
    {
        if (entries == null || row == null || WholeOutlinerOf(entries) is not { } whole)
            return null;
        var lines = wholeListed ??= ListedLines(whole);
        return lines.TryGetValue(row, out var found) ? found : null;
    }

    static Dictionary<SceneObservation, string> ListedLines(BuildContext whole)
    {
        var lines = new Dictionary<SceneObservation, string>();
        foreach (var u in whole.Units)
        {
            var kind = kindCategories.Contains(u.Category) ? u.Kind : null;
            var line = SceneObjectKinds.Listed(u.Category, kind);
            void Walk(OutlineNode node)
            {
                if (node.Row != null && !lines.ContainsKey(node.Row))
                    lines[node.Row] = line;
                foreach (var child in node.Children)
                    Walk(child);
            }
            Walk(u.Node);
        }
        return lines;
    }

    internal static (string Name, string? Place) ListedName(
        IReadOnlyList<SceneObservation>? entries,
        SceneObservation row
    )
    {
        if (entries != null && WholeOutlinerOf(entries) is { } whole)
        {
            if (wholeNames == null || wholeNamesByPlace != ByPlace)
            {
                wholeNames = ListedNames(whole);
                wholeNamesByPlace = ByPlace;
            }
            if (wholeNames.TryGetValue(row, out var found))
                return found;
        }
        return (RowName(row), null);
    }

    static Dictionary<SceneObservation, (string Name, string? Place)> ListedNames(BuildContext whole)
    {
        var names = new Dictionary<SceneObservation, (string Name, string? Place)>();
        void Walk(IReadOnlyList<OutlineNode> siblings, string? place)
        {
            var distinct = InventoryPresentationState.DistinctLabels(siblings);
            foreach (var node in siblings)
            {
                var at =
                    node.Level != OutlineLevel.Place ? place
                    : node.Placeless ? null
                    : node.Label;
                if (node.Row != null && !names.ContainsKey(node.Row))
                    names[node.Row] = (distinct.TryGetValue(node, out var shown) ? shown : node.Label, at);
                Walk(node.Children, at);
            }
        }
        var listed = whole.Units.Select(Entry);
        Walk(
            ByPlace ? OutlineTree.ByPlace(listed, kindCategories) : OutlineTree.ByCategory(listed, kindCategories),
            null
        );
        return names;
    }

    static GroupNode? GroupNodeOf(Unit u)
    {
        if (u.Crossing is not { } crossing)
            return null;
        var identity = u.CrossingPadMarkerId is { } padMarkerId
            ? CrossingObjectScene.Identity(crossing.Scene, crossing.Path, padMarkerId)
            : CrossingObjectScene.Identity(crossing.Scene, crossing.Path);
        return new GroupNode(
            u.Node.Label,
            Centre(u),
            identity,
            u.Members.Select(m => m.Row).OfType<SceneObservation>().ToArray()
        );
    }

    internal static Result Build(
        IReadOnlyList<SceneObservation>? rows,
        IReadOnlyList<SceneObservation>? inventory,
        string search,
        bool narrowed,
        Func<SceneObservation, double[]?>? trackPoint
    )
    {
        lastTops = null;
        var entries = inventory ?? rows ?? Array.Empty<SceneObservation>();
        Prepare(entries, trackPoint);
        var groupIndex = GroupIndexFor(entries);
        PrepareWhole(entries, trackPoint);
        var diagnostics = LogPending;
        var placeView = ByPlace;
        List<Unit> units;
        Result result;
        if (
            !narrowed
            && rows != null
            && wholeContext is { } whole
            && (rows.Count == entries.Count || AllRowsButSpans(rows, entries))
        )
        {
            var withoutSpans = rows.Count != entries.Count;
            units = whole.Units;
            result = new Result();
            if (diagnostics)
            {
                result.Hidden.AddRange(
                    withoutSpans
                        ? whole.Result.Hidden.Where(row => row.Reason != HiddenReason.TrackSpan)
                        : whole.Result.Hidden
                );
                result.Crossings.AddRange(whole.Result.Crossings);
                result.InspectionOnlyRows.AddRange(whole.Result.InspectionOnlyRows);
            }
        }
        else
        {
            var shaped = Shape(
                new BuildContext(
                    rows ?? Array.Empty<SceneObservation>(),
                    entries,
                    groupIndex,
                    search,
                    trackPoint,
                    diagnostics
                ),
                crossingNames
            );
            units = shaped.Units;
            result = shaped.Result;
        }
        var shown = units.Select(Entry).ToArray();
        var tops = placeView
            ? OutlineTree.ByPlace(shown, kindCategories)
            : OutlineTree.ByCategory(shown, kindCategories);
        foreach (var u in units)
        {
            Remember(result, u.Node, u);
            if (u.Row == null && GroupNodeOf(u) is { } node)
                result.GroupNodes[u.Key] = node;
        }
        result.Tops = lastTops = tops;
        result.GroupIndex = groupIndex;
        result.Listed = tops.Sum(t => t.Count);
        result.Unplaced = tops.Where(t =>
                t.Placeless || (t.Level == OutlineLevel.Category && t.Category == SceneCategory.Unclassified)
            )
            .Sum(t => t.Count);
        if (diagnostics)
        {
            result.CatchAll.AddRange(
                units.Where(u => u.Place == null || u.Category == SceneCategory.Unclassified).Select(Describe)
            );
            result.Violations.AddRange(OutlineTree.Violations(tops, placeView, places.All.Select(p => p.Name)));
        }
        return result;
    }

    static bool AllRowsButSpans(IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> entries)
    {
        var spans = 0;
        for (var i = 0; i < entries.Count; i++)
            if (SceneObjectRules.SpanWithoutRow(entries[i]))
                spans++;
        if (spans == 0 || rows.Count != entries.Count - spans)
            return false;
        for (var i = 0; i < rows.Count; i++)
            if (SceneObjectRules.SpanWithoutRow(rows[i]))
                return false;
        return true;
    }

    internal enum HiddenReason
    {
        SignHolder,
        OnePartGroup,
        TrackSpan,
    }

    internal readonly struct HiddenRow
    {
        internal HiddenRow(HiddenReason reason, string path)
        {
            Reason = reason;
            Path = path;
        }

        internal HiddenReason Reason { get; }
        internal string Path { get; }

        public override string ToString() =>
            (
                Reason == HiddenReason.SignHolder ? "sign holder "
                : Reason == HiddenReason.OnePartGroup ? "group with one part "
                : "track span "
            ) + Path;
    }

    static BuildContext Shape(BuildContext b, IReadOnlyDictionary<string, string>? numberedCrossings = null)
    {
        HideContainersAndSpans(b);
        BuildUnits(b);
        GroupProtectedCrossings(b);
        GroupUnprotectedCrossings(b);
        PlaceUnits(b, numberedCrossings);
        return b;
    }

    static OutlineEntry Entry(Unit u) => new(u.Node, u.Category, u.Kind, u.Place);

    static void Remember(Result result, OutlineNode node, Unit unit)
    {
        if (node.Row != null)
            result.Shown[node.Row] = new ShownGrouping(
                unit.Category,
                kindCategories.Contains(unit.Category) ? unit.Kind : null,
                unit.Place,
                unit.Bridge
            );
        foreach (var child in node.Children)
            Remember(result, child, unit);
    }

    static double[]? Centre(Unit u)
    {
        var at = u
            .Members.Select(m => m.Row)
            .OfType<SceneObservation>()
            .Where(HasPosition)
            .Select(r => r.Position)
            .ToArray();
        return at.Length == 0 ? null : new[] { at.Average(p => p[0]), at.Average(p => p[1]), at.Average(p => p[2]) };
    }

    static void HideContainersAndSpans(BuildContext b)
    {
        var hiddenGroups = b.GroupIndex.Hidden;
        var dissolved = b.GroupIndex.Dissolved;
        foreach (
            var r in b.Rows.Where(r =>
                hiddenGroups.Contains(r) || dissolved.Contains(r) || SceneObjectRules.SpanWithoutRow(r)
            )
        )
        {
            b.Hidden.Add(r);
            if (b.Diagnostics)
                b.Result.Hidden.Add(
                    new HiddenRow(
                        hiddenGroups.Contains(r) ? HiddenReason.SignHolder
                            : dissolved.Contains(r) ? HiddenReason.OnePartGroup
                            : HiddenReason.TrackSpan,
                        r.Identity.Path
                    )
                );
        }
        foreach (var e in b.Entries)
        {
            var at = new ScenePath(e.Identity.Scene, e.Identity.Path);
            if (e.GroupPath == null && e.HolderPath == null && !b.RootEntries.ContainsKey(at))
                b.RootEntries[at] = e;
        }
    }

    static void BuildUnits(BuildContext b)
    {
        var parts = new List<(SceneObservation Row, string Holder)>();
        foreach (var row in b.Rows.Where(r => !b.Hidden.Contains(r)))
        {
            var holder = MemberGroupOf(b.GroupIndex, row) ?? row.HolderPath;
            if (holder == null)
                b.Make(row, new ScenePath(row.Identity.Scene, row.Identity.Path), false).Node.Count = 1;
            else
                parts.Add((row, holder));
        }
        foreach (var (row, path) in parts)
        {
            var holderAt = new ScenePath(row.Identity.Scene, path);
            if (!b.ByPath.TryGetValue(holderAt, out var holder))
            {
                b.RootEntries.TryGetValue(holderAt, out var found);
                holder = b.Make(found, holderAt, true);
            }
            holder.Node.Children.Add(
                new OutlineNode
                {
                    Key = new ScenePath(row.Identity.Scene, row.Identity.Path).ToString(),
                    Label = RowName(row),
                    Row = row,
                    Count = 1,
                }
            );
            holder.Node.Count++;
        }
        foreach (var u in b.Units)
        {
            if (
                !u.Node.Context
                && u.Row != null
                && u.Node.Children.Count != 0
                && u.Row.GroupPath == null
                && u.Row.HolderPath == null
                && u.Row.FamilyId.IsSceneObjectGroup()
                && !u.Row.MatchesItself(b.Search)
                && !MatchesGrouping(u.Row, b.Search, b.Entries, b.TrackPoint)
            )
            {
                u.Node.Context = true;
                u.Node.Count--;
            }
            u.Node.Children.Sort(
                (x, y) =>
                {
                    var by = OutlineTree.NaturalComparer.Instance.Compare(x.Label, y.Label);
                    return by != 0 ? by : StringComparer.Ordinal.Compare(x.Row?.Identity.Path, y.Row?.Identity.Path);
                }
            );
        }
    }

    static void PlaceUnits(BuildContext b, IReadOnlyDictionary<string, string>? numberedCrossings)
    {
        var copiedCrossings = new Dictionary<Unit, (ScenePath Crossing, ScenePlace? Place)>();
        foreach (var u in b.Units)
        {
            var place =
                u.Row != null ? PlaceOf(u.Row, b.TrackPoint)
                : u.Crossing is { } at ? MembersPlace(u, at.Path, b.TrackPoint)
                : null;
            u.Place = place?.Name;
            if (u.Crossing is { } crossing)
            {
                if (numberedCrossings == null)
                    copiedCrossings[u] = (crossing, place);
                else if (numberedCrossings.TryGetValue(u.Key, out var name))
                    u.Node.Label = name;
            }
            if (u.Category == SceneCategory.GradeCrossing)
                u.Kind = SceneObjectRules.CrossingKind(u.Row?.FamilyId ?? FamilyId.CrossingObject);
            if (b.Diagnostics && u.Row?.InspectionOnly != null)
                b.Result.InspectionOnlyRows.Add(
                    u.Node.Label
                        + " ("
                        + u.Row.Identity.Path
                        + ") ["
                        + u.Row.Family
                        + "] under "
                        + SceneObjectCategories.Name(u.Category)
                        + ": "
                        + u.Row.LabeledInspectionOnly
                );
        }
        if (numberedCrossings != null)
            return;
        foreach (var group in copiedCrossings.GroupBy(pair => pair.Key.Place ?? ""))
        {
            var number = group.Count(pair => !ModObjects.Within(pair.Value.Crossing.Path));
            foreach (
                var pair in group
                    .Where(pair => ModObjects.IsRootPath(pair.Value.Crossing.Path))
                    .OrderBy(pair => pair.Value.Crossing.Scene, StringComparer.Ordinal)
                    .ThenBy(pair => pair.Value.Crossing.Path, ModObjects.PlacementOrder)
            )
                pair.Key.Node.Label = InventoryPresentationState.Numbered(
                    places.NameAt(ModObjects.NameOf(ModObjects.Plain(pair.Value.Crossing.Path)), pair.Value.Place),
                    ++number
                );
        }
    }

    static ScenePlace? MembersPlace(Unit u, string path, Func<SceneObservation, double[]?>? trackPoint)
    {
        var now = new List<double[]>();
        var then = new List<double[]>();
        foreach (var m in u.Members)
            if (Measure(m.Row, trackPoint) is { } at && PlacedBeforePatches(m.Row, trackPoint) is { } placedAt)
            {
                now.Add(at);
                then.Add(placedAt);
            }
        return places.Of(path, Mean(now), Mean(then));
    }

    static double[]? Mean(List<double[]> points) =>
        points.Count == 0 ? null : new[] { points.Average(p => p[0]), points.Average(p => p[1]) };

    static string Describe(Unit u) =>
        u.Node.Label + " [" + (u.Row?.Family ?? "no row") + "] " + (u.Row?.Identity.Path ?? u.Key.Replace("\n", " "));

    internal static string Tooltip(
        Result result,
        SceneObservation item,
        string label,
        bool changed,
        FailureKind? failure,
        IReadOnlyList<InspectionProblem>? problems = null
    )
    {
        ShownGrouping? shown = result.Shown.TryGetValue(item, out var found) ? found : null;
        var lines = new List<string?> { label, item.Identity.Path };
        var groupPath = MemberGroupOf(result.GroupIndex, item);
        if (groupPath != null)
            lines.Add(InventoryPresentationState.PartOf(item, groupPath));
        else if (item.FamilyId == FamilyId.SceneObject)
        {
            var railBridge = item.Bridge == BridgeKind.Rail || shown?.Bridge == BridgeKind.Rail;
            lines.Add(
                InventoryPresentationState.GroupLine(
                    InventoryPresentationState.TrackSide(
                        ComplexKind.SceneObject,
                        shown?.Category ?? item.Category,
                        railBridge ? BridgeKind.Rail : item.Bridge
                    )
                )
            );
        }
        if (groupPath == null && CrossingOf(wholeFrom, item) is { } crossing)
            lines.Add(InventoryPresentationState.PartOf(item, crossing.Label));
        if (shown is { } listed)
        {
            lines.Add(SceneObjectKinds.Listed(listed.Category, listed.Kind));
            if (listed.Place != null)
                lines.Add("Place: " + listed.Place);
        }
        if (!item.Active)
            lines.Add("Inactive");
        if (item.InspectionOnly != null)
            lines.Add(InventoryPresentationState.InspectionOnlyLine(item.InspectionOnly));
        if (failure != null)
            lines.Add(InventoryPresentationState.FailureTooltipLine(failure.Value));
        else if (changed)
            lines.Add(ChangedLine);
        lines.AddRange((problems ?? item.ProblemDetails).Select(problem => "Problem: " + problem.Text));
        return WithoutMarkup(String.Join("\n", lines));
    }

    internal const string ChangedLine = "This mod changes the object. See the Changes tab for details.";

    internal static string FolderTooltip(OutlineNode node) =>
        WithoutMarkup(
            node.Label
                + "\n"
                + node.Count.ToString(CultureInfo.InvariantCulture)
                + (node.Count == 1 ? " object" : " objects")
        );

    internal static string WithoutMarkup(string text) => text.Replace("<", "\\u003c").Replace(">", "\\u003e");

    internal static IReadOnlyList<KeyValuePair<string, int>> FitLabels()
    {
        var labels = new List<KeyValuePair<string, int>>();
        void Walk(OutlineNode node, int depth)
        {
            labels.Add(
                new KeyValuePair<string, int>(
                    (node.Row == null ? "(" + node.Count.ToString(CultureInfo.InvariantCulture) + ") " : "")
                        + node.Label,
                    depth
                )
            );
            foreach (var child in node.Children)
                Walk(child, depth + 1);
        }
        foreach (var top in lastTops ?? Array.Empty<OutlineNode>())
            Walk(top, 0);
        return labels;
    }

    static bool detailLogged;

    internal static void Log(Result result, int rowsShown, string search, string filter)
    {
        var tops = String.Join(
            ", ",
            result.Tops.Select(t => t.Label + "=" + t.Count.ToString(CultureInfo.InvariantCulture))
        );
        PatcherLog.Debug(
            "Built the outliner. View: "
                + (ByPlace ? "Place" : "Category")
                + ". Top-level folders: "
                + result.Tops.Count
                + ". Objects listed: "
                + result.Listed
                + ". Objects matching the search and filter: "
                + rowsShown
                + ". Objects with no row of their own: "
                + result.Hidden.Count
                + ". Objects under No place or Unclassified: "
                + result.Unplaced
                + ". Objects missing from the tree: "
                + (rowsShown - result.Hidden.Count - result.Listed)
                + ". Filter: "
                + filter
                + ". Search: '"
                + search
                + "'. Categories with kind subfolders: {"
                + String.Join(
                    ", ",
                    kindCategories.Select(SceneObjectCategories.Name).OrderBy(k => k, StringComparer.Ordinal)
                )
                + "}. Top-level object counts: ["
                + tops
                + "]"
        );
        PatcherLog.Debug(
            "Outliner objects with no place or category: "
                + result.CatchAll.Count
                + " {"
                + String.Join(" | ", result.CatchAll)
                + "}. Problems in the outliner tree: "
                + result.Violations.Count
                + " {"
                + String.Join(" | ", result.Violations)
                + "}"
        );
        if (detailLogged && !String.IsNullOrEmpty(search))
            return;
        detailLogged = true;
        PatcherLog.Debug("Places found for the outliner: " + placesLine);
        PatcherLog.Debug(
            "Crossings grouped in the outliner: "
                + result.Crossings.Count
                + " {"
                + String.Join(" | ", result.Crossings)
                + "}"
        );
        PatcherLog.Debug(
            "Objects listed for inspection only in the outliner: "
                + result.InspectionOnlyRows.Count
                + " {"
                + String.Join(" | ", result.InspectionOnlyRows)
                + "}"
        );
        PatcherLog.Debug(
            "Outliner exclusions, native containers and track spans: "
                + result.Hidden.Count
                + " {"
                + String.Join(" | ", result.Hidden)
                + "}"
        );
    }

    sealed class UnprotectedCrossing(ScenePath crossing, string? padMarkerId)
    {
        internal readonly ScenePath Crossing = crossing;
        internal readonly string? PadMarkerId = padMarkerId;
        internal readonly List<Unit> Members = new();
    }

    static bool CanJoinCrossing(SceneObservation r) =>
        !r.SeparatePart && (r.FamilyId.IsCrossingEquipment() || SceneObjectRules.IsCrossbuck(r));

    static int CrossingChildRank(SceneObservation? row) =>
        row == null ? 99
        : SceneObjectRules.IsCrossbuck(row) ? 0
        : FamilyDescriptors.ById(row.FamilyId)?.CrossingRank ?? 5;

    static string CrossingMemberLabel(SceneObservation? row, string label) =>
        row != null
        && !ModObjects.IsRootPath(row.Identity.Path)
        && (
            row.FamilyId == FamilyId.CrossingMast
            || row.FamilyId == FamilyId.CrossingBell
            || SceneObjectRules.IsCrossbuck(row)
        )
            ? ModObjects.NameOf(row.Identity.Path)
            : label;

    static int CompareCrossingChildren(OutlineNode a, OutlineNode b)
    {
        var byKind = CrossingChildRank(a.Row).CompareTo(CrossingChildRank(b.Row));
        if (byKind != 0)
            return byKind;
        var byName = StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
        return byName != 0
            ? byName
            : StringComparer.Ordinal.Compare(a.Row?.Identity.Path ?? a.Key, b.Row?.Identity.Path ?? b.Key);
    }

    internal static string[] CrossingPartLabels(IEnumerable<SceneObservation> parts)
    {
        var rows = parts
            .Select(part => new OutlineNode { Row = part, Label = CrossingMemberLabel(part, RowName(part)) })
            .ToArray();
        Array.Sort(rows, CompareCrossingChildren);
        return rows.Select(row => row.Label).ToArray();
    }

    static void Join(Unit holder, Unit member)
    {
        member.Node.Label = CrossingMemberLabel(member.Row, member.Node.Label);
        holder.Node.Children.Add(member.Node);
        holder.Node.Count += member.Node.Count;
    }

    static void GroupProtectedCrossings(BuildContext b)
    {
        var controllers = b
            .Entries.Where(e => e.FamilyId == FamilyId.CrossingController && e.HolderPath == null)
            .ToArray();
        var controllersPerFolder = new Dictionary<ScenePath, int>();
        foreach (var c in controllers)
        {
            var folder = ModObjects.ParentOf(c.Identity.Path);
            if (folder == null)
                continue;
            var at = new ScenePath(c.Identity.Scene, folder);
            controllersPerFolder.TryGetValue(at, out var count);
            controllersPerFolder[at] = count + 1;
        }
        string? SoleControllerFolder(SceneObservation c)
        {
            var folder = ModObjects.ParentOf(c.Identity.Path);
            if (folder == null || controllersPerFolder[new ScenePath(c.Identity.Scene, folder)] != 1)
                return null;
            return ReadFacts(c, SceneObjectRules.CrossingMayShareHolder) ? folder : null;
        }
        var ownFolders = controllers.ToDictionary(c => c, SoleControllerFolder);
        SceneObservation? ControllerOf(SceneObservation r)
        {
            if (!CanJoinCrossing(r))
                return null;
            var path = r.Identity.Path;
            return controllers
                .Where(c =>
                    c.Identity.Scene == r.Identity.Scene
                    && path.StartsWith(c.Identity.Path + "/", StringComparison.Ordinal)
                )
                .OrderByDescending(c => c.Identity.Path.Length)
                .FirstOrDefault()
                ?? controllers.FirstOrDefault(c =>
                    c.Identity.Scene == r.Identity.Scene
                    && ownFolders[c] != null
                    && ModObjects.ParentOf(path) == ownFolders[c]
                );
        }
        var joined = new HashSet<Unit>();
        foreach (var u in b.Units.ToArray())
        {
            var controller = u.Row == null ? null : ControllerOf(u.Row);
            if (controller == null)
                continue;
            var key = new ScenePath(controller.Identity.Scene, controller.Identity.Path);
            if (!b.ByPath.TryGetValue(key, out var holder))
                holder = b.Make(controller, key, true);
            Join(holder, u);
            joined.Add(u);
        }
        b.Units.RemoveAll(joined.Contains);
        foreach (var c in b.Units)
        {
            if (c.Row is not { FamilyId: FamilyId.CrossingController } controller || c.Node.Children.Count == 0)
                continue;
            c.Node.Children.Sort(CompareCrossingChildren);
            var own = ModObjects.NameOf(controller.Identity.Path);
            if (
                ownFolders.TryGetValue(controller, out var folder)
                && folder != null
                && (
                    own.Equals("Crossing", StringComparison.OrdinalIgnoreCase)
                    || own.Equals("Grade Crossing", StringComparison.OrdinalIgnoreCase)
                )
            )
                c.Node.Label = ModObjects.NameOf(folder);
            if (b.Diagnostics)
                b.Result.Crossings.Add(
                    "protected "
                        + c.Node.Label
                        + " ("
                        + controller.Identity.Path
                        + "): "
                        + String.Join(", ", c.Node.Children.Select(m => m.Row?.Family + " " + m.Label))
                );
        }
    }

    internal static string CrossingNodeKey(string scene, string path, string? padMarkerId) =>
        "crossing\n" + scene + "\n" + path + "\n" + padMarkerId;

    static void GroupUnprotectedCrossings(BuildContext b)
    {
        var crossingObjects = new HashSet<ScenePath>();
        var sharedPadIds = new Dictionary<ScenePath, HashSet<string>>();
        foreach (var e in b.Entries.Where(e => SceneObjectRules.IsCrossbuck(e) || e.FamilyId == FamilyId.CrossingPad))
        {
            var parent = ModObjects.ParentOf(e.Identity.Path);
            if (parent == null)
                continue;
            var crossing = new ScenePath(e.Identity.Scene, parent);
            crossingObjects.Add(crossing);
            if (SceneObjectRules.IsCrossbuck(e) && e.Identity.PadMarkerId is { Length: > 0 } padMarkerId)
            {
                if (!sharedPadIds.TryGetValue(crossing, out var ids))
                    sharedPadIds[crossing] = ids = new HashSet<string>(StringComparer.Ordinal);
                ids.Add(padMarkerId);
            }
        }
        var crossings = new Dictionary<(ScenePath, string?), UnprotectedCrossing>();
        foreach (var u in b.Units)
        {
            var r = u.Row;
            if (r == null || r.SeparatePart || !(SceneObjectRules.IsCrossbuck(r) || r.FamilyId == FamilyId.CrossingPad))
                continue;
            var parent = ModObjects.ParentOf(r.Identity.Path);
            if (parent == null)
                continue;
            var crossing = new ScenePath(r.Identity.Scene, parent);
            if (!crossingObjects.Contains(crossing))
                continue;
            string? padMarkerId = null;
            if (sharedPadIds.TryGetValue(crossing, out var ids))
            {
                var id = r.CrossingPadMarkerId;
                if (id != null && ids.Contains(id))
                    padMarkerId = id;
                else if (b.Diagnostics)
                    b.Result.Crossings.Add(
                        "unmatched in shared crossing "
                            + crossing.Path
                            + ": "
                            + r.Family
                            + " "
                            + ModObjects.NameOf(r.Identity.Path)
                            + " (marker ID "
                            + (id ?? "none")
                            + ")"
                    );
            }
            if (!crossings.TryGetValue((crossing, padMarkerId), out var found))
                crossings[(crossing, padMarkerId)] = found = new UnprotectedCrossing(crossing, padMarkerId);
            found.Members.Add(u);
        }
        var joined = new HashSet<Unit>();
        var crossingRows = new Dictionary<(ScenePath, string?), Unit>();
        foreach (var u in b.Units)
        {
            if (u.Row is not { FamilyId: FamilyId.CrossingObject } row)
                continue;
            var key = (new ScenePath(row.Identity.Scene, row.Identity.Path), (string?)row.Identity.PadMarkerId);
            if (!crossingRows.ContainsKey(key))
                crossingRows[key] = u;
        }
        var crossingEntries = new Dictionary<(ScenePath, string?), SceneObservation>();
        foreach (var e in b.Entries.Where(e => e.FamilyId == FamilyId.CrossingObject))
        {
            var key = (new ScenePath(e.Identity.Scene, e.Identity.Path), (string?)e.Identity.PadMarkerId);
            if (!crossingEntries.ContainsKey(key))
                crossingEntries[key] = e;
        }
        foreach (var crossing in crossings.Values.Where(c => c.Members.Count >= 2))
        {
            crossingRows.TryGetValue((crossing.Crossing, crossing.PadMarkerId), out var own);
            var row = own?.Row;
            if (row == null)
                crossingEntries.TryGetValue((crossing.Crossing, crossing.PadMarkerId), out row);
            var unit = new Unit(
                CrossingNodeKey(crossing.Crossing.Scene, crossing.Crossing.Path, crossing.PadMarkerId),
                ModObjects.NameOf(ModObjects.Plain(crossing.Crossing.Path)),
                row,
                own == null && row != null,
                SceneClassification.Class(SceneCategory.GradeCrossing, null)
            )
            {
                Members = crossing.Members,
                Crossing = crossing.Crossing,
                CrossingPadMarkerId = crossing.PadMarkerId,
            };
            var node = unit.Node;
            if (own != null)
            {
                node.Count += own.Node.Count;
                joined.Add(own);
            }
            foreach (var m in crossing.Members)
            {
                Join(unit, m);
                joined.Add(m);
            }
            node.Children.Sort(CompareCrossingChildren);
            b.Units.Add(unit);
            if (b.Diagnostics)
                b.Result.Crossings.Add(
                    "unprotected "
                        + node.Label
                        + " ("
                        + crossing.Crossing.Path
                        + (crossing.PadMarkerId == null ? "" : ", pad marker " + crossing.PadMarkerId)
                        + "): "
                        + String.Join(", ", crossing.Members.Select(m => m.Row?.Family + " " + m.Node.Label))
                );
        }
        b.Units.RemoveAll(joined.Contains);
    }
}
