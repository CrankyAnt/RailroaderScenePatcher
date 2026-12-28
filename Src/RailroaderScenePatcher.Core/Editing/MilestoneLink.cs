// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum LinkMoment
{
    TrackAppears,
    BuildPhase,
    FullyBuilt,
    Completed,
}

public readonly struct SegmentBuild(bool appeared, IReadOnlyList<string> phases, IReadOnlyList<string> unfinished)
{
    public bool Appeared { get; } = appeared;
    public IReadOnlyList<string> Phases { get; } = phases;
    public IReadOnlyList<string> Unfinished { get; } = unfinished;
}

public readonly struct MilestoneUnlock(bool completed, IReadOnlyList<string> objects)
{
    public bool Completed { get; } = completed;
    public IReadOnlyList<string> Objects { get; } = objects;
}

public readonly struct TrackMilestone(string id, string title, bool constructs)
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public bool Constructs { get; } = constructs;
}

public enum MilestoneKind
{
    Construction,
    Activation,
    Delivery,
}

public enum MilestoneProgress
{
    NotStarted,
    InProgress,
    Completed,
}

public readonly struct MilestoneStatus(MilestoneProgress progress, bool prerequisitesCompleted)
{
    public MilestoneProgress Progress { get; } = progress;
    public bool PrerequisitesCompleted { get; } = prerequisitesCompleted;
}

public interface IMilestoneScene
{
    IReadOnlyList<(string Id, string Title)> MilestonesOf(MilestoneKind kind);
    IReadOnlyList<string> SegmentsOf(string milestone);
    IReadOnlyList<double[]> PlacesOf(string milestone);
    MilestoneUnlock? UnlockOf(string deliveryMilestone);
    TrackMilestone? MilestoneOf(string segment);
    string? ActivationOf(string segment);
    MilestoneStatus? StatusOf(string milestone);
    void Complete(string milestone);
}

public readonly struct NativeSelection(string? name, string? segment = null, string? node = null, object? item = null)
{
    public static NativeSelection Nothing => default;
    public bool Any { get; } = true;
    public string? Name { get; } = name;
    public string? Segment { get; } = segment;
    public string? Node { get; } = node;
    public object? Item { get; } = item;
}

public interface INativeObjectScene
{
    NativeSelection? Selection { get; }
    void SelectObject(string? name);
    double[]? PositionOf(string name);
    bool HasObject(string name);
    bool HasLinkable(string name);
    string? KindOf(string name);
    bool IsDisabled(string name);
    (string Id, string Version)? PropModOf(string name);
    object? Find(string name);
}

internal enum TrackKind
{
    Track,
    Trestle,
    SteelBridge,
    Tunnel,
}

public sealed class LinkableSegment
{
    internal LinkableSegment(string id, SegmentBuild build, TrackMilestone? milestone)
    {
        Id = id;
        Kind = KindOf(build.Phases);
        Name = id + " · " + LabelOf(Kind);
        Label = Name + " · " + (milestone?.Title ?? "always present");
        Moments = milestone switch
        {
            null => Array.Empty<MilestoneLink>(),
            { Constructs: false } => new[] { MilestoneLink.TrackAppears(id) },
            _ => build
                .Phases.Select(phase => MilestoneLink.BuildPhase(id, phase))
                .Prepend(MilestoneLink.TrackAppears(id))
                .Append(MilestoneLink.FullyBuilt(id))
                .ToArray(),
        };
    }

    public string Id { get; }
    public string Name { get; }
    public string Label { get; }
    internal TrackKind Kind { get; }
    public IReadOnlyList<MilestoneLink> Moments { get; }

    static TrackKind KindOf(IReadOnlyList<string> phases) =>
        phases.Contains("bridgeSteel", StringComparer.Ordinal) ? TrackKind.SteelBridge
        : phases.Contains("bridgeWood", StringComparer.Ordinal) ? TrackKind.Trestle
        : phases.Contains("blasting", StringComparer.Ordinal) ? TrackKind.Tunnel
        : TrackKind.Track;

    static string LabelOf(TrackKind kind) =>
        kind switch
        {
            TrackKind.SteelBridge => "steel bridge",
            TrackKind.Trestle => "trestle",
            TrackKind.Tunnel => "tunnel",
            _ => "track",
        };
}

public readonly struct LinkedObject(MilestoneLink link, string? native, TargetIdentity? target, PatchSource? supplier)
{
    public MilestoneLink Link { get; } = link;
    public string? Native { get; } = native;
    public TargetIdentity? Target { get; } = target;
    public PatchSource? Supplier { get; } = supplier;
}

public enum UnlockedState
{
    InMap,
    Missing,
    Replaced,
    Removed,
}

public sealed class MilestoneObject(string? native, TargetIdentity? target, string? kind)
{
    public string? Native { get; } = native;
    public TargetIdentity? Target { get; } = target;
    public string? Kind { get; } = kind;
    public LinkedObject? Link { get; internal set; }
    public bool LinkedHere { get; internal set; }
    public UnlockedState? State { get; internal set; }
    public LinkedObject? Replacement { get; internal set; }
    public bool Marked { get; internal set; }
    public bool Unreadable { get; internal set; }
    public bool Disabled { get; internal set; }
    public IReadOnlyList<InspectionProblem> Problems { get; internal set; } = Array.Empty<InspectionProblem>();

    public bool SetByThisMod => Link is { Supplier: null } || Marked || Unreadable;

    public bool Same(MilestoneObject other) =>
        Native == other.Native && (Native != null || TargetIdentity.SameObject(Target, other.Target));
}

public sealed class MilestoneGroup(string? id, string name, MilestoneKind? kind, IReadOnlyList<MilestoneObject> objects)
{
    public string? Id { get; } = id;
    public string Name { get; } = name;
    public MilestoneKind? Kind { get; } = kind;
    public IReadOnlyList<MilestoneObject> Objects { get; } = objects;
    public bool Marked { get; internal set; }
    public bool MarkedByAnotherMod { get; internal set; }
    public bool Unreadable { get; internal set; }
    public IReadOnlyList<InspectionProblem> Problems { get; internal set; } = Array.Empty<InspectionProblem>();

    public bool SetByThisMod => Marked || Unreadable;

    public static string LabelOf(MilestoneKind kind, string name) => kind + ": " + name;
}

internal readonly struct LinkState(bool reached, string? problem = null)
{
    internal string? Problem { get; } = problem;
    internal bool Shows => reached || Problem != null;
}

public sealed class MilestoneLink
{
    public const string Member = "milestoneLink",
        RequiredVersion = "1.1.0";

    MilestoneLink(LinkMoment moment, string source, string? phase = null, string? replaces = null)
    {
        Moment = moment;
        Source = source;
        Phase = phase;
        Replaces = replaces;
    }

    public static MilestoneLink TrackAppears(string segment) => new(LinkMoment.TrackAppears, segment);

    public static MilestoneLink BuildPhase(string segment, string phase) => new(LinkMoment.BuildPhase, segment, phase);

    public static MilestoneLink FullyBuilt(string segment) => new(LinkMoment.FullyBuilt, segment);

    public static MilestoneLink Completed(string deliveryMilestone, string? replaces) =>
        new(LinkMoment.Completed, deliveryMilestone, replaces: replaces);

    public LinkMoment Moment { get; }
    public string Source { get; }
    public string? Phase { get; }
    public string? Replaces { get; }

    static string Words(string? phase) => Regex.Replace(phase ?? "", "(?<=.)[A-Z]", " $0").ToLowerInvariant();

    internal const string TrackAppearsLabel = "Track appears";

    internal static string PhaseLabel(string? phase) => EditReasons.Sentence(Words(phase) + " finished").TrimEnd('.');

    public string MomentLabel =>
        Moment switch
        {
            LinkMoment.TrackAppears => TrackAppearsLabel,
            LinkMoment.BuildPhase => PhaseLabel(Phase),
            LinkMoment.FullyBuilt => "Segment fully built",
            _ => "Delivery milestone completed",
        };

    public string Describe(Func<string, string>? milestoneName = null) =>
        Moment switch
        {
            LinkMoment.TrackAppears => "track segment " + Source + " appears",
            LinkMoment.BuildPhase => "the " + Words(Phase) + " build phase of track segment " + Source + " finishes",
            LinkMoment.FullyBuilt => "track segment " + Source + " is fully built",
            _ => DeliveryName(milestoneName) + " completes" + (Replaces == null ? "" : ", in place of " + ReplacedName),
        };

    internal string Summary(Func<string, string>? milestoneName) =>
        Moment switch
        {
            LinkMoment.Completed => DeliveryName(milestoneName)
                + (Replaces == null ? "" : " (in place of " + ReplacedName + ")"),
            LinkMoment.FullyBuilt => "track segment " + Source + " (fully built)",
            _ => "track segment " + Source + " (" + MomentLabel.ToLowerInvariant() + ")",
        };

    string DeliveryName(Func<string, string>? milestoneName) =>
        "delivery milestone " + (milestoneName?.Invoke(Source) ?? Source);

    string ReplacedName => "Map Editor object " + Replaces;

    internal JObject ToJson()
    {
        var value = new JObject
        {
            [Moment == LinkMoment.Completed ? "milestone" : "segment"] = Source,
            ["moment"] = Moment switch
            {
                LinkMoment.TrackAppears => "trackAppears",
                LinkMoment.BuildPhase => "buildPhase",
                LinkMoment.FullyBuilt => "fullyBuilt",
                _ => "completed",
            },
        };
        if (Phase != null)
            value["phase"] = Phase;
        if (Replaces != null)
            value["replaces"] = Replaces;
        return value;
    }

    internal static bool IsIn(JObject item) => (item["relationships"] as JObject)?[Member] != null;

    internal bool SameMoment(MilestoneLink? other) => Moment == other?.Moment && Phase == other.Phase;

    internal static bool Same(MilestoneLink? a, MilestoneLink? b) =>
        a?.Source == b?.Source && a?.Moment == b?.Moment && a?.Phase == b?.Phase && a?.Replaces == b?.Replaces;

    internal LinkState In(ITrackPoseScene tracks, IMilestoneScene? milestones) =>
        Moment == LinkMoment.Completed ? Completion(milestones) : Construction(tracks.BuildOf(Source));

    internal bool TakesPlaceOf(string nativeObject, IMilestoneScene? milestones) =>
        Replaces == nativeObject && Completion(milestones).Problem == null;

    LinkState Construction(SegmentBuild? build)
    {
        if (build is not { } segment)
            return new LinkState(false, "track segment " + Source + " is missing.");
        if (Phase != null && !segment.Phases.Contains(Phase, StringComparer.Ordinal))
            return new LinkState(false, "track segment " + Source + " has no " + Words(Phase) + " build phase.");
        return new LinkState(
            segment.Appeared
                && Moment switch
                {
                    LinkMoment.TrackAppears => true,
                    LinkMoment.BuildPhase => !segment.Unfinished.Contains(Phase, StringComparer.Ordinal),
                    _ => segment.Unfinished.Count == 0,
                }
        );
    }

    LinkState Completion(IMilestoneScene? milestones)
    {
        if (milestones == null)
            throw new InvalidOperationException("The milestones are unavailable in this scene");
        if (milestones.UnlockOf(Source) is not { } unlock)
            return new LinkState(false, "the map has no delivery milestone " + Source + ".");
        if (Replaces != null && !unlock.Objects.Contains(Replaces, StringComparer.Ordinal))
            return new LinkState(
                false,
                "delivery milestone " + Source + " doesn't unlock a Map Editor object named " + Replaces + "."
            );
        return new LinkState(unlock.Completed);
    }
}
