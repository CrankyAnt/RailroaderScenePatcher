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
using RailroaderScenePatcher.Core.Scene;

class FakeSpawn
{
    public double[] Position =  { 4194.8, 645.5, -3139.2 },
        Rotation =  { 0, 0, 0, 1 };
    public bool Active = true;
}

sealed class FakeSpawnWorld : FakeTargetWorld<ObjectState>
{
    public bool DriftOnPlacement,
        KeepDrift;

    public FakeSpawnWorld()
    {
        Origin = 1000;
        RequiredScene = "level4";
    }

    public override ObjectState Observe(object target)
    {
        var spawn = (FakeSpawn)target;
        return new ObjectState(new Placement(ToMap(spawn.Position), (double[])spawn.Rotation.Clone()), spawn.Active);
    }

    protected override void ApplyActive(object target, bool active) => ((FakeSpawn)target).Active = active;

    protected override void ApplyPlacement(object target, Placement placement)
    {
        var spawn = (FakeSpawn)target;
        spawn.Position = ToScene(placement.Position);
        spawn.Rotation = (double[])placement.Rotation.Clone();
        if (DriftOnPlacement)
        {
            spawn.Position[1] += 3;
            DriftOnPlacement = KeepDrift;
        }
    }
}
