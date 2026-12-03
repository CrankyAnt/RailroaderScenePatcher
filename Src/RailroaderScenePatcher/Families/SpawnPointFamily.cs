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
    // Native operations, priorities, and inventory registration for the Spawn point family (Character.SpawnPoint).
    // The game reads a spawn point's transform when it starts, rescues or teleports a player.
    internal sealed class SpawnPointFamily : UnityTargetWorld<ObjectState>, ISpawnPointPriorities {
        public override FamilyId FamilyId => FamilyId.SpawnPoint;
        public override string Structure => SpawnPoints.Structure;
        public override string UnavailableLogPrefix => "The patcher couldn't prepare to change spawn points: ";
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

        // The priorities of the scene's loaded map spawn points, enabled or not; the patcher's mod objects are left out.
        public IReadOnlyList<int> MapPriorities(string scene) =>
            Resources.FindObjectsOfTypeAll<SpawnPoint>().Where(c => c != null && Loaded(c.gameObject) && c.gameObject.scene.name == scene && !InModObject(c.transform))
                .Select(c => c.priority).ToArray();

        static bool InModObject(Transform t) { for (; t != null; t = t.parent) if (ModObjectWorld.IsModObject(t.gameObject)) return true; return false; }

        static SpawnPoint Point(object spawnPoint) =>
            (spawnPoint as GameObject)?.GetComponent<SpawnPoint>() ?? throw new InvalidOperationException("This object has no scene spawn point.");

        public int Priority(object spawnPoint) => Point(spawnPoint).priority;
        public void SetPriority(object spawnPoint, int priority) { Point(spawnPoint).priority = priority; }

        // The binding lines of a spawn point for the inventory: its name, its priority and every start setup the game
        // can use that names it.
        internal static IEnumerable<string> Bindings(Component point) {
            var spawnPoint = point as SpawnPoint;
            var lines = new List<string> {
                SpawnPoints.NameBinding(point.gameObject.name),
                SpawnPoints.PriorityBinding(spawnPoint != null ? spawnPoint.priority : 0)
            };
            foreach (var setup in Resources.FindObjectsOfTypeAll<SetupDescriptor>().Where(c => c != null && Loaded(c.gameObject) && c.gameObject.activeInHierarchy).OrderBy(c => c.GetInstanceID())) {
                if (ReferenceEquals(setup.spawnPoint, point)) {
                    var name = setup.identifier;
                    var line = SpawnPoints.SetupBinding(String.IsNullOrWhiteSpace(name) ? setup.gameObject.name : name);
                    if (line != null) lines.Add(line);
                }
            }
            return lines;
        }

        // How many spawns the loaded map's data declares, or null when that cannot be read.
        internal static int? NativeSpawnCount() {
            try { return MapSpawns.Shared?.Count; }
            catch { return null; }
        }
    }
}
