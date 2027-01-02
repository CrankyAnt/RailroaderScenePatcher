// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime;

public enum PatchDefinitionProblem
{
    Invalid,
    UnsupportedEnvelope,
    UnsupportedContent,
    InvalidOrUnsupportedTarget,
    MastDestinationRequired,
    ModObjectOwnerMismatch,
}

public sealed class InvalidPatchDefinitionException : ReportedException
{
    public InvalidPatchDefinitionException(
        ReportableText message,
        RefusalCode refusalCode = RefusalCode.None,
        PatchDefinitionProblem problem = PatchDefinitionProblem.Invalid,
        RefusalKind kind = RefusalKind.Other
    )
        : base(message)
    {
        RefusalCode = refusalCode;
        Problem = problem;
        Kind = kind;
    }

    public RefusalCode RefusalCode { get; }
    public RefusalKind Kind { get; }
    public PatchDefinitionProblem Problem { get; }
    public bool IsUnsupportedContent =>
        Problem is PatchDefinitionProblem.UnsupportedEnvelope or PatchDefinitionProblem.UnsupportedContent;
    internal bool MapEditorOnly => IsUnsupportedContent || Problem == PatchDefinitionProblem.InvalidOrUnsupportedTarget;
}

public enum Capability
{
    Checked,
    Unchecked,
    Incompatible,
}

public enum TargetKeyKind
{
    MarkerId,
    PadMarkerId,
    MapPosition,
}

internal enum SceneTargetMapStatus
{
    Valid,
    Mismatch,
    MapPatch,
}

public enum PadMarkerProblem
{
    NotAccepted,
    Unshared,
}

public sealed class TargetIdentity
{
    public const string PadMarkerMember = "padMarkerId",
        MarkerIdMember = "markerId",
        MapPositionMember = "mapPosition";
    public const double MapPositionTolerance = 0.05;

    public static string PadMarkerText(PadMarkerProblem problem) =>
        problem switch
        {
            PadMarkerProblem.NotAccepted =>
                "Use padMarkerId only for a crossbuck at an unprotected crossing when more than one crossbuck shares its path. ",
            PadMarkerProblem.Unshared =>
                "This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. ",
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        } + WindowGuidance.RemovePadMarkerId;

    public TargetIdentity(
        string scene,
        string path,
        string component,
        string? structure = null,
        string? padMarkerId = null
    )
    {
        Scene = scene;
        Path = path;
        Component = component;
        Structure = structure;
        PadMarkerId = padMarkerId;
    }

    public string Scene { get; internal set; }
    public string Path { get; internal set; }
    public string Component { get; internal set; }
    public string? Structure { get; internal set; }
    public string? PadMarkerId { get; internal set; }
    public string? MarkerId { get; set; }
    public double[]? MapPosition { get; set; }
    public bool Keyed => MarkerId != null || MapPosition != null;

    internal int Depth => Path.Count(c => c == '/');
    internal (string Scene, string Path) Place => (Scene, ModObjects.Canonical(Path));

    internal bool IsBelow(TargetIdentity above) =>
        Scene == above.Scene
        && ModObjects.Canonical(Path).StartsWith(ModObjects.Canonical(above.Path) + "/", StringComparison.Ordinal);

    public string Label => Name + " [" + Component + "]";
    internal string Name =>
        Scene
        + "/"
        + Path
        + (PadMarkerId == null ? "" : " (pad marker " + PadMarkerId + ")")
        + (MarkerId == null ? "" : " (marker " + MarkerId + ")")
        + (
            MapPosition == null
                ? ""
                : " (at "
                    + DisplayText.InvariantNumber(MapPosition[0])
                    + ", "
                    + DisplayText.InvariantNumber(MapPosition[1])
                    + ")"
        );

    internal string Text =>
        Scene
        + "|"
        + ModObjects.Canonical(Path)
        + "|"
        + Component
        + "|"
        + Structure
        + "|"
        + PadMarkerId
        + "|"
        + MarkerId
        + "|"
        + (
            MapPosition == null
                ? ""
                : DisplayText.InvariantNumber(MapPosition[0]) + "," + DisplayText.InvariantNumber(MapPosition[1])
        );

    public static bool SameObject(TargetIdentity? a, TargetIdentity? b) =>
        a != null
        && b != null
        && a.Scene == b.Scene
        && ModObjects.SamePath(a.Path, b.Path)
        && a.Component == b.Component
        && a.PadMarkerId == b.PadMarkerId
        && a.MarkerId == b.MarkerId
        && (a.MapPosition == null) == (b.MapPosition == null)
        && (a.MapPosition == null || TargetKeys.Matches(a.MapPosition, b.MapPosition));

    internal static bool SameTarget(TargetIdentity? a, TargetIdentity? b) =>
        SameObject(a, b) && (a?.Structure == null || b?.Structure == null || a.Structure == b.Structure);

    internal static bool SameObject(JObject? target, TargetIdentity? identity)
    {
        if (target == null || identity == null)
            return false;
        try
        {
            return SameObject(PatchEngine.ParseTarget(target), identity);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static bool SameText(TargetIdentity? a, TargetIdentity? b) =>
        ReferenceEquals(a, b)
        || (
            a != null
            && b != null
            && (a.Scene ?? "") == (b.Scene ?? "")
            && (a.Component ?? "") == (b.Component ?? "")
            && (a.Structure ?? "") == (b.Structure ?? "")
            && (a.PadMarkerId ?? "") == (b.PadMarkerId ?? "")
            && (a.MarkerId ?? "") == (b.MarkerId ?? "")
            && ModObjects.SamePath(a.Path, b.Path)
            && (
                a.MapPosition == null || b.MapPosition == null
                    ? a.MapPosition == null && b.MapPosition == null
                    : DisplayText.InvariantNumber(a.MapPosition[0]) == DisplayText.InvariantNumber(b.MapPosition[0])
                        && DisplayText.InvariantNumber(a.MapPosition[1])
                            == DisplayText.InvariantNumber(b.MapPosition[1])
            )
        );

    internal TargetIdentity Unkeyed() => new(Scene, Path, Component, Structure, PadMarkerId);

    internal TargetIdentity At(string path) =>
        new(Scene, path, Component, Structure, PadMarkerId) { MarkerId = MarkerId, MapPosition = MapPosition };

    internal JObject ToJson()
    {
        var value = new JObject
        {
            ["scene"] = Scene,
            ["path"] = Path,
            ["component"] = Component,
        };
        if (Structure != null)
            value["structure"] = Structure;
        if (PadMarkerId != null)
            value[PadMarkerMember] = PadMarkerId;
        if (MarkerId != null)
            value[MarkerIdMember] = MarkerId;
        if (MapPosition != null)
            value[MapPositionMember] = new JArray(MapPosition[0], MapPosition[1]);
        return value;
    }
}

public sealed class TargetKey
{
    public TargetKey(string? markerId, double[]? mapPosition)
    {
        MarkerId = markerId;
        MapPosition = mapPosition;
    }

    public static readonly TargetKey Any = new(null, null);
    public string? MarkerId { get; }
    public double[]? MapPosition { get; }
}

public static class TargetKeys
{
    public const string RequiredVersion = "0.5.0",
        MarkerComponent = "Track.TrackMarker";

    public static TargetKeyKind KindOf(IEnumerable<string>? components, bool crossbuck) =>
        crossbuck ? TargetKeyKind.PadMarkerId
        : components != null && components.Contains(MarkerComponent) ? TargetKeyKind.MarkerId
        : TargetKeyKind.MapPosition;

    public static TargetIdentity For(
        string scene,
        string path,
        string component,
        string? markerId,
        double[]? mapPosition,
        int holders,
        string? structure = null
    )
    {
        var identity = new TargetIdentity(scene, path, component, structure);
        if (holders < 2)
            return identity;
        if (!String.IsNullOrEmpty(markerId))
            identity.MarkerId = markerId;
        else if (mapPosition != null && mapPosition.Length >= 2)
            identity.MapPosition = new[] { Math.Round(mapPosition[0], 2), Math.Round(mapPosition[1], 2) };
        return identity;
    }

    public static bool Matches(double[]? a, double[]? b) =>
        a != null
        && b != null
        && a.Length >= 2
        && b.Length >= 2
        && Math.Abs(a[0] - b[0]) <= TargetIdentity.MapPositionTolerance
        && Math.Abs(a[1] - b[1]) <= TargetIdentity.MapPositionTolerance;

    public static bool Matches(TargetIdentity identity, TargetKey? key) =>
        key != null
        && (
            ReferenceEquals(key, TargetKey.Any)
            || (
                identity.MarkerId != null
                    ? key.MarkerId == identity.MarkerId
                    : identity.MapPosition == null || Matches(identity.MapPosition, key.MapPosition)
            )
        );
}

public sealed class Placement
{
    internal const string SeparatePartMember = "separatePart";

    public Placement(double[] position, double[] rotation)
    {
        Position = position;
        Rotation = rotation;
    }

    public double[] Position { get; internal set; }
    public double[] Rotation { get; internal set; }
    public FollowingPlacement? Following { get; internal set; }
    public Placement? Frame { get; internal set; }
    internal bool? SeparatePart { get; set; }
    internal bool SerializedPart { get; set; }

    internal Placement InFrame(Placement? now)
    {
        if (Frame == null || now?.Position == null || now.Rotation == null)
            return this;
        var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(Frame.Rotation));
        var turn = QuaternionMath.Normalize(now.Rotation);
        var moved = QuaternionMath.Rotate(
            turn,
            QuaternionMath.Rotate(
                inverse,
                new[]
                {
                    Position[0] - Frame.Position[0],
                    Position[1] - Frame.Position[1],
                    Position[2] - Frame.Position[2],
                }
            )
        );
        return new Placement(
            new[] { now.Position[0] + moved[0], now.Position[1] + moved[1], now.Position[2] + moved[2] },
            QuaternionMath.Normalize(QuaternionMath.Multiply(turn, QuaternionMath.Multiply(inverse, Rotation)))
        )
        {
            Frame = new Placement((double[])now.Position.Clone(), (double[])now.Rotation.Clone()),
            SeparatePart = SeparatePart,
            SerializedPart = SerializedPart,
        };
    }
}

internal enum PlaceOrigin
{
    Game,
    Mod,
    Track,
}

public sealed class ObjectState
{
    public ObjectState(
        Placement? placement,
        bool? active,
        MarkerBinding? marker = null,
        CrossingCoverage? coverage = null,
        StarterSetting? starter = null,
        string? crossingBell = null
    )
    {
        Placement = placement;
        Active = active;
        Marker = marker;
        Coverage = coverage;
        Starter = starter;
        CrossingBell = crossingBell;
    }

    internal static bool Same(ObjectState? a, ObjectState? b)
    {
        if (
            a == null
            || b == null
            || a.Active != b.Active
            || a.MarkerId != b.MarkerId
            || a.PadLength != b.PadLength
            || a.CrossingBell != b.CrossingBell
            || a.Placement == null
            || b.Placement == null
            || !MarkerBinding.Same(a.Marker, b.Marker)
            || !CrossingCoverage.Same(a.Coverage, b.Coverage)
            || !StarterSetting.Same(a.Starter, b.Starter)
            || !ConstructionSegments.Same(a.Segments, b.Segments)
        )
            return false;
        if (b.Placement.SeparatePart.HasValue && a.Placement.SeparatePart != b.Placement.SeparatePart)
            return false;
        return PlacementMath.SamePlacement(a.Placement, b.Placement);
    }

    ObjectState With(Action<ObjectState> set)
    {
        var copy = (ObjectState)MemberwiseClone();
        set(copy);
        return copy;
    }

    public Placement? Placement { get; private set; }
    public FollowingPlacement? Following { get; private set; }
    public bool HasPlacement => Placement != null || Following != null;
    public bool Follows => Following != null || Placement?.Following != null;
    public bool? Active { get; private set; }
    public MarkerBinding? Marker { get; private set; }
    public CrossingCoverage? Coverage { get; private set; }
    public string? CrossingBell { get; }
    public StarterSetting? Starter { get; private set; }
    public ConstructionSegments? Segments { get; private set; }
    public MilestoneLink? Link { get; private set; }
    public string? MarkerId { get; private set; }
    public double? PadLength { get; private set; }
    public bool LeavesActivity { get; private set; }
    internal PlaceOrigin PlaceOrigin { get; private set; }

    internal ObjectState At(Placement? placement) =>
        With(c =>
        {
            c.Placement = placement;
            c.Following = null;
        });

    internal ObjectState FollowingAt(FollowingPlacement following) =>
        With(c =>
        {
            c.Following = following;
            c.Placement = null;
        });

    internal ObjectState Under(EditorToolsEdit edit) =>
        With(c =>
        {
            c.Placement = null;
            c.Following = null;
            c.PlaceOrigin = PlaceOrigin.Game;
            c.Active = edit.Active == null ? c.Active : null;
        });

    internal ObjectState WithPlacementOf(ObjectState? source) =>
        source?.Following is { } following ? FollowingAt(following) : At(source?.Placement);

    internal ObjectState PlacedFrom(PlaceOrigin origin) => With(c => c.PlaceOrigin = origin);

    internal ObjectState OnTrack(MarkerBinding? marker, StarterSetting? starter, CrossingCoverage? coverage) =>
        With(c => (c.Marker, c.Starter, c.Coverage) = (marker, starter, coverage));

    internal ObjectState WithMarker(MarkerBinding? marker) => With(c => c.Marker = marker);

    public ObjectState WithSegments(ConstructionSegments? segments) => With(c => c.Segments = segments);

    internal ObjectState WithLink(MilestoneLink? link) => With(c => c.Link = link);

    public ObjectState WithMarkerId(string? markerId) => With(c => c.MarkerId = markerId);

    public ObjectState WithPadLength(double? length) => With(c => c.PadLength = length);

    public ObjectState LeavingActivity() => With(c => c.LeavesActivity = true);
}

public static class SceneTargetMapCheck
{
    public const string Mismatch = "The scene target map is neither the loaded map nor one of its layers";
    public const string EditorDefaultMap = "rr/editor-default-map";

    public static string BottomLayer(IEnumerable<string> mapIds)
    {
        var last = (mapIds ?? throw new ArgumentNullException(nameof(mapIds))).LastOrDefault();
        return last is { } layer && !String.IsNullOrWhiteSpace(layer)
            ? layer
            : throw new InvalidOperationException("The loaded map context is unavailable");
    }

    public static string[] Valid(SceneTargetHandler scene)
    {
        var patches = (scene.MapPatchIds ?? Enumerable.Empty<string>()).ToArray();
        return scene.MapIds.Where(id => !patches.Contains(id, StringComparer.Ordinal)).ToArray();
    }

    internal static (SceneTargetMapStatus Status, string? Message) Check(SceneTargetHandler scene, string mapId)
    {
        var maps = scene.MapIds.ToArray();
        if (!maps.Contains(mapId, StringComparer.Ordinal))
            return (SceneTargetMapStatus.Mismatch, Mismatch);
        if ((scene.MapPatchIds ?? Enumerable.Empty<string>()).Contains(mapId, StringComparer.Ordinal))
            return (
                SceneTargetMapStatus.MapPatch,
                mapId
                    + " is a map patch. The scene patch file wasn't applied; bottom map layer: "
                    + BottomLayer(maps)
                    + ". Use the bottom map layer."
            );
        return (SceneTargetMapStatus.Valid, null);
    }

    public static string? Problem(SceneTargetHandler scene, string mapId) => Check(scene, mapId).Message;
}

public sealed class Outcome
{
    public bool Applied { get; internal set; }
    public string? Error
    {
        get => Problem?.Shown;
        internal set => Problem = value == null ? null : new ReportableText(value);
    }
    internal ReportableText? Problem { get; set; }
    public object? ResolvedTarget { get; internal set; }
    public FailureCause Cause { get; internal set; }
    public bool MapEditorOnly { get; internal set; }
    public TargetIdentity? Target { get; internal set; }
    public bool UpdatesPadGeometry { get; internal set; }
    public PatchSource? Supplier { get; internal set; }
    internal bool PreventsFollowing { get; set; }
    internal bool RegistersMarker { get; set; }
    public bool Unchanged { get; internal set; }
    public bool Reverted { get; internal set; }
    public FailureKind Failure { get; internal set; }
    public RefusalCode RefusalCode { get; internal set; }
    public RefusalKind RefusalKind { get; internal set; }
    public string? Reason { get; internal set; }
    internal bool WasGuarded { get; set; }
    internal bool ExternalMarkerIdConflict { get; set; }
    internal bool GroupedMarkerIdConflict { get; set; }
    internal bool UnderlyingMarkerIdConflict { get; set; }
    public IReadOnlyList<string> Remaining { get; internal set; } = Array.Empty<string>();
    public string? Notice { get; internal set; }
    internal string? Incomplete { get; set; }
}

public sealed class ReentryResult
{
    internal ReentryResult(int retained, int released, IReadOnlyList<string> failures)
    {
        Retained = retained;
        Released = released;
        Failures = failures;
    }

    public int Retained { get; }
    public int Released { get; }
    public IReadOnlyList<string> Failures { get; }
}

public sealed class ScenePatchFileResult
{
    internal ScenePatchFileResult(IReadOnlyDictionary<string, Outcome> outcomes)
    {
        Outcomes = outcomes;
    }

    public string? Error => Problem?.Shown;
    internal ReportableText? Problem { get; set; }
    public IReadOnlyDictionary<string, Outcome> Outcomes { get; }
    public bool MapEditorOnly { get; internal set; }
    public string? EarlyRouteUnavailable { get; internal set; }
    public string? NotApplicable { get; internal set; }
    internal JObject? Modifications { get; set; }
    internal ScenePatchFile? File { get; set; }
    internal IReadOnlyList<SectionEntry> Entries { get; set; } = Array.Empty<SectionEntry>();
    internal IReadOnlyList<LastDecides> DecidedByLast { get; set; } = Array.Empty<LastDecides>();

    public ModificationEntry? EntryOf(string id) =>
        Modifications?[id] is JObject content ? new ModificationEntry(id, content) : null;
}

internal enum PlaceOfPart
{
    OnTrack,
    InGroup,
    Separate,
}

internal sealed class ObjectStanding(
    Placement? place,
    bool active,
    MilestoneLink? link,
    PlaceOfPart placeOfPart,
    bool dependsOnSurroundings
)
{
    internal Placement? Place => place;
    internal bool Active => active;
    internal MilestoneLink? Link => link;
    internal bool MovesWithGroup => placeOfPart == PlaceOfPart.InGroup;
    internal bool IsSeparate => placeOfPart == PlaceOfPart.Separate;
    internal bool DependsOnSurroundings => dependsOnSurroundings;
}

public sealed class PatchEngine
{
    enum TargetMatch
    {
        Unique,
        Missing,
        Ambiguous,
    }

    delegate bool EarlyRoute(string id, JObject entry, out string? unavailable);

    sealed class TargetRecord
    {
        internal int FirstRead;
        internal TargetIdentity? Identity,
            Source;
        internal ObjectState? Unpatched;
        internal readonly List<UnderlyingModification> Underlying = new();
        internal JObject? StandsAs;
        internal List<(object Pad, TargetIdentity Identity, int Index)>? Pads;
        internal readonly HashSet<string> SkippedPads = new HashSet<string>(StringComparer.Ordinal);
        internal bool AwaitingRelease,
            AwaitingRemoval,
            Placed;
        internal Placement? LastFollowed;
        internal IReadOnlyList<string> Remaining = Array.Empty<string>();
    }

    internal readonly struct ClaimKey : IEquatable<ClaimKey>
    {
        const string MarkerPrefix = "marker ID ";
        internal readonly bool IsMarkerId;
        internal readonly string Id;

        ClaimKey(bool isMarkerId, string id)
        {
            IsMarkerId = isMarkerId;
            Id = id;
        }

        internal static ClaimKey Marker(string id) => new(true, id);

        internal static ClaimKey Detection(string id) =>
            id.StartsWith(MarkerPrefix, StringComparison.Ordinal)
                ? new(true, id.Substring(MarkerPrefix.Length))
                : new(false, id);

        internal string LegacyKey => IsMarkerId ? MarkerPrefix + Id : Id;

        public bool Equals(ClaimKey other) =>
            IsMarkerId == other.IsMarkerId && String.Equals(Id, other.Id, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ClaimKey other && Equals(other);

        public override int GetHashCode() => (IsMarkerId ? 397 : 0) ^ StringComparer.Ordinal.GetHashCode(Id);
    }

    internal sealed class RunContext(
        JObject modifications,
        SortedDictionary<string, JObject> entries,
        Dictionary<string, Outcome> outcomes
    )
    {
        internal readonly SortedDictionary<string, JObject> Entries = entries;
        internal readonly Dictionary<string, Outcome> Outcomes = outcomes;
        internal HashSet<string> Visiting = new();
        internal string FileKey = "";
        internal IReadOnlyDictionary<string, InspectedTarget>? InspectedTargets;
        internal IReadOnlyDictionary<string, string>? MarkerConflicts;
        internal bool RetryFailures,
            GroupedMarkerConflicts,
            EarlyMarker,
            ConfirmsEarlyMarkers;
        internal HashSet<ClaimKey> SharedClaims = new();

        internal void Add(string key, JObject item)
        {
            var own = item.Parent == null ? item : (JObject)item.DeepClone();
            modifications[key] = own;
            Entries[key] = own;
        }

        internal void Refuse(string key, InvalidOperationException reason) =>
            Outcomes[key] = new Outcome
            {
                Problem = PatcherLog.Cause(reason),
                Failure = FailureKind.Refused,
                RefusalKind = RefusalKindException.Of(reason),
            };
    }

    internal sealed class ModObjectSource(TargetIdentity identity, string? build)
    {
        internal readonly TargetIdentity Identity = identity;
        internal readonly string? Build = build;
    }

    internal sealed class Modification(string id, TargetIdentity identity, ObjectState state)
    {
        internal readonly string Id = id;
        internal readonly TargetIdentity Identity = identity;
        internal readonly ObjectState State = state;
        internal string[] Dependencies = Array.Empty<string>();
        internal ModObjectSource? Source;
        internal TargetIdentity? DestinationController;
        internal string? TeleportName;
        internal string[] PartMarkerIds = Array.Empty<string>();
        internal TrackLocation[]? PartTrackLocations;
        internal OverriddenEdit? OverriddenEdit;
    }

    internal sealed class UnderlyingModification(PatchSource supplier, Modification modification, JObject entry)
    {
        internal readonly PatchSource Supplier = supplier;
        internal readonly Modification Modification = modification;
        internal readonly JObject Entry = entry;
        internal Placement? LastPlace;
        internal MarkerBinding? LastBinding;
    }

    public const string AttemptTrace = "Attempt trace",
        FollowingPlacementMode = "following",
        TrackAnchorType = "track";
    public const string TargetMissing = "This target doesn't match any object in the loaded map.";
    public const string TargetMissingAction =
        "Select the intended object in Scene Patcher. Compare Identity on the Details tab with scene, path, and component in the file. Correct the target or remove the modification.";
    public const string TargetAmbiguous = "This target matches more than one object in the loaded map.";
    public const string TargetAmbiguousAction = WindowGuidance.UseSpecificTarget;
    const string Following = "following placement",
        UnsupportedRelationship = "Unsupported relationship content",
        InvalidRelationship = "Invalid relationship: ";
    internal const string NoText = "Unreadable scene patch file. The scene patch file has no text";

    readonly SceneTargetHandler scene;
    readonly Dictionary<string, Outcome> failed = new();
    readonly Dictionary<(string File, string Id), (JObject Applied, object Target)> earlyMarkers = new();
    readonly Dictionary<object, TargetRecord> targetRecords = new(ByIdentity.Instance);
    readonly HashSet<object> unsafeTargets = new(ByIdentity.Instance);
    readonly HashSet<object> awaitingOutput = new(ByIdentity.Instance);
    readonly List<(object Target, TargetIdentity Identity)> resolutionOrder = new();
    readonly Dictionary<string, Dictionary<string, object>> builtObjects = new(StringComparer.Ordinal);
    readonly ConditionalWeakTable<object, Modification> mastCopies = new();
    readonly Dictionary<string, string> standingRoots = new(StringComparer.Ordinal);
    IReadOnlyList<LoadedMod> loadedMods = Array.Empty<LoadedMod>();
    HashSet<string> underlyingMods = new(StringComparer.Ordinal);
    Dictionary<string, List<PatchSource>> underlyingMarkerIds = new(StringComparer.Ordinal);
    List<(object Target, UnderlyingModification Modification)>? underlyingTrackUsers;
    UnderlyingModification[]? underlyingLinks;
    readonly HashSet<string> underlyingMarks = new(StringComparer.Ordinal);
    readonly Dictionary<string, (PatchSource Supplier, MilestoneLink Link)> underlyingNativeLinks = new(
        StringComparer.Ordinal
    );

    public PatchEngine(SceneTargetHandler scene)
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    internal SceneTargetHandler Scene => scene;
    public Func<IEnumerable<LoadedMod>>? AdditionalMarkerClaimSources { get; set; }
    public EditorToolsEdits? EditorTools { get; set; }
    EditedModifications? editedModifications;
    internal EditedModifications? Edited => editedModifications;
    internal Func<TargetIdentity, object>? ResolveOverride;

    int firstReads;

    TargetRecord Record(object target)
    {
        if (!targetRecords.TryGetValue(target, out var record))
            targetRecords.Add(target, record = new TargetRecord());
        return record;
    }

    bool TryRecord(object? target, [NotNullWhen(true)] out TargetRecord? record)
    {
        record = null;
        return target != null && targetRecords.TryGetValue(target, out record);
    }

    internal Dictionary<string, List<PatchSource>> OtherMarkerIdClaims(string owner) =>
        MarkerIdClaims.Loaded(
            scene,
            (AdditionalMarkerClaimSources?.Invoke() ?? loadedMods).Where(mod => mod?.Source.Identifier != owner)
        );

    void Observe(string stage, string scenePatchFile, string? id = null, string? path = null, string? error = null) =>
        PatcherLog.Debug(
            () =>
                new JObject
                {
                    ["stage"] = stage,
                    ["document"] = scenePatchFile,
                    ["id"] = id,
                    ["path"] = path,
                    ["error"] = error,
                    ["engineRuntimeId"] = RuntimeHelpers.GetHashCode(this),
                }.ToString(Newtonsoft.Json.Formatting.None),
            AttemptTrace
        );

    void Track(TargetIdentity identity, object? target)
    {
        if (target == null)
            return;
        var record = Record(target);
        if (record.Identity != null)
            return;
        record.Identity = identity;
        resolutionOrder.Add((target, identity));
    }

    public ReentryResult Reenter()
    {
        failed.Clear();
        earlyMarkers.Clear();
        int retained = 0,
            released = 0;
        var failures = new List<string>();
        foreach (var (target, identity) in resolutionOrder.ToArray())
        {
            var record = targetRecords[target];
            bool present;
            try
            {
                present =
                    !record.AwaitingRelease
                    && (
                        (Matches(identity) ?? Array.Empty<object>()).Any(m => ReferenceEquals(m, target))
                        || scene.Unsettled(target)
                    );
            }
            catch (Exception e)
            {
                failures.Add(
                    identity.Label
                        + ": the patcher couldn't check the existing object and left it unchanged: "
                        + PatcherLog.Reason(e)
                );
                retained++;
                continue;
            }
            if (present)
            {
                retained++;
                continue;
            }
            try
            {
                Forget(target);
            }
            catch (Exception e)
            {
                failures.Add(
                    identity.Label
                        + (
                            record.AwaitingRelease
                                ? ": owned state of the removed object remains: "
                                : ": owned state of the reconstructed object remains: "
                        )
                        + PatcherLog.Reason(e)
                );
                continue;
            }
            foreach (var built in builtObjects.Values)
            foreach (
                var id in built.Where(pair => ReferenceEquals(pair.Value, target)).Select(pair => pair.Key).ToArray()
            )
                built.Remove(id);
            released++;
        }
        return new ReentryResult(retained, released, failures);
    }

    public ScenePatchFileResult Apply(
        string? json,
        string scenePatchFileKey = "",
        IReadOnlyDictionary<string, InspectedTarget>? inspectedTargets = null
    ) =>
        json == null
            ? new ScenePatchFileResult(new Dictionary<string, Outcome>()) { Problem = NoText, MapEditorOnly = true }
            : ApplyText(json, scenePatchFileKey, inspectedTargets, null, false);

    internal ScenePatchFileResult ApplyLoaded(LoadedMod mod, IReadOnlyDictionary<string, string>? markerConflicts) =>
        mod.Reads(out var patches, out var unreadable)
            ? ApplyPatches(patches, mod.Source.Identifier, null, null, false, markerConflicts)
            : NotRead(unreadable);

    internal ScenePatchFileResult ApplyFileVersion(string json, string scenePatchFileKey) =>
        ApplyText(json, scenePatchFileKey, null, null, true);

    internal ScenePatchFileResult BeforeNativeCheck(
        LoadedMod mod,
        TargetIdentity target,
        object? nativeTarget,
        IReadOnlyDictionary<string, string>? markerConflicts,
        IEnumerable<(string Scene, string Path)>? otherTargets
    ) =>
        mod.Reads(out var patches, out var unreadable)
            ? ApplyPatches(
                patches,
                mod.Source.Identifier,
                null,
                null,
                false,
                markerConflicts,
                target ?? throw new ArgumentNullException(nameof(target)),
                nativeTarget,
                otherTargets
            )
            : NotRead(unreadable);

    public ScenePatchFileResult BeforeNewGameStart(string json, string scenePatchFileKey) =>
        ApplyText(json, scenePatchFileKey, null, EarlySpawn, false);

    internal ScenePatchFileResult BeforeNewGameStart(LoadedMod mod) =>
        mod.Reads(out var patches, out var unreadable)
            ? ApplyPatches(patches, mod.Source.Identifier, null, EarlySpawn, false)
            : NotRead(unreadable);

    static ScenePatchFileResult NotRead(UnreadableScenePatchFile unreadable) =>
        new(new Dictionary<string, Outcome>()) { Problem = unreadable.Error, MapEditorOnly = true };

    ScenePatchFileResult ApplyText(
        string json,
        string scenePatchFileKey,
        IReadOnlyDictionary<string, InspectedTarget>? inspectedTargets,
        EarlyRoute? early,
        bool retryFailures
    ) =>
        ScenePatchFile.Load(json).IsRead(out var file, out var unreadable)
            ? ApplyPatches(ApplyingPatches.AsShown(file), scenePatchFileKey, inspectedTargets, early, retryFailures)
            : NotRead(unreadable);

    string? NotApplicableText(SceneTargetMapStatus status, string problem, string mapId)
    {
        if (status != SceneTargetMapStatus.Mismatch)
            return problem;
        var maps = scene.MapIds.ToArray();
        if (maps.Length != 0 && maps[0] == SceneTargetMapCheck.EditorDefaultMap)
            return null;
        return "The scene patch file is for map "
            + mapId
            + ", which is neither the loaded map "
            + (maps.Length == 0 ? "unknown" : maps[0])
            + " nor one of its layers ("
            + (maps.Length < 2 ? "none" : String.Join(", ", maps.Skip(1)))
            + "). Its modifications weren't applied";
    }

    ScenePatchFileResult ApplyPatches(
        ApplyingPatches patches,
        string scenePatchFileKey,
        IReadOnlyDictionary<string, InspectedTarget>? inspectedTargets,
        EarlyRoute? early,
        bool retryFailures,
        IReadOnlyDictionary<string, string>? markerConflicts = null,
        TargetIdentity? marker = null,
        object? nativeTarget = null,
        IEnumerable<(string Scene, string Path)>? otherTargets = null
    )
    {
        if (scenePatchFileKey == null)
            throw new ArgumentNullException(nameof(scenePatchFileKey));
        Observe("document-dispatch", scenePatchFileKey);
        var outcomes = new Dictionary<string, Outcome>();
        var modifications = patches.Several.Count == 0 ? patches.Modifications : new JObject(patches.Modifications);
        var result = new ScenePatchFileResult(outcomes) { Modifications = modifications };
        try
        {
            var mapId = patches.File.MapId;
            var (mapStatus, mapProblem) = SceneTargetMapCheck.Check(scene, mapId);
            if (mapProblem != null)
            {
                result.Problem = mapProblem;
                result.MapEditorOnly = true;
                result.NotApplicable = NotApplicableText(mapStatus, mapProblem, mapId);
                return result;
            }
            if (scene.Capability == Capability.Incompatible)
            {
                result.Problem = "Placement capability is incompatible";
                return result;
            }
            result.File = patches.File;
            result.Entries = patches.Entries;
            var groupedMarkerConflicts = markerConflicts != null;
            if (markerConflicts == null && early == null && AdditionalMarkerClaimSources != null)
                markerConflicts = OtherMarkerIdClaims(scenePatchFileKey)
                    .ToDictionary(c => c.Key, c => MarkerIdClaims.OtherFile(c.Key, c.Value), StringComparer.Ordinal);
            var entries = Entries(modifications);
            var run = new RunContext(modifications, entries, outcomes)
            {
                FileKey = scenePatchFileKey,
                InspectedTargets = inspectedTargets,
                MarkerConflicts = markerConflicts,
                RetryFailures = retryFailures,
                GroupedMarkerConflicts = groupedMarkerConflicts,
                EarlyMarker = marker != null,
                ConfirmsEarlyMarkers = marker != null || (early == null && inspectedTargets == null && !retryFailures),
                SharedClaims = SharedClaimKeys(entries.Values),
            };
            Plan(modifications, scenePatchFileKey, markerConflicts, retryFailures ? entries.Keys.ToArray() : null);
            if (marker != null)
            {
                var selected = EarlyMarkerEntry(run, marker, nativeTarget, otherTargets, out var unavailable);
                result.EarlyRouteUnavailable = unavailable;
                if (selected != null)
                {
                    Execute(selected, run);
                    foreach (var item in outcomes.ToArray())
                    {
                        if (item.Value is { Applied: true, ResolvedTarget: { } applied })
                            earlyMarkers[(scenePatchFileKey, item.Key)] = (entries[item.Key], applied);
                        else if (
                            !item.Value.WasGuarded
                            && item.Value.Failure
                                is FailureKind.Refused
                                    or FailureKind.Restored
                                    or FailureKind.DependencyFailed
                        )
                        {
                            result.EarlyRouteUnavailable ??= "Early marker application deferred: " + item.Value.Error;
                            outcomes.Remove(item.Key);
                        }
                    }
                }
                return result;
            }
            if (early == null)
                result.DecidedByLast = patches.Decided.Concat(FeatureInstances.Place(this, run, patches)).ToArray();
            foreach (var id in entries.Keys)
            {
                if (early != null && !early(id, entries[id], out var unavailable))
                {
                    if (unavailable != null)
                        result.EarlyRouteUnavailable = unavailable;
                    continue;
                }
                Execute(id, run);
            }
            if (early == null)
                foreach (
                    var gone in BuiltFor(scenePatchFileKey)
                        .Where(pair =>
                            !entries.TryGetValue(pair.Key, out var entry) || entry[ModObjects.SourceMember] == null
                        )
                        .OrderByDescending(pair =>
                            TryRecord(pair.Value, out var rec) && rec.Identity != null
                                ? Standing(rec.Identity).Path.Length
                                : 0
                        )
                        .ToArray()
                )
                    try
                    {
                        RemoveModObject(scenePatchFileKey, gone.Key, gone.Value);
                    }
                    catch (Exception e)
                    {
                        PatcherLog.Debug(
                            "The patcher couldn't remove a mod object that is no longer in its scene patch file: "
                                + PatcherLog.Reason(e)
                        );
                    }
        }
        catch (Exception e)
        {
            result.Problem = PatcherLog.Cause(e).After("Scene check failed: ");
        }
        finally
        {
            Unplan();
        }
        return result;
    }

    internal void Plan(
        JObject modifications,
        string owner,
        IReadOnlyDictionary<string, string>? markerConflicts = null,
        ICollection<string>? retried = null
    )
    {
        if (!scene.UsesPlannedState)
            return;
        var entries = Entries(modifications);
        var moves = entries
            .Where(entry => entry.Value["starterPlacement"] != null)
            .Select(entry => entry.Key)
            .Where(id => RefusedBeforehand(modifications, id, owner, markerConflicts) == null)
            .ToList();
        for (var settled = false; !settled; )
        {
            scene.Plan(Moves(entries, moves, owner));
            var refused = new Dictionary<string, bool>(StringComparer.Ordinal);
            settled =
                moves.RemoveAll(id => WillBeRefused(id, entries, owner, retried ?? Array.Empty<string>(), refused))
                == 0;
        }
    }

    Dictionary<object, ObjectState> Moves(
        SortedDictionary<string, JObject> entries,
        IEnumerable<string> moves,
        string owner
    )
    {
        var desired = new Dictionary<object, ObjectState>(ByIdentity.Instance);
        foreach (var id in moves)
        {
            var parsed = Parse(entries[id], owner, id);
            var target = ResolveUnique(parsed.Identity);
            var state = OnTrack(target, parsed.State);
            desired[target] = desired.TryGetValue(target, out var before) ? Overlay(before, state) : state;
        }
        return desired;
    }

    bool WillBeRefused(
        string id,
        SortedDictionary<string, JObject> entries,
        string owner,
        ICollection<string> retried,
        Dictionary<string, bool> refused
    )
    {
        if (refused.TryGetValue(id, out var known))
            return known;
        try
        {
            var parsed = Parse(entries[id], owner, id);
            if (
                (!retried.Contains(id) && failed.ContainsKey(FailedKey(owner, id)))
                || parsed.Dependencies.Any(dep => WillBeRefused(dep, entries, owner, retried, refused))
            )
                return refused[id] = true;
            if (parsed.Source != null && StandingModObject(owner, id) == null)
                return refused[id] = false;
            var target = ResolveUnique(parsed.Identity);
            if (IsUnsafe(target))
                return refused[id] = true;
            if (parsed.Dependencies.Length == 0)
                CheckedState(target, parsed);
            else if (parsed.State.Starter != null)
                CheckRelationships(target, new ObjectState(null, null, null, null, parsed.State.Starter));
            return refused[id] = false;
        }
        catch (Exception)
        {
            return refused[id] = true;
        }
    }

    internal void Unplan() => scene.Plan(null);

    static bool RelatedMarkerPath(string? a, string? b)
    {
        if (a == null || b == null)
            return false;
        a = ModObjects.Canonical(a);
        b = ModObjects.Canonical(b);
        return a == b
            || a.StartsWith(b + "/", StringComparison.Ordinal)
            || b.StartsWith(a + "/", StringComparison.Ordinal);
    }

    string? EarlyMarkerEntry(
        RunContext run,
        TargetIdentity marker,
        object? nativeTarget,
        IEnumerable<(string Scene, string Path)>? otherTargets,
        out string? unavailable
    )
    {
        unavailable = null;
        var entries = run.Entries;
        var roots = entries
            .Where(item =>
                item.Value["target"] is JObject target
                && (string?)target["scene"] == marker.Scene
                && ModObjects.SamePath((string?)target["path"], marker.Path)
                && (string?)target["component"] == marker.Component
            )
            .ToArray();
        if (roots.All(item => item.Value["markerId"] == null))
            return null;

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var checkedIds = new HashSet<string>(StringComparer.Ordinal);
        var renames = new Dictionary<object, string>(ByIdentity.Instance);
        var targets = new HashSet<object>(ByIdentity.Instance);
        var paths = new List<TargetIdentity>();
        try
        {
            if (roots.Length > 1)
                roots = roots.Where(HasReadableDefinition).ToArray();
            if (roots.Length == 0)
                return null;
            if (roots.Length != 1)
                throw new InvalidOperationException("More than one modification targets this marker.");
            Check(roots[0].Key, true);
            var skipped = entries.Where(item => !checkedIds.Contains(item.Key));
            if (
                paths.Any(path =>
                    skipped.Any(item =>
                        item.Value["target"] is JObject target
                        && (string?)target["scene"] == path.Scene
                        && RelatedMarkerPath((string?)target["path"], path.Path)
                        && HasReadableDefinition(item)
                    )
                    || (
                        otherTargets != null
                        && otherTargets.Any(target =>
                            target.Scene == path.Scene && RelatedMarkerPath(target.Path, path.Path)
                        )
                    )
                )
            )
                throw new InvalidOperationException(
                    "Another modification targets the same object before the map has finished loading."
                );
            return roots[0].Key;
        }
        catch (Exception e)
        {
            unavailable = "Early marker application deferred: " + PatcherLog.Reason(e);
            return null;
        }

        bool HasReadableDefinition(KeyValuePair<string, JObject> item)
        {
            try
            {
                Parse(item.Value, run.FileKey, item.Key);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        void Check(string id, bool root)
        {
            if (checkedIds.Contains(id))
                return;
            if (!visiting.Add(id) || !entries.TryGetValue(id, out var entry))
                throw new InvalidOperationException(
                    "Early marker application needs an available, acyclic dependency chain."
                );
            var parsed = Parse(entry, run.FileKey, id);
            var identity = parsed.Identity;
            var state = parsed.State;
            var markerComponent =
                identity.Component == TargetKeys.MarkerComponent || identity.Component == MilepostScene.Component;
            var renameOnly =
                state.MarkerId != null && state.Marker == null && state.Starter == null && !state.HasPlacement;
            if (
                !markerComponent
                || parsed.Source != null
                || state.Active != null
                || state.PadLength != null
                || state.Coverage != null
                || state.Segments != null
                || state.Following != null
                || state.Placement?.SeparatePart != null
                || (root ? state.MarkerId == null : !renameOnly)
                || state.Marker?.IsDetached == true
            )
                throw new InvalidOperationException("Apply this modification after the world loads.");
            if (run.MarkerConflicts != null && MarkerIdClaims.Declarations(entry).Any(run.MarkerConflicts.ContainsKey))
                throw new InvalidOperationException("A declared marker ID conflicts with another scene patch file.");
            if (
                state.MarkerId != null
                && entries.Any(item =>
                    item.Key != id && MarkerIdClaims.Declarations(item.Value).Contains(state.MarkerId)
                )
            )
                throw new InvalidOperationException("Another modification in this file declares the marker ID.");
            var matches = Matches(identity);
            if (
                MatchOf(matches) != TargetMatch.Unique
                || (root && nativeTarget != null && !ReferenceEquals(nativeTarget, matches[0]))
            )
                throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
            var resolved = matches[0];
            if (!targets.Add(resolved) || IsUnsafe(resolved) || failed.ContainsKey(FailedKey(run.FileKey, id)))
                throw new InvalidOperationException("The target isn't ready for early application.");
            if (
                root
                && marker.Structure != null
                && identity.Structure != null
                && identity.Structure != marker.Structure
            )
                throw new InvalidOperationException("The target structure differs from the marker's structure.");

            foreach (var dep in parsed.Dependencies)
                Check(dep, false);
            Preflight(resolved, state.MarkerId);
            var desired = Evaluate(RecordedState(resolved, state).LeavingActivity());
            if (renames.Count != 0)
                scene.CheckEarlyRelationships(resolved, desired, renames);
            else
                CheckRelationships(resolved, desired);
            if (state.MarkerId != null)
            {
                if (renames.ContainsValue(state.MarkerId))
                    throw new InvalidOperationException("The early modifications declare the same marker ID.");
                renames.Add(resolved, state.MarkerId);
            }
            paths.Add(identity);
            visiting.Remove(id);
            checkedIds.Add(id);
        }
    }

    bool EarlySpawn(string id, JObject entry, out string? unavailable)
    {
        unavailable = null;
        try
        {
            var parsed = Parse(entry, null, id);
            var identity = parsed.Identity;
            if (
                parsed.Source != null
                || identity.Component != SpawnPoints.Component
                || (identity.Structure != null && identity.Structure != SpawnPoints.Structure)
            )
                return false;
            var state = parsed.State;
            if (
                parsed.Dependencies.Length != 0
                || state.Following != null
                || state.Marker != null
                || state.Coverage != null
                || state.CrossingBell != null
                || state.Starter != null
                || state.Segments != null
                || state.MarkerId != null
                || state.PadLength != null
            )
            {
                unavailable =
                    "Modification "
                    + id
                    + " must wait for the world to load because it has dependencies, following placement, or relationships.";
                return false;
            }
            try
            {
                var matches = Matches(identity);
                if (MatchOf(matches) != TargetMatch.Unique)
                    throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
                if (IsUnsafe(matches[0]))
                    throw new InvalidOperationException("Cleanup for this object couldn't be verified.");
                scene.Preflight(matches[0]);
                return true;
            }
            catch (Exception e)
            {
                unavailable =
                    "A prerequisite for placing spawn points before the new game starts is unavailable: "
                    + PatcherLog.Reason(e);
                return false;
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal Outcome Execute(string id, RunContext run)
    {
        if (run.Outcomes.TryGetValue(id, out var prior))
            return prior;
        var outcome = new Outcome();
        if (!run.Visiting.Add(id))
        {
            outcome.Error = "The modification dependencies form a cycle";
            outcome.Cause = FailureCause.InvalidDefinition;
            outcome.Failure = FailureKind.Refused;
            return outcome;
        }
        var key = FailedKey(run.FileKey, id);
        object? builtNow = null;
        Exception? mutationFailure = null;
        try
        {
            var item = run.Entries[id];
            var underlyingTaken = UnderlyingMarkerIdRefusal(item, run.FileKey);
            var taken = underlyingTaken;
            if (
                taken == null
                && run.MarkerConflicts is { } conflicts
                && MarkerIdClaims.Declarations(item).FirstOrDefault(conflicts.ContainsKey) is string conflict
            )
                taken = conflicts[conflict];
            if (taken != null)
            {
                outcome.ExternalMarkerIdConflict = true;
                outcome.GroupedMarkerIdConflict = run.GroupedMarkerConflicts;
                outcome.UnderlyingMarkerIdConflict = underlyingTaken != null;
                outcome.Target = TryParseTarget(item["target"] as JObject);
                throw Invalid(taken, kind: RefusalKind.InvalidId);
            }
            if (failed.TryGetValue(key, out var previous))
            {
                if (run.RetryFailures && (previous.ResolvedTarget == null || !IsUnsafe(previous.ResolvedTarget)))
                    failed.Remove(key);
                else
                {
                    Observe("retry-blocked", run.FileKey, id);
                    const string failedBefore = "Operation already failed during this load: ";
                    outcome.Problem = (previous.Problem ?? default).After(failedBefore);
                    outcome.Cause = previous.Cause;
                    outcome.MapEditorOnly = previous.MapEditorOnly;
                    outcome.Target = previous.Target;
                    outcome.Failure = FailureKind.AlreadyFailed;
                    outcome.Remaining = previous.Remaining;
                    outcome.RefusalKind = previous.RefusalKind;
                    outcome.Reason = previous.Reason;
                    return run.Outcomes[id] = outcome;
                }
            }
            RequireSupportedEnvelope(id, item);
            var shared = ClaimKeys(item).FirstOrDefault(run.SharedClaims.Contains);
            if (shared.Id != null)
                throw Invalid(SharedAddition(shared));
            outcome.Target = TryParseTarget(item["target"] as JObject);
            foreach (var dep in Dependencies(item))
            {
                if (!run.Entries.ContainsKey(dep))
                    throw Invalid("Dependency " + dep + " is missing from the scene patch file");
                var dependency = Execute(dep, run);
                if (!dependency.Applied)
                {
                    outcome.Cause = dependency.Cause;
                    outcome.MapEditorOnly = dependency.MapEditorOnly;
                    outcome.ExternalMarkerIdConflict = dependency.ExternalMarkerIdConflict;
                    outcome.UnderlyingMarkerIdConflict = dependency.UnderlyingMarkerIdConflict;
                    throw new AttemptFailure(FailureKind.DependencyFailed, "A required modification failed: " + dep);
                }
            }
            var parsed = Parse(item, run.FileKey, id, envelopeChecked: true);
            var identity = parsed.Identity;
            outcome.Target = identity;
            Observe("resolve", run.FileKey, id, identity.Path);
            IReadOnlyList<object> matches;
            try
            {
                matches = Matches(identity);
            }
            catch (InvalidOperationException)
            {
                outcome.Cause = FailureCause.InvalidDefinition;
                throw;
            }
            var match = MatchOf(matches);
            if (parsed.Source is { } copy && match == TargetMatch.Missing)
            {
                try
                {
                    builtNow = Build(parsed, copy, run.FileKey);
                }
                catch (InvalidOperationException e) when (e is not AttemptFailure)
                {
                    outcome.Cause = FailureCause.InvalidDefinition;
                    throw;
                }
                matches = Matches(identity);
                match = MatchOf(matches);
            }
            if (match != TargetMatch.Unique)
            {
                var reason = match == TargetMatch.Missing ? TargetMissing : TargetAmbiguous;
                outcome.RefusalKind =
                    match == TargetMatch.Missing ? RefusalKind.MissingTarget : RefusalKind.AmbiguousTarget;
                throw Invalid(
                    run.InspectedTargets == null
                        ? reason + " " + (match == TargetMatch.Missing ? TargetMissingAction : TargetAmbiguousAction)
                        : reason
                );
            }
            var resolved = matches[0];
            Track(identity, resolved);
            var mapContext = scene.MapIds.ToArray();
            InspectedTarget? expected = null;
            if (
                run.InspectedTargets != null
                && (!run.InspectedTargets.TryGetValue(id, out expected) || expected == null)
            )
                throw new RefusalKindException(
                    RefusalKind.OutdatedTarget,
                    "An inspected target is required for every edited modification. " + WindowGuidance.RefreshAndInspect
                );
            expected?.Validate(scene, identity, resolved);
            outcome.ResolvedTarget = resolved;
            if (IsUnsafe(resolved))
                throw Guarded(resolved, "Cleanup for this object couldn't be verified");
            Observe("preflight", run.FileKey, id, identity.Path);
            var state = CheckedState(resolved, parsed);
            if (
                run.ConfirmsEarlyMarkers
                && earlyMarkers.TryGetValue((run.FileKey, id), out var early)
                && PreservingJson.SameModification(early.Applied, item)
                && ReferenceEquals(early.Target, resolved)
                && StillApplied(state, scene.Read(resolved))
            )
            {
                Observe("early-confirmed", run.FileKey, id, identity.Path);
                outcome.Applied = true;
                return run.Outcomes[id] = outcome;
            }
            if (
                EditorTools?.KindsActedOn is { Count: not 0 } acted
                && EditOver(resolved, run.FileKey) is { } edit
                && acted.Contains(edit.Kind)
                && parsed.OverriddenEdit?.Is(edit) != true
            )
            {
                KeepPlaceOnTrack(resolved, state);
                state = state.Under(edit);
            }
            Observe("capture", run.FileKey, id, identity.Path);
            Unpatched(resolved);
            ObjectState? before;
            try
            {
                before = scene.Read(resolved);
            }
            catch
            {
                before = null;
            }
            var snapshot = scene.Capture(resolved);
            GuardMutation(identity, resolved, mapContext, expected, state.MarkerId);
            KeepLostCircuits(resolved, state);
            try
            {
                Observe("mutation", run.FileKey, id, identity.Path);
                scene.Apply(resolved, state);
                if (builtNow == null)
                    NameStanding(parsed, resolved);
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripAfterMutation();
#endif
                Observe("applied", run.FileKey, id, identity.Path);
            }
            catch (Exception e)
            {
                mutationFailure = e;
                var restored = false;
                Exception? restoreError = null;
                Observe("restore-request", run.FileKey, id, identity.Path);
                try
                {
#if SCENE_PATCHER_FAULTS
                    FaultInjection.TripRestoration();
#endif
                    restored = scene.Restore(resolved, snapshot);
                }
                catch (Exception r)
                {
                    restoreError = r;
                }
                Observe("restore-result", run.FileKey, id, identity.Path, restored ? "verified" : "unverified");
                if (!restored)
                {
                    var left = RemainingState.Describe(
                        before,
                        () => scene.Read(resolved),
                        PatcherLog.Reason(restoreError) ?? ""
                    );
                    SetUnsafe(resolved, true, left);
                    throw new AttemptFailure(
                        FailureKind.IncompleteCleanup,
                        "The change failed. Cleanup couldn't be verified. Reason: ",
                        e,
                        left
                    );
                }
                if (AwaitOutput(resolved))
                    throw new AttemptFailure(
                        FailureKind.AwaitingOutput,
                        "The change failed. The object is back as it was. Wait for the game to finish regenerating terrain before editing it again. Reason: ",
                        e
                    );
                throw new AttemptFailure(
                    FailureKind.Restored,
                    "The change failed. The object is back as it was. Reason: ",
                    e
                );
            }
            RecordPlaced(resolved, state);
            outcome.Applied = true;
        }
        catch (Exception e)
        {
#if SCENE_PATCHER_FAULTS
            FaultInjection.EndAttempt();
#endif
            var failure = e;
            if (builtNow != null && !unsafeTargets.Contains(builtNow))
            {
                var removalFailure = CleanupFailedModObject(run.FileKey, id, builtNow, mutationFailure ?? e);
                if (removalFailure != null)
                {
                    failure = removalFailure;
                    outcome.Cause = FailureCause.Unknown;
                }
                BuiltFor(run.FileKey).TryGetValue(id, out var remaining);
                outcome.ResolvedTarget = remaining;
            }
            outcome.Problem = PatcherLog.Cause(failure);
            outcome.RefusalCode = Refusal.CodeOf(failure);
            if (outcome.RefusalKind == RefusalKind.Other)
                outcome.RefusalKind = RefusalKindException.Of(failure);
            if (failure is InvalidPatchDefinitionException definition)
            {
                if (definition.Problem != PatchDefinitionProblem.UnsupportedEnvelope)
                    outcome.Cause = FailureCause.InvalidDefinition;
                if (definition.MapEditorOnly)
                    outcome.MapEditorOnly = true;
            }
            if (outcome.Failure == FailureKind.None)
            {
                var attempt = failure as AttemptFailure;
                outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
                if (attempt != null)
                {
                    outcome.Remaining = attempt.Remaining;
                    outcome.WasGuarded = attempt.WasGuarded;
                    outcome.Reason = attempt.Reason;
                }
                if (
                    outcome.Failure == FailureKind.IncompleteCleanup
                    && outcome.ResolvedTarget == null
                    && BuiltFor(run.FileKey).TryGetValue(id, out var remaining)
                )
                    outcome.ResolvedTarget = remaining;
            }
            if (!run.EarlyMarker && (!outcome.ExternalMarkerIdConflict || outcome.UnderlyingMarkerIdConflict))
                failed[key] = outcome;
            Observe("failed", run.FileKey, id, error: outcome.Error);
        }
        finally
        {
            run.Visiting.Remove(id);
        }
        return run.Outcomes[id] = outcome;
    }

    Dictionary<string, object> BuiltFor(string? scenePatchFileKey)
    {
        var key = scenePatchFileKey ?? "";
        if (!builtObjects.TryGetValue(key, out var built))
            builtObjects[key] = built = new Dictionary<string, object>(StringComparer.Ordinal);
        return built;
    }

    internal object? StandingModObject(string scenePatchFileKey, string id) =>
        BuiltFor(scenePatchFileKey).TryGetValue(id, out var built) ? built : null;

    void CheckNewMarkerId(object template, string id)
    {
        if (ReplacementMarkerIds.CheckNewUse(scene, template, id) is { } refused)
            throw Invalid(refused.Text, kind: RefusalKind.InvalidId);
    }

    internal JObject? StandsAs(object modObject) => TryRecord(modObject, out var record) ? record.StandsAs : null;

    internal void SetStandsAs(object modObject, JObject? modifications) => Record(modObject).StandsAs = modifications;

    internal TargetIdentity? BuiltAs(object modObject) => TryRecord(modObject, out var record) ? record.Identity : null;

    internal IReadOnlyList<object> StandingModObjects(string scenePatchFileKey) =>
        BuiltFor(scenePatchFileKey).Values.ToArray();

    internal IReadOnlyDictionary<string, Outcome> Failures => new Dictionary<string, Outcome>(failed);

    internal void RestoreFailures(IReadOnlyDictionary<string, Outcome> failures)
    {
        failed.Clear();
        foreach (var failure in failures)
            failed.Add(failure.Key, failure.Value);
    }

    internal object TemplateOf(Modification parsed, ModObjectSource copy) => SourceOf(parsed, copy).Template;

    (object Template, string Path, TargetMatch Match) SourceOf(Modification parsed, ModObjectSource copy)
    {
        var modHost = ModObjects.Scene(scene) as ModObjectHost;
        var sources = Matches(copy.Identity);
        var sourceMatch = MatchOf(sources);
        SourceInstance? instead = null;
        if (sourceMatch == TargetMatch.Missing && modHost != null && modHost.SupportsSources)
        {
            var candidates =
                parsed.Identity.Structure == SpawnPoints.Structure ? modHost.Instances(copy.Identity)
                : copy.Build != null ? modHost.Identical(copy.Identity, copy.Build)
                : null;
            instead = candidates?.FirstOrDefault(i =>
                i?.Handle != null && !ModObjects.Within(i.Path) && !IsBuilt(i.Handle)
            );
        }
        return sourceMatch == TargetMatch.Unique ? (sources[0], copy.Identity.Path, sourceMatch)
            : instead != null ? (instead.Handle, instead.Path, sourceMatch)
            : throw new InvalidOperationException(
                sourceMatch == TargetMatch.Missing ? ModObjects.SourceMissing : ModObjects.SourceAmbiguous
            );
    }

    internal object BuildAsInPlay(Modification parsed, string scenePatchFileKey, JObject modifications)
    {
        var copy = parsed.Source ?? throw new InvalidOperationException(ModObjects.TargetShape);
        var (template, path, _) = SourceOf(parsed, copy);
        var source = copy.Identity.At(path);
        var appliedBefore = new JObject(
            ModObjectChanges
                .InDependencyOrder(modifications)
                .TakeWhile(key => key != parsed.Id)
                .Select(key => new JProperty(key, modifications[key]))
        );
        bool ShapesTheCopy(object target, Modification changed) =>
            ReferenceEquals(target, template)
                ? changed.State.HasPlacement && !ModObjects.IsSceneMarker(changed.Identity.Structure)
                : changed.Identity.Structure != CrossingPadScene.Structure
                    && ApplyingPatches.IsPart(changed.Identity, source);
        var changedLater = new EffectiveModifications(this, modifications, scenePatchFileKey)
            .ByTarget()
            .Where(own =>
                own.Any(item => item.Source == null && appliedBefore[item.Id] == null && ShapesTheCopy(own.Key, item))
            )
            .Select(own => own.Key)
            .OrderByDescending(target => Record(target).FirstRead)
            .ToArray();
        var reverted = new Stack<(object Target, ObjectState Now, object Snapshot)>();
        object? built = null;
        Exception? failure = null;
        try
        {
            foreach (var target in changedLater)
            {
                var now = scene.Read(target);
                reverted.Push((target, now, scene.Capture(target)));
                var before = Desired(appliedBefore, target, scenePatchFileKey);
                var isWhole = ReferenceEquals(target, template);
                scene.Apply(target, isWhole ? new ObjectState(before.Placement, null) : before);
                if (!ObjectState.Same(scene.Read(target), isWhole ? now.At(before.Placement) : before))
                    throw new InvalidOperationException("The original didn't return to its state without this mod");
            }
            built = Build(parsed, copy, scenePatchFileKey);
#if SCENE_PATCHER_FAULTS
            if (reverted.Count != 0)
                FaultInjection.TripAfterMutation();
#endif
        }
        catch (Exception e)
        {
            failure = e;
        }
        var left = new List<string>();
        foreach (var (target, now, snapshot) in reverted)
            if (
                !PatchEditingSession.TryRestoreAndDescribe(
                    this,
                    scene,
                    target,
                    now,
                    () =>
                        scene.Restore(target, snapshot)
                        || PatchEditingSession.RestorePrior(scene, target, now, snapshot),
                    out var remaining,
                    tripFault: true
                )
            )
                left.AddRange(remaining ?? Array.Empty<string>());
        if (failure == null && left.Count == 0 && built != null)
            return built;
        failure ??= new InvalidOperationException("The original couldn't be put back");
        if (built != null && CleanupFailedModObject(scenePatchFileKey, parsed.Id, built, failure) is { } incomplete)
            left.AddRange(incomplete.Remaining);
        if (left.Count == 0)
            ExceptionDispatchInfo.Capture(failure).Throw();
        throw new AttemptFailure(
            FailureKind.IncompleteCleanup,
            "The change failed. Cleanup is incomplete. Reason: ",
            failure,
            left
        );
    }

    internal object Build(Modification parsed, ModObjectSource copy, string scenePatchFileKey)
    {
        var builder = ModObjects.Scene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var modHost = builder as ModObjectHost;
        var (template, templatePath, sourceMatch) = SourceOf(parsed, copy);
        var placement = Evaluate(parsed.State, parsed.State.Following?.LastPlace).Placement
            ?? throw Invalid(ModObjects.NeedsPlacement);
        var markerId = parsed.State.MarkerId;
        string? sceneMarkerId = null;
        if (ModObjects.IsSceneMarker(parsed.Identity.Structure))
            CheckNewMarkerId(template, sceneMarkerId = markerId ?? throw Invalid(ModObjects.NeedsMarkerId));
        var partSources = modHost?.PartMarkers(template) ?? Array.Empty<object>();
        if (partSources.Count != parsed.PartMarkerIds.Length)
            throw Invalid(ModObjects.PartMarkerIdCount(partSources.Count, parsed.PartMarkerIds.Length));
        for (var i = 0; i < partSources.Count; i++)
            CheckNewMarkerId(partSources[i], parsed.PartMarkerIds[i]);
        var parent =
            parsed.DestinationController != null
                ? Standing(parsed.DestinationController).Path
                : ModObjects.StandsIn(parsed.Identity.Path, copy.Identity.Path, templatePath);
        var root = (parent == null ? "" : parent + "/") + ModObjects.NameOf(parsed.Identity.Path);
        var target = parsed.Identity.At(root);
        object built;
        if (parsed.DestinationController != null)
        {
            var mastWorld = ModObjects.MastScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var masts = (scene as SceneCapabilities)?.MastCapability
                ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var controllers = Matches(parsed.DestinationController);
            if (MatchOf(controllers) != TargetMatch.Unique)
                throw new InvalidOperationException(ModObjects.MastDestinationMissing);
            built = mastWorld.BuildMast(
                target,
                template,
                masts.MapForController(controllers[0], placement),
                controllers[0]
            );
        }
        else if (
            target.Structure == CrossingPadScene.Structure
            && parsed.State.Marker?.Location is TrackLocation padLocation
            && sceneMarkerId != null
        )
        {
            var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            built = pads.BuildPad(target, template, placement, sceneMarkerId, padLocation);
        }
        else if (parsed.PartTrackLocations is { } partLocations)
        {
            var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            built = pads.BuildCrossing(target, template, placement, parsed.PartMarkerIds, partLocations);
        }
        else
            built =
                modHost != null && partSources.Count != 0
                    ? modHost.Build(target, template, placement, markerId, parsed.PartMarkerIds)
                    : builder.Build(target, template, placement, markerId);
        if (built == null)
            throw new InvalidOperationException(ModObjects.Unavailable);
        standingRoots[ModObjects.MarkOf(root) ?? throw new InvalidOperationException(ModObjects.TargetShape)] = root;
        BuiltFor(scenePatchFileKey)[parsed.Id] = built;
        Track(parsed.Identity, built);
        Record(built).Source = copy.Identity;
        try
        {
            Prepare(parsed, built, template);
        }
        catch (Exception e)
        {
            throw CleanupFailedModObject(scenePatchFileKey, parsed.Id, built, e) ?? e;
        }
        if (sourceMatch != TargetMatch.Unique)
            PatcherLog.Warning(
                ModObjects.FallbackWarning(scenePatchFileKey, parsed.Id, copy.Identity.Path, templatePath)
            );
        if (parsed.DestinationController != null)
            mastCopies.Add(built, parsed);
        foreach (var (pad, _, _) in PadsOf(built))
            scene.NoteTrack(pad);
        return built;
    }

    static string FailedKey(string? scenePatchFileKey, string id)
    {
        var scope = scenePatchFileKey ?? "";
        return scope.Length + ":" + scope + id;
    }

    internal static TargetIdentity? TryParseTarget(JObject? target)
    {
        try
        {
            return ParseTarget(target);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal static ModObjectSource? TryParseSource(JObject? source)
    {
        try
        {
            return ParseSource(source);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal AttemptFailure? CleanupFailedModObject(string file, string id, object built, Exception failure)
    {
        try
        {
            RemoveModObject(file, id, built);
            return null;
        }
        catch (Exception cleanup)
        {
            var left = (cleanup as AttemptFailure)?.Remaining
                ?? new[]
                {
                    "The mod object may still be in the scene. "
                        + ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(cleanup) ?? ""),
                };
            if (BuiltFor(file).TryGetValue(id, out var remaining) && ReferenceEquals(remaining, built))
            {
                Record(built).AwaitingRemoval = true;
                SetUnsafe(built, true, left);
            }
            return new AttemptFailure(
                FailureKind.IncompleteCleanup,
                "The change failed. Cleanup is incomplete. Reason: ",
                failure,
                left
            );
        }
    }

    internal Modification? MastCopyOf(object handle) => mastCopies.TryGetValue(handle, out var parsed) ? parsed : null;

    bool IsBuilt(object handle) => builtObjects.Values.Any(built => built.Values.Any(o => ReferenceEquals(o, handle)));

    void Prepare(Modification parsed, object built, object source)
    {
        if (parsed.Identity.Structure != SpawnPoints.Structure)
            return;
        var priorities =
            scene as ISpawnPointPriorities
            ?? (scene as SceneCapabilities)?.SpawnPriorities
            ?? throw new InvalidOperationException(SpawnPointCopies.Unavailable);
        var priority = SpawnPointCopies.Priority(
            priorities.MapPriorities(parsed.Identity.Scene),
            priorities.Priority(source)
        );
        priorities.SetPriority(built, priority);
        if (priorities.Priority(built) != priority)
            throw new InvalidOperationException(
                "The mod object's spawn point priority didn't match the expected value."
            );
        if (parsed.TeleportName != null)
            Name(built, parsed.TeleportName);
    }

    void NameStanding(Modification parsed, object modObject)
    {
        if (
            parsed.Source != null
            && ModObjects.TakesTeleportName(parsed.Identity.Structure)
            && (parsed.TeleportName != null || ModObjects.Host(scene)?.SupportsNames == true)
        )
            Name(modObject, parsed.TeleportName);
    }

    internal void Name(object modObject, string? name)
    {
        var names = ModObjects.Host(scene);
        if (names == null || !names.SupportsNames)
            throw new InvalidOperationException(ModObjects.NamesUnavailable);
        names.Name(modObject, name);
        if (name != null && names.NameOf(modObject) != name)
            throw new InvalidOperationException("The mod object's name didn't match the expected name.");
    }

    TargetIdentity Standing(TargetIdentity identity)
    {
        var mark = ModObjects.MarkOf(identity.Path);
        if (mark == null || !standingRoots.TryGetValue(mark, out var root))
            return identity;
        var path = ModObjects.Moved(identity.Path, root);
        return path == identity.Path ? identity : identity.At(path);
    }

    internal void RemoveModObject(string scenePatchFileKey, string id, object modObject)
    {
        var known = TryRecord(modObject, out var modRecord) ? modRecord.Identity : null;
        var path = known == null ? null : ModObjects.Canonical(known.Path);
        if (scene is SceneCapabilities capabilities)
            capabilities.RemoveModObject(modObject);
        else
            ModObjects.Scene(scene)?.Remove(modObject);
        if (modRecord != null)
            modRecord.AwaitingRemoval = false;
        BuiltFor(scenePatchFileKey).Remove(id);
        mastCopies.Remove(modObject);
        if (known != null && ModObjects.MarkOf(known.Path) is string mark)
            standingRoots.Remove(mark);
        var failures = new List<string>();
        foreach (
            var (target, identity) in resolutionOrder
                .Where(t =>
                    ReferenceEquals(t.Target, modObject)
                    || (
                        path != null
                        && ModObjects.Canonical(t.Identity.Path).StartsWith(path + "/", StringComparison.Ordinal)
                    )
                )
                .ToArray()
        )
        {
            try
            {
                Forget(target);
            }
            catch (Exception e)
            {
                Record(target).AwaitingRelease = true;
                failures.Add(identity.Label + ": " + PatcherLog.Reason(e));
            }
        }
        if (failures.Count > 0)
            throw new AttemptFailure(
                FailureKind.IncompleteCleanup,
                "Some owned state of the removed mod object remains. " + WindowGuidance.ReloadMapEditor,
                failures
            );
    }

    void Forget(object target)
    {
        scene.Release(target);
        targetRecords.Remove(target);
        underlyingTrackUsers = null;
        underlyingLinks = null;
        resolutionOrder.RemoveAll(t => ReferenceEquals(t.Target, target));
        unsafeTargets.Remove(target);
        awaitingOutput.Remove(target);
    }

    internal void ResetUnderlying(IEnumerable<LoadedMod> mods)
    {
        loadedMods = mods.Where(mod => mod != null).ToArray();
        var supplying = loadedMods.Where(mod => mod.Source.Underlying).ToArray();
        underlyingMods = new HashSet<string>(supplying.Select(mod => mod.Source.Identifier), StringComparer.Ordinal);
        underlyingMarkerIds = MarkerIdClaims.Loaded(scene, supplying);
        underlyingTrackUsers = null;
        underlyingLinks = null;
        underlyingNativeLinks.Clear();
        underlyingMarks.Clear();
        lostFollowers.Clear();
        editedModifications = null;
        EditorTools?.BeginLoad();
        foreach (var record in targetRecords.Values)
        {
            record.Underlying.Clear();
            record.Placed = false;
            record.LastFollowed = null;
        }
    }

    internal void AddUnderlying(PatchSource supplier, ScenePatchFileResult result)
    {
        foreach (var entry in result.Entries)
        {
            if (entry.Link is { } link)
                underlyingNativeLinks[entry.Name] = (supplier, link);
            if (entry.Marked)
                underlyingMarks.Add(entry.Key);
        }
        foreach (var outcome in result.Outcomes)
        {
            var lost = outcome.Value is { Applied: false, RefusalCode: RefusalCode.FollowAnchor };
            if (
                outcome.Value is not { Applied: true, ResolvedTarget: not null } && !lost
                || result.Modifications?[outcome.Key] is not JObject entry
            )
                continue;
            var modification = new UnderlyingModification(
                supplier,
                Parse(entry, supplier.Identifier, outcome.Key),
                entry
            );
            if (modification.Modification.State.HasPlacement)
                lostFollowers.RemoveAll(follower =>
                    TargetIdentity.SameObject(follower.Modification.Identity, modification.Modification.Identity)
                );
            if (lost)
                lostFollowers.Add(modification);
            if (lost || outcome.Value.ResolvedTarget is not { } target)
                continue;
            if (modification.Modification.State.Following is { } following)
                modification.LastPlace = PlaceOf(modification, following) ?? scene.Read(target).Placement;
            BindingOf(modification, target);
            Record(target).Underlying.Add(modification);
            if (modification.Modification.PartTrackLocations is not { } locations)
                continue;
            foreach (var (pad, identity, index) in PadsOf(target))
                Record(pad)
                    .Underlying.Insert(
                        0,
                        new UnderlyingModification(
                            supplier,
                            new Modification(
                                outcome.Key,
                                identity,
                                new ObjectState(null, null, MarkerBinding.At(locations[index]))
                            ),
                            entry
                        )
                    );
        }
        underlyingTrackUsers = null;
        underlyingLinks = null;
    }

    internal IReadOnlyList<(object Pad, TargetIdentity Identity, int Index)> PadsOf(object crossing)
    {
        if (!TryRecord(crossing, out var record) || record.Identity is not { } identity)
            return Array.Empty<(object, TargetIdentity, int)>();
        if (record.Pads != null)
            return record.Pads;
        var pads = new List<(object, TargetIdentity, int)>();
        if (ModObjects.Host(scene) is not { } host)
            return record.Pads = pads;
        var parts = host.PartMarkers(crossing);
        for (var i = 0; i < parts.Count; i++)
        {
            if (host.PartPath(crossing, parts[i]) is not { } relative)
            {
                Skip("Crossing pad " + i + " of " + identity.Path + " has no path");
                continue;
            }
            var pad = ModObjects.PadOf(identity, relative);
            try
            {
                if (ReferenceEquals(ResolveUnique(pad), parts[i]))
                    pads.Add((parts[i], pad, i));
                else
                    Skip("Crossing pad " + pad.Path + " resolves to another object");
            }
            catch (InvalidOperationException e)
            {
                Skip("Crossing pad " + pad.Path + " doesn't resolve: " + PatcherLog.Reason(e));
            }
        }
        if (pads.Count == parts.Count)
            record.Pads = pads;
        return pads;

        void Skip(string reason)
        {
            if (record.SkippedPads.Add(reason))
                PatcherLog.Debug(reason);
        }
    }

    readonly List<UnderlyingModification> lostFollowers = new();

    internal IEnumerable<UnderlyingModification> UnderlyingFollowers =>
        UnderlyingTrackUsers
            .Select(user => user.Modification)
            .Where(modification =>
                modification.Modification.State.Following != null
                && !lostFollowers.Any(lost =>
                    TargetIdentity.SameObject(lost.Modification.Identity, modification.Modification.Identity)
                )
            )
            .Concat(lostFollowers);

    internal IReadOnlyList<UnderlyingModification> UnderlyingLinks =>
        underlyingLinks ??= targetRecords
            .Values.Select(record => record.Underlying.LastOrDefault(item => item.Modification.State.Link != null))
            .OfType<UnderlyingModification>()
            .ToArray();

    internal IReadOnlyDictionary<string, (PatchSource Supplier, MilestoneLink Link)> UnderlyingNativeLinks =>
        underlyingNativeLinks;

    internal bool MarkedByUnderlying(EntrySection section, string name) => underlyingMarks.Contains(section.Key(name));

    static UnderlyingModification? Placing(TargetRecord record) =>
        record.Underlying.LastOrDefault(modification => modification.Modification.State.HasPlacement);

    internal IReadOnlyList<(object Target, UnderlyingModification Modification)> UnderlyingTrackUsers
    {
        get
        {
            if (underlyingTrackUsers != null)
                return underlyingTrackUsers;
            underlyingTrackUsers = new();
            foreach (var pair in targetRecords.Where(pair => pair.Value.Underlying.Count != 0))
                if (scene.IsCrossingPad(pair.Key))
                    underlyingTrackUsers.Add((pair.Key, Binding(pair.Value) ?? pair.Value.Underlying.Last()));
                else if (
                    Placing(pair.Value) is { Modification.State.Following: not null }
                    && PlacedBy(pair.Key).Modification is { } placing
                )
                    underlyingTrackUsers.Add((pair.Key, placing));
            return underlyingTrackUsers;
        }
    }

    static UnderlyingModification? Binding(TargetRecord record) =>
        record.Underlying.LastOrDefault(modification => modification.Modification.State.Marker != null);

    internal string? MissingUnderlyingTrack(object target, MarkerBinding? current) =>
        TryRecord(target, out var record)
        && Binding(record) is { } binding
        && OnTrack(target, BindingOf(binding, target)) is { Location: { } location } bound
        && MarkerBinding.Same(bound, current)
            ? scene.Reading(target, location).Problem
            : null;

    internal PatchSource? UnderlyingRootCreator(TargetIdentity identity) =>
        ModObjects.RootOf(identity.Path) is { } root
            ? targetRecords
                .Values.SelectMany(record => record.Underlying)
                .FirstOrDefault(modification =>
                    modification.Modification.Source != null
                    && modification.Modification.Identity.Scene == identity.Scene
                    && ModObjects.SamePath(modification.Modification.Identity.Path, root)
                )
                ?.Supplier
            : null;

    internal IEnumerable<PatchSource> UnderlyingSuppliers(object target) =>
        TryRecord(target, out var record)
            ? record.Underlying.Select(modification => modification.Supplier)
            : Enumerable.Empty<PatchSource>();

    internal PatchSource? UnderlyingDeactivation(object target) =>
        TryRecord(target, out var record)
        && record.Underlying.LastOrDefault(modification => modification.Modification.State.Active != null) is { } last
        && last.Modification.State.Active == false
            ? last.Supplier
            : null;

    internal UnderlyingModification? UnderlyingCreation(TargetIdentity target)
    {
        try
        {
            return TryRecord(ResolveUnique(target), out var record)
                ? record.Underlying.FirstOrDefault(modification => modification.Modification.Source != null)
                : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal FollowingPlacement? UnderlyingFollowing(object target) =>
        PlacedBy(target).Modification?.Modification.State.Following;

    internal string? FollowProblem(FollowingPlacement following) =>
        SceneTracks is { HasTrackGraph: true } tracks ? TrackLocationRule.Problem(tracks, following.Anchor) : null;

    internal string? LinkProblem(MilestoneLink link) =>
        SceneTracks is { HasTrackGraph: true } tracks ? link.In(tracks, Milestones).Problem : null;

    internal Outcome? RefusalOf(MilestoneLink? link) =>
        link?.NeverShows(SceneTracks, Milestones) is { } reason
            ? new Outcome { Error = reason, Failure = FailureKind.Refused }
            : null;

    internal string? NativeLinkProblem(string name, MilestoneLink link) =>
        NativeObjects?.HasLinkable(name) == false
            ? "the map has no Prop or structure named " + name + "."
            : LinkProblem(link);

    internal INativeObjectScene? NativeObjects =>
        scene as INativeObjectScene ?? (scene as SceneCapabilities)?.NativeObjects;

    internal IMilestoneScene? Milestones => scene as IMilestoneScene ?? (scene as SceneCapabilities)?.Milestones;

    internal ITrackPoseScene? SceneTracks => scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;

    ITrackPoseScene Tracks =>
        SceneTracks ?? throw new InvalidOperationException("Following placement is unavailable in this scene");

    internal string? UnderlyingMarkerIdRefusal(JObject modification, string owner) =>
        underlyingMarkerIds.Count != 0
        && !underlyingMods.Contains(owner)
        && MarkerIdClaims.Declarations(modification).FirstOrDefault(underlyingMarkerIds.ContainsKey) is { } id
            ? MarkerIdClaims.OtherFile(id, underlyingMarkerIds[id])
            : null;

    MarkerBinding? BindingOf(UnderlyingModification modification, object target)
    {
        var written = modification.Modification.State.Marker;
        var stored = StoredBinding(target, written);
        if (!ReferenceEquals(stored, written))
            modification.LastBinding = stored;
        return modification.LastBinding ?? written;
    }

    Placement? PlaceOf(UnderlyingModification modification, FollowingPlacement following)
    {
        try
        {
            modification.LastPlace = Evaluate(following);
        }
        catch (InvalidOperationException) { }
        return modification.LastPlace;
    }

    internal ObjectState Underlying(object target)
    {
        var state = Unpatched(target);
        var record = Record(target);
        var edit = EditOf(target) is { Underlying: true } underlying ? underlying : null;
        foreach (var modification in record.Underlying)
        {
            if (edit?.Overrides(modification.Supplier.Identifier) == false)
            {
                state = Overlay(state, StateOf(target, edit));
                edit = null;
            }
            state = Overlay(
                state,
                OnTrack(target, modification.Modification.State.WithMarker(BindingOf(modification, target)))
            );
        }
        if (edit != null)
            state = Overlay(state, StateOf(target, edit));
        return state.Following is { } following && Placing(record) is { } placing
            ? state.At(PlaceOf(placing, following))
            : state;
    }

    internal void UseEdited(EditedModifications modifications) => editedModifications = modifications;

    internal EditorToolsEdit? EditOf(object target) =>
        EditorTools?.Of(target) is not { } edit ? null
        : IsOldCopy(target, edit) ? edit.AsOldCopy()
        : edit;

    bool IsOldCopy(object target, EditorToolsEdit edit) =>
        TryRecord(target, out var record)
            && record.Underlying.Any(modification =>
                modification.Modification.OverriddenEdit?.Is(edit) == true
                && edit.Overrides(modification.Supplier.Identifier)
            )
        || editedModifications?.HoldRecordOf(edit, item => Resolves(item, target)) == true;

    bool Resolves(JObject item, object target)
    {
        try
        {
            return ReferenceEquals(ResolveUnique(ParseTarget(item["target"] as JObject)), target);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    EditorToolsEdit? EditOver(object target, string mod) =>
        EditOf(target) is { } edit && edit.Overrides(mod) ? edit : null;

    internal (EditorToolsEdit? Edit, UnderlyingModification? Modification) PlacedBy(object target)
    {
        var modification = TryRecord(target, out var record) ? Placing(record) : null;
        return EditOf(target) is { } edit && (modification == null || edit.Overrides(modification.Supplier.Identifier))
            ? (edit, null)
            : (null, modification);
    }

    ObjectState StateOf(object target, EditorToolsEdit edit) =>
        new ObjectState(scene.Recorded(target, edit.Placement), edit.Active);

    internal IReadOnlyList<object> SettleEditorTools(
        EditorToolsKind kind,
        Func<object, IReadOnlyList<Modification>> edited
    )
    {
        if (EditorTools is not { } tools)
            return Array.Empty<object>();
        if (kind == EditorToolsKind.Removed)
            return SettleRemovals(tools, edited);
        var changed = tools.Acted(kind);
        underlyingTrackUsers = null;
        underlyingLinks = null;
        var objects = new HashSet<object>(ByIdentity.Instance);
        foreach (var (target, edit) in tools.Objects(kind))
        {
            objects.Add(target);
            if (edit == null && !PlacedByMod(target) && tools.Above(target).Any(PlacedByMod) && !tools.Previews(target))
                PutBack(target, () =>
                {
                    if (tools.Original(kind, target) is { } original)
                        tools.Place(target, original.Placement);
                });
        }
        foreach (var (target, _) in resolutionOrder.ToArray())
            if (objects.Contains(target) || tools.Above(target).Any(objects.Contains))
                PutBack(target, () =>
                    Settle(
                        target,
                        edited(target),
                        kind == EditorToolsKind.LightPole && objects.Contains(target) && tools.RemovalOf(target) == null
                    )
                );
        KeepEditorToolsParts(edited);
        return changed;
    }

    IReadOnlyList<object> SettleRemovals(EditorToolsEdits tools, Func<object, IReadOnlyList<Modification>> edited)
    {
        var changed = tools.ActedOnRemovals();
        foreach (var target in changed)
            if (
                tools.RemovalOf(target) == null
                && TryRecord(target, out var record)
                && record.Unpatched != null
                && !unsafeTargets.Contains(target)
            )
                PutBack(target, () => SettleActivity(target, edited(target)));
        return changed;
    }

    void SettleActivity(object target, IReadOnlyList<Modification> own)
    {
        var wanted = new ObjectState(null, Combined(own, target).Active);
        if (StillApplied(wanted, scene.Read(target)))
            return;
        scene.Apply(target, wanted);
        if (!StillApplied(wanted, scene.Read(target)))
            throw new InvalidOperationException("The object isn't enabled or disabled as it was written");
    }

    internal void KeepEditorToolsParts(Func<object, IReadOnlyList<Modification>> edited)
    {
        if (EditorTools is not { } tools)
            return;
        foreach (var (target, edit) in tools.Edited())
            if (tools.Above(target).Any(PlacedByMod) && !tools.Previews(target))
                PutBack(target, () =>
                {
                    if (TryRecord(target, out var record) && record.Unpatched != null)
                        Settle(target, edited(target), visibility: false);
                    else
                        tools.Place(target, edit.Placement);
                });
    }

    bool PlacedByMod(object target) => TryRecord(target, out var record) && record.Placed;

    void PutBack(object target, Action place)
    {
        try
        {
            place();
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't put "
                    + (
                        TryRecord(target, out var record) && record.Identity is { } identity
                            ? identity.Label
                            : "an object"
                    )
                    + " back at its place beside RR Editor Tools: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ".",
                ReportTo.PatcherAuthor
            );
        }
    }

    void Settle(object target, IReadOnlyList<Modification> own, bool visibility)
    {
        var record = Record(target);
        if (
            record.Unpatched == null
            || unsafeTargets.Contains(target)
            || scene.IsCrossingPad(target)
            || EditorTools is not { } tools
            || tools.Previews(target)
        )
            return;
        var edit = EditOf(target);
        var placed = edit != null || record.Placed || own.Any(modification => modification.State.HasPlacement);
        if (!placed && !visibility)
            return;
        var state = Combined(own, target);
        if (state.Following is { } following && FollowProblem(following) != null)
            state = state.At(record.LastFollowed ?? following.LastPlace);
        var desired = Evaluate(state);
        var wanted = new ObjectState(
            placed ? desired.Placement : null,
            visibility ? desired.Active : null
        ).LeavingActivity();
        var byEdit = edit != null && StillApplied(StateOf(target, edit), wanted);
        if (
            byEdit && scene.FramePlacement(target) == null
            || StillApplied(wanted, scene.Read(target)) && !(byEdit && record.Placed)
        )
            return;
        scene.Apply(target, wanted);
        RecordPlaced(target, desired);
        if (!StillApplied(wanted, scene.Read(target)))
            throw new InvalidOperationException("The object isn't at the place that was written");
    }

    internal bool HasUnderlying(object target) =>
        HasUnderlyingModifications(target) || EditOf(target) is { Underlying: true };

    bool HasUnderlyingModifications(object target) => TryRecord(target, out var record) && record.Underlying.Count != 0;

    internal ObjectState ModValuesOf(object target, LoadedScenePatchFile file, IEnumerable<string> keys)
    {
        var values = keys.Select(key => file.Result?.Modifications?[key])
            .OfType<JObject>()
            .Select(entry => RecordedState(target, Parse(entry, file.Mod.Source.Identifier).State))
            .Aggregate(Overlay);
        return EditOver(target, file.Mod.Source.Identifier) is { } edit ? values.Under(edit) : values;
    }

    internal ObjectState? UnderlyingSettings(object target) =>
        HasUnderlyingModifications(target)
            ? Record(target).Underlying.Select(modification => modification.Modification.State).Aggregate(Overlay)
            : null;

    ObjectState Unpatched(object target)
    {
        var record = Record(target);
        if (record.Unpatched == null)
        {
            record.Unpatched = ReadUnpatched(target);
            record.FirstRead = ++firstReads;
        }
        var state = record.Unpatched;
        if (state.Placement?.Frame == null)
            return state;
        var now = scene.FramePlacement(target);
        return now == null ? state : state.At(state.Placement.InFrame(now));
    }

    internal void BuiltOnTrack(object pad, TrackLocation location) =>
        Record(pad).Unpatched = Unpatched(pad).WithMarker(MarkerBinding.At(location));

    ObjectState ReadUnpatched(object target)
    {
        var state = scene.Read(target);
        if (state.Active == false && EditorTools?.ActiveBeforeRemoval(target) is { } active)
            state = Overlay(state, new ObjectState(null, active));
        if (EditorTools?.OriginalWhileMoved(target) is not { } original || state.Placement is not { } now)
            return state;
        var unpatched = state.At(
            new Placement(original.Placement.Position, original.Placement.Rotation)
            {
                Frame = now.Frame,
                SeparatePart = now.SeparatePart,
                SerializedPart = now.SerializedPart,
            }
        );
        return original.Active == null ? unpatched : Overlay(unpatched, new ObjectState(null, original.Active));
    }

    internal object ResolveUnique(TargetIdentity identity) =>
        ResolveOverride != null ? ResolveOverride(identity) : ResolveFresh(identity);

    internal object? ResolveOrNull(TargetIdentity identity)
    {
        try
        {
            return ResolveUnique(identity);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    IReadOnlyList<object> Matches(TargetIdentity identity)
    {
        identity = Standing(identity);
        if (identity.PadMarkerId != null && scene.PadMarkerRefusal(identity) is { } problem)
            throw new InvalidOperationException(TargetIdentity.PadMarkerText(problem));
        return scene.Matching(identity);
    }

    public static string InspectedShared(TargetIdentity? identity, int matches) =>
        (matches > 2 ? (matches - 1) + " other objects in the loaded map have" : "Another object in the loaded map has")
        + " the same name and path as the inspected object, "
        + identity?.Path
        + ", so the patcher can't tell which one to change. "
        + WindowGuidance.RefreshAndInspect
        + " If it's still refused, this object can only be inspected.";

    public static string? InspectedUnresolved(TargetIdentity? identity, IReadOnlyList<object>? matches) =>
        MatchOf(matches) == TargetMatch.Missing ? TargetMissing
        : matches is { Count: > 1 } several ? InspectedShared(identity, several.Count)
        : null;

    public static RefusalKindException? InspectedUnresolvedRefusal(
        TargetIdentity? identity,
        IReadOnlyList<object>? matches
    ) =>
        InspectedUnresolved(identity, matches) is string unresolved
            ? new RefusalKindException(
                MatchOf(matches) == TargetMatch.Missing ? RefusalKind.MissingTarget : RefusalKind.OutdatedTarget,
                unresolved
            )
            : null;

    static TargetMatch MatchOf(IReadOnlyList<object>? matches) =>
        matches == null || matches.Count == 0 || (matches.Count == 1 && matches[0] == null) ? TargetMatch.Missing
        : matches.Count == 1 ? TargetMatch.Unique
        : TargetMatch.Ambiguous;

    static bool StillApplied(ObjectState desired, ObjectState? actual) =>
        actual != null
        && (desired.MarkerId == null || desired.MarkerId == actual.MarkerId)
        && (!desired.Active.HasValue || desired.Active == actual.Active)
        && (desired.Marker == null || MarkerBinding.Same(desired.Marker, actual.Marker))
        && (
            desired.Placement == null
            || (
                actual.Placement != null
                && (
                    !desired.Placement.SeparatePart.HasValue
                    || desired.Placement.SeparatePart == actual.Placement.SeparatePart
                )
                && PlacementMath.Near(desired.Placement.Position, actual.Placement.Position)
                && PlacementMath.SameRotation(desired.Placement.Rotation, actual.Placement.Rotation)
            )
        )
        && (
            desired.Starter == null
            || (
                actual.Starter != null
                && MarkerBinding.Same(desired.Starter.Track, actual.Starter.Track)
                && (!desired.Starter.Wreck.HasValue || desired.Starter.Wreck == actual.Starter.Wreck)
            )
        );

    internal object ResolveFresh(TargetIdentity identity)
    {
        var matches = Matches(identity);
        var match = MatchOf(matches);
        if (match != TargetMatch.Unique)
            throw new RefusalKindException(
                match == TargetMatch.Missing ? RefusalKind.MissingTarget : RefusalKind.AmbiguousTarget,
                match == TargetMatch.Missing ? TargetMissing : TargetAmbiguous
            );
        Track(identity, matches[0]);
        return matches[0];
    }

    internal void Preflight(object target, string? markerId)
    {
        if (markerId != null)
            scene.PreflightMarkerId(target, markerId);
        else
            scene.Preflight(target);
    }

    internal void GuardMutation(
        TargetIdentity identity,
        object resolved,
        string[] mapContext,
        InspectedTarget? expected,
        string? markerId = null
    )
    {
        Preflight(resolved, markerId);
        var current = Matches(identity);
        if (current == null || current.Count != 1 || !ReferenceEquals(current[0], resolved))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The target changed before the patcher could edit it. " + WindowGuidance.RefreshAndInspect
            );
        if (!mapContext.SequenceEqual(scene.MapIds))
            throw new InvalidOperationException("The map context changed before the patcher could apply the edit");
        expected?.Validate(scene, identity, resolved);
    }

    internal ObjectState CheckedState(object target, Modification modification)
    {
        Preflight(target, modification.State.MarkerId);
        CheckModificationPlacement(target, modification);
        var state = Evaluate(
            RecordedState(target, modification.State)
                .LeavingActivity()
                .PlacedFrom(modification.State.HasPlacement ? PlaceOrigin.Mod : PlaceOrigin.Game),
            modification.State.Following?.LastPlace
        );
        CheckLoaded(target, state);
        return state;
    }

    internal void CheckLoaded(object target, ObjectState state)
    {
        var onTrack = WithoutLostTrack(target, state);
        if (!ReferenceEquals(onTrack.Marker, state.Marker))
            scene.CheckMarkerId(target, state);
        CheckRelationships(target, onTrack.OnTrack(onTrack.Marker, onTrack.Starter, null));
        if (state.Coverage is { } coverage)
            scene.CheckLoadedCoverage(target, coverage);
    }

    [Flags]
    internal enum TrackSettings
    {
        None = 0,
        Following = 1,
        Binding = 2,
        Segments = 4,
        Circuits = 8,
        Starter = 16,
    }

    internal TrackSettings LostSettings(object target, ObjectState state)
    {
        var lost = TrackSettings.None;
        if (SceneTracks is { HasTrackGraph: false })
            return lost;
        if (state.Following is { } following && FollowProblem(following) != null)
            lost |= TrackSettings.Following;
        var binding = state.Marker ?? (state.PadLength == null ? null : scene.Read(target).Marker);
        if (binding?.Location is { } location && scene.Reading(target, location).OffTrack)
            lost |= TrackSettings.Binding;
        if (state.Segments is { } segments && scene.LostSegments(target, segments))
            lost |= TrackSettings.Segments;
        if (state.Coverage is { } coverage && scene.LostCircuits(target, coverage))
            lost |= TrackSettings.Circuits;
        if (state.Starter?.Track?.Location is { } track && scene.StarterCutProblem(target, track) != null)
            lost |= TrackSettings.Starter;
        return lost;
    }

    internal ObjectState WithoutLostTrack(object target, ObjectState state, ObjectState? prior = null)
    {
        var lost = LostSettings(target, state);
        var keepsBinding =
            prior == null
            || (state.Marker == null || MarkerBinding.Same(state.Marker, prior.Marker))
                && (state.PadLength == null || state.PadLength == prior.PadLength);
        var keepsSegments = prior == null || ConstructionSegments.Same(state.Segments, prior.Segments);
        if (keepsBinding && lost.HasFlag(TrackSettings.Binding))
            state = state.WithMarker(null).WithPadLength(null);
        return keepsSegments && lost.HasFlag(TrackSettings.Segments) ? state.WithSegments(null) : state;
    }

    internal void KeepLostCircuits(object target, ObjectState state)
    {
        if (state.Coverage is { } coverage)
            scene.KeepLostCircuits(target, coverage);
    }

    internal void CheckRelationships(object target, ObjectState state) =>
        scene.ValidateRelationships(target, RecordedState(target, state));

    internal Outcome? Failure(string scenePatchFileKey, string id) =>
        failed.TryGetValue(FailedKey(scenePatchFileKey, id), out var outcome) ? outcome : null;

    internal bool IsUnsafe(object target)
    {
        if (unsafeTargets.Contains(target))
            return true;
        if (!awaitingOutput.Contains(target))
            return false;
        var output = Output(target);
        if (output.Error != null)
        {
            awaitingOutput.Remove(target);
            unsafeTargets.Add(target);
            return true;
        }
        if (!output.Settled)
            return true;
        awaitingOutput.Remove(target);
        return false;
    }

    internal void SetUnsafe(object target, bool value, IReadOnlyList<string>? remaining = null)
    {
        if (value)
        {
            unsafeTargets.Add(target);
            Record(target).Remaining = remaining ?? Array.Empty<string>();
        }
        else
        {
            unsafeTargets.Remove(target);
            awaitingOutput.Remove(target);
            if (TryRecord(target, out var record))
                record.Remaining = Array.Empty<string>();
        }
    }

    internal IReadOnlyList<string>? UnverifiedCleanup(TargetIdentity? identity) =>
        identity == null
            ? null
            : unsafeTargets
                .Where(t => !awaitingOutput.Contains(t) && ResolvedUnder(t, identity))
                .Select(Remaining)
                .FirstOrDefault();

    internal bool CleanupNeedsReload(object target) => TryRecord(target, out var record) && record.AwaitingRemoval;

    internal bool CleanupNeedsReload(TargetIdentity? identity) =>
        identity != null && targetRecords.Values.Any(r => r.AwaitingRemoval && ResolvedUnder(r, identity));

    internal Exception? GuardFor(TargetIdentity? identity, string blocked)
    {
        if (identity == null)
            return null;
        foreach (var target in unsafeTargets.Concat(awaitingOutput).ToArray())
            if (ResolvedUnder(target, identity) && IsUnsafe(target))
                return Guarded(target, blocked);
        return null;
    }

    bool ResolvedUnder(object target, TargetIdentity identity) =>
        TryRecord(target, out var record) && ResolvedUnder(record, identity);

    static bool ResolvedUnder(TargetRecord record, TargetIdentity identity) =>
        record.Identity != null
        && TargetIdentity.SameObject(record.Identity, identity)
        && (
            record.Identity.Structure == null
            || identity.Structure == null
            || record.Identity.Structure == identity.Structure
        );

    internal Exception Guarded(object target, string blocked) =>
        awaitingOutput.Contains(target)
            ? new AttemptFailure(
                FailureKind.AwaitingOutput,
                "The game is still regenerating terrain after an earlier edit.",
                wasGuarded: true
            )
            : new AttemptFailure(FailureKind.Blocked, blocked, Remaining(target));

    IReadOnlyList<string> Remaining(object target) =>
        unsafeTargets.Contains(target) && TryRecord(target, out var record) ? record.Remaining : Array.Empty<string>();

    internal DependentOutput Output(object? target) =>
        target == null ? DependentOutput.None : scene.Output(target) ?? DependentOutput.None;

    internal bool AwaitOutput(object target)
    {
        if (Output(target).Settled)
            return false;
        awaitingOutput.Add(target);
        return true;
    }

    static IEnumerable<string> DetectionAdditionIds(JObject item) =>
        (((item["relationships"] as JObject)?["crossingCoverage"] as JObject)?["additions"] as JObject)
            ?.Properties()
            .Select(p => p.Name)
            .Where(name => !String.IsNullOrWhiteSpace(name))
        ?? Enumerable.Empty<string>();

    static IEnumerable<ClaimKey> ClaimKeys(JObject item) =>
        DetectionAdditionIds(item)
            .Select(ClaimKey.Detection)
            .Concat(MarkerIdClaims.Declarations(item).Select(ClaimKey.Marker));

    internal static IEnumerable<string> AdditionIds(JObject item) => ClaimKeys(item).Select(c => c.LegacyKey);

    static HashSet<ClaimKey> SharedClaimKeys(IEnumerable<JObject> items)
    {
        var seen = new HashSet<ClaimKey>();
        var shared = new HashSet<ClaimKey>();
        foreach (var item in items)
        foreach (var claim in ClaimKeys(item))
            if (!seen.Add(claim))
                shared.Add(claim);
        return shared;
    }

    static string SharedAddition(ClaimKey claim) =>
        claim.IsMarkerId
            ? ReplacementMarkerIds.Shared(claim.Id)
            : "Addition ID "
                + claim.Id
                + " is used by more than one modification. Use each addition ID only once in the scene patch file";

    internal IReadOnlyList<Modification> EffectiveFor(JObject modifications, object target, string owner = "") =>
        new EffectiveModifications(this, modifications, owner).On(target);

    internal ObjectState Desired(
        JObject modifications,
        object target,
        string owner = "",
        Placement? withoutTrack = null
    ) => Desired(EffectiveFor(modifications, target, owner), target, withoutTrack);

    internal ObjectState Desired(
        IReadOnlyList<Modification> effective,
        object target,
        Placement? withoutTrack = null
    ) => Evaluate(Combined(effective, target), withoutTrack);

    internal ObjectStanding StandingWith(JObject? modification, object target)
    {
        var own = modification == null ? Array.Empty<Modification>() : new[] { Parse(modification) };
        var state = Desired(own, target, own.FirstOrDefault()?.State.Following?.LastPlace);
        var active = state.Active != false;
        var location = state.Starter?.Track?.Location ?? (scene.IsCrossingPad(target) ? state.Marker?.Location : null);
        if (location != null)
        {
            var pose = TrackPose(FollowAnchor.At(location));
            return new ObjectStanding(
                new Placement(pose.Position, pose.Rotation),
                active,
                state.Link,
                PlaceOfPart.OnTrack,
                true
            );
        }
        var isPart = scene.FramePlacement(target) != null;
        var placeOfPart =
            state.Following != null ? PlaceOfPart.OnTrack
            : isPart && IsSeparatePart(state.Placement, target) ? PlaceOfPart.Separate
            : PlaceOfPart.InGroup;
        return new ObjectStanding(
            state.Placement == null ? null : scene.InMap(target, state.Placement),
            active,
            state.Link,
            placeOfPart,
            placeOfPart == PlaceOfPart.OnTrack || isPart
        );
    }

    internal bool IsSeparatePart(Placement? recorded, object target) =>
        (recorded?.SeparatePart ?? scene.Read(target).Placement?.SeparatePart) == true;

    ObjectState Combined(IReadOnlyList<Modification> effective, object target)
    {
        var state = Underlying(target);
        foreach (var item in effective)
            state = Overlay(state, RecordedState(target, item.State));
        return WithEditOnTop(target, state);
    }

    internal ObjectState WithEditOnTop(object target, ObjectState state) =>
        EditOf(target) is { Underlying: false } edit ? Overlay(state, StateOf(target, edit)) : state;

    internal (PatchSource? Supplier, Modification Modification)? Lacking(
        object target,
        ObjectState current,
        ObjectState desired,
        IReadOnlyList<Modification> edited
    )
    {
        bool Holds(ObjectState state, Modification modification) =>
            ObjectState.Same(state, Overlay(state, RecordedState(target, modification.State.At(null))));
        var underlying = Record(target).Underlying.Select(item => ((PatchSource?)item.Supplier, item.Modification));
        foreach (var item in underlying.Concat(edited.Select(own => ((PatchSource?)null, own))).Reverse())
            if (Holds(desired, item.Item2) && !Holds(current, item.Item2))
                return item;
        return null;
    }

    internal ObjectState RecordedState(object target, ObjectState state)
    {
        var marker = StoredBinding(target, state.Marker);
        return OnTrack(target, ReferenceEquals(marker, state.Marker) ? state : state.WithMarker(marker));
    }

    ObjectState OnTrack(object target, ObjectState state)
    {
        TrackLocation InGame(TrackLocation location) => scene.Reading(target, location).InGame;
        var marker = OnTrack(target, state.Marker);
        var starter =
            state.Starter is { Track: { } track } setting
            && OnTrack(target, track) is var placed
            && !ReferenceEquals(placed, track)
                ? new StarterSetting(setting.Setup, placed, setting.Wreck)
                : state.Starter;
        var coverage = state.Coverage?.At(InGame);
        return
            ReferenceEquals(marker, state.Marker)
            && ReferenceEquals(starter, state.Starter)
            && ReferenceEquals(coverage, state.Coverage)
            ? state
            : state.OnTrack(marker, starter, coverage);
    }

    internal ObjectState UnderlyingInGame(object target)
    {
        var state = Underlying(target);
        bool Holds(TrackLocation location) => !scene.Reading(target, location, TrackMargin.Game).OffTrack;
        MarkerBinding? Held(MarkerBinding? binding) =>
            binding?.Location is { } location && !Holds(location) ? null : binding;
        var starter = state.Starter;
        return state.OnTrack(
            Held(state.Marker),
            starter == null ? null : new StarterSetting(starter.Setup, Held(starter.Track), starter.Wreck),
            state.Coverage?.Where(Holds)
        );
    }

    MarkerBinding? OnTrack(object target, MarkerBinding? binding) =>
        binding?.Location is { } location
        && scene.Reading(target, location).InGame is var placed
        && !ReferenceEquals(placed, location)
            ? MarkerBinding.At(placed)
            : binding;

    internal MarkerBinding? StoredBinding(object target, MarkerBinding? binding)
    {
        var location = binding?.Location;
        if (location?.End != "b")
            return binding;
        var stored = scene.StoredBinding(target, location);
        return ReferenceEquals(stored, location) ? binding : MarkerBinding.At(stored);
    }

    static ObjectState Overlay(ObjectState under, ObjectState mod) =>
        new ObjectState(
            null,
            mod.Active ?? under.Active,
            mod.Marker ?? under.Marker,
            CrossingCoverage.Overlay(under.Coverage, mod.Coverage),
            StarterSetting.Overlay(under.Starter, mod.Starter),
            mod.CrossingBell ?? under.CrossingBell
        )
            .WithPlacementOf(mod.HasPlacement ? mod : under)
            .PlacedFrom(mod.HasPlacement ? PlaceOrigin.Mod : under.PlaceOrigin)
            .WithSegments(ConstructionSegments.Overlay(under.Segments, mod.Segments))
            .WithLink(mod.Link ?? under.Link)
            .WithMarkerId(mod.MarkerId ?? under.MarkerId)
            .WithPadLength(mod.PadLength ?? under.PadLength);

    internal ObjectState Evaluate(ObjectState state, Placement? withoutTrack = null)
    {
        if (state.Following is not { } following)
            return state;
        var lost = withoutTrack != null && following.LastPlace != null && FollowProblem(following) != null;
        return state.At(lost ? withoutTrack : Evaluate(following)).PlacedFrom(PlaceOrigin.Track);
    }

    internal void RecordPlaced(object target, ObjectState applied)
    {
        if (EditorTools == null || applied.PlaceOrigin == PlaceOrigin.Game)
            return;
        Record(target).Placed = true;
        KeepPlaceOnTrack(target, applied);
    }

    void KeepPlaceOnTrack(object target, ObjectState state)
    {
        if (state.PlaceOrigin == PlaceOrigin.Track)
            Record(target).LastFollowed = state.Placement;
    }

    internal Placement Evaluate(FollowingPlacement following) => following.Evaluate(TrackPose(following.Anchor));

    internal TrackPose TrackPose(FollowAnchor anchor) => TrackLocationRule.Pose(Tracks, anchor);

    internal void CheckModificationPlacement(object target, Modification modification)
    {
        var state = modification.State;
        if (
            (state.Following != null || state.Placement != null && modification.Source == null)
            && scene.IsCrossingPad(target)
        )
            throw Invalid(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
        if (
            modification.Source is { } copy
            && TryRecord(target, out var record)
            && record.Source is { } source
            && !TargetIdentity.SameObject(source, copy.Identity)
        )
            SourceOf(modification, copy);
    }

    internal string? RefusedBeforehand(
        JObject modifications,
        string key,
        string owner,
        IReadOnlyDictionary<string, string>? markerConflicts = null
    )
    {
        return InvalidReason(modifications, key, owner, Check, Check);

        void Check(string id, SortedDictionary<string, JObject> entries, HashSet<ClaimKey> shared, string file)
        {
            var parsed = ValidateDefinition(id, entries, shared, file);
            if (
                markerConflicts != null
                && MarkerIdClaims.Declarations(entries[id]).FirstOrDefault(markerConflicts.ContainsKey) is { } taken
            )
                throw Invalid(markerConflicts[taken], kind: RefusalKind.InvalidId);
            if (parsed.Source is { } copy)
            {
                if (StandingModObject(file, id) is { } standing)
                    CheckModificationPlacement(standing, parsed);
                else
                    SourceOf(parsed, copy);
            }
            else if (
                !ModObjects.Within(parsed.Identity.Path)
                || MatchOf(Matches(parsed.Identity)) != TargetMatch.Missing
            )
                CheckModificationPlacement(ResolveUnique(parsed.Identity), parsed);
        }
    }

    Modification ValidateDefinition(
        string id,
        SortedDictionary<string, JObject> entries,
        HashSet<ClaimKey> shared,
        string owner
    )
    {
        var parsed = Parse(entries[id], owner, id);
        if (UnderlyingMarkerIdRefusal(entries[id], owner) is { } taken)
            throw Invalid(taken, kind: RefusalKind.InvalidId);
        var addition = ClaimKeys(entries[id]).FirstOrDefault(shared.Contains);
        return addition.Id == null ? parsed : throw Invalid(SharedAddition(addition));
    }

    void ValidateEntry(string id, SortedDictionary<string, JObject> entries, HashSet<ClaimKey> shared, string owner)
    {
        var parsed = ValidateDefinition(id, entries, shared, owner);
        CheckModificationPlacement(ResolveUnique(parsed.Identity), parsed);
    }

    internal sealed class EffectiveModifications(PatchEngine engine, JObject modifications, string owner)
    {
        HashSet<ClaimKey>? shared;
        readonly Dictionary<string, Modification?> effective = new(StringComparer.Ordinal);
        readonly List<Modification> order = new();
        readonly Dictionary<Modification, object> targets = new();
        readonly HashSet<string> visiting = new();

        internal IReadOnlyList<Modification> On(object target) => On(target, Entries(modifications).Keys);

        internal ILookup<object, Modification> ByTarget()
        {
            foreach (var id in Entries(modifications).Keys)
                Read(id);
            return order.ToLookup(item => targets[item], ByIdentity.Instance);
        }

        internal IReadOnlyList<Modification> On(object target, IEnumerable<string> ids)
        {
            foreach (var id in ids)
                Read(id);
            return order.Where(item => ReferenceEquals(targets[item], target)).ToList();
        }

        bool IsShared(ClaimKey claim) =>
            (shared ??= SharedClaimKeys(modifications.PropertyValues().OfType<JObject>())).Contains(claim);

        Modification? Read(string id)
        {
            if (effective.TryGetValue(id, out var known))
                return known;
            Modification? result = null;
            if (modifications[id] is JObject item && visiting.Add(id))
            {
                try
                {
                    var parsed = Parse(item, owner, id);
                    if (
                        !ClaimKeys(item).Any(IsShared)
                        && engine.UnderlyingMarkerIdRefusal(item, owner) == null
                        && parsed.Dependencies.All(d => Read(d) != null)
                    )
                    {
                        var target = engine.ResolveUnique(parsed.Identity);
                        engine.CheckModificationPlacement(target, parsed);
                        targets[parsed] = target;
                        result = parsed;
                        order.Add(parsed);
                    }
                }
                catch (InvalidOperationException) { }
                visiting.Remove(id);
            }
            return effective[id] = result;
        }
    }

    internal string? NotAppliedReason(JObject modifications, string key, string owner) =>
        InvalidReason(modifications, key, owner, ValidateEntry);

    internal string? NotBuiltReason(JObject modifications, string key, string owner) =>
        InvalidReason(modifications, key, owner, (id, entries, shared, file) =>
            ValidateDefinition(id, entries, shared, file)
        );

    string? InvalidReason(
        JObject modifications,
        string key,
        string owner,
        Action<string, SortedDictionary<string, JObject>, HashSet<ClaimKey>, string> validate,
        Action<string, SortedDictionary<string, JObject>, HashSet<ClaimKey>, string>? validateDependency = null
    )
    {
        var entries = Entries(modifications);
        if (!entries.ContainsKey(key))
            return null;
        try
        {
            validate(key, entries, SharedClaimKeys(entries.Values), owner);
        }
        catch (InvalidOperationException e)
        {
            return ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "");
        }
        return DependencyProblem(
            key,
            entries,
            SharedClaimKeys(entries.Values),
            owner,
            new List<string>(),
            validateDependency ?? ValidateEntry
        );
    }

    internal string? IneffectiveReason(JObject modifications, string key, string owner)
    {
        var entries = Entries(modifications);
        return entries.ContainsKey(key)
            ? DependencyProblem(key, entries, SharedClaimKeys(entries.Values), owner, new List<string>(), ValidateEntry)
            : null;
    }

    static string? DependencyProblem(
        string id,
        SortedDictionary<string, JObject> entries,
        HashSet<ClaimKey> shared,
        string owner,
        List<string> chain,
        Action<string, SortedDictionary<string, JObject>, HashSet<ClaimKey>, string> validate
    )
    {
        chain.Add(id);
        try
        {
            string[] dependencies;
            try
            {
                dependencies = Dependencies(entries[id]);
            }
            catch (InvalidOperationException)
            {
                return "in modification " + id + ", dependsOn must list modification IDs";
            }
            foreach (var dependency in dependencies)
            {
                var loop = chain.IndexOf(dependency);
                if (loop >= 0)
                    return "its dependencies form the cycle "
                        + String.Join(" -> ", chain.Skip(loop).Concat(new[] { dependency }));
                if (!entries.ContainsKey(dependency))
                    return "dependency " + dependency + " is missing from the scene patch file";
                try
                {
                    validate(dependency, entries, shared, owner);
                }
                catch (InvalidOperationException e)
                {
                    return "dependency "
                        + dependency
                        + " didn't apply ("
                        + ScenePatchFile.WithoutFinalPeriod(PatcherLog.Reason(e) ?? "")
                        + ")";
                }
                if (DependencyProblem(dependency, entries, shared, owner, chain, validate) is string deeper)
                    return deeper;
            }
            return null;
        }
        finally
        {
            chain.RemoveAt(chain.Count - 1);
        }
    }

    static InvalidPatchDefinitionException Invalid(
        string message,
        RefusalCode code = RefusalCode.None,
        PatchDefinitionProblem problem = PatchDefinitionProblem.Invalid,
        RefusalKind kind = RefusalKind.Other
    ) => new(message, code, problem, kind: kind);

    internal static InvalidPatchDefinitionException Unsupported(string message) =>
        new(message, problem: PatchDefinitionProblem.UnsupportedContent);

    static InvalidPatchDefinitionException InvalidTarget() =>
        new("Invalid or unsupported target", problem: PatchDefinitionProblem.InvalidOrUnsupportedTarget);

    static bool IsNumber(JToken? token) => token?.Type is JTokenType.Integer or JTokenType.Float;

    static bool IsFinite(double v) => !Double.IsNaN(v) && !Double.IsInfinity(v);

    static string? RequiredText(JObject obj, string name) =>
        obj[name]?.Type == JTokenType.String && (string?)obj[name] is string text && !String.IsNullOrWhiteSpace(text)
            ? text
            : null;

    static bool RequiredString(JObject obj, string name) => RequiredText(obj, name) != null;

    internal static bool RequireBool(JToken token, string error) =>
        token.Type == JTokenType.Boolean ? (bool)token : throw Invalid(error);

    static void RequireSchema(JObject obj, IReadOnlyList<string> allowed, string unsupportedMessage)
    {
        if (!ScenePatchSchema.Only(obj, allowed))
            throw Unsupported(unsupportedMessage);
    }

    internal static double[] Numbers(JToken? token, int count, Func<InvalidPatchDefinitionException>? onError = null) =>
        token is JArray a && a.Count == count && a.All(IsNumber)
            ? a.Select(x => (double)x).ToArray()
            : throw onError?.Invoke() ?? Invalid("Invalid placement coordinates");

    internal static TargetIdentity ParseTarget(JObject? target)
    {
        if (
            target == null
            || !ScenePatchSchema.Only(target, ScenePatchSchema.Target)
            || RequiredText(target, "scene") is not string scene
            || RequiredText(target, "path") is not string path
            || RequiredText(target, "component") is not string component
        )
            throw InvalidTarget();
        var structure = target["structure"];
        var padMarker = target[TargetIdentity.PadMarkerMember];
        var markerId = target[TargetIdentity.MarkerIdMember];
        var mapPos = target[TargetIdentity.MapPositionMember];
        if (
            (structure != null && structure.Type != JTokenType.String)
            || (
                padMarker != null
                && (padMarker.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)padMarker))
            )
            || (
                markerId != null && (markerId.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)markerId))
            )
        )
            throw InvalidTarget();
        double[]? position = null;
        if (mapPos != null)
        {
            position = Numbers(mapPos, 2, InvalidTarget);
            if (!position.All(IsFinite))
                throw InvalidTarget();
        }
        if ((padMarker != null ? 1 : 0) + (markerId != null ? 1 : 0) + (position != null ? 1 : 0) > 1)
            throw InvalidTarget();
        return new TargetIdentity(scene, path, component, (string?)structure, (string?)padMarker)
        {
            MarkerId = (string?)markerId,
            MapPosition = position,
        };
    }

    static ModObjectSource ParseSource(JObject? source)
    {
        if (source?[ModObjects.BuildMember] == null)
            return new ModObjectSource(ParseTarget(source), null);
        var build = RequiredText(source, ModObjects.BuildMember) ?? throw Invalid(ModObjects.InvalidBuild);
        var target = (JObject)source.DeepClone();
        target.Remove(ModObjects.BuildMember);
        return new ModObjectSource(ParseTarget(target), build);
    }

    internal static Placement CheckPlacement(double[]? position, double[]? rotation)
    {
        if (position == null || rotation == null || position.Length != 3 || rotation.Length != 4)
            throw Invalid("Invalid placement coordinates");
        if (!position.Concat(rotation).All(IsFinite))
            throw Invalid("Placement coordinates must be finite numbers");
        if (rotation.All(x => x == 0))
            throw Invalid("Zero rotation quaternion");
        return new Placement(position, rotation);
    }

    static string[] Dependencies(JObject item) =>
        item["dependsOn"] is JArray dependencies
        && !dependencies.Any(x => x.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)x))
            ? dependencies
                .Select(x => (string?)x)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray()
            : throw Invalid("dependsOn must list modification IDs");

    internal static SortedDictionary<string, JObject> Entries(JObject modifications)
    {
        var entries = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var property in modifications.Properties())
            if (property.Value is JObject item)
                entries[property.Name] = item;
        return entries;
    }

    static void RequireSupportedEnvelope(string? id, JObject item)
    {
        if (item["id"] != null)
            throw new InvalidPatchDefinitionException(
                "Unsupported modification content: modification "
                    + id
                    + " has an id member. Remove it. The modification's key is its ID.",
                problem: PatchDefinitionProblem.UnsupportedEnvelope
            );
        if (!ScenePatchSchema.Only(item, ScenePatchSchema.Modification))
            throw new InvalidPatchDefinitionException(
                "Unsupported modification content",
                problem: PatchDefinitionProblem.UnsupportedEnvelope
            );
    }

    internal static Modification Parse(JObject item, string? owner = null, string? id = null) =>
        Parse(item, owner, id, envelopeChecked: false);

    static Modification Parse(JObject item, string? owner, string? id, bool envelopeChecked)
    {
        id ??= ScenePatchFile.KeyOrNull(item);
        if (!envelopeChecked)
            RequireSupportedEnvelope(id, item);
        var relationships = item["relationships"] as JObject;
        if (relationships?.Property("crossingEquipment") != null)
            throw Invalid("This modification uses relationships.crossingEquipment, which is no longer supported.");
        var dependencies = Dependencies(item);
        var namesModFeatures = ModFeature.Of(item).Count != 0;
        var identity = ParseTarget(item["target"] as JObject);
        TargetIdentity? source = null,
            destinationController = null;
        string? teleportName = null;
        ModObjectSource? copy = null;
        if (item[ModObjects.DestinationControllerMember] is JToken destination)
        {
            destinationController = ParseTarget(destination as JObject);
            if (
                item[ModObjects.SourceMember] == null
                || identity.Structure != ExistingEquipmentScene.MastStructure
                || destinationController.Structure != CrossingCoverageScene.Structure
                || destinationController.Component != CrossingCoverageScene.ComponentType
                || identity.Scene != destinationController.Scene
                || !ModObjects.SamePath(ModObjects.ParentOf(identity.Path), destinationController.Path)
            )
                throw Invalid(ModObjects.MastDestinationShape);
        }
        if (item[ModObjects.SourceMember] is JToken sourceToken)
        {
            copy = ParseSource(sourceToken as JObject);
            source = copy.Identity;
            if (
                identity.Keyed
                || identity.PadMarkerId != null
                || (destinationController == null && identity.Scene != source.Scene)
                || identity.Component != source.Component
                || identity.Structure != ModObjects.StructureOf(source.Structure)
                || !ModObjects.IsRootPath(identity.Path)
            )
                throw Invalid(ModObjects.TargetShape);
            if (identity.Structure == ExistingEquipmentScene.MastStructure && destinationController == null)
                throw Invalid(
                    ModObjects.MastDestinationRequired,
                    problem: PatchDefinitionProblem.MastDestinationRequired
                );
            if (owner != null && ModObjects.MarkOf(identity.Path) != ModObjects.Mark(owner, id ?? ""))
                throw Invalid(
                    ModObjects.OtherMarkedModId(identity.Path, id ?? "") is { } marked
                        ? ModObjects.ChangedModId(marked, owner)
                        : ModObjects.TargetShape,
                    problem: PatchDefinitionProblem.ModObjectOwnerMismatch
                );
            if (item["placement"] == null)
                throw Invalid(ModObjects.NeedsPlacement);
        }
        if (item[ModObjects.TeleportNameMember] != null)
        {
            if (source == null || !ModObjects.TakesTeleportName(identity.Structure))
                throw Invalid(ModObjects.TeleportNameOnlySpawnPoints);
            teleportName = RequiredText(item, ModObjects.TeleportNameMember)
                ?? throw Invalid(ModObjects.TeleportNameNotAString);
            if (ModObjects.TeleportNameProblem(teleportName) is string problem)
                throw Invalid(problem);
        }
        Placement? checkedPlacement = null;
        FollowingPlacement? following = null;
        OverriddenEdit? overriddenEdit = null;
        if (item["placement"] is JToken placementToken)
        {
            var placement = placementToken as JObject;
            var mode = placement?["mode"]?.Type == JTokenType.String ? (string?)placement["mode"] : null;
            if (source != null && identity.Structure == CrossingPadScene.Structure && mode == FollowingPlacementMode)
                throw Invalid(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
            if (
                placement != null
                && mode == "fixed"
                && ScenePatchSchema.Only(placement, ScenePatchSchema.FixedPlacement)
            )
            {
                checkedPlacement = CheckPlacement(Numbers(placement["position"], 3), Numbers(placement["rotation"], 4));
                if (placement[Placement.SeparatePartMember] is JToken separate)
                    checkedPlacement.SeparatePart = RequireBool(separate, "Separate part must be true or false");
            }
            else if (
                placement != null
                && mode == FollowingPlacementMode
                && ScenePatchSchema.Only(placement, ScenePatchSchema.FollowingPlacementMembers)
            )
                following = ParseFollowing(placement);
            else
                throw Unsupported("Unsupported placement");
            if (placement[OverriddenEdit.Member] is JToken overridden)
                overriddenEdit = OverriddenEdit.Parse(overridden);
        }
        bool? active = item["active"] is JToken activeToken
            ? RequireBool(activeToken, "active must be true or false")
            : null;
        MarkerBinding? marker = null;
        CrossingCoverage? coverage = null;
        ConstructionSegments? segments = null;
        MilestoneLink? link = null;
        string? crossingBell = null;
        if (item["relationships"] != null)
        {
            if (
                relationships == null
                || !ScenePatchSchema.Only(relationships, ScenePatchSchema.Relationships)
                || !relationships.HasValues
            )
                throw Unsupported("Unsupported relationships");
            if (relationships[CrossingBellChoice.Member] is JToken choice)
                crossingBell =
                    choice.Type == JTokenType.String
                    && (string?)choice is string bell
                    && !String.IsNullOrWhiteSpace(bell)
                        ? bell
                        : throw Invalid("Set the crossing bell sound to none, default, or a Bell definition ID.");
            if (relationships["trackMarker"] is JToken tm)
                marker = tm is JObject obj
                    ? ParseBinding(obj, "relationship", UnsupportedRelationship)
                    : throw Unsupported(
                        "Unsupported relationships: specify a location for trackMarker or explicitly detach it"
                    );
            if (relationships["crossingCoverage"] is JToken cc)
            {
                coverage = ParseCoverage(cc, owner ?? "");
                if (namesModFeatures)
                    coverage.AllowingNoDetection();
            }
            if (relationships["constructionSegments"] is JToken cs)
                segments = ParseSegments(cs);
            if (relationships[MilestoneLink.Member] is JToken ml)
                link = ParseLink(ml);
        }
        double? padLength = item[CrossingPadScene.LengthMember] is JToken len
            ? (
                IsNumber(len)
                    ? CrossingPadScene.CheckedLength((double)len)
                    : throw Invalid(CrossingPadScene.InvalidLength)
            )
            : null;
        var starter = item["starterPlacement"] is JToken st ? ParseStarter(st) : null;
        var markerId = item[ReplacementMarkerIds.Member] is JToken mi ? ParseMarkerId(mi) : null;
        var partMarkerIds = Array.Empty<string>();
        if (item[ModObjects.PartMarkerIdsMember] is JToken partIdsToken)
        {
            if (source == null)
                throw Invalid(ModObjects.PartMarkerIdsOnlyModObject);
            if (partIdsToken is not JArray list || list.Any(x => x.Type != JTokenType.String))
                throw Invalid(ModObjects.PartMarkerIdsShape);
            partMarkerIds = list.Select(ParseMarkerId).ToArray();
            if (
                partMarkerIds.Concat(new[] { markerId }).Where(x => x != null).Distinct(StringComparer.Ordinal).Count()
                != partMarkerIds.Length + (markerId == null ? 0 : 1)
            )
                throw Invalid(ModObjects.PartMarkerIdsShape);
        }
        TrackLocation[]? partTrackLocations = null;
        if (item[ModObjects.PartTrackLocationsMember] is JToken partLocationsToken)
        {
            if (
                source == null
                || !ModObjects.HasCrossingPads(identity.Structure)
                || partMarkerIds.Length == 0
                || partLocationsToken is not JArray locations
                || locations.Count != partMarkerIds.Length
                || locations.Any(token => token is not JObject)
            )
                throw Invalid(ModObjects.PartTrackLocationsShape);
            partTrackLocations = locations
                .Cast<JObject>()
                .Select(location =>
                    ParseLocation(
                        location,
                        "crossing pad track location",
                        "Unsupported crossing pad track location track content"
                    )
                )
                .ToArray();
        }
        if (
            checkedPlacement == null
            && following == null
            && active == null
            && marker == null
            && coverage == null
            && starter == null
            && segments == null
            && link == null
            && markerId == null
            && padLength == null
            && crossingBell == null
            && !namesModFeatures
        )
            throw Unsupported("Unsupported placement");
        var state = new ObjectState(checkedPlacement, active, marker, coverage, starter, crossingBell)
            .WithSegments(segments)
            .WithLink(link)
            .WithMarkerId(markerId)
            .WithPadLength(padLength);
        return new Modification(id ?? "", identity, following == null ? state : state.FollowingAt(following))
        {
            Dependencies = dependencies,
            Source = copy,
            DestinationController = destinationController,
            TeleportName = teleportName,
            PartMarkerIds = partMarkerIds,
            PartTrackLocations = partTrackLocations,
            OverriddenEdit = overriddenEdit,
        };
    }

    static string ParseMarkerId(JToken token)
    {
        if (token.Type != JTokenType.String || (string?)token is not string id)
            throw Invalid(ReplacementMarkerIds.NotAString);
        return ReplacementMarkerIds.Problem(id) is string problem
            ? throw Invalid(problem, kind: RefusalKind.InvalidId)
            : id;
    }

    static FollowingPlacement ParseFollowing(JObject placement)
    {
        if (placement["anchor"] is not JObject anchor)
            throw Invalid("Following placement requires an anchor object with a type that specifies what to follow");
        var type = RequiredText(anchor, "type")
            ?? throw Invalid("Set the type of what the object follows, for example \"" + TrackAnchorType + "\"");
        if (type != TrackAnchorType)
            throw Unsupported(
                "Unsupported following placement: this patcher version can't follow type \"" + type + "\""
            );
        var parsed =
            anchor["node"] != null
                ? (
                    ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackNodeAnchor)
                    && RequiredText(anchor, "node") is string node
                        ? FollowAnchor.Endpoint(node)
                        : throw Invalid(
                            "Invalid following placement: node must name a track node. Only node and type are allowed here"
                        )
                )
                : (
                    ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackLocationAnchor)
                        ? FollowAnchor.At(LocationFields(anchor, Following))
                        : throw Invalid(
                            "Invalid following placement: a track location holds only type, segment, end, and distance"
                        )
                );
        var offset = Numbers(placement["offset"], 3);
        var rotation = Numbers(placement["rotation"], 4);
        CheckPlacement(offset, rotation);
        Placement? lastPlace = null;
        if (placement[FollowingPlacement.LastPlaceMember] is JToken token)
            lastPlace =
                token is JObject place && ScenePatchSchema.Only(place, ScenePatchSchema.LastPlace)
                    ? CheckPlacement(Numbers(place["position"], 3), Numbers(place["rotation"], 4))
                    : throw Unsupported("Unsupported placement");
        return new FollowingPlacement(parsed, offset, rotation, lastPlace);
    }

    static MarkerBinding ParseBinding(JObject obj, string context, string unsupportedMessage) =>
        ParseDetach(obj, context)
            ? MarkerBinding.Detached
            : MarkerBinding.At(ParseLocation(obj, context, unsupportedMessage));

    static TrackLocation ParseLocation(JObject marker, string context, string unsupportedMessage)
    {
        RequireSchema(marker, ScenePatchSchema.Location, unsupportedMessage);
        return LocationFields(marker, context);
    }

    static TrackLocation LocationFields(JObject marker, string context)
    {
        var segment = RequiredText(marker, "segment")
            ?? throw Invalid("Invalid " + context + ": segment must name a track segment");
        if (
            marker["end"]?.Type != JTokenType.String
            || (string?)marker["end"] is not { } end
            || (end != "a" && end != "b")
        )
            throw Invalid("Invalid " + context + ": end must be \"a\" or \"b\"");
        if (marker["distance"] is not JToken distanceToken || !IsNumber(distanceToken))
            throw Invalid("Invalid " + context + ": distance must be a number");
        var distance = (double)distanceToken;
        return IsFinite(distance) && TrackLocationRule.ReachesStart(distance)
            ? new TrackLocation(segment, end, distance)
            : throw Invalid("Invalid " + context + ": distance must be a nonnegative finite number");
    }

    static bool ParseDetach(JObject obj, string context) =>
        obj["detach"] is JToken detach
        && (
            ScenePatchSchema.Only(obj, ScenePatchSchema.Detach) && detach.Type == JTokenType.Boolean && (bool)detach
                ? true
                : throw Invalid("Invalid " + context + ": detach must be true and must be the only field")
        );

    static ConstructionSegments ParseSegments(JToken token)
    {
        if (token is not JObject value)
            throw Invalid(
                InvalidRelationship + "set constructionSegments to an object with a segments list of track segment IDs."
            );
        if (ParseDetach(value, "relationship"))
            return ConstructionSegments.Detached;
        RequireSchema(value, ScenePatchSchema.ConstructionSegmentsList, UnsupportedRelationship);
        if (value["segments"] is not JArray ids || ids.Count == 0)
            throw Invalid(InvalidRelationship + "segments must list at least one track segment ID.");
        if (ids.Any(id => id.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)id)))
            throw Invalid(InvalidRelationship + "give each construction segment as a track segment ID.");
        var segments = ids.Select(id => (string?)id).OfType<string>().ToArray();
        var duplicate = segments.GroupBy(id => id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
            throw Invalid(InvalidRelationship + "construction segment " + duplicate.Key + " is listed more than once.");
        return ConstructionSegments.Of(segments);
    }

    internal static IReadOnlyList<SectionEntry> ParseEntries(JObject root) =>
        EntrySection
            .All.SelectMany(section =>
                root[section.Name] switch
                {
                    null => Array.Empty<SectionEntry>(),
                    JObject entries => entries.Properties().Select(entry => ParseEntry(section, entry)),
                    var other => new[] { new SectionEntry(section, section.Name, other, error: section.Unreadable) },
                }
            )
            .ToArray();

    static SectionEntry ParseEntry(EntrySection section, JProperty entry)
    {
        try
        {
            if (entry.Value is not JObject { Count: > 0 } value)
                throw Invalid("Set it to a JSON object with " + String.Join(" or ", section.Members) + ".");
            RequireSchema(value, section.Members, "Unsupported content");
            return new SectionEntry(
                section,
                entry.Name,
                entry,
                ParseLinks(entry.Name, value),
                ParseMark(section, value[section.Mark])
            );
        }
        catch (InvalidOperationException e)
        {
            return new SectionEntry(
                section,
                entry.Name,
                entry,
                error: "The entry for " + section.Subject + " " + entry.Name + " has no effect. " + e.Message
            );
        }
    }

    static ObjectVariants ParseLinks(string native, JObject entry)
    {
        var values = new List<JObject>();
        if (entry[MilestoneLink.Member] is { } link)
            values.Add(new JObject { [MilestoneLink.Member] = PreservingJson.Copy(link) });
        if (entry[LinkVariants.Member] is { } named)
        {
            if (named is not JArray { Count: > 0 } list || list.Any(item => item is not JObject))
                throw Invalid("Set variants to a nonempty list of JSON objects, each with modFeatures.");
            values.AddRange(list.Cast<JObject>());
            foreach (JObject item in list)
            {
                RequireSchema(item, ScenePatchSchema.LinkVariant, "Unsupported content");
                if (ModFeature.Of(item).Count == 0)
                    throw Invalid("Each variant needs modFeatures. Put the base mod's link in milestoneLink.");
            }
            var features = values.SelectMany(ModFeature.Of).ToArray();
            if (features.Distinct().Count() != features.Length)
                throw Invalid("List each mod feature in only one variant.");
        }
        foreach (var value in values)
            LinkIn(value);
        return ObjectVariants.Of(native, values);
    }

    internal static MilestoneLink? LinkIn(JObject? value) =>
        value?[MilestoneLink.Member] is { } link ? ParseLink(link) : null;

    static IReadOnlyList<ModFeature>? ParseMark(EntrySection section, JToken? mark)
    {
        if (mark is null)
            return null;
        if (mark is JValue { Value: true })
            return Array.Empty<ModFeature>();
        if (mark is not JObject { Count: > 0 } value)
            throw Invalid(
                "Set " + section.Mark + " to true or to a JSON object with " + ModFeature.Member + ", or omit it."
            );
        RequireSchema(value, ScenePatchSchema.Mark, "Unsupported content");
        return ModFeature.Of(value);
    }

    static MilestoneLink ParseLink(JToken token)
    {
        if (token is not JObject value)
            throw Invalid(InvalidRelationship + "milestoneLink must be an object with appears, disappears, or both.");
        RequireSchema(value, ScenePatchSchema.MilestoneLink, UnsupportedRelationship);
        MilestoneMoment? Moment(string name) => value[name] is { } moment ? ParseMoment(moment, name) : null;
        return new MilestoneLink(
            Moment("appears"),
            Moment("disappears"),
            value["replaces"] == null ? null : LinkText(value, "replaces")
        );
    }

    static MilestoneMoment ParseMoment(JToken token, string name)
    {
        if (token is not JObject value)
            throw Invalid(InvalidRelationship + name + " must be an object with a milestone and a moment.");
        var moment = LinkText(value, "moment");
        RequireSchema(
            value,
            moment == "buildPhase" ? ScenePatchSchema.PhaseMoment : ScenePatchSchema.MilestoneMoment,
            UnsupportedRelationship
        );
        var milestone = LinkText(value, "milestone");
        return moment switch
        {
            "started" => MilestoneMoment.Started(milestone),
            "buildPhase" => MilestoneMoment.BuildPhase(milestone, LinkText(value, "segment"), LinkText(value, "phase")),
            "completed" => MilestoneMoment.Completed(milestone),
            _ => throw Unsupported(UnsupportedRelationship + ": this patcher version has no moment \"" + moment + "\""),
        };
    }

    static string LinkText(JObject value, string name) =>
        RequiredText(value, name)
        ?? throw Invalid(InvalidRelationship + name + " in milestoneLink must be a nonblank string.");

    static StarterSetting ParseStarter(JToken token)
    {
        if (token is not JObject starter)
            throw Invalid(
                "Invalid starter placement: include setup in starterPlacement along with track, wreck, or both"
            );
        RequireSchema(starter, ScenePatchSchema.Starter, "Unsupported starter placement content");
        var setup = RequiredText(starter, "setup")
            ?? throw Invalid("Invalid starter placement: set setup to the start setup that places cars at this marker");
        bool? wreck = starter.Property("wreck") is { } wreckMember
            ? RequireBool(wreckMember.Value, "Invalid starter placement: wreck must be true or false")
            : null;
        if (starter.Property("track") == null)
            return wreck == null ? throw Invalid(StarterPlacements.NothingSet) : new StarterSetting(setup, null, wreck);
        if (starter["track"] is not JObject track)
            throw Invalid("Invalid starter placement: track must be a track location with segment, end, and distance");
        return new StarterSetting(
            setup,
            ParseBinding(track, "starter placement", "Unsupported starter placement track content"),
            wreck
        );
    }

    static CrossingCoverage ParseCoverage(JToken token, string owner)
    {
        if (token is not JObject coverage || !coverage.HasValues)
            throw Invalid(
                InvalidRelationship + "crossingCoverage must be an object that contains circuits, additions or both"
            );
        RequireSchema(coverage, ScenePatchSchema.Coverage, UnsupportedRelationship);
        var parsed = new List<KeyValuePair<CircuitKey, CircuitCoverage>>();
        foreach (var name in ScenePatchSchema.Coverage)
        {
            if (coverage[name] == null)
                continue;
            var addition = name == "additions";
            if (coverage[name] is not JObject entries || !entries.HasValues)
                throw Invalid(
                    InvalidRelationship
                        + name
                        + " must be an object with at least one entry, keyed by "
                        + (addition ? "addition ID" : "the island span ID of the circuit")
                );
            foreach (var property in entries.Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (String.IsNullOrWhiteSpace(property.Name))
                    throw Invalid(
                        InvalidRelationship
                            + "a key of "
                            + name
                            + " is empty. "
                            + (
                                addition
                                    ? "Use the addition ID as the key"
                                    : "Use the island span ID as the circuit key"
                            )
                    );
                var label = (addition ? "addition " : "circuit ") + property.Name;
                if (property.Value is not JObject circuit)
                    throw Invalid(InvalidRelationship + label + " must be an object");
                var key = addition ? CircuitKey.Addition(owner, property.Name) : CircuitKey.Native(property.Name);
                if (!addition && CircuitKey.ReadsAsAddition(property.Name))
                    throw Invalid(InvalidRelationship + property.Name + " is not the ID of an island span");
                if (circuit["detach"] != null)
                {
                    if (addition)
                        throw Invalid(InvalidRelationship + "to delete an addition, remove its entry.");
                    ParseDetach(circuit, "relationship");
                    parsed.Add(new KeyValuePair<CircuitKey, CircuitCoverage>(key, CircuitCoverage.Detached));
                    continue;
                }
                RequireSchema(circuit, ScenePatchSchema.CoverageCircuit, UnsupportedRelationship);
                var ranges = new SpanRange[3];
                for (var i = 0; i < 3; i++)
                {
                    if (circuit[CircuitCoverage.Roles[i]] is not JObject range)
                        throw Invalid(
                            InvalidRelationship
                                + label
                                + " needs approachA, island, and approachB"
                                + (addition ? "" : " unless you explicitly detach the circuit")
                        );
                    RequireSchema(range, ScenePatchSchema.Span, UnsupportedRelationship);
                    ranges[i] = new SpanRange(RangeEnd(range["from"]), RangeEnd(range["to"]));
                }
                parsed.Add(
                    new KeyValuePair<CircuitKey, CircuitCoverage>(
                        key,
                        addition
                            ? CircuitCoverage.Added(ranges[0], ranges[1], ranges[2])
                            : CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2])
                    )
                );
            }
        }
        return new CrossingCoverage(parsed);
    }

    static TrackLocation RangeEnd(JToken? token) =>
        token is JObject location
            ? ParseLocation(location, "relationship", UnsupportedRelationship)
            : throw Invalid(InvalidRelationship + "include segment, end, and distance for the track location");
}
