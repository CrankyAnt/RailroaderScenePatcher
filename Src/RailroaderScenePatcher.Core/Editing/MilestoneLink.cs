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
}

public readonly struct SegmentBuild(bool appeared, IReadOnlyList<string> phases, IReadOnlyList<string> unfinished)
{
    public bool Appeared { get; } = appeared;
    public IReadOnlyList<string> Phases { get; } = phases;
    public IReadOnlyList<string> Unfinished { get; } = unfinished;
}

public sealed class MilestoneLink
{
    public const string Member = "milestoneLink",
        RequiredVersion = "1.1.0";

    MilestoneLink(string segment, LinkMoment moment, string? phase = null)
    {
        Segment = segment;
        Moment = moment;
        Phase = phase;
    }

    public static MilestoneLink TrackAppears(string segment) => new(segment, LinkMoment.TrackAppears);

    public static MilestoneLink BuildPhase(string segment, string phase) => new(segment, LinkMoment.BuildPhase, phase);

    public static MilestoneLink FullyBuilt(string segment) => new(segment, LinkMoment.FullyBuilt);

    public string Segment { get; }
    public LinkMoment Moment { get; }
    public string? Phase { get; }

    public string Display =>
        Moment switch
        {
            LinkMoment.TrackAppears => "track segment " + Segment + " appears",
            LinkMoment.BuildPhase => "build phase " + Phase + " of track segment " + Segment + " is finished",
            _ => "track segment " + Segment + " is fully built",
        };

    internal static bool Same(MilestoneLink? a, MilestoneLink? b) =>
        a?.Segment == b?.Segment && a?.Moment == b?.Moment && a?.Phase == b?.Phase;

    internal string? Problem(SegmentBuild? build) =>
        build is not { } segment ? "track segment " + Segment + " is missing."
        : Phase != null && !segment.Phases.Contains(Phase, StringComparer.Ordinal)
            ? "track segment " + Segment + " has no build phase " + Phase + "."
        : null;

    internal bool Shows(SegmentBuild? build) =>
        build is not { } segment
        || Problem(build) != null
        || segment.Appeared
            && Moment switch
            {
                LinkMoment.TrackAppears => true,
                LinkMoment.BuildPhase => !segment.Unfinished.Contains(Phase, StringComparer.Ordinal),
                _ => segment.Unfinished.Count == 0,
            };
}

internal sealed class NativeLink(string name, JToken source, MilestoneLink? link, string? error = null)
{
    internal const string Section = "nativeObjects";

    internal string Name { get; } = name;
    internal JToken Source { get; } = source;
    internal MilestoneLink? Link { get; } = link;
    internal string? Error { get; } = error;
}
