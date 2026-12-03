// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // A scene that builds mod objects: objects a mod created with Duplicate from a supported scene object. A mod
    // object stands beside its source in the hierarchy, under the path its modification's target names, so the
    // capability of its family resolves and edits it like any other object of that family.
    public interface IModObjectScene {
        // Builds the mod object of the identity from the source object, at the placement, and returns it. Afterwards
        // the identity resolves to that object alone. The source is read and never changed. A mod object that is a
        // scene marker holds markerId as its marker ID before it starts, so it never registers under its source's.
        // It throws, and leaves nothing behind, when the object cannot be built or another object already stands
        // under the identity.
        object Build(TargetIdentity identity, object source, Placement placement, string markerId);
        // Removes a mod object this scene built, with everything below it.
        void Remove(object modObject);
    }
    // Deep base class for a host that builds and manages mod objects, providing virtual defaults for optional
    // source-fallback, part-marker, crossing-pad, mast-controller, and teleport-name capabilities.
    public abstract class ModObjectHost : IModObjectScene {
        public abstract object Build(TargetIdentity identity, object source, Placement placement, string markerId);
        public abstract void Remove(object modObject);

        // Source model/build signatures and identical-instance lookup for missing originals (ADR 0008).
        public virtual bool SupportsSources => false;
        public virtual string BuildOf(object source) => null;
        public virtual IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) => Array.Empty<SourceInstance>();
        public virtual IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => Array.Empty<SourceInstance>();

        // Scene markers below a source (such as crossing pads below a crossing) that receive their own marker IDs.
        public virtual IReadOnlyList<object> PartMarkers(object source) => Array.Empty<object>();
        public virtual object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds) =>
            throw new InvalidOperationException(ModObjects.Unavailable);

        // Crossing pads and crossing copies built with bound track locations.
        public virtual bool SupportsPads => false;
        public virtual object BuildPad(TargetIdentity identity, object source, Placement placement, string id, TrackLocation location) =>
            throw new InvalidOperationException(ModObjects.Unavailable);
        public virtual double[] PlacedPadPosition(object crossing, object pad, Placement placement) =>
            throw new InvalidOperationException(ModObjects.Unavailable);
        public virtual object BuildCrossing(TargetIdentity identity, object source, Placement placement, IReadOnlyList<string> ids, IReadOnlyList<TrackLocation> locations) =>
            throw new InvalidOperationException(ModObjects.Unavailable);

        // Crossing masts duplicated onto a destination crossing controller.
        public virtual bool SupportsMasts => false;
        public virtual IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() =>
            Array.Empty<(TargetIdentity, double[])>();
        public virtual object BuildMast(TargetIdentity identity, object source, Placement placement, object destination) =>
            throw new InvalidOperationException(ModObjects.Unavailable);

        // Custom object names in the game (such as a duplicated spawn point's teleport name).
        public virtual bool SupportsNames => false;
        public virtual void Name(object modObject, string name) => throw new InvalidOperationException(ModObjects.NamesUnavailable);
        public virtual string NameOf(object modObject) => null;
    }
    // A loaded object that can stand in for a missing original, with the hierarchy path the log names it by.
    public sealed class SourceInstance {
        public SourceInstance(string path, object handle) { Path = path; Handle = handle; }
        public string Path { get; }
        public object Handle { get; }
    }
    // The texts and the hierarchy path of mod objects. A mod object's name ends with a mark that holds the supplying
    // mod and the modification's key, so its path is unique among the loaded objects and names no place: the place of
    // a mod object comes from where it stands.
    public static class ModObjects {
        public const string SourceMember = "source", BuildMember = "build", RequiredVersion = "0.5.0", KeyPrefix = "mod-object-";
        const string Open = " [mod object ", Close = "]";
        public const string Unavailable = "Mod objects are unavailable in this scene.";
        public const string NeedsPlacement = "Invalid mod object: a mod object needs a placement.";
        public const string TargetShape = "Invalid mod object. Use the source's scene, component, and structure in the target. If the source is a part, use scene-object-v1 for the structure. End the target path with [mod object <mod ID> <modification ID>]. Use the ID of the mod that supplies the scene patch file.";
        public const string SourceMissing = "The source of this mod object doesn't match any object in the loaded map.";
        public const string SourceAmbiguous = "The source of this mod object matches more than one object in the loaded map.";
        public const string InvalidBuild = "Invalid mod object: the source's build must be a non-empty string.";
        // The Player log warning when the patcher uses another map object because the original is missing.
        public static string FallbackWarning(string scenePatchFile, string id, string original, string instance) =>
            "The patcher built mod object " + id + " in " + scenePatchFile + " from " + instance + " because its source " + original + " isn't in the loaded map.";
        public const string Taken = "Another object already has this mod object's path.";
        public const string UnfinishedRemoval = "The unfinished mod object still needs to be removed.";
        public const string NeedsMarkerId = "Invalid mod object: a mod object that is a scene marker needs a marker ID of its own.";
        // The member of a duplicated spawn point's modification that holds its teleport name, and its refusals.
        public const string TeleportNameMember = "teleportName";
        public const string TeleportNameNotAString = "Invalid teleport name: a teleport name must be a non-empty string.";
        public const string TeleportNameOnlySpawnPoints = "Invalid teleport name: only a duplicated spawn point can have a teleport name.";
        public const string TeleportNameSlash = "A teleport name can't contain a slash (/), because a slash splits the hierarchy path.";
        public const string NamesUnavailable = "Mod object names are unavailable in this scene.";
        // Why the text can't be a teleport name, or null. Null and empty text clear the teleport name and pass.
        public static string TeleportNameProblem(string name) =>
            name == null || name.Length == 0 ? null : name.Trim().Length == 0 ? TeleportNameNotAString : name.IndexOf('/') >= 0 ? TeleportNameSlash : null;
        // Whether a mod object of the structure takes a teleport name.
        public static bool TakesTeleportName(string structure) => structure == SpawnPoints.Structure;
        public const string KeepsMarkerId = "A mod object keeps a marker ID of its own.";
        // The marker IDs of the scene markers below a mod object, the pads of a duplicated crossing, in hierarchy order.
        public const string NoPadTrack = "The game couldn't find track near the crossing pad. Place it closer to the track.";
        public const string DestinationControllerMember = "destinationController";
        public const string NoMastController = "No crossing controller is near enough for the mast to work. Place it within 100 m of a crossing controller.";
        public const string ChooseMastController = "Select a crossing controller. The nearest controllers are equally close.";
        public const string MastControllerChanged = "The nearest crossing controller changed. Choose a placement again.";
        internal const string MastDestinationMissing = "The recorded crossing controller doesn't match a unique object in the loaded map.";
        internal const string MastDestinationRequired = "A duplicated crossing mast needs a destinationController that names its crossing controller.";
        internal const string MastDestinationShape = "Only a duplicated crossing mast can have a destinationController. It must name the crossing controller that holds the mast.";
        internal static IModObjectScene Scene(IScene scene) =>
            scene is SceneCapabilities capabilities ? capabilities.ModObjectWorld : scene as IModObjectScene ?? (scene as SceneTargetHandler)?.ModObjectBuilder;
        internal static ModObjectHost Host(IScene scene) => Scene(scene) as ModObjectHost;
        internal static ModObjectHost MastScene(IScene scene) {
            var host = Host(scene);
            return host != null && host.SupportsMasts ? host : null;
        }
        // The inclusive range is exact. A centimetre for ties absorbs the measured 2.9 mm distance difference
        // from repeated float-based terrain hits while keeping visibly different distances distinct.
        internal static IReadOnlyList<TargetIdentity> NearestMastControllers(ModObjectHost world, double[] at) {
            const double limit = 100, tieTolerance = 0.01;
            var nearby = world.MastControllers()
                .Select(candidate => (candidate.Identity, Distance: Math.Sqrt(candidate.Position.Zip(at, (x, y) => (x - y) * (x - y)).Sum())))
                .Where(candidate => candidate.Distance <= limit).ToArray();
            if (nearby.Length == 0) return Array.Empty<TargetIdentity>();
            var nearest = nearby.Min(candidate => candidate.Distance);
            return nearby.Where(candidate => candidate.Distance - nearest <= tieTolerance).Select(candidate => candidate.Identity)
                .OrderBy(identity => identity.Label, StringComparer.Ordinal).ToArray();
        }
        public const string PartMarkerIdsMember = "partMarkerIds";
        public const string PartTrackLocationsMember = "partTrackLocations";
        public const string PartTrackLocationsShape = "A crossing copy needs one track location for each of its pad marker IDs.";
        internal static bool HasCrossingPads(string structure) => structure == CrossingObjectScene.Structure || structure == CrossingCoverageScene.Structure;
        internal static ModObjectHost PadScene(IScene scene) {
            var host = Host(scene);
            return host != null && host.SupportsPads ? host : null;
        }
        public const string PartMarkerIdsShape = "Invalid mod object: partMarkerIds must be a list of marker IDs that differ from each other and from markerId.";
        public const string PartMarkerIdsOnlyModObject = "Invalid modification: only a mod object can have partMarkerIds.";
        public static string PartMarkerIdCount(int pads, int ids) =>
            "Invalid mod object: partMarkerIds must contain a marker ID for each crossing pad of the source. The source has " + pads + " pads, and partMarkerIds has " + ids + " IDs.";
        // The global ID of a key-value object in a mod object, from the ID its source holds: the game keeps the values
        // of such an object, such as the lights and gates of a crossing, under that ID in the save and between the
        // peers of a multiplayer game, so a copy under its source's ID would share them. The mod object's mark makes
        // the ID its own, the same at every load and on every peer. An empty ID stays empty: the game registers none.
        public static string OwnGlobalId(string sourceId, string path) {
            var mark = MarkOf(path);
            return String.IsNullOrEmpty(sourceId) || mark == null ? sourceId : sourceId + " " + mark;
        }
        // The fields a copy never takes from its source, with the value the copy holds instead: the origin flag of a
        // milepost. Helpers.MilePost.Origin caches, per prefix, the first loaded post with the flag that
        // FindObjectsByType returns, in no fixed order, so a copy with the flag could become its prefix's origin.
        public static readonly IReadOnlyList<KeyValuePair<string, string>> NotCopied = new[] { new KeyValuePair<string, string>("Helpers.MilePost", "origin") };
        // Whether a mod object of the structure is a scene marker: it holds a marker ID of its own.
        // Whether a mod object of the structure stands beside the object that holds its source: a crossing pad's copy
        // stands beside the crossing, not in it.
        public static bool StandsBesideHolder(string structure) => structure == CrossingPadScene.Structure;
        public static bool IsSceneMarker(string structure) => structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure || structure == CrossingPadScene.Structure;
        // Whether a mod object of the structure binds at placement to the track the game finds at its position.
        public static bool BindsAtPlacement(string structure) => structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure;
        // A slash would split the name into two path segments.
        static string Safe(string text) => (text ?? "").Replace('/', ':');
        // The path of the mod object that the mod makes from the source under the modification key.
        public static string Path(string sourcePath, string modId, string key) => Plain(sourcePath) + " " + Mark(modId, key);
        // The mark of the mod object that the mod makes under the modification key: "[mod object <mod ID> <key>]".
        public static string Mark(string modId, string key) => Open.Substring(1) + Safe(modId) + " " + Safe(key) + Close;
        static bool IsName(string name) => name.EndsWith(Close, StringComparison.Ordinal) && name.IndexOf(Open, StringComparison.Ordinal) > 0;
        // Whether the path is the path of a mod object itself.
        public static bool IsPath(string path) => path != null && IsName(path.Substring(path.LastIndexOf('/') + 1));
        // The path of the nearest enclosing mod object, including a mod object under another mod object.
        public static string RootOf(string path) {
            if (path == null) return null;
            string root = null;
            for (var start = 0; start <= path.Length;) {
                var end = path.IndexOf('/', start);
                if (end < 0) end = path.Length;
                if (IsName(path.Substring(start, end - start))) root = path.Substring(0, end);
                start = end + 1;
            }
            return root;
        }
        public static bool Within(string path) => RootOf(path) != null;
        // Whether the path names or lies in a mod object that the mod made: its mark carries the mod's ID. A mod
        // object of another mod, or no mod, is not the mod's.
        public static bool MadeBy(string path, string modId) => !String.IsNullOrEmpty(modId) && MarkOf(path) != null && PlacementKey(path).Mod == Safe(modId);
        // The mark of the mod object that the path names or lies in, such as "[mod object author:pack key]", or null.
        // The mark holds the mod and the modification key, so it names one mod object wherever it stands.
        public static string MarkOf(string path) {
            var root = RootOf(path);
            if (root == null) return null;
            var name = NameOf(root);
            return name.Substring(name.LastIndexOf(Open, StringComparison.Ordinal) + 1);
        }
        // Orders mod object paths in the order their mod objects were placed: by mod, then by the placement sequence of
        // the modification key (Sequence), then ordinally. Duplicate gives each new mod object a sequence above every
        // mod object key in the file (NextKey), so a placement never moves ahead of one placed before it, whatever its
        // source and after a removal. Ordinal order would put the key -10 before -2 and both before the key itself.
        public static readonly IComparer<string> PlacementOrder = Comparer<string>.Create((a, b) => {
            var x = PlacementKey(a); var y = PlacementKey(b);
            var order = StringComparer.Ordinal.Compare(x.Mod, y.Mod);
            if (order == 0) order = x.Sequence.CompareTo(y.Sequence);
            return order != 0 ? order : StringComparer.Ordinal.Compare(a, b);
        });
        static (string Mod, long Sequence) PlacementKey(string path) {
            var mark = MarkOf(path);
            if (mark == null) return (path ?? "", 0);
            mark = mark.Substring(Open.Length - 1).TrimEnd(']');
            var space = mark.LastIndexOf(' ');
            return space < 0 ? ("", Sequence(mark)) : (mark.Substring(0, space), Sequence(mark.Substring(space + 1)));
        }
        // The placement sequence of a modification key: the number after its last hyphen, or 1 for a key without one,
        // such as the first mod object of a file.
        public static long Sequence(string key) {
            var dash = key?.LastIndexOf('-') ?? -1;
            if (dash > 0 && dash < key.Length - 1 && key.Length - dash <= 10 && key[dash + 1] != '0' && key.Substring(dash + 1).All(Char.IsDigit))
                return Int64.Parse(key.Substring(dash + 1), System.Globalization.CultureInfo.InvariantCulture);
            return 1;
        }
        // The key of a new mod object from its stem, such as mod-object-alarka-jct-station: the stem itself for the first
        // mod object of the file, and otherwise the stem with a sequence above every mod object key the file holds, so
        // a removal frees no number for a later placement.
        public static string NextKey(string stem, ICollection<string> used) {
            var held = used.Where(key => key.StartsWith(KeyPrefix, StringComparison.Ordinal)).ToArray();
            if (held.Length == 0 && !used.Contains(stem)) return stem;
            var n = Math.Max(1, held.Length == 0 ? 1 : held.Max(Sequence)) + 1;
            while (used.Contains(stem + "-" + n)) n++;
            return stem + "-" + n;
        }
        // The path by which identities compare: a path in a mod object is its mark and the rest below it, because a mod
        // object built beside an identical instance stands in another parent than its written target names. Any other
        // path is itself.
        public static string Canonical(string path) {
            var root = RootOf(path);
            return root == null ? path : MarkOf(root) + path.Substring(root.Length);
        }
        public static bool SamePath(string a, string b) => a == b || (a != null && b != null && Canonical(a) == Canonical(b));
        // The path where the object stands, for a path written below a mod object that now stands at another root.
        public static string Moved(string path, string standingRoot) {
            var root = RootOf(path);
            return root == null || standingRoot == null ? path : standingRoot + path.Substring(root.Length);
        }
        // The path without the marks of mod objects: the path of the source, by which the rules name its kind.
        public static string Plain(string path) {
            if (path == null) return null;
            var segments = path.Split('/');
            for (var i = 0; i < segments.Length; i++)
                while (IsName(segments[i])) segments[i] = segments[i].Substring(0, segments[i].LastIndexOf(Open, StringComparison.Ordinal));
            return String.Join("/", segments);
        }
        // The structure of a mod object made from a source of the structure: a part's copy is a scene object of its own.
        public static string StructureOf(string sourceStructure) => sourceStructure == ChildObjects.Structure ? SceneObjects.Structure : sourceStructure;
        // The path a mod object made from the source is named after and stands beside. A part's copy stands beside the
        // part's group, in the group's parent, under the part's own name; any other copy stands beside its source.
        // group is the path of the source's group, or null for an object that is no part.
        public static string Beside(string sourcePath, string group) {
            var source = Plain(sourcePath);
            var parent = group == null ? null : ParentOf(Plain(group));
            return group == null ? source : parent == null ? NameOf(source) : parent + "/" + NameOf(source);
        }
        // The parent a mod object stands in when it is built from the object at builtFrom: as many levels above that
        // object as its written target's parent stands above its written source. A copy stands beside its source, and a
        // part's copy beside the source part's group, also when an identical instance stands in for the original.
        // Without that relation it stands beside the object it is built from.
        public static string StandsIn(string target, string source, string builtFrom) {
            string written = ParentOf(target), above = ParentOf(source), parent = ParentOf(builtFrom);
            if (written == null || above == null || !(above + "/").StartsWith(written + "/", StringComparison.Ordinal)) return parent;
            for (var at = above; at != written && parent != null; at = ParentOf(at)) parent = ParentOf(parent);
            return parent;
        }
        // The name of a mod object in its parent: the last segment of its path.
        public static string NameOf(string path) => path.Substring(path.LastIndexOf('/') + 1);
        public static string ParentOf(string path) { var slash = path.LastIndexOf('/'); return slash < 0 ? null : path.Substring(0, slash); }
    }

    // What the placing ghost of a mod object shows of its source: what the placed object will show.
    public static class PlacingGhostRules {
        public static bool ShownWhenPlaced<T>(T node, T source, Func<T, T> parent, Func<T, bool> active, ICollection<T> culled) where T : class {
            if (node == null || source == null || parent == null || active == null) return false;
            for (var at = node; at != null; at = parent(at)) {
                if (ReferenceEquals(at, source)) return true;
                if (!active(at) && (culled == null || !culled.Contains(at))) return false;
            }
            return false;
        }
    }
}
