// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Mow;
using Game.Progression;
using Game.State;
using Newtonsoft.Json.Linq;
using Track;

namespace GamePilot;

// Milestones, build phases, track states and map features. Direct calls: prerequisites, cost and work trains are skipped.
static class Milestones
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    static Milestone Named(JObject q)
    {
        var id = Request.Text(q, "target");
        var all = Progression.Shared != null ? Progression.Shared.Milestones : null;
        if (all == null)
            throw new InvalidOperationException("no milestones here (Company railroad only)");
        return all.FirstOrDefault(m => m.Identifier == id)
            ?? throw new InvalidDataException(
                $"no milestone {id}; have {string.Join(", ", all.Select(m => m.Identifier))}"
            );
    }

    static void Begin(Milestone milestone)
    {
        var start = typeof(Progression).GetMethod("StartMilestone", Private)
            ?? throw new MissingMethodException("Progression.StartMilestone");
        start.Invoke(Progression.Shared, new object[] { milestone });
    }

    internal static JObject Start(JObject q)
    {
        StateManager.AssertIsHost();
        var milestone = Named(q);
        if (milestone.State != MilestoneState.NotStarted)
            throw new InvalidOperationException($"{milestone.Identifier} is {milestone.State}");
        Begin(milestone);
        return new JObject { ["line"] = $"started {milestone.Identifier} '{milestone.Title}': {milestone.State}" };
    }

    internal static JObject Complete(JObject q)
    {
        StateManager.AssertIsHost();
        var milestone = Named(q);
        if (!(milestone is DeliveryMilestone))
            throw new InvalidOperationException(
                $"{milestone.Identifier} is not a delivery milestone; finish its phases"
            );
        if (milestone.State == MilestoneState.Completed)
            throw new InvalidOperationException($"{milestone.Identifier} is already completed");
        if (milestone.State == MilestoneState.NotStarted)
            Begin(milestone);
        milestone.DebugAdvance();
        return new JObject { ["line"] = $"completed {milestone.Identifier} '{milestone.Title}': {milestone.State}" };
    }

    // The track segments and track groups of the request.
    internal static List<TrackSegment> Segments(JObject q)
    {
        var list = Request
            .Texts(q, "segment")
            .Select(id => Graph.Shared.GetSegment(id) ?? throw new InvalidDataException("no track segment " + id))
            .ToList();
        foreach (var group in Request.Texts(q, "group"))
        {
            var found = Graph.Shared.SegmentsInGroups(new[] { group }, includeGroupDisabled: true).ToList();
            if (found.Count == 0)
                throw new InvalidDataException("no segments in track group " + group);
            list.AddRange(found);
        }
        return list.Distinct().ToList();
    }

    internal static List<string> Phases(TrackConstructionState state) =>
        Order().Where(p => (state & p) != 0).Select(p => p.ToString()).ToList();

    static IEnumerable<TrackConstructionState> Order() =>
        Profile().constructionRequirements.Select(r => r.constructionState);

    internal static TrackMaintenanceProfile Profile() =>
        (TrackMaintenanceProfile)(
            typeof(TrackConditionController).GetField("profile", Private)?.GetValue(TrackConditionController.Shared)
            ?? throw new MissingFieldException("TrackConditionController.profile")
        );

    static JObject Changed(List<TrackSegment> segments, Func<TrackSegment, TrackConstructionState> target, string what)
    {
        var changed = 0;
        foreach (var s in segments)
        {
            var state = target(s);
            if (state == s.ConstructionState)
                continue;
            TrackConditionController.Shared.SetConstructionState(s, state);
            changed++;
        }
        return new JObject
        {
            ["changed"] = changed,
            ["line"] = $"{what}: changed {changed} of {segments.Count} segments",
        };
    }

    // Target: next, all or the name of a phase.
    internal static JObject BuildPhase(JObject q)
    {
        StateManager.AssertIsHost();
        var segments = Segments(q);
        if (segments.Count == 0)
            throw new InvalidDataException("name a segment or a group");
        var phase = Request.Text(q, "target");
        if (phase.Equals("all", StringComparison.OrdinalIgnoreCase))
            return Changed(segments, _ => TrackConstructionState.Complete, "finished all phases");
        TrackConstructionState bits;
        if (phase.Equals("next", StringComparison.OrdinalIgnoreCase))
        {
            bits = Order().FirstOrDefault(p => segments.Any(s => (s.ConstructionState & p) != 0));
            if (bits == 0)
                throw new InvalidOperationException("nothing left to build");
        }
        else
            bits = Flags(phase);
        return Changed(segments, s => s.ConstructionState & ~bits, "finished " + bits);
    }

    // The Track window's Set State. Target: NotStarted, Cleared, Ballasted, Tied, Complete or flags.
    internal static JObject TrackState(JObject q)
    {
        StateManager.AssertIsHost();
        var segments = Segments(q);
        if (segments.Count == 0)
            throw new InvalidDataException("name a segment or a group");
        var text = Request.Text(q, "target");
        const TrackConstructionState rails = TrackConstructionState.NeedsRails,
            ties = TrackConstructionState.NeedsTies,
            ballast = TrackConstructionState.NeedsBallast;
        Func<TrackSegment, TrackConstructionState> target;
        switch (text.ToLowerInvariant())
        {
            case "notstarted":
                target = TrackConditionController.GetUnconstructedState;
                break;
            case "cleared":
                target = _ => rails | ties | ballast;
                break;
            case "ballasted":
                target = _ => rails | ties;
                break;
            case "tied":
                target = _ => rails;
                break;
            default:
                var flags = Flags(text);
                target = _ => flags;
                break;
        }
        return Changed(segments, target, "state " + text);
    }

    static TrackConstructionState Flags(string text) =>
        Enum.TryParse(text, true, out TrackConstructionState value) && !int.TryParse(text, out _)
            ? value
            : throw new InvalidDataException(
                $"unknown phase or state '{text}'; use {string.Join(", ", Enum.GetNames(typeof(TrackConstructionState)))}"
            );

    // As a tick in the View window of the Map Editor.
    internal static JObject Feature(JObject q)
    {
        StateManager.AssertIsHost();
        var manager = MapFeatureManager.Shared;
        var id = Request.Text(q, "target");
        if (manager.AvailableFeatures.All(f => f.identifier != id))
            throw new InvalidDataException(
                $"no map feature {id}; have {string.Join(", ", manager.AvailableFeatures.Select(f => f.identifier))}"
            );
        var on = !Request.On(q, "off");
        manager.SetFeatureEnables(new Dictionary<string, bool> { [id] = on });
        return new JObject { ["line"] = $"map feature {id} {(on ? "on" : "off")}" };
    }
}
