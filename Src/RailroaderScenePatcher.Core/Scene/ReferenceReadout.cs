// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

public enum ReferenceStatus
{
    Unverified,
    Observed,
    Missing,
    Ambiguous,
    Stored,
}

public enum ReferenceKind
{
    Node,
    Segment,
    Span,
    Marker,
}

public static class ReferenceReadout
{
    public static string Id(ReferenceKind kind, string? id, ReferenceStatus status, bool captionNamesKind = false)
    {
        if (String.IsNullOrEmpty(id))
            return "None";
        return (captionNamesKind ? "" : Prefix(kind)) + id + Suffix(status);
    }

    static string Prefix(ReferenceKind kind)
    {
        switch (kind)
        {
            case ReferenceKind.Node:
                return "Track node ";
            case ReferenceKind.Segment:
                return "Track segment ";
            case ReferenceKind.Span:
                return "Span ID ";
            case ReferenceKind.Marker:
                return "Marker ID ";
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    public static string Location(TrackLocation? value, ReferenceStatus status, bool captionNamesSegment = false) =>
        value == null ? "Unknown" : Location(value.Segment, value.End, value.Distance, status, captionNamesSegment);

    public static string Location(
        string? segment,
        string? end,
        double? distance,
        ReferenceStatus status,
        bool captionNamesSegment = false
    )
    {
        if (String.IsNullOrEmpty(segment) && String.IsNullOrEmpty(end) && !distance.HasValue)
            return "Unknown";
        return Segment(segment, captionNamesSegment)
            + " / "
            + End(end)
            + " / "
            + (distance.HasValue ? Metres(distance.Value) : "Unknown")
            + Suffix(status);
    }

    static string Segment(string? id, bool captionNamesSegment) =>
        (captionNamesSegment ? "" : "Segment ") + (String.IsNullOrEmpty(id) ? "Unknown" : id);

    static string End(string? end) => end == null || end.Length == 0 ? "Unknown" : "End " + end.ToUpperInvariant();

    public static string Metres(double distance) => DisplayText.Number(distance) + " m";

    public static string Range(
        TrackLocation? from,
        ReferenceStatus fromStatus,
        TrackLocation? to,
        ReferenceStatus toStatus
    )
    {
        if (from != null && to != null && from.Segment == to.Segment && fromStatus == toStatus)
        {
            var segment = Segment(from.Segment, false) + " / ";
            if (String.Equals(from.End, to.End, StringComparison.OrdinalIgnoreCase))
                return segment
                    + End(from.End)
                    + " / "
                    + DisplayText.Number(from.Distance)
                    + " to "
                    + Metres(to.Distance)
                    + Suffix(fromStatus);
            return segment
                + End(from.End)
                + " / "
                + Metres(from.Distance)
                + " to "
                + End(to.End)
                + " / "
                + Metres(to.Distance)
                + Suffix(fromStatus);
        }
        return Location(from, fromStatus) + " to " + Location(to, toStatus);
    }

    public static string Target(TargetIdentity? target, ReferenceStatus status, string? field = null) =>
        target == null
            ? "Unknown"
            : Keyed(target, Component(target.Scene + "/" + target.Path, target.Component, field), status);

    public static string SceneObject(TargetIdentity? target, ReferenceStatus status) =>
        target == null ? "Unknown" : Keyed(target, target.Scene + "/" + target.Path, status);

    public static string SceneObjectName(TargetIdentity? target, ReferenceStatus status) =>
        target == null ? "Unknown" : Keyed(target, ModObjects.NameOf(target.Path), status);

    static string Keyed(TargetIdentity target, string name, ReferenceStatus status)
    {
        if (target.PadMarkerId != null)
            name += " (pad marker ID " + target.PadMarkerId + ")";
        if (target.MarkerId != null)
            name += " (" + Id(ReferenceKind.Marker, target.MarkerId, ReferenceStatus.Observed) + ")";
        if (target.MapPosition != null)
            name += " (at " + EnteredEditValues.MapPositionLine(target.MapPosition[0], target.MapPosition[1]) + ")";
        return name + Suffix(status);
    }

    internal static string RelativeTarget(string relative, string? component, ReferenceStatus status, string? field) =>
        Component(relative.Length == 0 ? "this object" : relative, component, field) + Suffix(status);

    internal static string HierarchyObject(string relative, ReferenceStatus status) =>
        (relative.Length == 0 ? "This object" : relative) + Suffix(status);

    public static string SceneObjectPath(string sceneAndPath, ReferenceStatus status) => sceneAndPath + Suffix(status);

    static string Component(string path, string? component, string? field) =>
        path
        + (String.IsNullOrEmpty(component) ? "" : " [" + component + "]")
        + (String.IsNullOrEmpty(field) ? "" : "." + field);

    public static string FollowAnchor(FollowAnchor? anchor, ReferenceStatus status) =>
        anchor == null ? "None"
        : anchor.Node != null ? Id(ReferenceKind.Node, anchor.Node, status)
        : Location(anchor.Location, status);

    public static string Selection(SelectionIdentity? selection, ReferenceStatus status)
    {
        if (selection == null)
            return "None";
        return selection.Target != null
            ? SceneObject(selection.Target, status)
            : Id(
                selection.Kind == SelectionKind.TrackNode ? ReferenceKind.Node : ReferenceKind.Segment,
                selection.Identifier,
                status
            );
    }

    public static string Binding(MarkerBinding? binding, ReferenceStatus status) =>
        binding == null ? "Unknown"
        : binding.IsDetached ? "Detached"
        : Location(binding.Location, status);

    public static string Circuit(CircuitKey key) =>
        key.IsAddition
            ? "Detection addition " + key.Id
            : "Circuit " + Id(ReferenceKind.Span, key.Id, ReferenceStatus.Observed);

    public static string Circuit(CircuitKey key, string? islandName, string? qualifier = null, int? number = null)
    {
        if (key.IsAddition)
            return Circuit(key);
        if (String.IsNullOrWhiteSpace(islandName))
            return number.HasValue ? "Circuit " + number.Value : Circuit(key);
        return "Circuit at " + islandName + (qualifier == null ? "" : " (" + qualifier + ")");
    }

    public static Dictionary<CircuitKey, string> NativeCircuits(
        IReadOnlyList<(CircuitKey Key, string? IslandPath)> circuits
    )
    {
        var islands = circuits
            .Select(c =>
                (
                    c.Key,
                    Name: c.IslandPath is { } path ? path.Substring(path.LastIndexOf('/') + 1) : null,
                    Path: c.IslandPath
                )
            )
            .ToArray();
        var names = new Dictionary<CircuitKey, string>();
        for (var i = 0; i < islands.Length; i++)
        {
            var (key, name, path) = islands[i];
            var duplicate =
                name == null
                    ? Array.Empty<string?>()
                    : islands
                        .Where(other => other.Key != key && other.Name == name)
                        .Select(other => other.Path)
                        .ToArray();
            var qualifier =
                duplicate.Length == 0 ? null
                : duplicate.Contains(path) ? path + " / " + key.Id
                : path;
            names[key] = Circuit(key, name, qualifier, i + 1);
        }
        return names;
    }

    public static string Segments(ConstructionSegments? value, ReferenceStatus status)
    {
        if (value == null)
            return "Unknown";
        if (value.IsDetached)
            return "Detached";
        return value.Ids.Count == 0
            ? "None"
            : String.Join(
                ", ",
                value.Sorted.Select(id => Id(ReferenceKind.Segment, id, status, captionNamesKind: true))
            );
    }

    public static string Coverage(
        CircuitCoverage? value,
        Func<string, ReferenceStatus> segmentStatus,
        Func<string, ReferenceStatus> spanStatus
    )
    {
        if (value == null)
            return "Unknown";
        if (value.Kind == CircuitKind.Detached)
            return "Detached. It does not trigger the crossing";
        var roles = CircuitCoverage.Roles.Select(
            (role, i) =>
            {
                var caption = CircuitCoverage.RoleCaption(role);
                if (value.SpanIds is { } spanIds)
                    return caption + " " + Id(ReferenceKind.Span, spanIds[i], spanStatus(spanIds[i]));
                if (value.Ranges is not { } ranges)
                    return caption;
                var range = ranges[i];
                return caption
                    + " "
                    + Range(range.From, segmentStatus(range.From.Segment), range.To, segmentStatus(range.To.Segment));
            }
        );
        var prefix =
            value.Kind == CircuitKind.Native ? "The map's own detection spans: "
            : value.Kind == CircuitKind.Added ? "Added for tracks: "
            : "Selected tracks: ";
        return prefix + String.Join("; ", roles);
    }

    public static ReferenceStatus Membership(string? id, ISet<string>? observedIds) =>
        observedIds == null || id == null || id.Length == 0 ? ReferenceStatus.Unverified
        : observedIds.Contains(id) ? ReferenceStatus.Observed
        : ReferenceStatus.Missing;

    public static ReferenceStatus Current(ReferenceStatus status, bool stale) =>
        stale ? ReferenceStatus.Unverified : status;

    static string Suffix(ReferenceStatus status)
    {
        switch (status)
        {
            case ReferenceStatus.Missing:
                return " (missing)";
            case ReferenceStatus.Ambiguous:
                return " (ambiguous)";
            case ReferenceStatus.Unverified:
                return " (not checked)";
            default:
                return "";
        }
    }
}

public enum HierarchyReferenceKind
{
    ComponentDisabled,
    ComponentEnabled,
    ReferrerAbove,
    Component,
    ConstructionTarget,
    GeneratedPadObject,
    RuntimeReferrer,
    Referrer,
    RuntimeComponent,
    RuntimeObject,
}

public sealed class HierarchyReference
{
    public HierarchyReference(TargetIdentity target, HierarchyReferenceKind kind, string? field = null)
        : this(target, kind, field, null, null, null) { }

    HierarchyReference(
        TargetIdentity target,
        HierarchyReferenceKind kind,
        string? field,
        int? constructionState,
        string? constructionStateName,
        ConstructionCondition? constructionCondition
    )
    {
        Target = target;
        Kind = kind;
        Field = field;
        ConstructionState = constructionState;
        ConstructionStateName = constructionStateName;
        ConstructionCondition = constructionCondition;
    }

    public static HierarchyReference ConstructionTarget(
        TargetIdentity target,
        int state,
        string stateName,
        ConstructionCondition condition
    ) => new HierarchyReference(target, HierarchyReferenceKind.ConstructionTarget, null, state, stateName, condition);

    public TargetIdentity Target { get; }
    public HierarchyReferenceKind Kind { get; }
    public string? Field { get; }
    public int? ConstructionState { get; }
    public string? ConstructionStateName { get; }
    public ConstructionCondition? ConstructionCondition { get; }

    internal bool SameFingerprint(HierarchyReference? other) =>
        other != null
        && TargetIdentity.SameText(Target, other.Target)
        && Kind == other.Kind
        && Field == other.Field
        && ConstructionState == other.ConstructionState
        && ConstructionCondition == other.ConstructionCondition;

    string Before =>
        Kind switch
        {
            HierarchyReferenceKind.ReferrerAbove => "Above this object, referenced by ",
            HierarchyReferenceKind.Component => "Component ",
            HierarchyReferenceKind.ConstructionTarget => "Construction target ",
            HierarchyReferenceKind.GeneratedPadObject => "Generated pad object ",
            HierarchyReferenceKind.RuntimeReferrer => "While the game runs, referenced by ",
            HierarchyReferenceKind.Referrer => "Referenced by ",
            HierarchyReferenceKind.RuntimeComponent => "Runtime component ",
            HierarchyReferenceKind.RuntimeObject => "Runtime object ",
            _ => "",
        };
    string After =>
        Kind switch
        {
            HierarchyReferenceKind.ComponentEnabled => " enabled",
            HierarchyReferenceKind.ComponentDisabled => " disabled",
            HierarchyReferenceKind.ConstructionTarget => " (state="
                + ConstructionStateName
                + "; condition="
                + ConstructionCondition
                + ").",
            _ => "",
        };
    bool ListedWithItsObject =>
        Kind
            is HierarchyReferenceKind.Component
                or HierarchyReferenceKind.ComponentEnabled
                or HierarchyReferenceKind.ComponentDisabled
                or HierarchyReferenceKind.RuntimeComponent
                or HierarchyReferenceKind.RuntimeObject
                or HierarchyReferenceKind.GeneratedPadObject;
    string ComponentState =>
        Kind switch
        {
            HierarchyReferenceKind.ComponentEnabled => " enabled",
            HierarchyReferenceKind.ComponentDisabled => " disabled",
            HierarchyReferenceKind.RuntimeComponent => " (runtime component)",
            HierarchyReferenceKind.RuntimeObject => " (runtime object)",
            HierarchyReferenceKind.GeneratedPadObject => " (generated pad object)",
            _ => "",
        };

    string? RelativeTo(TargetIdentity root)
    {
        if (Target.Scene != root.Scene)
            return null;
        if (Target.Path == root.Path)
            return "";
        var prefix = root.Path + "/";
        return Target.Path.StartsWith(prefix, StringComparison.Ordinal) ? Target.Path.Substring(prefix.Length) : null;
    }

    string Render(ReferenceStatus status, string? relative = null) =>
        Before
        + (
            relative == null
                ? ReferenceReadout.Target(Target, status, Field)
                : ReferenceReadout.RelativeTarget(relative, Target.Component, status, Field)
        )
        + After;

    public static IEnumerable<string> Describe(
        IReadOnlyList<HierarchyReference> references,
        TargetIdentity root,
        bool shortForm,
        bool stale
    )
    {
        var status = ReferenceReadout.Current(ReferenceStatus.Observed, stale);
        var grouped = new List<KeyValuePair<string, HierarchyReference>>();
        foreach (var reference in references)
        {
            var relative = shortForm ? reference.RelativeTo(root) : null;
            if (relative != null && reference.ListedWithItsObject)
                grouped.Add(new KeyValuePair<string, HierarchyReference>(relative, reference));
            else
                yield return reference.Render(status, relative);
        }
        foreach (var group in grouped.OrderBy(pair => pair.Key.Length == 0 ? 0 : 1).GroupBy(pair => pair.Key))
        {
            var entries = group.Select(pair =>
            {
                var component = pair.Value.Target.Component;
                return component.Substring(component.LastIndexOf('.') + 1) + pair.Value.ComponentState;
            });
            yield return ReferenceReadout.HierarchyObject(group.Key, status) + ": " + String.Join(", ", entries);
        }
    }
}

public enum ReferenceRole
{
    SpanId,
    TrackSegment,
    LowerEndpoint,
    UpperEndpoint,
    Controller,
    CircuitSpan,
    ActiveMarkerIdHolder,
    InactiveMarkerIdHolder,
    ConstructionSegment,
    TrackBinding,
    RegisteredLocation,
    RegistrationBucket,
    RegistrationOwner,
}

public enum ReferenceAbsence
{
    None,
    Unknown,
    Detached,
}

public sealed class ObservedReference
{
    ObservedReference(ReferenceRole role, ReferenceStatus status, ReferenceAbsence absence)
    {
        Role = role;
        Status = status;
        Absence = absence;
    }

    public ReferenceRole Role { get; }
    public string Caption =>
        Role switch
        {
            ReferenceRole.SpanId => "Span ID",
            ReferenceRole.TrackSegment => "Track segment",
            ReferenceRole.LowerEndpoint => "Lower endpoint",
            ReferenceRole.UpperEndpoint => "Upper endpoint",
            ReferenceRole.Controller => "Controller",
            ReferenceRole.CircuitSpan => "Circuit "
                + Circuit
                + " "
                + (SpanRole is { } spanRole ? CircuitCoverage.RoleCaption(CircuitCoverage.Key(spanRole)) : ""),
            ReferenceRole.ActiveMarkerIdHolder => "Active marker ID holder",
            ReferenceRole.InactiveMarkerIdHolder => "Inactive marker ID holder",
            ReferenceRole.ConstructionSegment => "Construction segment",
            ReferenceRole.TrackBinding => "Track binding",
            ReferenceRole.RegisteredLocation => "Registered track location",
            ReferenceRole.RegistrationBucket => "Registration bucket",
            ReferenceRole.RegistrationOwner => "Registration owner",
            _ => Role.ToString(),
        };
    public ReferenceStatus Status { get; }
    public ReferenceKind Kind { get; private set; }
    public string? Id { get; private set; }
    public ObservedTrackLocation? Location { get; private set; }
    public TargetIdentity? Target { get; private set; }
    public ReferenceAbsence Absence { get; }
    public bool IsBinding { get; private set; }
    public int? Circuit { get; private set; }
    public CircuitRole? SpanRole { get; private set; }

    public static ObservedReference ForId(
        ReferenceRole role,
        ReferenceKind kind,
        string id,
        ReferenceStatus status,
        bool isBinding = false
    ) =>
        new ObservedReference(role, status, ReferenceAbsence.None)
        {
            Kind = kind,
            Id = id,
            IsBinding = isBinding,
        };

    public static ObservedReference ForLocation(
        ReferenceRole role,
        TrackLocation? location,
        ReferenceStatus status,
        ReferenceAbsence absence = ReferenceAbsence.Unknown,
        bool isBinding = false
    ) =>
        new ObservedReference(role, status, absence)
        {
            Location = ObservedTrackLocation.Of(location),
            IsBinding = isBinding,
        };

    public static ObservedReference ForTarget(
        ReferenceRole role,
        TargetIdentity? target,
        ReferenceStatus status,
        ReferenceAbsence absence = ReferenceAbsence.None
    ) => new ObservedReference(role, status, absence) { Target = target };

    public static ObservedReference ForCircuitSpan(int circuit, CircuitRole role, TargetIdentity? span) =>
        new ObservedReference(
            ReferenceRole.CircuitSpan,
            span == null ? ReferenceStatus.Missing : ReferenceStatus.Observed,
            ReferenceAbsence.None
        )
        {
            Target = span,
            Circuit = circuit,
            SpanRole = role,
        };

    public string Display(bool stale = false)
    {
        var current = ReferenceReadout.Current(Status, stale);
        if (Location != null)
            return ReferenceReadout.Location(Location.Segment, Location.End, Location.Distance, current);
        if (Target != null)
            return ReferenceReadout.SceneObject(Target, current);
        if (Id != null)
            return ReferenceReadout.Id(Kind, Id, current, captionNamesKind: true);
        return Absence switch
        {
            ReferenceAbsence.Unknown => "Unknown",
            ReferenceAbsence.Detached => "Detached",
            _ => "None",
        };
    }

    internal bool SameFingerprint(ObservedReference? other) =>
        other != null
        && Role == other.Role
        && Circuit == other.Circuit
        && SpanRole == other.SpanRole
        && Status == other.Status
        && Kind == other.Kind
        && Id == other.Id
        && Absence == other.Absence
        && IsBinding == other.IsBinding
        && SameLocation(Location, other.Location)
        && TargetIdentity.SameText(Target, other.Target);

    internal static bool SameLocation(TrackLocation? a, TrackLocation? b) =>
        SameLocation(ObservedTrackLocation.Of(a), ObservedTrackLocation.Of(b));

    static bool SameLocation(ObservedTrackLocation? a, ObservedTrackLocation? b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a == null || b == null)
            return false;
        return (a.Segment ?? "") == (b.Segment ?? "")
            && (a.End ?? "") == (b.End ?? "")
            && a.Distance.Equals(b.Distance);
    }

    internal string? SearchText => Id ?? Location?.Segment ?? Target?.Path;

    public static ObservedReference StoredMarkerBinding(TrackLocation? location, ISet<string>? loadedSegments) =>
        ForLocation(
            ReferenceRole.TrackBinding,
            String.IsNullOrWhiteSpace(location?.Segment) ? null : location,
            ReferenceReadout.Membership(location?.Segment, loadedSegments),
            location == null ? ReferenceAbsence.Unknown : ReferenceAbsence.Detached
        );

    public static IEnumerable<ObservedReference> MarkerRegistrations(
        IReadOnlyList<MarkerRegistration>? registrations,
        ISet<string>? loadedSegments
    )
    {
        if (registrations == null || registrations.Count == 0)
        {
            yield return ForLocation(
                ReferenceRole.RegisteredLocation,
                null,
                registrations == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                registrations == null ? ReferenceAbsence.Unknown : ReferenceAbsence.None
            );
            yield break;
        }
        foreach (var registration in registrations)
        {
            var location = registration.ObservedLocation;
            var status = location.Segment is { Length: > 0 } segment
                ? ReferenceReadout.Membership(segment, loadedSegments)
                : ReferenceStatus.Unverified;
            yield return new ObservedReference(ReferenceRole.RegisteredLocation, status, ReferenceAbsence.Unknown)
            {
                Location = location,
            };
            if (
                registration.Bucket != null
                && !String.Equals(registration.Bucket, location.Segment, StringComparison.Ordinal)
            )
                yield return ForId(
                    ReferenceRole.RegistrationBucket,
                    ReferenceKind.Segment,
                    registration.Bucket,
                    ReferenceStatus.Observed
                );
            yield return ForTarget(
                ReferenceRole.RegistrationOwner,
                registration.OwnerIdentity,
                ReferenceStatus.Observed,
                ReferenceAbsence.Unknown
            );
        }
    }
}
