// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.Text;
using System;
using Game.Mow;
using Game.Progression;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Finds the objects the game switches on or off in the loaded scenes: track construction, progression controllers
    // and map features. In Railroader 0.6.3 these are TrackConstructionScenery entries,
    // ProgressionEntityObjectController (Awake and IndustriesDidChange) and MapFeature.gameObjectsEnableOnUnlock.
    internal static class GameSwitches {
        // The switch components of the loaded scenes, kept until the loaded scenes change.
        static readonly Dictionary<Type, Component[]> loaded = new Dictionary<Type, Component[]>();
        static string loadedScenes;
        static int scenesFrame = -1;
        // The switched objects of the current frame, with the kinds of switch that reach each.
        static Dictionary<GameObject, GameSwitch> targets;
        static int targetsFrame = -1;

        internal static string MembersProblem {
            get {
                if (SceneryAccess.HasProgressionLists) return null;
                var report = PatcherLog.ReportToAuthor;
                return $"The patcher can't read which objects the game's progression controllers switch on or off. {report}";
            }
        }

        // Rail bridge top objects carry the construction switches and construction segments.
        internal static bool RailBridgeRoot(GameObject go) {
            var verdict = SceneVerdicts.VerdictOf(go);
            return verdict?.Disposition == GroupDisposition.Group && verdict.Bridge == BridgeKind.Rail;
        }

        // The kinds of switch that reach the object, including diverted objects whose switches now hold stand-ins.
        internal static GameSwitch Kinds(GameObject go) {
            if (go == null) return GameSwitch.None;
            var listed = Targets().TryGetValue(go, out var kinds) ? kinds : GameSwitch.None;
            return listed | (WorldActivity.Diversions?.Kinds(go) ?? GameSwitch.None);
        }

        internal static bool Switched(GameObject go) => Kinds(go) != GameSwitch.None;

        // All switched objects at or below root, diverted ones included.
        internal static IEnumerable<object> Nodes(GameObject root) {
            var diverted = WorldActivity.Diversions?.Held ?? Enumerable.Empty<GameObject>();
            return Targets().Keys
                .Concat(diverted)
                .Where(go => go != null && go.transform.IsChildOf(root.transform))
                .Distinct()
                .Cast<object>()
                .ToArray();
        }

        // Forgets the switched objects of this frame after a diversion changed the game's lists.
        internal static void Invalidate() => targets = null;

        // The live game arrays and lists, so SwitchHost can divert their slots to stand-ins.
        internal static IEnumerable<KeyValuePair<IList, GameSwitch>> Lists() {
            foreach (var controller in LoadedOf<TrackConstructionScenery>()) {
                if (controller.entries == null) continue;
                foreach (var entry in controller.entries) {
                    if (entry.targets != null) yield return new KeyValuePair<IList, GameSwitch>(entry.targets, GameSwitch.Construction);
                }
            }
            if (SceneryAccess.HasProgressionLists) {
                foreach (var controller in LoadedOf<ProgressionEntityObjectController>()) {
                    var on = SceneryAccess.ActiveOnProgressionEnabled(controller);
                    if (on != null) yield return new KeyValuePair<IList, GameSwitch>(on, GameSwitch.Progression);
                    var off = SceneryAccess.InactiveOnProgressionEnabled(controller);
                    if (off != null) yield return new KeyValuePair<IList, GameSwitch>(off, GameSwitch.Progression);
                }
            }
            foreach (var feature in LoadedOf<MapFeature>()) {
                var unlocks = feature.gameObjectsEnableOnUnlock;
                if (unlocks != null) yield return new KeyValuePair<IList, GameSwitch>(unlocks, GameSwitch.MapFeature);
            }
        }

        // The segment IDs, missing ones included, of the TrackConstructionScenery that controls the object.
        internal static string[] ConstructionSegmentsOf(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform; t != null; t = t.parent) {
                var controller = t.GetComponent<TrackConstructionScenery>();
                if (controller == null) continue;
                return controller.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable.");
            }
            return null;
        }

        internal static IEnumerable<T> LoadedOf<T>() where T : Component {
            var type = typeof(T);
            if (scenesFrame != Time.frameCount) {
                scenesFrame = Time.frameCount;
                var scenes = ScenesKey();
                if (scenes != loadedScenes) {
                    loadedScenes = scenes;
                    loaded.Clear();
                }
            }
            if (!loaded.TryGetValue(type, out var found) || found.Any(c => c == null)) {
                loaded[type] = found = Resources.FindObjectsOfTypeAll<T>()
                    .Where(c => c != null && SceneHierarchy.Loaded(c.gameObject))
                    .Cast<Component>()
                    .ToArray();
            }
            return found.Cast<T>();
        }

        static string ScenesKey() {
            var key = new StringBuilder();
            for (var i = 0; i < SceneManager.sceneCount; i++) {
                var scene = SceneManager.GetSceneAt(i);
                key.Append(scene.handle).Append(scene.isLoaded ? '+' : '-').Append(',');
            }
            return key.ToString();
        }

        static Dictionary<GameObject, GameSwitch> Targets() {
            if (targets != null && targetsFrame == Time.frameCount) return targets;
            var found = new Dictionary<GameObject, GameSwitch>();
            foreach (var list in Lists()) {
                foreach (var item in list.Key) {
                    if (!(item is GameObject target) || target == null) continue;
                    found.TryGetValue(target, out var kinds);
                    found[target] = kinds | list.Value;
                }
            }
            targetsFrame = Time.frameCount;
            return targets = found;
        }
    }
}
