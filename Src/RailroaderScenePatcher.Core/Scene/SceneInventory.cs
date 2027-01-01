// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

public interface IInspectionScene
{
    IEnumerable<string> MapIds { get; }
    IEnumerable<SceneObservation> Discover();
    IEnumerable<SceneObservation?> DiscoverInSteps();
    SceneObservation? Observe(object handle, TargetIdentity identity);
    IEnumerable<SceneObservation?>? ObserveRelated(object handle, TargetIdentity identity);
    bool Present(object handle);
    IEnumerable<UnlistedRule?> CheckedObjects();
    object? HolderOf(object handle);
    IReadOnlyList<FamilyId>? FamiliesBelow(object handle);
}

public static class MapOrigin
{
    public static double ConvertCoordinate(double coordinate, double offset, bool toScene) =>
        toScene ? coordinate + offset : coordinate - offset;

    public static double[] Position(
        IReadOnlyList<double> scenePosition,
        IReadOnlyList<double> originOffset,
        bool movesWithOrigin
    )
    {
        if (scenePosition == null)
            throw new ArgumentNullException(nameof(scenePosition));
        if (!movesWithOrigin)
            return scenePosition.ToArray();
        if (originOffset == null || originOffset.Count != scenePosition.Count)
            throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
        return scenePosition
            .Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: false))
            .ToArray();
    }

    public static double[] ScenePosition(
        IReadOnlyList<double> mapPosition,
        IReadOnlyList<double> originOffset,
        bool movesWithOrigin
    )
    {
        if (mapPosition == null)
            throw new ArgumentNullException(nameof(mapPosition));
        if (!movesWithOrigin)
            return mapPosition.ToArray();
        if (originOffset == null || originOffset.Count != mapPosition.Count)
            throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
        return mapPosition
            .Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: true))
            .ToArray();
    }
}

public static class FocusTarget
{
    public static double[]? Point(
        FamilyId family,
        IReadOnlyList<double>? mapPosition,
        IReadOnlyList<double[]>? trackPositions,
        out string? refusal
    )
    {
        refusal = null;
        if (family != FamilyId.StarterPlacement)
            return mapPosition?.ToArray();
        var found = (trackPositions ?? Array.Empty<double[]>())
            .Where(p => p != null && p.Length == 3 && p.All(v => !Double.IsNaN(v) && !Double.IsInfinity(v)))
            .ToArray();
        if (found.Length == 0)
        {
            refusal = StarterPlacements.NoTrackPoint;
            return null;
        }
        return Enumerable.Range(0, 3).Select(axis => found.Sum(p => p[axis]) / found.Length).ToArray();
    }
}

public static class ActivityApartFromCulling
{
    public static bool InHierarchy(IEnumerable<(bool Enabled, bool Culled)> chain)
    {
        if (chain == null)
            throw new ArgumentNullException(nameof(chain));
        return chain.All(link => link.Culled || link.Enabled);
    }

    public static bool Enabled(bool activeSelf, bool listedByCuller, bool cullerShows) =>
        activeSelf || (listedByCuller && !cullerShows);
}

public static class DiscoveryWalk
{
    public static IEnumerable<SceneObservation?> Steps<T>(
        Func<IEnumerable<T>> find,
        Func<T, bool> loaded,
        Func<T, bool> read,
        Action afterReads,
        Func<T, FamilyId> family,
        Action beforeObservations,
        Func<T, FamilyId, SceneObservation?> observe
    )
    {
        var found = find();
        yield return null;
        var all = new List<T>();
        foreach (var component in found)
        {
            if (loaded(component))
                all.Add(component);
            yield return null;
        }
        foreach (var owner in all)
        {
            if (loaded(owner) && !read(owner))
                break;
            yield return null;
        }
        afterReads();
        var candidates = new List<KeyValuePair<T, FamilyId>>();
        foreach (var component in all)
        {
            if (loaded(component))
            {
                var id = family(component);
                if (id != FamilyId.None)
                    candidates.Add(new KeyValuePair<T, FamilyId>(component, id));
            }
            yield return null;
        }
        beforeObservations();
        yield return null;
        foreach (var candidate in candidates)
            if (loaded(candidate.Key))
                yield return observe(candidate.Key, candidate.Value);
    }
}

[Flags]
public enum MastParts
{
    None = 0,
    Lights = 1,
    Gate = 2,
}

public sealed class SceneObservationDetails
{
    public IEnumerable<ObservedBinding>? MarkerBindings { get; set; }
    public string? MarkerNote { get; set; }
    public IEnumerable<SetupReader>? SetupReaders { get; set; }
    public IEnumerable<string>? RuntimeState { get; set; }
    public bool? Enabled { get; set; }
    public IEnumerable<string>? Notes { get; set; }
    public string? InspectionOnly { get; set; }
    internal ReasonLabel InspectionOnlyLabel { get; set; }
    public IEnumerable<DetectionFault>? DetectionFaults { get; set; }
    public IEnumerable<InspectionFact>? Facts { get; set; }
    public bool BatchedLake { get; set; }
    public string? DisplayName { get; set; }
    public string? GroupPath { get; set; }
    public SceneCategory? Category { get; set; }
    public SceneKind? Kind { get; set; }
    public string? HolderPath { get; set; }
    public string? Storage { get; set; }
    public BridgeKind Bridge { get; set; }
    public IEnumerable<string>? Information { get; set; }
    public IEnumerable<double>? GamePosition { get; set; }
    public TrackLocation? MarkerLocation { get; set; }
    public bool MarkerOffTrack { get; set; }
    public string? MarkerType { get; set; }
    public ReferenceStatus MarkerLocationStatus { get; set; } = ReferenceStatus.Unverified;
    public IEnumerable<ObservedReference>? ConnectionReferences { get; set; }
    public IEnumerable<ObservedReference>? DependencyReferences { get; set; }
    public bool DuplicateMarkerId { get; set; }
    public string? MarkerId { get; set; }
    internal InteractiveBindings? Interactive { get; set; }
    internal IndustryStorage? IndustryStorage { get; set; }
    internal GroundMaskHolders? GroundMask { get; set; }
    public IEnumerable<HierarchyReference>? HierarchyDependencies { get; set; }
    public IEnumerable<HierarchyReference>? RuntimeReferences { get; set; }
    public IEnumerable<ObservedReference>? CoverageReferences { get; set; }
    public string? MarkerIdNote { get; set; }
    public ReferenceStatus MarkerIdStatus { get; set; } = ReferenceStatus.Observed;
    public IEnumerable<InspectionProblem>? ProblemDetails { get; set; }
    public double? MarkerSegmentLength { get; set; }
    public double? PadLength { get; set; }
    public string? OriginalPadMarkerId { get; set; }
    public bool HoldsTrackMarkers { get; set; }
    public bool PatcherOwnedSpan { get; set; }
    public bool Crossbuck { get; set; }
    public bool FollowsTrackGroup { get; set; }
    public MastParts MastParts { get; set; }
    public bool SeparatePart { get; set; }
    public string? SeparateFrom { get; set; }
    public Refusal? Refusal { get; set; }
}

public sealed class SceneObservation
{
    public object Handle { get; }
    public TargetIdentity Identity { get; }
    public string DisplayName { get; }
    public string Family { get; }
    public FamilyId FamilyId { get; }
    public bool Active { get; }
    public IReadOnlyList<double> Position { get; }
    public IReadOnlyList<double> Rotation { get; }
    public IReadOnlyList<string> Bindings { get; }
    public IReadOnlyList<ObservedBinding> MarkerBindings { get; }
    public string? MarkerNote { get; }
    public IReadOnlyList<SetupReader> SetupReaders { get; }
    public IReadOnlyList<ObservedBinding> OtherBindings { get; }
    internal InteractiveBindings Interactive { get; }
    internal IndustryStorage IndustryStorage { get; }
    internal GroundMaskHolders? GroundMask { get; }
    public TrackLocation? MarkerLocation { get; }
    public bool MarkerOffTrack { get; }
    public double? PadLength { get; }
    public string? MarkerType { get; }
    public ReferenceStatus MarkerLocationStatus { get; }
    public double? MarkerSegmentLength { get; }
    public IReadOnlyList<ObservedReference> ConnectionReferences { get; }
    public IReadOnlyList<ObservedReference> DependencyReferences { get; }
    public IReadOnlyList<HierarchyReference> HierarchyDependencies { get; }
    public IReadOnlyList<HierarchyReference> RuntimeReferences { get; }
    readonly IReadOnlyList<ObservedReference> coverageReferences;

    public ReferenceStatus CoverageStatus(ReferenceKind kind, string id, bool stale) =>
        stale
            ? ReferenceStatus.Unverified
            : coverageReferences.FirstOrDefault(reference => reference.Kind == kind && reference.Id == id)?.Status
                ?? ReferenceStatus.Unverified;

    public string? MarkerIdNote { get; }
    public bool DuplicateMarkerId { get; }
    public ReferenceStatus MarkerIdStatus { get; }
    public string? OriginalPadMarkerId { get; }
    public IEnumerable<string> MissingConstructionSegments =>
        ConnectionReferences
            .Where(reference =>
                reference.IsBinding
                && reference.Kind == ReferenceKind.Segment
                && reference.Status == ReferenceStatus.Missing
            )
            .Select(reference => reference.Id)
            .OfType<string>();
    internal IEnumerable<ObservedReference> DifferingRegistrations =>
        DuplicateMarkerId
            ? Enumerable.Empty<ObservedReference>()
            : ConnectionReferences.Where(reference =>
                reference.Role == ReferenceRole.RegisteredLocation
                && reference.Location is { } registered
                && !TrackLocation.Same(
                    registered.Segment is { } segment
                        ? new TrackLocation(segment, registered.End, registered.Distance)
                        : null,
                    MarkerLocation
                )
            );
    public IEnumerable<string> BoundSegmentIds =>
        new[] { MarkerLocation?.Segment }
            .Concat(
                ConnectionReferences
                    .Where(reference => reference.IsBinding)
                    .Select(reference => reference.Location?.Segment ?? reference.Id)
            )
            .Where(id => !String.IsNullOrWhiteSpace(id))
            .OfType<string>();
    public IReadOnlyList<string> Dependencies { get; }
    public IReadOnlyList<string> Problems { get; }
    public IReadOnlyList<InspectionProblem> ProblemDetails { get; }
    public string? Operations { get; }
    public Refusal? Refusal { get; }
    public IReadOnlyList<string> RuntimeState { get; }
    public bool Enabled { get; }
    public IReadOnlyList<string> Notes { get; }
    public IReadOnlyList<string> Information { get; }
    public string? InspectionOnly { get; }
    internal ReasonLabel InspectionOnlyLabel { get; }
    internal string? LabeledInspectionOnly =>
        InspectionOnly == null ? null : EditReasons.Labeled(InspectionOnlyLabel, InspectionOnly);
    public IReadOnlyList<DetectionFault> DetectionFaults { get; }
    public IReadOnlyList<InspectionFact> Facts { get; }
    public bool BatchedLake { get; }
    public string? GroupPath { get; }
    public bool SeparatePart { get; }
    public string? SeparateFrom { get; }
    public string? HomeGroup => GroupPath ?? SeparateFrom;
    public SceneCategory? Category { get; }
    public string? CategoryName => Category is { } category ? SceneObjectCategories.Name(category) : null;
    public SceneKind? Kind { get; }
    public BridgeKind Bridge { get; }
    public bool HoldsTrackMarkers { get; }
    public string? HolderPath { get; }
    public bool PatcherOwnedSpan { get; }
    public bool Crossbuck { get; }
    public bool FollowsTrackGroup { get; }
    public MastParts MastParts { get; }
    public string? Storage { get; }
    public IReadOnlyList<double>? GamePosition { get; }

    public static ObservedBinding MarkerIdBinding(string? id, string? type) =>
        ObservedBinding.Of("Marker", ("ID", id ?? ""), ("type", type ?? ""));

    public string? MarkerId { get; }
    public string? CrossingPadMarkerId => Identity.PadMarkerId ?? OriginalPadMarkerId ?? MarkerId;

    public SceneObservation(
        object handle,
        TargetIdentity identity,
        FamilyId family,
        bool active,
        IEnumerable<double> position,
        IEnumerable<double> rotation,
        IEnumerable<ObservedBinding> bindings,
        IEnumerable<string> dependencies,
        IEnumerable<string> problems,
        string? operations,
        SceneObservationDetails? details = null
    )
    {
        var d = details ?? new SceneObservationDetails();
        MarkerLocation = d.MarkerLocation;
        MarkerOffTrack = d.MarkerOffTrack;
        PadLength = d.PadLength;
        OriginalPadMarkerId = d.OriginalPadMarkerId;
        MarkerType = d.MarkerType;
        MarkerLocationStatus = d.MarkerLocationStatus;
        MarkerSegmentLength = d.MarkerSegmentLength;
        ConnectionReferences = Array.AsReadOnly(
            (d.ConnectionReferences ?? Enumerable.Empty<ObservedReference>()).ToArray()
        );
        DependencyReferences = Array.AsReadOnly(
            (d.DependencyReferences ?? Enumerable.Empty<ObservedReference>()).ToArray()
        );
        HierarchyDependencies = Array.AsReadOnly(
            (d.HierarchyDependencies ?? Enumerable.Empty<HierarchyReference>()).ToArray()
        );
        RuntimeReferences = Array.AsReadOnly((d.RuntimeReferences ?? Enumerable.Empty<HierarchyReference>()).ToArray());
        coverageReferences = Array.AsReadOnly(
            (d.CoverageReferences ?? Enumerable.Empty<ObservedReference>()).ToArray()
        );
        MarkerIdNote = d.MarkerIdNote;
        DuplicateMarkerId = d.DuplicateMarkerId;
        MarkerIdStatus = d.DuplicateMarkerId ? ReferenceStatus.Ambiguous : d.MarkerIdStatus;
        MarkerId = d.MarkerId is { Length: > 0 } id ? id : null;
        GamePosition = d.GamePosition == null ? null : Array.AsReadOnly(d.GamePosition.ToArray());
        Enabled = d.Enabled ?? active;
        HolderPath = d.HolderPath;
        Storage = d.Storage;
        GroupPath = d.GroupPath;
        Category = d.Category;
        Kind = d.Kind;
        Bridge = d.Bridge;
        HoldsTrackMarkers = d.HoldsTrackMarkers;
        PatcherOwnedSpan = d.PatcherOwnedSpan;
        MastParts = d.MastParts;
        Crossbuck = d.Crossbuck;
        FollowsTrackGroup = d.FollowsTrackGroup;
        SeparatePart = d.SeparatePart;
        SeparateFrom = d.SeparatePart ? d.SeparateFrom : null;
        Information = Array.AsReadOnly((d.Information ?? Array.Empty<string>()).ToArray());
        InspectionOnly = d.InspectionOnly;
        InspectionOnlyLabel = d.InspectionOnlyLabel;
        DetectionFaults = Array.AsReadOnly((d.DetectionFaults ?? Array.Empty<DetectionFault>()).ToArray());
        Facts = Array.AsReadOnly((d.Facts ?? Array.Empty<InspectionFact>()).ToArray());
        BatchedLake = d.BatchedLake;
        var noted = (d.Notes ?? Array.Empty<string>()).ToArray();
        var findings = problems
            .Select(text => new InspectionProblem(text))
            .Concat(
                (d.ProblemDetails ?? Enumerable.Empty<InspectionProblem>()).Where(problem =>
                    Enabled || problem.ReadsWhenDisabled
                )
            )
            .ToArray();
        if (d.InspectionOnly != null)
        {
            noted = noted.Concat(findings.Select(problem => problem.Text)).ToArray();
            findings = Array.Empty<InspectionProblem>();
        }
        Notes = Array.AsReadOnly(noted);
        Handle = handle ?? throw new ArgumentNullException(nameof(handle));
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        Family = family.ToFamilyName() ?? "";
        FamilyId = family;
        Active = active;
        DisplayName = d.DisplayName ?? identity.Path.Substring(identity.Path.LastIndexOf('/') + 1);
        Position = Array.AsReadOnly(position.ToArray());
        Rotation = Array.AsReadOnly(rotation.ToArray());
        MarkerNote = d.MarkerNote;
        var marker = d.MarkerBindings ?? Array.Empty<ObservedBinding>();
        MarkerBindings = Array.AsReadOnly(
            (
                MarkerNote == null
                    ? marker
                    : marker.Append(ObservedBinding.Sentence(MarkerNote, ObservedBinding.MarkerNoteCaption))
            ).ToArray()
        );
        SetupReaders = Array.AsReadOnly((d.SetupReaders ?? Array.Empty<SetupReader>()).ToArray());
        OtherBindings = Array.AsReadOnly(bindings.ToArray());
        Bindings = Array.AsReadOnly(
            MarkerBindings
                .Select(binding => binding.Line)
                .Concat(SetupReaders.Select(reader => reader.Line))
                .Concat(OtherBindings.Select(binding => binding.Line))
                .ToArray()
        );
        Interactive = d.Interactive ?? InteractiveBindings.None;
        IndustryStorage = d.IndustryStorage ?? IndustryStorage.None;
        GroundMask = d.GroundMask;
        Dependencies = Array.AsReadOnly(dependencies.ToArray());
        ProblemDetails = Array.AsReadOnly(findings);
        Problems = Array.AsReadOnly(findings.Select(problem => problem.Text).ToArray());
        Operations = operations;
        Refusal = d.Refusal;
        RuntimeState = Array.AsReadOnly((d.RuntimeState ?? Array.Empty<string>()).ToArray());
    }

    public const double PositionTolerance = 0.02;

    bool SamePosition(IReadOnlyList<double> position)
    {
        if (Position.Count != position.Count)
            return false;
        for (var i = 0; i < Position.Count; i++)
            if (Math.Abs(Position[i] - position[i]) > PositionTolerance)
                return false;
        return true;
    }

    internal bool StandsAt(IReadOnlyList<double> position, IReadOnlyList<double> rotation) =>
        SamePosition(position) && SameDoubles(Rotation, rotation);

    public string Difference(SceneObservation other)
    {
        if (other == null)
            return "missing";
        if (Active != other.Active)
            return "activity";
        if (!SamePosition(other.Position))
            return "position";
        if (!Rotation.SequenceEqual(other.Rotation))
            return "rotation";
        if (FamilyId != other.FamilyId)
            return "family";
        if (SeparatePart != other.SeparatePart || GroupPath != other.GroupPath)
            return "group membership";
        if (PadLength != other.PadLength)
            return "pad length";
        if (Operations != other.Operations)
            return "supported edits";
        if (LabeledInspectionOnly != other.LabeledInspectionOnly)
            return "inspection only";
        if (MarkerLocation?.ToString() != other.MarkerLocation?.ToString())
            return "binding: " + ReferenceReadout.Location(MarkerLocation, MarkerLocationStatus);
        if (MarkerId != other.MarkerId)
            return "marker ID: "
                + ReferenceReadout.Id(ReferenceKind.Marker, MarkerId, MarkerIdStatus, captionNamesKind: true);
        if (MarkerSegmentLength != other.MarkerSegmentLength)
            return "binding: "
                + ReferenceReadout.Location(MarkerLocation, MarkerLocationStatus)
                + ". Segment length "
                + (MarkerSegmentLength.HasValue ? ReferenceReadout.Metres(MarkerSegmentLength.Value) : "Unknown");
        foreach (
            var part in new[]
            {
                new KeyValuePair<string, IReadOnlyList<string>[]>(
                    "bindings",
                    new[] { ShownBindings, other.ShownBindings }
                ),
                new KeyValuePair<string, IReadOnlyList<string>[]>(
                    "dependencies",
                    new[] { Dependencies, other.Dependencies }
                ),
                new KeyValuePair<string, IReadOnlyList<string>[]>("problems", new[] { Problems, other.Problems }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("notes", new[] { Notes, other.Notes }),
                new KeyValuePair<string, IReadOnlyList<string>[]>(
                    "information",
                    new[] { Information, other.Information }
                ),
            }
        )
        {
            if (!part.Value[0].SequenceEqual(part.Value[1]))
                return ChangedLine(part.Key, part.Value[0], part.Value[1]);
        }
        return UnseenChange(other) ?? (SameReferences(other) ? "identity" : "references");
    }

    string? UnseenChange(SceneObservation other) =>
        (SameRefusal(other) ? null : "supported edits")
        ?? (BatchedLake != other.BatchedLake ? "lake surface" : null)
        ?? (SameDetectionFaults(other) ? null : "crossing detection")
        ?? (ObservedNumbers.Same(Facts, other.Facts, InspectionFact.Same) ? null : "check results")
        ?? IndustryStorage.ChangedField(other.IndustryStorage)
        ?? GroundMaskHolders.ChangedField(GroundMask, other.GroundMask)
        ?? Interactive.ChangedField(other.Interactive)
        ?? (SameReaders(other) ? null : "setup readers");

    bool SameRefusal(SceneObservation other) =>
        Refusal?.Code == other.Refusal?.Code
        && Refusal?.Detail == other.Refusal?.Detail
        && Refusal?.Label == other.Refusal?.Label
        && Operations == null == (other.Operations == null)
        && InspectionOnly == other.InspectionOnly
        && InspectionOnlyLabel == other.InspectionOnlyLabel;

    bool SameDetectionFaults(SceneObservation other) =>
        ObservedNumbers.Same(DetectionFaults, other.DetectionFaults, DetectionFault.Same);

    bool SameMarkerBindings(SceneObservation other) =>
        MarkerNote == null == (other.MarkerNote == null)
        && ObservedNumbers.Same(BindingsWithoutNote, other.BindingsWithoutNote, ObservedBinding.Same);

    IReadOnlyList<ObservedBinding> BindingsWithoutNote =>
        MarkerNote == null ? MarkerBindings : MarkerBindings.Take(MarkerBindings.Count - 1).ToArray();

    bool SameReaders(SceneObservation other) =>
        ObservedNumbers.Same(SetupReaders, other.SetupReaders, SetupReader.Same);

    static string ChangedLine(string part, IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var line = before.Except(after).Concat(after.Except(before)).FirstOrDefault() ?? "order";
        return part + ": " + (line.Length > 160 ? line.Substring(0, 160) + "..." : line);
    }

    IReadOnlyList<string> ShownBindings => Bindings.Concat(Interactive.Lines).ToArray();

    static bool SameNullableDouble(double? a, double? b) => a is double x ? b is double y && x.Equals(y) : b == null;

    static bool SameDoubles(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!a[i].Equals(b[i]))
                return false;
        return true;
    }

    static bool SameStrings(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!String.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        return true;
    }

    static bool SameObservedReferences(IReadOnlyList<ObservedReference> a, IReadOnlyList<ObservedReference> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!a[i].SameFingerprint(b[i]))
                return false;
        return true;
    }

    static bool SameHierarchyReferences(IReadOnlyList<HierarchyReference> a, IReadOnlyList<HierarchyReference> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!a[i].SameFingerprint(b[i]))
                return false;
        return true;
    }

    static bool SameProblemKinds(IReadOnlyList<InspectionProblem> a, IReadOnlyList<InspectionProblem> b)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (a[i].Kind != b[i].Kind || a[i].ReadsWhenDisabled != b[i].ReadsWhenDisabled)
                return false;
        return true;
    }

    internal bool SameContent(SceneObservation other) =>
        Identity.Scene == other.Identity.Scene
        && Identity.Path == other.Identity.Path
        && Identity.Component == other.Identity.Component
        && Identity.Structure == other.Identity.Structure
        && FamilyId == other.FamilyId
        && GroupPath == other.GroupPath
        && SeparatePart == other.SeparatePart
        && Active == other.Active
        && SameNullableDouble(PadLength, other.PadLength)
        && Crossbuck == other.Crossbuck
        && BatchedLake == other.BatchedLake
        && SameRefusal(other)
        && SameMarkerBindings(other)
        && SameReaders(other)
        && ObservedNumbers.Same(OtherBindings, other.OtherBindings, ObservedBinding.Same)
        && Interactive.SameFingerprint(other.Interactive)
        && IndustryStorage.Same(other.IndustryStorage)
        && GroundMaskHolders.Same(GroundMask, other.GroundMask)
        && SameDetectionFaults(other)
        && ObservedNumbers.Same(Facts, other.Facts, InspectionFact.Same)
        && Dependencies.Count == other.Dependencies.Count
        && Notes.Count == other.Notes.Count
        && Information.Count == other.Information.Count
        && SameReferences(other);

    bool SameReferences(SceneObservation other) =>
        MarkerId == other.MarkerId
        && MarkerIdStatus == other.MarkerIdStatus
        && MarkerLocationStatus == other.MarkerLocationStatus
        && SameNullableDouble(MarkerSegmentLength, other.MarkerSegmentLength)
        && ObservedReference.SameLocation(MarkerLocation, other.MarkerLocation)
        && SameObservedReferences(ConnectionReferences, other.ConnectionReferences)
        && SameObservedReferences(DependencyReferences, other.DependencyReferences)
        && SameHierarchyReferences(HierarchyDependencies, other.HierarchyDependencies)
        && SameObservedReferences(coverageReferences, other.coverageReferences)
        && SameProblemKinds(ProblemDetails, other.ProblemDetails);

    public bool Matches(SceneObservation? current) =>
        current != null
        && ReferenceEquals(Handle, current.Handle)
        && StandsAt(current.Position, current.Rotation)
        && SameContent(current);

    internal bool IsSameObject(SceneObservation other) =>
        ReferenceEquals(Handle, other.Handle)
        && TargetIdentity.SameObject(Identity, other.Identity)
        && Identity.Structure == other.Identity.Structure;

    public bool MatchesItself(string? text) =>
        String.IsNullOrEmpty(text) || SearchText.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

    string? searchText;
    internal string SearchText =>
        searchText
        ?? (
            searchText = String.Join(
                " ",
                new[]
                {
                    DisplayName,
                    Identity.Path,
                    GroupPath == null ? null : SceneObjectRules.PartName(GroupPath, Identity.Path),
                    CategoryName,
                    Kind is { } kind ? SceneObjectKinds.Name(kind) : null,
                    MarkerId,
                    InventoryPresentationState.RowMark(this),
                }.Where(s => !String.IsNullOrEmpty(s))
            )
        );
}

public sealed class SceneInventory
{
    readonly IInspectionScene scene;
    string[] maps = Array.Empty<string>();
    public IReadOnlyList<SceneObservation> Entries { get; private set; } = Array.Empty<SceneObservation>();

    public IReadOnlyList<TargetIdentity> RemovalTargets(SceneObservation entry) =>
        OutlinerGrouping.DissolvedGroupOf(Entries, entry) is { } group
            ? new[] { entry.Identity, group.Identity }
            : new[] { entry.Identity };

    public bool IsStale { get; private set; } = true;
    public const string StaleRefusal = "The outliner is out of date";
    public string? StaleReason { get; private set; } = "not yet scanned";
    readonly Func<IReadOnlyList<SceneObservation>, IEnumerable<object>>? beforeCommit;

    public SceneInventory(
        IInspectionScene scene,
        Func<IReadOnlyList<SceneObservation>, IEnumerable<object>>? beforeCommit = null
    )
    {
        this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
        this.beforeCommit = beforeCommit;
    }

    public int CheckedCount { get; private set; }
    public IReadOnlyList<UnlistedRule> UnlistedReasons { get; private set; } = Array.Empty<UnlistedRule>();
    IEnumerator<SceneObservation?>? check;
    FreshnessComparison? checkComparison;
    bool checkRetried;
    public bool CheckInProgress => check != null || checkRetried;
    IEnumerator<SceneObservation?>? refresh;
    IReadOnlyList<SceneObservation>? refreshed;
    public bool RefreshInProgress => refresh != null;
    public int CompletedPasses { get; private set; }

    public InspectedTarget PinAfterPass(SceneObservation entry, int passesBefore, bool validateEvery = false)
    {
        if (IsStale)
            throw new RefusalException(
                RefusalCode.StaleInventory,
                StaleRefusal + ". " + WindowGuidance.RefreshAndInspect
            );
        if (CompletedPasses <= passesBefore)
            throw new InvalidOperationException("The patcher hasn't finished checking the scene for this edit");
        if (!Entries.Contains(entry))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The object you inspected is no longer in the outliner. " + WindowGuidance.RefreshAndInspect
            );
        return new InspectedTarget(maps, entry) { ComparedNow = !validateEvery };
    }

    public InspectedTarget PinCompared(SceneObservation entry)
    {
        if (IsStale)
            throw new RefusalException(
                RefusalCode.StaleInventory,
                StaleRefusal + ". " + WindowGuidance.RefreshAndInspect
            );
        if (!Entries.Contains(entry))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The object you inspected is no longer in the outliner. " + WindowGuidance.RefreshAndInspect
            );
        return new InspectedTarget(maps, entry);
    }

    static IEnumerable<SceneObservation> Inventoried(IEnumerable<SceneObservation?> observations) =>
        observations.OfType<SceneObservation>();

    void CommitRefresh(IReadOnlyList<SceneObservation> observations)
    {
        maps = scene.MapIds.ToArray();
        Entries = observations;
        IsStale = false;
        StaleReason = null;
        var checks = scene.CheckedObjects()?.ToArray() ?? Array.Empty<UnlistedRule?>();
        CheckedCount = checks.Length;
        UnlistedReasons = Array.AsReadOnly(checks.OfType<UnlistedRule>().ToArray());
    }

    public void Refresh()
    {
        CancelFreshnessCheck();
        CancelRefresh();
        CommitRefresh(Array.AsReadOnly(Inventoried(scene.Discover()).ToArray()));
    }

    public void BeginSteppedRefresh()
    {
        CancelFreshnessCheck();
        CancelRefresh();
        refresh = SteppedRefresh().GetEnumerator();
    }

    IEnumerable<SceneObservation?> SteppedRefresh()
    {
        var found = new List<SceneObservation>();
        foreach (var observation in scene.DiscoverInSteps())
        {
            if (observation != null)
                found.Add(observation);
            yield return null;
        }
        var entries = Array.AsReadOnly(found.ToArray());
        if (beforeCommit != null)
            foreach (var step in beforeCommit(entries))
                yield return null;
        refreshed = entries;
    }

    public bool AdvanceRefresh(Func<bool> more)
    {
        if (more == null)
            throw new ArgumentNullException(nameof(more));
        if (refresh == null)
            return true;
        try
        {
            do
            {
                if (!refresh.MoveNext())
                {
                    var observations = refreshed ?? Array.Empty<SceneObservation>();
                    CancelRefresh();
                    CommitRefresh(observations);
                    return true;
                }
            } while (more());
            return false;
        }
        catch
        {
            CancelRefresh();
            throw;
        }
    }

    public void FinishSteppedRefresh()
    {
        if (refresh == null)
            return;
        AdvanceRefresh(() => true);
    }

    public void CancelRefresh()
    {
        var ended = refresh;
        refresh = null;
        refreshed = null;
        try
        {
            ended?.Dispose();
        }
        catch { }
    }

    public IEnumerable<SceneObservation> Search(string? text) =>
        Entries.Where(e => e.SearchText.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0);

    public IReadOnlyList<DefinitionInspection> InspectScenePatchFile(string? json)
    {
        if (json == null)
            return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { PatchEngine.NoText }) };
        if (!ScenePatchFile.Load(json).IsRead(out var scenePatchFile, out var unreadable))
            return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { unreadable.Error }) };
        if (!maps.Contains(scenePatchFile.MapId, StringComparer.Ordinal))
            return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), OtherMap) };
        var entries = PatchEngine.Entries(scenePatchFile.Modifications);
        var byPath = Entries.ToLookup(e => ModObjects.Canonical(e.Identity.Path));
        var byParent = byPath.ToLookup(objects => ModObjects.ParentOf(objects.Key));
        var results = new List<DefinitionInspection>();
        foreach (var entry in entries)
        {
            var problems = new List<string>();
            var matches = 0;
            var id = entry.Key;
            var item = entry.Value;
            var deps = item["dependsOn"] as JArray;
            if (deps == null || deps.Any(d => d.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)d)))
                problems.Add("Invalid modification dependencies");
            var dependencies =
                deps == null
                    ? Array.Empty<string>()
                    : deps.Where(d => d.Type == JTokenType.String).Select(d => (string?)d).OfType<string>().ToArray();
            foreach (var dependency in dependencies)
                if (!entries.ContainsKey(dependency))
                    problems.Add("Dependency " + dependency + " is missing from the scene patch file");
            var target = item["target"] as JObject;
            if (
                target == null
                || TargetKeys.Any(k =>
                    target[k]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string?)target[k])
                )
                || (target["structure"] is { } structure && structure.Type != JTokenType.String)
            )
                problems.Add("Invalid target identity");
            else
            {
                var identity = PatchEngine.TryParseTarget(target);
                matches =
                    identity == null ? 0
                    : identity.Structure == CrossingObjectScene.Structure ? CrossingObjects(identity, byParent)
                    : byPath[ModObjects.Canonical(identity.Path)]
                        .Count(e =>
                            TargetIdentity.SameObject(identity, e.Identity)
                            && (identity.Structure == null || e.Identity.Structure == identity.Structure)
                        );
                if (matches != 1)
                    problems.Add(
                        matches == 0
                            ? "The target is missing or the patcher can't inspect it"
                            : "More than one object matches the target"
                    );
            }
            results.Add(new DefinitionInspection(id, matches, dependencies.Where(entries.ContainsKey), problems));
        }
        return results.AsReadOnly();
    }

    static readonly string[] OtherMap = { "This file is for a different map. The patcher skipped its targets" };
    static readonly string[] TargetKeys = { "scene", "path", "component" };

    int CrossingObjects(TargetIdentity target, ILookup<string?, IGrouping<string, SceneObservation>> byParent)
    {
        try
        {
            var below = byParent[ModObjects.Canonical(target.Path)].SelectMany(objects => objects);
            return CrossingObjectScene.CountObserved(below, target, scene.HolderOf);
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    public IReadOnlyList<(SceneObservation Before, SceneObservation Now)> ReobserveRelated(
        IReadOnlyList<SceneObservation> observed
    )
    {
        var listed = new HashSet<object>(Entries, ByIdentity.Instance);
        var alone = new Dictionary<object, SceneObservation>(ByIdentity.Instance);
        var related = new Dictionary<object, List<SceneObservation>>(ByIdentity.Instance);
        var found = new List<SceneObservation>();
        var updated = new List<(SceneObservation Before, SceneObservation Now)>();
        SceneObservation? Related(SceneObservation entry) =>
            related.TryGetValue(entry.Handle, out var at) ? at.Find(now => SameObject(entry, now)) : null;
        foreach (var entry in observed.Where(listed.Remove))
        {
            if (Related(entry) is not { } now)
            {
                if (scene.ObserveRelated(entry.Handle, entry.Identity) is { } read)
                {
                    var current = Inventoried(read).ToArray();
                    if (current.FirstOrDefault(other => SameObject(entry, other)) is not { } self)
                        continue;
                    now = self;
                    foreach (var added in current.Where(other => Related(other) == null).ToArray())
                    {
                        if (!related.TryGetValue(added.Handle, out var at))
                            related.Add(added.Handle, at = new List<SceneObservation>());
                        at.Add(added);
                        found.Add(added);
                    }
                }
                else if (scene.Observe(entry.Handle, entry.Identity) is { } self)
                    alone[entry] = now = self;
                else
                    continue;
            }
            updated.Add((entry, now));
        }
        if (updated.Count == 0)
            return updated;
        CancelFreshnessCheck();
        CancelRefresh();
        var entries = new List<SceneObservation>();
        var taken = new HashSet<object>(ByIdentity.Instance);
        foreach (var old in Entries)
        {
            if (Related(old) is { } now)
            {
                if (taken.Add(now))
                    entries.Add(now);
            }
            else if (alone.TryGetValue(old, out var self))
                entries.Add(self);
            else if (found.Count == 0 || scene.Present(old.Handle))
                entries.Add(old);
        }
        entries.AddRange(found.Where(now => !taken.Contains(now)));
        Entries = entries.AsReadOnly();
        return updated;
    }

    public IReadOnlyList<(SceneObservation Before, SceneObservation Now)> TakePlaces(
        Func<SceneObservation, bool> placed
    )
    {
        var entries = Entries.ToArray();
        var taken = new List<(SceneObservation Before, SceneObservation Now)>();
        for (var i = 0; i < entries.Length; i++)
        {
            var before = entries[i];
            if (
                !placed(before)
                || scene.Observe(before.Handle, before.Identity) is not { } now
                || before.StandsAt(now.Position, now.Rotation)
                || !before.SameContent(now)
            )
                continue;
            entries[i] = now;
            taken.Add((before, now));
        }
        if (taken.Count == 0)
            return taken;
        CancelFreshnessCheck();
        CancelRefresh();
        Entries = Array.AsReadOnly(entries);
        return taken;
    }

    public InspectedTarget Pin(SceneObservation entry)
    {
        CheckFreshness();
        if (IsStale)
            throw new RefusalException(
                RefusalCode.StaleInventory,
                StaleRefusal + ". " + WindowGuidance.RefreshAndInspect
            );
        if (!Entries.Contains(entry))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The object you inspected is no longer in the outliner. " + WindowGuidance.RefreshAndInspect
            );
        return new InspectedTarget(maps, entry);
    }

    public InspectedTarget PinForEdit(SceneObservation entry)
    {
        var pinned = Pin(entry);
        pinned.ComparedNow = true;
        return pinned;
    }

    public void CheckFreshness()
    {
        if (IsStale)
            return;
        try
        {
            var byHandle = IndexByHandle();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var current = Inventoried(scene.Discover()).ToArray();
                var comparison = new FreshnessComparison(
                    0,
                    new int[Entries.Count],
                    new SceneObservation[Entries.Count],
                    byHandle
                );
                for (var c = 0; c < current.Length; c++)
                {
                    comparison.Seen++;
                    RecordObservation(comparison, current[c], stopOnDuplicate: false);
                }
                if (!Conclude(comparison, attempt == 0))
                    break;
            }
        }
        catch (Exception e)
        {
            MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true));
        }
        if (IsStale)
            CancelFreshnessCheck();
    }

    static bool SameObject(SceneObservation a, SceneObservation b) =>
        ReferenceEquals(a.Handle, b.Handle) && a.Identity.Component == b.Identity.Component;

    Dictionary<object, List<int>> IndexByHandle()
    {
        var index = new Dictionary<object, List<int>>(Entries.Count, ByIdentity.Instance);
        for (var i = 0; i < Entries.Count; i++)
        {
            var handle = Entries[i].Handle;
            if (!index.TryGetValue(handle, out var list))
                index[handle] = list = new List<int>(1);
            list.Add(i);
        }
        return index;
    }

    void RecordObservation(FreshnessComparison comparison, SceneObservation current, bool stopOnDuplicate)
    {
        if (!comparison.ByHandle.TryGetValue(current.Handle, out var indices))
            return;
        for (var k = 0; k < indices.Count; k++)
        {
            var i = indices[k];
            var entry = Entries[i];
            if (SameObject(entry, current))
                comparison.SameObjectObservations[i] = current;
            if (entry.Matches(current) && ++comparison.Matches[i] > 1 && stopOnDuplicate)
                MarkStale(entry.Identity.Name + " matches " + comparison.Matches[i] + " objects");
        }
    }

    sealed class FreshnessComparison
    {
        public int Seen;
        public readonly int[] Matches;
        public readonly SceneObservation[] SameObjectObservations;
        public readonly Dictionary<object, List<int>> ByHandle;

        public FreshnessComparison(
            int seen,
            int[] matches,
            SceneObservation[] sameObjectObservations,
            Dictionary<object, List<int>> byHandle
        )
        {
            Seen = seen;
            Matches = matches;
            SameObjectObservations = sameObjectObservations;
            ByHandle = byHandle;
        }
    }

    bool Conclude(FreshnessComparison comparison, bool allowRetry)
    {
        if (!maps.SequenceEqual(scene.MapIds))
        {
            MarkStale("the map context changed");
            return false;
        }
        if (comparison.Seen != Entries.Count)
        {
            MarkStale(comparison.Seen + " observations instead of " + Entries.Count);
            return false;
        }
        for (var i = 0; i < comparison.Matches.Length; i++)
        {
            var matches = comparison.Matches[i];
            if (matches == 1)
                continue;
            var expected = Entries[i];
            if (matches > 1)
            {
                MarkStale(expected.Identity.Name + " appears " + matches + " times");
                return false;
            }
            var current = comparison.SameObjectObservations[i];
            var padBindingChanged =
                current != null
                && expected.FamilyId == FamilyId.CrossingPad
                && !TrackLocation.Same(expected.MarkerLocation, current.MarkerLocation);
            if (allowRetry && padBindingChanged)
                return true;
            var change =
                current == null
                    ? " changed or is missing"
                    : " changed ("
                        + (padBindingChanged ? current.Difference(expected) : expected.Difference(current))
                        + ")";
            MarkStale(expected.Identity.Name + change);
            return false;
        }
        return false;
    }

    void MarkStale(string reason)
    {
        if (!IsStale)
            StaleReason = reason;
        IsStale = true;
    }

    public void AdvanceFreshnessCheck(Func<bool> more)
    {
        if (more == null)
            throw new ArgumentNullException(nameof(more));
        if (IsStale)
        {
            CancelFreshnessCheck();
            return;
        }
        try
        {
            do
            {
                if (check == null || checkComparison == null)
                {
                    if (!maps.SequenceEqual(scene.MapIds))
                    {
                        MarkStale("the map context changed");
                        break;
                    }
                    checkComparison = new FreshnessComparison(
                        0,
                        new int[Entries.Count],
                        new SceneObservation[Entries.Count],
                        IndexByHandle()
                    );
                    check = scene.DiscoverInSteps().GetEnumerator();
                }
                if (!check.MoveNext())
                {
                    var retry = Conclude(checkComparison, !checkRetried);
                    CancelFreshnessCheck();
                    if (retry)
                    {
                        checkRetried = true;
                        continue;
                    }
                    if (!IsStale)
                        CompletedPasses++;
                    return;
                }
                var current = check.Current;
                if (current == null)
                    continue;
                if (++checkComparison.Seen > Entries.Count)
                    MarkStale(
                        "the scene check found more observations than the inventory snapshot contains ("
                            + Entries.Count
                            + "). First extra observation: "
                            + current.Identity.Name
                    );
                RecordObservation(checkComparison, current, stopOnDuplicate: true);
            } while (!IsStale && more());
        }
        catch (Exception e)
        {
            MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true));
        }
        if (IsStale)
            CancelFreshnessCheck();
    }

    public void CancelFreshnessCheck()
    {
        var ended = check;
        check = null;
        checkComparison = null;
        checkRetried = false;
        try
        {
            ended?.Dispose();
        }
        catch { }
    }
}

public sealed class DefinitionInspection
{
    public string? Id { get; }
    public int MatchCount { get; }
    public IReadOnlyList<string> Dependencies { get; }
    public IReadOnlyList<string> Problems { get; }

    internal DefinitionInspection(
        string? id,
        int matches,
        IEnumerable<string> dependencies,
        IEnumerable<string> problems
    )
    {
        Id = id;
        MatchCount = matches;
        Dependencies = Array.AsReadOnly(dependencies.ToArray());
        Problems = Array.AsReadOnly(problems.ToArray());
    }
}

public sealed class InspectedTarget
{
    readonly string[] maps;
    readonly SceneObservation observed;

    internal InspectedTarget(string[] maps, SceneObservation observed)
    {
        this.maps = (string[])maps.Clone();
        this.observed = observed;
    }

    internal bool ComparedNow;

    public void Validate(SceneTargetHandler? scene, TargetIdentity identity, object resolved)
    {
        (scene as SceneCapabilities)?.CheckAvailable(resolved);
        if (
            scene == null
            || !maps.SequenceEqual(scene.MapIds)
            || !ReferenceEquals(resolved, observed.Handle)
            || !TargetIdentity.SameObject(identity, observed.Identity)
            || (identity.Structure != null && identity.Structure != observed.Identity.Structure)
            || !(scene is IInspectionScene inspection)
        )
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The map context for this object changed. " + WindowGuidance.RefreshAndInspect
            );
        if (ComparedNow)
        {
            ComparedNow = false;
            return;
        }
        var current = inspection.Observe(observed.Handle, identity);
        if (!observed.Matches(current))
            throw new RefusalKindException(RefusalKind.OutdatedTarget, Changed(observed, current));
    }

    public static string Changed(SceneObservation observed, SceneObservation? now) =>
        Changed(
            now == null ? "missing"
            : !ReferenceEquals(now.Handle, observed.Handle) ? "another object"
            : observed.Difference(now)
        );

    static string Changed(string difference) =>
        "Inspected target changed (" + difference + "). " + WindowGuidance.RefreshAndInspect;
}

public enum InspectionProblemKind
{
    Other,
    MarkerBinding,
    MarkerDistance,
    SpanBinding,
    ConstructionSegments,
    CrossingDetection,
    StarterCut,
    FollowAnchor,
    PadGeometry,
    MilestoneLink,
    Mark,
    MissingObject,
    Modification,
    DuplicateMarkerId,
    ModFeatures,
    MissingModFeature,
}

public sealed class InspectionProblem
{
    public InspectionProblem(
        string text,
        InspectionProblemKind kind = InspectionProblemKind.Other,
        bool readsWhenDisabled = false
    )
    {
        Text = text;
        Kind = kind;
        ReadsWhenDisabled = readsWhenDisabled;
    }

    public string Text { get; }
    public InspectionProblemKind Kind { get; }
    public bool ReadsWhenDisabled { get; }
    public PatchSource? Supplier { get; internal set; }

    public override string ToString() => Text;
}
