// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum MomentKind
{
    Started,
    BuildPhase,
    Completed,
}

public readonly struct SegmentBuild(bool appeared, IReadOnlyList<string> phases, IReadOnlyList<string> unfinished)
{
    public bool Appeared { get; } = appeared;
    public IReadOnlyList<string> Phases { get; } = phases;
    public IReadOnlyList<string> Unfinished { get; } = unfinished;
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

public static class MilestoneKinds
{
    public static bool HasStart(this MilestoneKind kind) => kind != MilestoneKind.Activation;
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
    IReadOnlyList<string> PrerequisitesOf(string milestone);
    MilestoneProgress? ProgressOf(string milestone);
    IReadOnlyList<string>? UnlocksOf(string deliveryMilestone);
    TrackMilestone? MilestoneOf(string segment);
    string? ActivationOf(string segment);
    MilestoneMap ReadOrder();
    MilestoneStatus? StatusOf(string milestone);
    void Complete(string milestone);
}

public readonly record struct NativeSelection
{
    readonly IReadOnlyList<string>? together;

    public NativeSelection(string? name, string? segment = null, string? node = null)
    {
        Any = true;
        Name = name;
        Segment = segment;
        Node = node;
    }

    NativeSelection(IReadOnlyList<string> names)
    {
        Any = true;
        together = names;
    }

    public static NativeSelection Nothing => default;
    public bool Any { get; }
    public string? Name { get; }
    public string? Segment { get; }
    public string? Node { get; }
    public IReadOnlyList<string> Together => together ?? Array.Empty<string>();

    public static NativeSelection Of(IReadOnlyList<string> names) =>
        names.Count switch
        {
            0 => Nothing,
            1 => new NativeSelection(names[0]),
            _ => new NativeSelection(names),
        };

    public bool Equals(NativeSelection other) =>
        Any == other.Any
        && Name == other.Name
        && Segment == other.Segment
        && Node == other.Node
        && Together.SequenceEqual(other.Together, StringComparer.Ordinal);

    public override int GetHashCode() => (Any, Name, Segment, Node, Together.Count).GetHashCode();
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
        Name = id + SuffixOf(Kind);
        Moments = milestone is { Constructs: true } constructing
            ? build.Phases.Select(phase => MilestoneMoment.BuildPhase(constructing.Id, id, phase)).ToArray()
            : Array.Empty<MilestoneMoment>();
    }

    public string Id { get; }
    public string Name { get; }
    internal TrackKind Kind { get; }
    public IReadOnlyList<MilestoneMoment> Moments { get; }

    static TrackKind KindOf(IReadOnlyList<string> phases) =>
        phases.Contains("bridgeSteel", StringComparer.Ordinal) ? TrackKind.SteelBridge
        : phases.Contains("bridgeWood", StringComparer.Ordinal) ? TrackKind.Trestle
        : phases.Contains("blasting", StringComparer.Ordinal) ? TrackKind.Tunnel
        : TrackKind.Track;

    static string SuffixOf(TrackKind kind) =>
        kind switch
        {
            TrackKind.SteelBridge => " · steel bridge",
            TrackKind.Trestle => " · trestle",
            TrackKind.Tunnel => " · tunnel",
            _ => "",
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
    public bool LinkedInAnyVersion { get; internal set; }
    public bool CountsAsLinkedHere => LinkedHere || Link == null && LinkedInAnyVersion;
    public UnlockedState? State { get; internal set; }
    public LinkedObject? Replacement { get; internal set; }
    public bool Marked { get; internal set; }
    public IReadOnlyList<ModFeature> MarkModFeatures { get; internal set; } = Array.Empty<ModFeature>();
    public ObjectModFeatures LinkModFeatures { get; internal set; } = ObjectModFeatures.None;
    public bool Unreadable { get; internal set; }
    public bool Disabled { get; internal set; }
    public IReadOnlyList<InspectionProblem> Problems { get; internal set; } = Array.Empty<InspectionProblem>();

    public bool SetByThisMod => Link is { Supplier: null } || Marked || LinkModFeatures.All.Any() || Unreadable;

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
    public IReadOnlyList<ModFeature> MarkModFeatures { get; internal set; } = Array.Empty<ModFeature>();
    public bool MarkedByAnotherMod { get; internal set; }
    public bool Unreadable { get; internal set; }
    public IReadOnlyList<InspectionProblem> Problems { get; internal set; } = Array.Empty<InspectionProblem>();

    public bool SetByThisMod => Marked || Unreadable;

    public static string HeadingOf(MilestoneKind kind) => kind + " milestones";
}

internal readonly struct MomentState(bool reached, string? problem = null)
{
    internal bool Reached { get; } = reached;
    internal string? Problem { get; } = problem;
}

public sealed class MilestoneMoment
{
    MilestoneMoment(string milestone, MomentKind kind, string? segment = null, string? phase = null)
    {
        Milestone = milestone;
        Kind = kind;
        Segment = segment;
        Phase = phase;
    }

    public static MilestoneMoment Started(string milestone) => new(milestone, MomentKind.Started);

    public static MilestoneMoment BuildPhase(string milestone, string segment, string phase) =>
        new(milestone, MomentKind.BuildPhase, segment, phase);

    public static MilestoneMoment Completed(string milestone) => new(milestone, MomentKind.Completed);

    public string Milestone { get; }
    public MomentKind Kind { get; }
    public string? Segment { get; }
    public string? Phase { get; }

    static string Words(string? phase) => Regex.Replace(phase ?? "", "(?<=.)[A-Z]", " $0").ToLowerInvariant();

    internal static string PhaseLabel(string? phase) => EditReasons.Sentence(Words(phase) + " finished").TrimEnd('.');

    internal string Describe(Func<string, string>? milestoneName)
    {
        var name = milestoneName?.Invoke(Milestone) ?? Milestone;
        var phase = Words(Phase);
        return Kind switch
        {
            MomentKind.Started => name + " starts",
            MomentKind.BuildPhase => "the "
                + phase
                + " of track segment "
                + Segment
                + (phase.EndsWith("s", StringComparison.Ordinal) ? " are" : " is")
                + " finished",
            _ => name + " is completed",
        };
    }

    internal JObject ToJson()
    {
        var value = new JObject
        {
            ["milestone"] = Milestone,
            ["moment"] = Kind switch
            {
                MomentKind.Started => "started",
                MomentKind.BuildPhase => "buildPhase",
                _ => "completed",
            },
        };
        if (Kind == MomentKind.BuildPhase)
        {
            value["segment"] = Segment;
            value["phase"] = Phase;
        }
        return value;
    }

    public static bool Same(MilestoneMoment? a, MilestoneMoment? b) =>
        a?.Milestone == b?.Milestone && a?.Kind == b?.Kind && a?.Segment == b?.Segment && a?.Phase == b?.Phase;

    internal bool AlwaysBefore(MilestoneMoment later, ITrackPoseScene? tracks, IMilestoneScene? milestones)
    {
        if (Milestone != later.Milestone)
            return milestones != null && Requires(milestones, later.Milestone, Milestone);
        if (Kind != later.Kind)
            return Kind < later.Kind;
        return Segment is { } segment
            && segment == later.Segment
            && tracks?.BuildOf(segment) is { } build
            && build.Phases.SkipWhile(phase => phase != Phase).Skip(1).Contains(later.Phase, StringComparer.Ordinal);
    }

    static bool Requires(IMilestoneScene milestones, string milestone, string required)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(new[] { milestone });
        while (open.Count != 0)
            foreach (var earlier in milestones.PrerequisitesOf(open.Pop()))
            {
                if (earlier == required)
                    return true;
                if (seen.Add(earlier))
                    open.Push(earlier);
            }
        return false;
    }

    internal MomentState In(ITrackPoseScene tracks, IMilestoneScene milestones)
    {
        if (Segment is { } id)
            return Construction(id, tracks.BuildOf(id), milestones.MilestoneOf(id));
        return milestones.ProgressOf(Milestone) is not { } progress
            ? new MomentState(false, "the map has no milestone " + Milestone + ".")
            : new MomentState(
                progress == MilestoneProgress.Completed
                    || Kind == MomentKind.Started && progress == MilestoneProgress.InProgress
            );
    }

    MomentState Construction(string id, SegmentBuild? build, TrackMilestone? builder)
    {
        if (build is not { } segment)
            return new MomentState(false, "track segment " + id + " is missing.");
        if (builder is not { Constructs: true } constructing || constructing.Id != Milestone)
            return new MomentState(false, "milestone " + Milestone + " doesn't build track segment " + id + ".");
        if (!segment.Phases.Contains(Phase, StringComparer.Ordinal))
            return new MomentState(false, "track segment " + id + " has no " + Words(Phase) + " build phase.");
        return new MomentState(segment.Appeared && !segment.Unfinished.Contains(Phase, StringComparer.Ordinal));
    }
}

internal readonly struct LinkState(bool reached, string? problem)
{
    internal string? Problem { get; } = problem;
    internal bool Shows => reached || Problem != null;
}

public sealed class MilestoneLink
{
    public const string Member = "milestoneLink",
        RequiredVersion = "1.1.0";

    public MilestoneLink(MilestoneMoment? appears, MilestoneMoment? disappears = null, string? replaces = null)
    {
        Milestone = (appears ?? disappears)?.Milestone
            ?? throw new InvalidPatchDefinitionException(
                "Invalid relationship: milestoneLink must name a moment at which the object appears or disappears."
            );
        if (replaces != null && appears?.Kind != MomentKind.Completed)
            throw new InvalidPatchDefinitionException(
                "Invalid relationship: an object that replaces another one must appear when the milestone is completed."
            );
        Appears = appears;
        Disappears = disappears;
        Replaces = replaces;
    }

    public MilestoneMoment? Appears { get; }
    public MilestoneMoment? Disappears { get; }
    public string? Replaces { get; }
    public string Milestone { get; }
    public IEnumerable<string> Milestones =>
        new[] { Appears, Disappears }.OfType<MilestoneMoment>().Select(moment => moment.Milestone).Distinct();

    public string Describe(Func<string, string>? milestoneName = null, bool hasEffect = true)
    {
        string Moment(string verb, MilestoneMoment? moment) =>
            moment == null ? "" : verb + (hasEffect ? "s" : "") + " when " + moment.Describe(milestoneName);
        return (hasEffect ? "" : "should ")
            + Moment("appear", Appears)
            + (Replaces == null ? "" : ", in place of Map Editor object " + Replaces + (Disappears == null ? "" : ","))
            + (Appears == null || Disappears == null ? "" : " and ")
            + Moment("disappear", Disappears);
    }

    internal JObject ToJson()
    {
        var value = new JObject();
        if (Appears != null)
            value["appears"] = Appears.ToJson();
        if (Disappears != null)
            value["disappears"] = Disappears.ToJson();
        if (Replaces != null)
            value["replaces"] = Replaces;
        return value;
    }

    internal static bool IsIn(JObject item) => (item["relationships"] as JObject)?[Member] != null;

    public static bool Same(MilestoneLink? a, MilestoneLink? b) =>
        MilestoneMoment.Same(a?.Appears, b?.Appears)
        && MilestoneMoment.Same(a?.Disappears, b?.Disappears)
        && a?.Replaces == b?.Replaces;

    internal string? NeverShows(ITrackPoseScene? tracks, IMilestoneScene? milestones) =>
        Appears is not { } appears || Disappears is not { } disappears ? null
        : MilestoneMoment.Same(appears, disappears)
            ? "The object would never show because it appears and disappears at the same moment."
        : disappears.AlwaysBefore(appears, tracks, milestones)
            ? "The object would never show because it disappears before it appears."
        : null;

    internal LinkState In(ITrackPoseScene tracks, IMilestoneScene? milestones)
    {
        if (milestones == null)
            throw new InvalidOperationException("The milestones are unavailable in this scene");
        var appears = Appears?.In(tracks, milestones) ?? new MomentState(true);
        var disappears = Disappears?.In(tracks, milestones) ?? new MomentState(false);
        return new LinkState(
            appears.Reached && !disappears.Reached,
            appears.Problem ?? disappears.Problem ?? ReplacementProblem(milestones)
        );
    }

    internal bool TakesPlaceOf(string nativeObject, IMilestoneScene? milestones) =>
        Replaces == nativeObject && milestones != null && ReplacementProblem(milestones) == null;

    string? ReplacementProblem(IMilestoneScene milestones) =>
        Replaces == null || milestones.UnlocksOf(Milestone)?.Contains(Replaces, StringComparer.Ordinal) == true
            ? null
            : "milestone " + Milestone + " doesn't unlock a Map Editor object named " + Replaces + ".";
}
