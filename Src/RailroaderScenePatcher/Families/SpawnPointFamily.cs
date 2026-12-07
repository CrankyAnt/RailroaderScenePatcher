// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Character;
using Game.Progression;
using Game;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Spawn point family (Character.SpawnPoint read on start, rescue, and teleport).
    internal sealed class SpawnPointFamily : UnityTargetWorld<ObjectState>, ISpawnPointPriorities {
        public override FamilyId FamilyId => FamilyId.SpawnPoint;
        public override bool RegisterEarly => true;
        protected override string DependencyText => null;
        protected override string OperationsText => SpawnPoints.Operations;
        protected override string UnavailableRefusalText => "Scene spawn point editing is unavailable.";
        protected override string ExpectedComponent => SpawnPoints.Component;
        protected override string MissingTargetMessage => "The scene spawn point no longer exists.";
        protected override bool SyncPhysics => false;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new SpawnPointFamily();
            context.Capabilities.SpawnPriorities = world;
            return new SpawnPointScene(world, Capability.Unchecked, context.GroundMasks);
        }

        protected override bool MatchesTarget(GameObject go) =>
            go.GetComponent<SpawnPoint>() != null && NativeSceneObjects.ScopeExclusion(go) == null;

        protected override Refusal CheckTarget(GameObject go) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The scene spawn point's scene isn't loaded.");
            if (go.GetComponent<SpawnPoint>() == null) return new Refusal(RefusalCode.Structure, "This object has no scene spawn point.");
            return null;
        }

        protected override void ObserveExtra(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            context.Read(() => {
                details.Bindings.AddRange(Bindings(target));
                details.Dependencies.Add(SpawnPoints.Dependency);
            });
        }

        protected override ObjectState ObserveObject(GameObject go) => ReadRootState(go);

        public IReadOnlyList<int> MapPriorities(string scene) {
            bool InMap(SpawnPoint c) => c != null && Loaded(c.gameObject) && c.gameObject.scene.name == scene && !InModObject(c.transform);
            return Resources.FindObjectsOfTypeAll<SpawnPoint>()
                .Where(InMap)
                .Select(c => c.priority)
                .ToArray();
        }

        static bool InModObject(Transform t) {
            for (; t != null; t = t.parent) {
                if (ModObjectWorld.IsModObject(t.gameObject)) return true;
            }
            return false;
        }

        static SpawnPoint Point(object spawnPoint) {
            var point = (spawnPoint as GameObject)?.GetComponent<SpawnPoint>();
            return point ?? throw new InvalidOperationException("This object has no scene spawn point.");
        }

        public int Priority(object spawnPoint) => Point(spawnPoint).priority;
        public void SetPriority(object spawnPoint, int priority) => Point(spawnPoint).priority = priority;

        // Cached once per discovery so each SpawnPoint does not re-scan all SetupDescriptors.
        static Dictionary<Component, List<string>> setupBindings;
        internal static void InvalidateSetups() => setupBindings = null;

        internal static IEnumerable<string> Bindings(Component point) {
            var spawnPoint = point as SpawnPoint;
            var lines = new List<string> {
                SpawnPoints.NameBinding(point.gameObject.name),
                SpawnPoints.PriorityBinding(spawnPoint != null ? spawnPoint.priority : 0)
            };
            if (setupBindings == null) setupBindings = ReadSetupBindings();
            if (setupBindings.TryGetValue(point, out var found)) lines.AddRange(found);
            return lines;
        }

        // The setup binding lines of each spawn point that an active setup starts the player at.
        static Dictionary<Component, List<string>> ReadSetupBindings() {
            var map = new Dictionary<Component, List<string>>();
            var setups = Resources.FindObjectsOfTypeAll<SetupDescriptor>()
                .Where(c => c != null && Loaded(c.gameObject) && c.gameObject.activeInHierarchy)
                .OrderBy(c => c.GetInstanceID());
            foreach (var setup in setups) {
                if (setup.spawnPoint == null) continue;
                var name = String.IsNullOrWhiteSpace(setup.identifier) ? setup.gameObject.name : setup.identifier;
                var line = SpawnPoints.SetupBinding(name);
                if (line == null) continue;
                if (!map.TryGetValue(setup.spawnPoint, out var list)) {
                    list = new List<string>();
                    map[setup.spawnPoint] = list;
                }
                list.Add(line);
            }
            return map;
        }

        internal static int? NativeSpawnCount() {
            try {
                return MapSpawns.Shared?.Count;
            } catch {
                return null;
            }
        }
    }
}
