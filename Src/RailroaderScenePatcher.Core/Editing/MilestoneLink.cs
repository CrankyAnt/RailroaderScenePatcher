// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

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

public interface IMilestoneScene
{
    MilestoneUnlock? UnlockOf(string deliveryMilestone);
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

    public string Display =>
        Moment switch
        {
            LinkMoment.TrackAppears => "track segment " + Source + " appears",
            LinkMoment.BuildPhase => "build phase " + Phase + " of track segment " + Source + " is finished",
            LinkMoment.FullyBuilt => "track segment " + Source + " is fully built",
            _ => "delivery milestone "
                + Source
                + " is completed"
                + (Replaces == null ? "" : ", in place of native object " + Replaces),
        };

    internal static bool IsIn(JObject item) => (item["relationships"] as JObject)?[Member] != null;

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
            return new LinkState(false, "track segment " + Source + " has no build phase " + Phase + ".");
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
        RemovedMember = "removed";

    internal string Name { get; } = name;
    internal JToken Source { get; } = source;
    internal MilestoneLink? Link { get; } = link;
    internal bool Removed { get; } = removed;
    internal string? Error { get; } = error;
}
