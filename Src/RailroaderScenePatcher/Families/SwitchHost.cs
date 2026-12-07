// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Diverts the game's switch list slots to hidden SwitchStandIn objects, so the patcher decides the final activity.
    internal sealed class SwitchHost : IGameSwitchHost {
        sealed class Diversion {
            internal GameObject StandIn;
            internal GameSwitch Kinds;
            internal IReadOnlyList<KeyValuePair<IList, int>> Slots;
        }

        readonly Dictionary<GameObject, Diversion> diversions = new Dictionary<GameObject, Diversion>();

        internal GameSwitch Kinds(GameObject go) => diversions.TryGetValue(go, out var diversion) ? diversion.Kinds : GameSwitch.None;

        internal IEnumerable<GameObject> Held => diversions.Keys.ToArray();

        internal GameObject HeldBy(GameObject standIn) => diversions.FirstOrDefault(pair => pair.Value.StandIn == standIn).Key;

        public GameSwitch Switches(object node) => node is GameObject go && go != null ? GameSwitches.Kinds(go) : GameSwitch.None;

        public bool Active(object node) => ((GameObject)node).activeSelf;

        public void Divert(object node, bool choice, Action<bool> changed) {
            var go = (GameObject)node;
            var standIn = new GameObject("Scene Patcher switch stand-in") { hideFlags = HideFlags.HideAndDontSave };
            try {
                standIn.SetActive(choice);
                var forward = standIn.AddComponent<SwitchStandIn>();
                forward.Changed = changed;
                forward.Path = SceneHierarchy.PathOf(go.transform);
                // The diversion is recorded only once every list slot is diverted; a partial failure rolls back.
                var slots = SwitchSlots.Divert(GameSwitches.Lists(), go, standIn, out var kinds);
                diversions[go] = new Diversion { StandIn = standIn, Slots = slots, Kinds = kinds };
            } catch {
                Discard(standIn);
                throw;
            } finally {
                GameSwitches.Invalidate();
            }
        }

        public void Restore(object node) {
            if (!(node is GameObject go) || !diversions.TryGetValue(go, out var diversion)) return;
            diversions.Remove(go);
            SwitchSlots.Restore(diversion.Slots, go, diversion.StandIn);
            if (diversion.StandIn != null) Discard(diversion.StandIn);
            GameSwitches.Invalidate();
        }

        public void SetActive(object node, bool active) {
            ((GameObject)node).SetActive(active);
            Physics.SyncTransforms();
        }

        public bool Alive(object node) => node is GameObject go && go != null;

        internal void Unload() {
            foreach (var diversion in diversions.Values) {
                if (diversion.StandIn != null) UnityEngine.Object.Destroy(diversion.StandIn);
            }
            diversions.Clear();
        }

        // Stops the stand-in forwarding changes before it is destroyed at the end of the frame.
        static void Discard(GameObject standIn) {
            var forward = standIn.GetComponent<SwitchStandIn>();
            if (forward != null) forward.Changed = null;
            UnityEngine.Object.Destroy(standIn);
        }
    }
}
