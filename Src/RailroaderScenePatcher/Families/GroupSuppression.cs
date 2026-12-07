// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Scenery;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Disables a group whose separate parts must stay: the group keeps its hierarchy under game rules, while the
    // renderers, colliders, lights, piles, ground masks and pickable toggles of its members stop doing their work.
    internal sealed class GroupSuppression {
        // The undo action of each suppressed member, per group; shared by every world.
        static readonly Dictionary<GameObject, Dictionary<Component, Action>> suppressed =
            new Dictionary<GameObject, Dictionary<Component, Action>>();

        // The groups this world suppressed.
        readonly HashSet<GameObject> groups = new HashSet<GameObject>();

        internal static bool IsSuppressed(GameObject root) => suppressed.ContainsKey(root);

        internal static bool Suppressed(GameObject root, Component member) =>
            suppressed.TryGetValue(root, out var restores) && restores.ContainsKey(member);

        internal bool Holds(GameObject root) => groups.Contains(root);

        // Suppresses the members outside separate parts, and gives back the members that became separate.
        internal void Suppress(GameObject root) {
            if (!suppressed.TryGetValue(root, out var restores)) {
                suppressed.Add(root, restores = new Dictionary<Component, Action>());
                groups.Add(root);
            }
            var released = restores.Keys
                .Where(member => member == null || GroupMembership.SeparateFrom(root.transform, member.transform))
                .ToArray();
            foreach (var member in released) {
                restores[member]();
                restores.Remove(member);
            }
            foreach (var member in root.GetComponentsInChildren<Component>(true)) {
                if (member == null || restores.ContainsKey(member)) continue;
                if (GroupMembership.SeparateFrom(root.transform, member.transform)) continue;
                SuppressMember(member, restores);
            }
            Physics.SyncTransforms();
        }

        static void SuppressMember(Component member, Dictionary<Component, Action> restores) {
            switch (member) {
                case Renderer draw when !draw.forceRenderingOff:
                    restores.Add(draw, () => {
                        if (draw != null) draw.forceRenderingOff = false;
                    });
                    draw.forceRenderingOff = true;
                    break;
                case Collider shape when shape.enabled:
                    restores.Add(shape, () => {
                        if (shape != null) shape.enabled = true;
                    });
                    shape.enabled = false;
                    break;
                case Behaviour behaviour when behaviour.enabled && Suppressible(behaviour):
                    restores.Add(behaviour, () => {
                        if (behaviour != null) behaviour.enabled = true;
                    });
                    behaviour.enabled = false;
                    break;
            }
        }

        static bool Suppressible(Behaviour behaviour) {
            var type = behaviour.GetType().FullName;
            return behaviour is Light
                || behaviour is BulkScenery
                || SceneObjectRules.HoldsGroundMask(new[] { type })
                || type == CommandBand.PickableToggle;
        }

        internal void Restore(GameObject root) {
            if (!suppressed.TryGetValue(root, out var restores)) return;
            foreach (var restore in restores.Values) restore();
            suppressed.Remove(root);
            groups.Remove(root);
            Physics.SyncTransforms();
        }

        // Restores every group this world suppressed; a failing group is logged and the others still restore.
        internal void RestoreAll() {
            foreach (var root in groups.ToArray()) {
                try {
                    Restore(root);
                } catch (Exception e) {
                    var message = $"The patcher couldn't restore the activity of a scene object group. {PatcherLog.ReportToAuthor}";
                    PatcherLog.Warning(message, e);
                }
            }
        }
    }
}
