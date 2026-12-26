// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class SegmentMomentChoice(ScenePatcherUi ui, Action beginPick)
{
    MilestoneLink? moment;

    internal string? Segment { get; private set; }
    internal bool Picking { get; set; }

    internal bool TakePick(ConfirmedSelection? picked)
    {
        if (!Picking)
            return false;
        Picking = false;
        Segment = picked?.Identity.Identifier ?? Segment;
        return true;
    }

    internal void Clear()
    {
        Segment = null;
        moment = null;
    }

    internal MilestoneLink? Draw(
        UIPanelBuilder builder,
        IReadOnlyList<(string Id, string Label, LinkableSegment? Track)> segments,
        string? id,
        MilestoneLink? current,
        string? block,
        string? pickBlock
    )
    {
        var chosen = segments.ToList().FindIndex(option => option.Id == id);
        if (segments.Count < 2)
            ScenePatcherUi.Field(
                builder,
                "Track segment",
                segments.Select(option => option.Label).FirstOrDefault() ?? "None"
            );
        else
            ui.Choice(
                builder,
                "Track segment",
                "The object follows the construction of this segment.",
                segments.Select(option => option.Label),
                chosen,
                block,
                index => Segment = segments[index].Id
            );
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Track",
                    "Select a track segment in the world and click Confirm.",
                    pickBlock,
                    beginPick,
                    "Choose a track segment"
                ),
            },
            null
        );
        if (chosen < 0 || segments[chosen].Track is not { } track)
            return null;
        if (track.Moments.Count == 0)
        {
            ScenePatcherUi.PlainLabel(
                builder,
                "This segment is always present, so it has no moment to choose. Choose a segment that appears or is built during a milestone."
            );
            return null;
        }
        var link = track.Moments.FirstOrDefault(option => option.SameMoment(moment ?? current))
            ?? (track.Moments.Count == 1 ? track.Moments[0] : null);
        ui.Choice(
            builder,
            "Moment",
            "The object shows from this moment. The moments are listed in the order in which the game builds the segment.",
            track.Moments.Select(option => option.MomentLabel),
            track.Moments.ToList().FindIndex(option => ReferenceEquals(option, link)),
            block,
            index => moment = track.Moments[index]
        );
        return link;
    }
}
