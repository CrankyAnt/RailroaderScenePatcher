// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Character;
using Game;
using Game.Progression;
using HarmonyLib;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The scene spawn points (Character.SpawnPoint) in the loaded scenes. The game reads a spawn point's transform when
    // it starts, rescues or teleports a player, so a placement writes the transform and nothing else follows.
    internal sealed class SpawnPointWorld : ISpawnPointWorld, ISpawnPointPriorities {
        internal SpawnPointWorld() { }
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        static bool Loaded(GameObject g) => g != null && g.scene.IsValid() && g.scene.isLoaded;
        public IReadOnlyList<object> Find(string scene, string path) =>
            BoardScene.LoadedAt(scene, path).Where(g => Loaded(g) && g.GetComponent<SpawnPoint>() != null && NativeSceneObjects.ScopeExclusion(g) == null).Cast<object>().ToArray();
        public string Refusal(object target) => Problem(target as GameObject);
        // Why a spawn point cannot be edited now, or null. Shared with the inventory.
        internal static Refusal ProblemRefusal(GameObject go) {
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "The scene spawn point's scene isn't loaded.");
            if (go.GetComponent<SpawnPoint>() == null) return new Refusal(RefusalCode.Structure, "This object has no scene spawn point.");
            return null;
        }
        internal static string Problem(GameObject go) => ProblemRefusal(go)?.Detail;
        public ObjectState Observe(object target) {
            var go = (GameObject)target;
            var position = NativeInventory.MapPosition(go.transform); var rotation = go.transform.rotation;
            return new ObjectState(new Placement(new double[] { position.x, position.y, position.z }, new double[] { rotation.x, rotation.y, rotation.z, rotation.w }), go.activeSelf);
        }
        public void SetActive(object target, bool active) => ((GameObject)target).SetActive(active);
        public void SetPlacement(object target, Placement placement) {
            var go = (GameObject)target;
            var map = new Vector3(Checked(placement.Position[0]), Checked(placement.Position[1]), Checked(placement.Position[2]));
            var rotation = new Quaternion(Checked(placement.Rotation[0]), Checked(placement.Rotation[1]), Checked(placement.Rotation[2]), Checked(placement.Rotation[3]));
            var moves = NativeInventory.MovesWithOrigin(go.transform);
            var scene = NativeInventory.ScenePosition(map, moves);
            if ((NativeInventory.MapPosition(scene, moves) - map).sqrMagnitude > 0.0001f) throw new InvalidOperationException("Converting the position to scene coordinates and back changed the map coordinates.");
            go.transform.SetPositionAndRotation(scene, rotation);
        }
        // The priorities of the scene's loaded map spawn points, enabled or not; the patcher's mod objects are left out.
        public IReadOnlyList<int> MapPriorities(string scene) =>
            Resources.FindObjectsOfTypeAll<SpawnPoint>().Where(c => c != null && Loaded(c.gameObject) && c.gameObject.scene.name == scene && !InModObject(c.transform))
                .Select(c => c.priority).ToArray();
        static bool InModObject(Transform t) { for (; t != null; t = t.parent) if (ModObjectWorld.IsModObject(t.gameObject)) return true; return false; }
        SpawnPoint Point(object spawnPoint) => (spawnPoint as GameObject)?.GetComponent<SpawnPoint>() ?? throw new InvalidOperationException("This object has no scene spawn point.");
        public int Priority(object spawnPoint) => Point(spawnPoint).priority;
        public void SetPriority(object spawnPoint, int priority) { Point(spawnPoint).priority = priority; }
        static float Checked(double value) { var f = (float)value; if (Single.IsNaN(f) || Single.IsInfinity(f)) throw new InvalidOperationException("A coordinate exceeds the game's numeric precision."); return f; }
        // The binding lines of a spawn point for the inventory: its name, its priority and every start setup the game
        // can use that names it. The game finds setups with FindObjectsByType, so only setups active in the hierarchy
        // count, as for the starter placement markers. A setup without an identifier is named by its object.
        internal static IEnumerable<string> Bindings(Component point) {
            var spawnPoint = point as SpawnPoint;
            var lines = new List<string> { SpawnPoints.NameBinding(point.gameObject.name),
                SpawnPoints.PriorityBinding(spawnPoint != null ? spawnPoint.priority : 0) };
            foreach (var setup in Resources.FindObjectsOfTypeAll<SetupDescriptor>().Where(c => c != null && Loaded(c.gameObject) && c.gameObject.activeInHierarchy).OrderBy(c => c.GetInstanceID()))
                if (ReferenceEquals(setup.spawnPoint, point)) {
                    var name = setup.identifier;
                    var line = SpawnPoints.SetupBinding(String.IsNullOrWhiteSpace(name) ? setup.gameObject.name : name);
                    if (line != null) lines.Add(line);
                }
            return lines;
        }
        // How many spawns the loaded map's data declares, or null when that cannot be read. The game keeps them in
        // MapSpawns.Shared once the map loads, an empty collection for a map without a spawns section; before that it
        // is null, which is unknown, not zero.
        internal static int? NativeSpawnCount() {
            try { return MapSpawns.Shared?.Count; }
            catch { return null; }
        }
    }
    // Places the spawn points a new game reads before the mods' OnWorldLoad. GlobalGameManager.LoadMap calls
    // StateManager.ApplyNewGameSetup once the map scenes are loaded; it reads the start setup's spawn point transform for
    // a company with no cars and no balance, and right after it InitializeDefaultSpawnIfNeeded reads the first active
    // spawn point when neither that nor native spawns set the start. The prefix applies the spawn point modifications of
    // the applicable scene patch files first, through the engine's own execution; the world load applies every
    // modification again. It never skips the original, and any internal failure leaves the game's own start.
    internal static class NewGameStartHook {
        const string Id = "crankyant.scene-patcher.new-game-start";
        static HarmonyScope harmony;
        static EntryPoint owner;
        // Why the hook is not installed, or null.
        internal static string Error { get; private set; }
        internal static void Install(EntryPoint value) {
            owner = value;
            try {
                harmony = HarmonyHost.Install(Id, patcher => {
                    var method = TrackMarkerAccess.ApplyNewGameSetupMethod();
                    patcher.Patch(method, prefix: new HarmonyMethod(typeof(NewGameStartHook), nameof(Before)));
                });
            } catch (Exception e) { harmony = null; Error = "The patcher couldn't prepare to apply spawn point changes before a new game starts: " + PatcherLog.Reason(e, useBaseException: true); }
        }
        internal static void Remove() { harmony?.Dispose(); harmony = null; owner = null; }
        static void Before() {
            try { owner?.BeforeNewGameStart(); } catch { /* The game's own start stays. */ }
        }
    }
}
