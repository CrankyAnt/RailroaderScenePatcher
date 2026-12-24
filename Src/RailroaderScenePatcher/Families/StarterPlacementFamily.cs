// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Progression;
using Game.State;
using Helpers;
using Model;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class StarterPlacementFamily : TrackMarkerFamily, IStarterPlacementWorld
{
    StarterSetups? setups;
    int setupsFrame = -1;

    public override FamilyId FamilyId => FamilyId.StarterPlacement;
    public override bool RegisterEarly => true;
    public override bool MovesGroundMasks => false;
    protected override bool AllowStarterScope => true;

    StarterPlacementFamily(bool checkPrerequisites)
        : base(checkPrerequisites) { }

    internal static new StarterPlacementFamily Descriptor() => new StarterPlacementFamily(checkPrerequisites: false);

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var world = new StarterPlacementFamily(checkPrerequisites: true) { KnownReferrers = context.KnownReferrers };
        return new StarterPlacementScene(world, Capability.Unchecked);
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details)
    {
        details.Structure = Structure;
        details.Operations = StarterPlacements.Operations;
    }

    public StarterSetups Setups()
    {
        if (InMarkerCheck)
            return ReadStarterSetups(VisibleForCheck);
        if (setupsFrame == Time.frameCount && setups != null)
            return setups;
        try
        {
            setups = StarterSetups();
        }
        catch (Exception e)
        {
            setups = Core.Families.StarterSetups.Unreadable(PatcherLog.Reason(e, useBaseException: true));
        }
        setupsFrame = Time.frameCount;
        return setups;
    }

    protected override bool Belongs(GameObject g)
    {
        if (g.GetComponent<TrackCurveMeshBuilder>() != null)
            return false;
        var m = g.GetComponent<TrackMarker>();
        return m != null && Setups().Use(m) == StarterUse.Used;
    }

    public object Marker(object target) => MarkerOf(target);

    public void SetWreck(StarterCarPlacement placement, bool value)
    {
        var handle = placement?.Handle
            ?? throw new InvalidOperationException("The game's car placement is unavailable");
        if (!(handle is SetupDescriptor.CarPlacement carPlacement))
            throw new InvalidOperationException(
                "The car placement has an unexpected type. Expected " + typeof(SetupDescriptor.CarPlacement).FullName
            );
        setupsFrame = -1;
        carPlacement.wreck = value;
    }

    public TrackLocation? PlacementLocation(object marker) =>
        marker is Component c && c != null ? Location(c.gameObject) : null;

    public override string? PatternProblem(object target)
    {
        var go = target as GameObject;
        if (!VisibleForCheck(go))
            return "The starter placement marker's scene isn't loaded";
        return ConsumersRefusal(
            go,
            SingleMarker(go),
            CurrentReferrers(),
            null,
            (owner, field) => owner is TrackRelativePosition c && c.gameObject == go && field == "_marker",
            groupActivityRefusal: "The track group switches the starter placement marker on and off. The patcher can't edit this marker",
            setupCheck: marker =>
                Setups().Use(marker) != StarterUse.Used
                    ? new Refusal(RefusalCode.Structure, StarterPlacements.NoReader)
                    : null
        )?.Detail;
    }

    public double CutLength(IReadOnlyList<string> cars)
    {
        var built = StateManager.DescriptorsForIdentifiers(cars.ToArray());
        return ConsistLength.OfDescriptors(built);
    }

    static T Walk<T>(Func<T> step)
    {
        try
        {
            return step();
        }
        catch (StarterTrackException)
        {
            throw;
        }
        catch (EndOfTrack)
        {
            throw new StarterTrackException("Not enough track.");
        }
        catch (SwitchAgainstMovement)
        {
            throw new StarterTrackException("A switch is lined against the direction of travel.");
        }
        catch (Exception e)
        {
            throw new StarterTrackException(
                "The patcher couldn't trace the track for car placement: " + e.Message,
                StarterCutFindingKind.Unchecked
            );
        }
    }

    static TrackSegment? Segment(string id) => Walk<TrackSegment?>(() => Graph().GetSegment(id));

    static Location NativeLocation(TrackLocation at)
    {
        var segment = Segment(at.Segment) ?? throw new StarterTrackException("No track at that location.");
        return Walk(() =>
            new Location(segment, (float)at.Distance, at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B)
        );
    }

    static TrackLocation Of(Location native) =>
        Walk(() =>
        {
            var segment = native.segment ?? throw new StarterTrackException("No track at that location.");
            return new TrackLocation(segment.id, native.end == TrackSegment.End.A ? "a" : "b", native.distance);
        });

    public TrackLocation Move(TrackLocation from, double distance)
    {
        var start = NativeLocation(from);
        return Of(Walk(() => Graph().LocationByMoving(start, (float)distance, true, false)));
    }

    public string? Unplaceable(TrackLocation at)
    {
        var segment = Segment(at.Segment);
        if (segment == null)
            return "No track at that location.";
        return Walk(() => segment.Available) ? null : "Track not available.";
    }

    public double[] Position(TrackLocation at)
    {
        var native = NativeLocation(at);
        var p = Walk(() => Graph().GetPosition(native));
        if (Single.IsNaN(p.x + p.y + p.z) || Single.IsInfinity(p.x + p.y + p.z))
            throw new StarterTrackException("The track has no finite position at " + at.Display + ".");
        return new double[] { p.x, p.y, p.z };
    }
}
