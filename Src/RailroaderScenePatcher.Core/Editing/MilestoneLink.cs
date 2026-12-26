// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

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

public interface IMilestoneScene
{
    IReadOnlyList<(string Id, string Title)> ConstructionMilestones { get; }
    IReadOnlyList<(string Id, string Title)> DeliveryMilestones { get; }
    IReadOnlyList<string> SegmentsOf(string constructionMilestone);
    MilestoneUnlock? UnlockOf(string deliveryMilestone);
    TrackMilestone? MilestoneOf(string segment);
}

public sealed class LinkableSegment
{
    internal LinkableSegment(string id, SegmentBuild build, TrackMilestone? milestone)
    {
        Id = id;
        Special = Kind(build.Phases) != Track;
        Name = id + " · " + Kind(build.Phases);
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

    const string Track = "track";

    public string Id { get; }
    public string Name { get; }
    public string Label { get; }
    internal bool Special { get; }
    public IReadOnlyList<MilestoneLink> Moments { get; }

    static string Kind(IReadOnlyList<string> phases) =>
        phases.Contains("bridgeSteel", StringComparer.Ordinal) ? "steel bridge"
        : phases.Contains("bridgeWood", StringComparer.Ordinal) ? "trestle"
        : phases.Contains("blasting", StringComparer.Ordinal) ? "tunnel"
        : Track;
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

public readonly struct UnlockedObject(string name, UnlockedState state, bool marked, LinkedObject? replacement)
{
    public string Name { get; } = name;
    public UnlockedState State { get; } = state;
    public bool Marked { get; } = marked;
    public LinkedObject? Replacement { get; } = replacement;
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

    public string MomentLabel =>
        Moment switch
        {
            LinkMoment.TrackAppears => "Track appears",
            LinkMoment.BuildPhase => EditReasons.Sentence(Words(Phase) + " finished").TrimEnd('.'),
            LinkMoment.FullyBuilt => "Segment fully built",
            _ => "Delivery milestone completed",
        };

    public string Describe(Func<string, string>? milestoneName = null) =>
        Moment switch
        {
            LinkMoment.TrackAppears => "track segment " + Source + " appears",
            LinkMoment.BuildPhase => "build phase " + Words(Phase) + " of track segment " + Source + " is finished",
            LinkMoment.FullyBuilt => "track segment " + Source + " is fully built",
            _ => "delivery milestone "
                + (milestoneName?.Invoke(Source) ?? Source)
                + " is completed"
                + (Replaces == null ? "" : ", in place of native object " + Replaces),
        };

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
            return new LinkState(false, "track segment " + Source + " has no build phase " + Words(Phase) + ".");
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
                "delivery milestone " + Source + " doesn't unlock a native object named " + Replaces + "."
            );
        return new LinkState(unlock.Completed);
    }
}

internal sealed class NativeEntry(
    string name,
    JToken source,
    MilestoneLink? link = null,
    bool removed = false,
    string? error = null
)
{
    internal const string Section = "nativeObjects",
        RemovedMember = "removed",
        Unreadable = "Set nativeObjects to a JSON object keyed by map object name.";

    internal static string Key(string name) => Section + "/" + name;

    internal string Name { get; } = name;
    internal JToken Source { get; } = source;
    internal MilestoneLink? Link { get; } = link;
    internal bool Removed { get; } = removed;
    internal string? Error { get; } = error;
}
