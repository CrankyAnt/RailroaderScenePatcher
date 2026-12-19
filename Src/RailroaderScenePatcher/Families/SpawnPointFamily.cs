// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Character;
using Game;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class SpawnPointFamily : UnityTargetWorld<ObjectState>, ISpawnPointPriorities
{
    public override FamilyId FamilyId => FamilyId.SpawnPoint;
    public override bool RegisterEarly => true;
    protected override string? DependencyText => null;
    protected override string OperationsText => SpawnPoints.Operations;
    protected override string? UnavailableRefusalText => "You can't edit scene spawn points.";
    protected override string? ExpectedComponent => SpawnPoints.Component;
    protected override string MissingTargetMessage => "The scene spawn point no longer exists.";
    protected override bool SyncPhysics => false;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var world = new SpawnPointFamily();
        context.Capabilities.SpawnPriorities = world;
        return new SpawnPointScene(world, Capability.Unchecked, context.GroundMasks);
    }

    protected override bool MatchesTarget(GameObject go) =>
        go.GetComponent<SpawnPoint>() != null && NativeSceneObjects.InScope(go);

    protected override Refusal? CheckTarget(GameObject? go)
    {
        if (!Loaded(go))
            return new Refusal(RefusalCode.Scene, "The scene containing this spawn point isn't loaded.");
        if (go.GetComponent<SpawnPoint>() == null)
            return new Refusal(RefusalCode.Structure, "This object has no scene spawn point.");
        return null;
    }

    protected override void ObserveExtra(
        Component target,
        FamilyObservationContext context,
        FamilyObservationDetails details
    )
    {
        context.Read(() =>
        {
            details.Bindings.AddRange(Bindings(target));
            details.Dependencies.Add(SpawnPoints.Dependency);
        });
    }

    protected override ObjectState ObserveObject(GameObject go) => ReadRootState(go);

    public IReadOnlyList<int> MapPriorities(string scene) =>
        Resources
            .FindObjectsOfTypeAll<SpawnPoint>()
            .Where(c =>
                c != null && Loaded(c.gameObject) && c.gameObject.scene.name == scene && !InModObject(c.transform)
            )
            .Select(c => c.priority)
            .ToArray();

    static bool InModObject(Transform t)
    {
        for (; t != null; t = t.parent)
            if (ModObjectWorld.IsModObject(t.gameObject))
                return true;
        return false;
    }

    static SpawnPoint Point(object spawnPoint)
    {
        var point = spawnPoint is GameObject go && go != null ? go.GetComponent<SpawnPoint>() : null;
        if (point == null)
            throw new InvalidOperationException("This object has no scene spawn point.");
        return point;
    }

    public int Priority(object spawnPoint) => Point(spawnPoint).priority;

    public void SetPriority(object spawnPoint, int priority)
    {
        Point(spawnPoint).priority = priority;
    }

    static Dictionary<Component, List<ObservedBinding>>? setupBindings;

    internal static void InvalidateSetups()
    {
        setupBindings = null;
    }

    internal static IEnumerable<ObservedBinding> Bindings(Component point)
    {
        var spawnPoint = point as SpawnPoint;
        var lines = new List<ObservedBinding>
        {
            SpawnPoints.NameBinding(point.gameObject.name),
            SpawnPoints.PriorityBinding(spawnPoint != null ? spawnPoint.priority : 0),
        };
        if (setupBindings == null)
        {
            var map = new Dictionary<Component, List<ObservedBinding>>();
            foreach (
                var setup in Resources
                    .FindObjectsOfTypeAll<SetupDescriptor>()
                    .Where(c => c != null && Loaded(c.gameObject) && c.gameObject.activeInHierarchy)
                    .OrderBy(c => c.GetInstanceID())
            )
            {
                if (setup.spawnPoint == null)
                    continue;
                var name = setup.identifier;
                var line = SpawnPoints.SetupBinding(String.IsNullOrWhiteSpace(name) ? setup.gameObject.name : name);
                if (line == null)
                    continue;
                if (!map.TryGetValue(setup.spawnPoint, out var list))
                    map[setup.spawnPoint] = list = new List<ObservedBinding>();
                list.Add(line);
            }
            setupBindings = map;
        }
        if (setupBindings.TryGetValue(point, out var found))
            lines.AddRange(found);
        return lines;
    }

    internal static int? NativeSpawnCount()
    {
        try
        {
            return MapSpawns.Shared?.Count;
        }
        catch
        {
            return null;
        }
    }
}
