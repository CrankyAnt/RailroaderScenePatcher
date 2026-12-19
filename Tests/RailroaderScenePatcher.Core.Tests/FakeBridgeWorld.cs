// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class FakeScenery
{
    internal static ColliderShape Box(params double[] size) =>
        new ColliderShape("UnityEngine.BoxCollider", false, 0, 0.01, center: new double[3], size: size);

    internal static ColliderShape Mesh(int mesh) =>
        new ColliderShape(
            "UnityEngine.MeshCollider",
            false,
            0,
            0.01,
            mesh: mesh,
            vertices: 24,
            convex: false,
            cooking: 0
        );

    internal static SeparateScenery Trestle(int id, params double[] position) => Trestle(id, position, null);

    internal static SeparateScenery Trestle(int id, double[] position, IEnumerable<string>? segments) =>
        new SeparateScenery(
            new[]
            {
                new TrestleState(
                    id,
                    "World/Trestle " + id,
                    0,
                    position,
                    new double[] { 0, 0, 0, 1 },
                    new double[] { 1, 1, 1 },
                    true,
                    true,
                    true,
                    true,
                    null,
                    12,
                    "beams"
                ),
            },
            segments == null
                ? null
                : new[]
                {
                    new ConstructionSceneryState(
                        id,
                        "World/Construction " + id,
                        new double[3],
                        new double[] { 0, 0, 0, 1 },
                        true,
                        true,
                        segments,
                        Array.Empty<ConstructionEntryState>()
                    ),
                }
        );
}

sealed class FakeCollider
{
    public required string Id;
    public required double[] Offset;
    public bool Enabled = true,
        ChainActive = true;
    public ColliderShape Shape = FakeScenery.Box(1, 1, 1);
}

sealed class FakeBridge
{
    static readonly double[] SteelOffset =  { 0.0, 2.0, 0.0 },
        AbutmentsOffset =  { 10.0, 0.0, 0.0 };
    public double[] Position =  { 50, 5, 7 },
        Rotation =  { 0, 0, 0, 1 };
    public bool Active = true,
        ParentActive = true;
    public List<FakeCollider> Colliders = new List<FakeCollider>
    {
        new FakeCollider { Id = "Steel#1", Offset = SteelOffset },
        new FakeCollider
        {
            Id = "Abutments#2",
            Offset = AbutmentsOffset,
            Shape = FakeScenery.Mesh(7),
        },
    };
}

sealed class FakeBridgeWorld : FakeTargetWorld<BridgeObservation>
{
    public double[] TrestlePosition = { 60, 4, 7 };
    public string[] Segments = { "a", "b" };
    public string[]? SegmentsOnPlacement;
    public bool DesyncOnPlacement,
        MoveTrestleOnPlacement,
        StaleBoundsOnPlacement,
        KeepDesync,
        KeepSegments;
    (FakeCollider Collider, double[] Offset)? desync;
    string[]? heldSegments;
    bool staleBounds;

    public FakeBridgeWorld()
    {
        Origin = 1000;
    }

    public override BridgeObservation Observe(object target)
    {
        var bridge = (FakeBridge)target;
        var colliders = bridge.Colliders.Select(c => new ColliderState(
            c.Id,
            c.Shape,
            c.Enabled,
            c.ChainActive,
            bridge.ParentActive && bridge.Active && c.ChainActive,
            c.Offset,
            new double[] { 0, 0, 0, 1 },
            !staleBounds
        ));
        return new BridgeObservation(
            new ObjectState(new Placement(ToMap(bridge.Position), (double[])bridge.Rotation.Clone()), bridge.Active),
            bridge.ParentActive && bridge.Active,
            colliders,
            FakeScenery.Trestle(1, TrestlePosition, Segments)
        );
    }

    protected override void ApplyActive(object target, bool active) => ((FakeBridge)target).Active = active;

    protected override void ApplyPlacement(object target, Placement placement)
    {
        var bridge = (FakeBridge)target;
        bridge.Position = ToScene(placement.Position);
        bridge.Rotation = (double[])placement.Rotation.Clone();
        if (desync is { } held && !KeepDesync)
        {
            held.Collider.Offset = held.Offset;
            desync = null;
        }
        staleBounds = StaleBoundsOnPlacement;
        StaleBoundsOnPlacement = false;
        if (DesyncOnPlacement && desync == null)
        {
            var collider = bridge.Colliders[0];
            desync = (collider, collider.Offset);
            collider.Offset = new[] { 3.0, 3.0, 3.0 };
            DesyncOnPlacement = false;
        }
        if (MoveTrestleOnPlacement)
            TrestlePosition = new[] { TrestlePosition[0] + 5, TrestlePosition[1], TrestlePosition[2] };
        if (SegmentsOnPlacement is { } changed)
        {
            heldSegments = Segments;
            Segments = changed;
            SegmentsOnPlacement = null;
        }
        else if (heldSegments is { } original && !KeepSegments)
        {
            Segments = original;
            heldSegments = null;
        }
    }
}
