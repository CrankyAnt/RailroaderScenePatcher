// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class LinkDraft(ScenePatcherUi ui, Action beginPick)
{
    MilestoneLink? moment;
    bool? completion;
    string? delivery;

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
        completion = null;
        delivery = null;
    }

    internal bool DrawSource(UIPanelBuilder builder, bool completes)
    {
        completes = completion ?? completes;
        ui.TwoSegmentSwitch(
            builder,
            "Track segment",
            !completes,
            () => completion = false,
            "Show the object starting at a moment in a track segment's construction.",
            "Delivery milestone",
            completes,
            () => completion = true,
            "Show the object when the player completes a delivery milestone.",
            compact: true
        );
        return completes;
    }

    internal MilestoneLink? DrawDelivery(
        UIPanelBuilder builder,
        IReadOnlyList<(string Id, string Name)> deliveries,
        MilestoneLink? current,
        bool faulty,
        string? block
    )
    {
        if (deliveries.Count == 0)
        {
            ScenePatcherUi.PlainLabel(builder, "This map has no delivery milestones.");
            return null;
        }
        var kept = current?.Moment == LinkMoment.Completed ? current : null;
        var id = delivery ?? kept?.Source;
        var chosen = deliveries.ToList().FindIndex(option => option.Id == id);
        ui.Choice(
            builder,
            "Delivery milestone",
            "The object shows when the player completes this milestone.",
            deliveries.Select(option => option.Name),
            chosen,
            block,
            index => delivery = deliveries[index].Id
        );
        return chosen < 0 ? null
            : kept?.Source == id && !faulty ? kept
            : MilestoneLink.Completed(deliveries[chosen].Id, null);
    }

    internal MilestoneLink? DrawSegment(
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
                "The object shows based on this segment's construction.",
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
                    "Select a track segment"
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
                "This segment is always present, so it has no moment to select. Select a segment that appears or is built during a milestone."
            );
            return null;
        }
        var link = track.Moments.FirstOrDefault(option => option.SameMoment(moment ?? current))
            ?? (track.Moments.Count == 1 ? track.Moments[0] : null);
        ui.Choice(
            builder,
            "Moment",
            "The object shows from this moment on. Moments are listed in the order the game builds the segment.",
            track.Moments.Select(option => option.MomentLabel),
            track.Moments.ToList().FindIndex(option => ReferenceEquals(option, link)),
            block,
            index => moment = track.Moments[index]
        );
        return link;
    }
}
