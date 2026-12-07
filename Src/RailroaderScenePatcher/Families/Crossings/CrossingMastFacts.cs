// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Audio;
using Helpers.Culling;
using KeyValue.Runtime;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Reads what the mast pattern checks about a crossing light object and its surroundings.
    internal static class CrossingMastFacts {
        internal static MastFacts Read(GameObject go) {
            var owner = CrossingDeviceWorld.ControllerOf(go);
            var nearest = NearestKeyValueObject(go);
            var facts = new MastFacts {
                MissingScript = go.GetComponentsInChildren<Component>(true).Any(c => c == null),
                BelowController = owner != null && nearest != null && nearest.gameObject == owner,
                Controllers = CrossingDeviceWorld.All<GradeCrossingController>(go).Length,
                KeyValueObjects = CrossingDeviceWorld.All<KeyValueObject>(go).Length,
                Spans = CrossingDeviceWorld.All<TrackSpan>(go).Length,
                Cullers = CrossingDeviceWorld.All<GameObjectCuller>(go).Length,
                Bells = CrossingDeviceWorld.All<IntegerLoopingPlayer>(go).Length,
                Rigidbodies = go.GetComponentsInChildren<Rigidbody>(true).Length,
                SharedPath = SharedPathCount(go),
            };
            var own = go.GetComponents<KeyValueLampMaterialController>()
                .Where(c => c != null)
                .ToArray();
            foreach (var lamp in own) facts.Lamps.Add(LampOf(go, lamp));
            facts.LampsBelow = own.Length == 0 ? 0 : CrossingDeviceWorld.All<KeyValueLampMaterialController>(go).Length - own.Length;
            // Sibling gates under mast parent that lie outside this light object.
            var above = go.transform.parent;
            var beside = own.Length != 0 && above != null && above.gameObject != owner;
            if (beside) facts.GatesBeside = GatesOutside(go, above.gameObject);
            foreach (var gate in CrossingDeviceWorld.All<KeyValueBoolAnimator>(go)) {
                facts.Gates.Add(new GateFacts { Name = gate.name, Key = gate.key });
            }
            facts.FollowsTrackGroup = Followers(go, owner).Any(TrackMarkerAccess.FollowsTrackGroup);
            return facts;
        }

        static KeyValueObject NearestKeyValueObject(GameObject go) {
            KeyValueObject nearest = null;
            for (var t = go.transform; t != null && nearest == null; t = t.parent) nearest = t.GetComponent<KeyValueObject>();
            return nearest;
        }

        // How many loaded objects share the path of this one and hold a mast light or gate.
        static int SharedPathCount(GameObject go) {
            return SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform))
                .Count(held => held != null && HoldsMastPart(held));
        }

        static bool HoldsMastPart(GameObject held) {
            return held.GetComponent<KeyValueLampMaterialController>() != null || held.GetComponent<KeyValueBoolAnimator>() != null;
        }

        static LampFacts LampOf(GameObject go, KeyValueLampMaterialController lamp) {
            var targets = lamp.targetObjects ?? Array.Empty<GameObject>();
            var outside = targets.Count(t => t != null && !Inside(go, t));
            return new LampFacts { Name = lamp.name, Key = lamp.key, OutsideTargets = outside };
        }

        static int GatesOutside(GameObject go, GameObject above) {
            return CrossingDeviceWorld.All<KeyValueBoolAnimator>(above).Count(g => !Inside(go, g.gameObject));
        }

        // The track followers on the object and on its ancestors below the controller.
        static List<TrackRelativePosition> Followers(GameObject go, GameObject owner) {
            var followers = CrossingDeviceWorld.All<TrackRelativePosition>(go).ToList();
            for (var t = go.transform.parent; t != null && (owner == null || t.gameObject != owner); t = t.parent) {
                followers.AddRange(t.GetComponents<TrackRelativePosition>().Where(c => c != null));
            }
            return followers;
        }

        static bool Inside(GameObject root, GameObject child) => child != null && child.transform.IsChildOf(root.transform);
    }
}
