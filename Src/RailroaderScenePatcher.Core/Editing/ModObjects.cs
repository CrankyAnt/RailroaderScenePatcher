// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public interface IModObjectScene
{
    object Build(TargetIdentity identity, object source, Placement placement, string? markerId);
    void Remove(object modObject);
}

public abstract class ModObjectHost : IModObjectScene
{
    public abstract object Build(TargetIdentity identity, object source, Placement placement, string? markerId);
    public abstract void Remove(object modObject);

    public virtual bool SupportsSources => false;

    public virtual string? BuildOf(object source) => null;

    public virtual IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) =>
        Array.Empty<SourceInstance>();

    public virtual IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => Array.Empty<SourceInstance>();

    public virtual IReadOnlyList<object> PartMarkers(object source) => Array.Empty<object>();

    public virtual IReadOnlyList<object> WhistleSigns(object crossing) => Array.Empty<object>();

    public virtual string? PartPath(object holder, object part) => null;

    public virtual object Build(
        TargetIdentity identity,
        object source,
        Placement placement,
        string? markerId,
        IReadOnlyList<string> partMarkerIds
    ) => throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual bool SupportsPads => false;

    public virtual object BuildPad(
        TargetIdentity identity,
        object source,
        Placement placement,
        string id,
        TrackLocation location
    ) => throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual double[] PlacedPadPosition(object crossing, object pad, Placement placement) =>
        throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual object BuildCrossing(
        TargetIdentity identity,
        object source,
        Placement placement,
        IReadOnlyList<string> ids,
        IReadOnlyList<TrackLocation>? locations,
        IReadOnlyList<string> whistleSignIds
    ) => throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual bool SupportsMasts => false;

    public virtual IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() =>
        Array.Empty<(TargetIdentity, double[])>();

    public virtual object BuildMast(TargetIdentity identity, object source, Placement placement, object destination) =>
        throw new InvalidOperationException(ModObjects.Unavailable);

    public virtual bool SupportsNames => false;

    public virtual void Name(object modObject, string? name) =>
        throw new InvalidOperationException(ModObjects.NamesUnavailable);

    public virtual string? NameOf(object modObject) => null;
}

public sealed class SourceInstance
{
    public SourceInstance(string path, object handle)
    {
        Path = path;
        Handle = handle;
    }

    public string Path { get; }
    public object Handle { get; }
}

public static class ModObjects
{
    public const string SourceMember = "source",
        BuildMember = "build",
        RequiredVersion = "0.5.0",
        KeyPrefix = "mod-object-";
    const string Open = " [mod object ",
        Close = "]";
    public const string Unavailable = "Mod objects are unavailable in this scene.";
    public const string NeedsPlacement = "Add a placement to the mod object's modification.";
    public const string TargetShape =
        "Invalid mod object. Use the source's scene, component, and structure in the target. If the source is a part, use scene-object-v1 for the structure. End the target path with [mod object <mod ID> <modification ID>]. Use the ID of the mod that supplies the scene patch file.";

    public static string ChangedModId(string markedModId, string modId) =>
        "This mod object belongs to the mod ID "
        + markedModId.Replace(':', '/')
        + ", but the mod's ID is now "
        + modId
        + ". Change the ID in Info.json back to "
        + markedModId.Replace(':', '/')
        + ", or replace "
        + markedModId
        + " with "
        + Safe(modId)
        + " in every object path in Data/scene-patches.json.";

    internal static string? OtherMarkedModId(string path, string key)
    {
        var mark = MarkOf(path) ?? "";
        var start = Open.Length - 1;
        var length = mark.Length - start - (" " + Safe(key) + Close).Length;
        return
            length > 0 && mark == Mark(mark.Substring(start, length), key) && mark.IndexOf(' ', start) == start + length
            ? mark.Substring(start, length)
            : null;
    }

    public const string SourceMissing = "The source of this mod object doesn't match any object in the loaded map.";
    public const string SourceAmbiguous =
        "The source of this mod object matches more than one object in the loaded map.";
    public const string InvalidBuild = "Invalid mod object: the source's build must be a non-empty string.";

    public static string FallbackWarning(string scenePatchFile, string id, string original, string instance) =>
        "The patcher built mod object "
        + id
        + " in "
        + scenePatchFile
        + " from "
        + instance
        + " because its source "
        + original
        + " isn't in the loaded map.";

    public const string Taken = "Another object already has this mod object's path.";
    public const string UnfinishedRemoval = "Scene Patcher hasn't removed the unfinished mod object.";
    public const string NeedsMarkerId =
        "Invalid mod object: a mod object that is a scene marker needs a marker ID of its own.";
    public const string TeleportNameMember = "teleportName";
    public const string TeleportNameNotAString = "Invalid teleport name: a teleport name must be a non-empty string.";
    public const string TeleportNameOnlySpawnPoints =
        "Invalid teleport name: only a duplicated spawn point can have a teleport name.";
    public const string TeleportNameSlash =
        "Remove any slashes (/) from the teleport name. Slashes separate parts of an object's path.";
    public const string NamesUnavailable = "Mod object names are unavailable in this scene.";

    public static string? TeleportNameProblem(string? name) =>
        name == null || name.Length == 0 ? null
        : name.Trim().Length == 0 ? TeleportNameNotAString
        : name.IndexOf('/') >= 0 ? TeleportNameSlash
        : null;

    public static bool TakesTeleportName(string? structure) => structure == SpawnPoints.Structure;

    public const string KeepsMarkerId = "A mod object keeps a marker ID of its own.";
    public const string NoPadTrack =
        "The game couldn't find track near the crossing pad. Place it closer to the track.";
    public const string NoCrossingPadTrack =
        "The game couldn't find track near a crossing pad. Click on a track at a place where each pad of the crossing has track within 25 meters.";
    public const string DestinationControllerMember = "destinationController";
    public const string NoMastController = "Place the mast within 100 m of a crossing controller.";
    public const string ChooseMastController =
        "The nearest crossing controllers are the same distance away. Select one.";
    public const string MastControllerChanged = "The nearest crossing controller changed. Place the mast again.";
    internal const string MastDestinationMissing =
        "The recorded crossing controller doesn't match exactly one object in the loaded map.";
    internal const string MastDestinationRequired =
        "A duplicated crossing mast needs a destinationController that names its crossing controller.";
    internal const string MastDestinationShape =
        "Only a duplicated crossing mast can have a destinationController. It must name the crossing controller that holds the mast.";

    internal static IModObjectScene? Scene(SceneTargetHandler? scene) => scene?.ModObjectBuilder;

    internal static ModObjectHost? Host(SceneTargetHandler? scene) => Scene(scene) as ModObjectHost;

    internal static TargetIdentity PadOf(TargetIdentity crossing, string relativePath) =>
        new TargetIdentity(
            crossing.Scene,
            crossing.Path + "/" + relativePath,
            TargetKeys.MarkerComponent,
            CrossingPadScene.Structure
        );

    internal static ModObjectHost? MastScene(SceneTargetHandler? scene)
    {
        var host = Host(scene);
        return host != null && host.SupportsMasts ? host : null;
    }

    internal static IReadOnlyList<TargetIdentity> NearestMastControllers(ModObjectHost world, double[] at)
    {
        const double limit = 100,
            tieTolerance = 0.01;
        var nearby = world
            .MastControllers()
            .Select(candidate =>
                (candidate.Identity, Distance: Math.Sqrt(candidate.Position.Zip(at, (x, y) => (x - y) * (x - y)).Sum()))
            )
            .Where(candidate => candidate.Distance <= limit)
            .ToArray();
        if (nearby.Length == 0)
            return Array.Empty<TargetIdentity>();
        var nearest = nearby.Min(candidate => candidate.Distance);
        return nearby
            .Where(candidate => candidate.Distance - nearest <= tieTolerance)
            .Select(candidate => candidate.Identity)
            .OrderBy(identity => identity.Label, StringComparer.Ordinal)
            .ToArray();
    }

    public const string PartMarkerIdsMember = "partMarkerIds";
    public const string PartTrackLocationsMember = "partTrackLocations";
    public const string PartTrackLocationsShape =
        "A mod object made from a crossing needs one track location for each pad marker ID.";

    internal static bool HasCrossingPads(string? structure) =>
        structure == CrossingObjectScene.Structure || structure == CrossingCoverageScene.Structure;

    internal static ModObjectHost? PadScene(SceneTargetHandler? scene)
    {
        var host = Host(scene);
        return host != null && host.SupportsPads ? host : null;
    }

    public const string PartMarkerIdsShape =
        "Invalid mod object: partMarkerIds must be a list of marker IDs that differ from each other and from markerId.";
    public const string PartMarkerIdsOnlyModObject = "Invalid modification: only a mod object can have partMarkerIds.";

    public static string PartMarkerIdCount(int pads, int ids) =>
        "Invalid mod object: partMarkerIds must contain a marker ID for each crossing pad of the source. The source has "
        + pads
        + " pads, and partMarkerIds has "
        + ids
        + " IDs.";

    public const string WhistleSignMarkerIdsMember = "whistleSignMarkerIds";
    public const string WhistleSignsRequiredVersion = "1.3.0";
    public const string WhistleSignMarkerIdsShape =
        "Invalid mod object: whistleSignMarkerIds must be a list of marker IDs that differ from each other and from the crossing pads' marker IDs.";
    public const string WhistleSignMarkerIdsOnlyCrossings =
        "Invalid modification: only a mod object made from a crossing can have whistleSignMarkerIds.";

    public static string WhistleSignMarkerIdCount(int signs, int ids) =>
        "Invalid mod object: whistleSignMarkerIds must contain a marker ID for each whistle sign of the source. The source has "
        + signs
        + " whistle signs, and whistleSignMarkerIds has "
        + ids
        + " IDs.";

    internal static InspectionProblem WhistleSignOffTrack(string name) =>
        new InspectionProblem(
            "The whistle sign "
                + name
                + " isn't on track yet, so it has no effect. Select the sign, and then set its track location on the Connections tab.",
            InspectionProblemKind.WhistleSign,
            readsWhenDisabled: true
        );

    public static string? OwnGlobalId(string? sourceId, string path)
    {
        var mark = MarkOf(path);
        return String.IsNullOrEmpty(sourceId) || mark == null ? sourceId : sourceId + " " + mark;
    }

    public static readonly IReadOnlyList<KeyValuePair<string, string>> NotCopied = new[]
    {
        new KeyValuePair<string, string>("Helpers.MilePost", "origin"),
    };

    public static bool StandsBesideHolder(string? structure) => structure == CrossingPadScene.Structure;

    public static bool IsSceneMarker(string? structure) =>
        structure == TrackMarkerScene.Structure
        || structure == MilepostScene.Structure
        || structure == CrossingPadScene.Structure;

    public static bool BindsAtPlacement(string? structure) =>
        structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure;

    static string Safe(string text) => (text ?? "").Replace('/', ':');

    public static string Path(string sourcePath, string modId, string key) =>
        Plain(sourcePath) + " " + Mark(modId, key);

    public static string Mark(string modId, string key) => Open.Substring(1) + Safe(modId) + " " + Safe(key) + Close;

    static bool IsName(string name) =>
        name.EndsWith(Close, StringComparison.Ordinal) && name.IndexOf(Open, StringComparison.Ordinal) > 0;

    public static bool IsRootPath([NotNullWhen(true)] string? path) =>
        path != null && IsName(path.Substring(path.LastIndexOf('/') + 1));

    public static string? RootOf(string? path)
    {
        if (path == null)
            return null;
        string? root = null;
        for (var start = 0; start <= path.Length; )
        {
            var end = path.IndexOf('/', start);
            if (end < 0)
                end = path.Length;
            if (IsName(path.Substring(start, end - start)))
                root = path.Substring(0, end);
            start = end + 1;
        }
        return root;
    }

    public static bool Within(string? path) => RootOf(path) != null;

    public static bool MadeBy(string path, string modId) =>
        !String.IsNullOrEmpty(modId) && MarkOf(path) != null && PlacementKey(path).Mod == Safe(modId);

    public static string? MarkOf(string path)
    {
        var root = RootOf(path);
        if (root == null)
            return null;
        var name = NameOf(root);
        return name.Substring(name.LastIndexOf(Open, StringComparison.Ordinal) + 1);
    }

    internal static string? KeyIn(string path) =>
        IsRootPath(path) && MarkOf(path) is { } mark
            ? mark.Substring(mark.LastIndexOf(' ') + 1, mark.Length - mark.LastIndexOf(' ') - 1 - Close.Length)
            : null;

    public static readonly IComparer<string> PlacementOrder = Comparer<string>.Create(
        (a, b) =>
        {
            var x = PlacementKey(a);
            var y = PlacementKey(b);
            var order = StringComparer.Ordinal.Compare(x.Mod, y.Mod);
            if (order == 0)
                order = x.Sequence.CompareTo(y.Sequence);
            return order != 0 ? order : StringComparer.Ordinal.Compare(a, b);
        }
    );

    static (string Mod, long Sequence) PlacementKey(string path)
    {
        var mark = MarkOf(path);
        if (mark == null)
            return (path ?? "", 0);
        mark = mark.Substring(Open.Length - 1).TrimEnd(']');
        var space = mark.LastIndexOf(' ');
        return space < 0 ? ("", Sequence(mark)) : (mark.Substring(0, space), Sequence(mark.Substring(space + 1)));
    }

    public static long Sequence(string? key)
    {
        if (key == null)
            return 1;
        var dash = key.LastIndexOf('-');
        if (
            dash > 0
            && dash < key.Length - 1
            && key.Length - dash <= 10
            && key[dash + 1] != '0'
            && key.Substring(dash + 1).All(Char.IsDigit)
        )
            return Int64.Parse(key.Substring(dash + 1), System.Globalization.CultureInfo.InvariantCulture);
        return 1;
    }

    public static string NextKey(string stem, ICollection<string> used)
    {
        var held = used.Where(key => key.StartsWith(KeyPrefix, StringComparison.Ordinal)).ToArray();
        if (held.Length == 0 && !used.Contains(stem))
            return stem;
        var n = Math.Max(1, held.Length == 0 ? 1 : held.Max(Sequence)) + 1;
        while (used.Contains(stem + "-" + n))
            n++;
        return stem + "-" + n;
    }

    public static string Canonical(string path)
    {
        var root = RootOf(path);
        return root == null ? path : MarkOf(root) + path.Substring(root.Length);
    }

    public static bool SamePath(string? a, string? b) =>
        a == b || (a != null && b != null && Canonical(a) == Canonical(b));

    public static string Moved(string path, string? standingRoot)
    {
        var root = RootOf(path);
        return root == null || standingRoot == null ? path : standingRoot + path.Substring(root.Length);
    }

    [return: NotNullIfNotNull(nameof(path))]
    public static string? Plain(string? path)
    {
        if (path == null)
            return null;
        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
            while (IsName(segments[i]))
                segments[i] = segments[i].Substring(0, segments[i].LastIndexOf(Open, StringComparison.Ordinal));
        return String.Join("/", segments);
    }

    public static string? StructureOf(string? sourceStructure) =>
        sourceStructure == ChildObjects.Structure ? SceneObjects.Structure : sourceStructure;

    public static string Beside(string sourcePath, string? group)
    {
        var source = Plain(sourcePath);
        var parent = group == null ? null : ParentOf(Plain(group));
        return group == null ? source
            : parent == null ? NameOf(source)
            : parent + "/" + NameOf(source);
    }

    public static string? StandsIn(string target, string source, string builtFrom)
    {
        string? written = ParentOf(target),
            above = ParentOf(source),
            parent = ParentOf(builtFrom);
        if (written == null || above == null || !(above + "/").StartsWith(written + "/", StringComparison.Ordinal))
            return parent;
        for (string? at = above; at != null && at != written && parent != null; at = ParentOf(at))
            parent = ParentOf(parent);
        return parent;
    }

    public static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);

    public static string? ParentOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? null : path.Substring(0, slash);
    }
}

public static class PlacingGhostRules
{
    public static bool ShownWhenPlaced<T>(
        T node,
        T source,
        Func<T, T> parent,
        Func<T, bool> active,
        ICollection<T> culled
    )
        where T : class
    {
        if (node == null || source == null || parent == null || active == null)
            return false;
        for (var at = node; at != null; at = parent(at))
        {
            if (ReferenceEquals(at, source))
                return true;
            if (!active(at) && (culled == null || !culled.Contains(at)))
                return false;
        }
        return false;
    }
}
