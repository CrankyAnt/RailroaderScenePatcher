// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The activity of scene objects in the loaded world: the own culling of moved parts and the shared arbitration of
    // construction, progression and map-feature switches. One world holds this state at a time, so the inventory, the
    // inspector and every family share one view of it.
    internal static class WorldActivity {
        // The state a world took; GroupWorld returns it to the game when the world is disposed.
        internal sealed class Lease {
            internal Lease(PartCullingHost host, PartCullingController culling, GameSwitchActivity switches) {
                Host = host;
                Culling = culling;
                Switches = switches;
            }

            internal PartCullingHost Host { get; }
            internal PartCullingController Culling { get; }
            internal GameSwitchActivity Switches { get; }
        }

        static PartCullingHost host;
        static PartCullingController culling;
        static GameSwitchActivity switches;
        static SwitchHost switchHost;
        static readonly LogOnce tickFailures = new LogOnce();

        // Releases the previous world's state before the next world's state starts.
        internal static Lease Take() {
            var next = new PartCullingHost();
            culling?.ReleaseAll();
            switches?.ReleaseAll();
            host?.Dispose();
            host = next;
            culling = new PartCullingController(host);
            switchHost = new SwitchHost();
            switches = new GameSwitchActivity(switchHost, culling);
            var current = culling;
            var shared = switches;
            var stands = switchHost;
            host.Unloaded = () => {
                current.Unload();
                shared.Unload();
                stands.Unload();
                GroupObserver.ForgetTrestles();
            };
            culling.Fault = PatcherLog.Warning;
            culling.GroupName = GroupName;
            // Without the members of the progression and map-feature lists, explicit disables can't hold against game switches.
            if (GameSwitches.MembersProblem != null) PatcherLog.Warning(GameSwitches.MembersProblem);
            return new Lease(host, culling, switches);
        }

        internal static void Release(Lease lease) {
            try {
                lease.Culling.ReleaseAll();
            } catch (Exception e) {
                PatcherLog.Warning($"The patcher couldn't restore visibility checks for moved parts. {PatcherLog.ReportToAuthor}", e);
            }
            try {
                lease.Switches.ReleaseAll();
            } catch (Exception e) {
                PatcherLog.Warning(
                    "The patcher couldn't restore control of these objects to progression, map features and track construction. "
                    + $"The objects may stop turning on or off as the game progresses. {PatcherLog.ReportToAuthor}", e);
            }
            if (ReferenceEquals(switches, lease.Switches)) {
                switches = null;
                switchHost = null;
            }
            lease.Host.Dispose();
            if (ReferenceEquals(culling, lease.Culling)) {
                culling = null;
                host = null;
            }
        }

        static string GroupName(object group) {
            if (!(group is GameObject root) || root == null) return null;
            return $"{root.scene.name}/{SceneHierarchy.PathOf(root.transform)}";
        }

        // Whether a world arbitrates game-switched activity.
        internal static bool Arbitrates => switches != null;

        // The diversions of the current world's game switches; null without a world.
        internal static SwitchHost Diversions => switchHost;

        // Installs deferred own-culling hooks once native cullers start; logs each failure once.
        internal static void Tick() {
            try {
                culling?.Tick();
            } catch (Exception e) {
                tickFailures.Warning(e.GetBaseException().Message, PartCullingMessages.CullingUpdateFailure(null), e);
            }
        }

        internal static void WorldLoaded() => host?.WorldLoaded();

        internal static void ReportCulling() => culling?.Report();

        // Objects own culling removed from GameObjectCuller lists, each with its culler and whether its sphere shows it.
        internal static IEnumerable<Tuple<GameObject, Component, bool>> HandedOver() {
            if (culling == null) return new Tuple<GameObject, Component, bool>[0];
            return culling
                .HandedOver()
                .Where(item => item.Item1 as GameObject != null && item.Item2 as Component != null)
                .Select(item => Tuple.Create((GameObject)item.Item1, (Component)item.Item2, item.Item3))
                .ToArray();
        }

        internal static IEnumerable<object> HandedOverBy(GameObjectCuller culler) => culling?.HandedOver(culler);

        internal static IReadOnlyList<ObservedRegion> OwnSpheres(GameObject root) =>
            culling == null || root == null ? new ObservedRegion[0] : culling.Regions(root);

        // The serialized or desired activity, kept while own culling hides the object.
        internal static bool OwnActivity(GameObject go) =>
            SharedEnabled(go) ?? CullingActivity.Desired(go.activeSelf, culling?.Desired(go));

        // The inventory's Enabled readout: false while the group is partly disabled, else game-switch or serialized activity.
        internal static bool Enabled(GameObject go) => !GroupSuppression.IsSuppressed(go) && (SharedEnabled(go) ?? Serialized(go));

        // The game-switch Enabled applies to rail bridge top objects and their parts, and to any progression or
        // feature-switched object.
        static bool? SharedEnabled(GameObject go) {
            var onRailBridge = go != null && switches != null
                && (GameSwitches.RailBridgeRoot(go) || GameSwitches.RailBridgeRoot(SceneVerdicts.TopObjectOf(go)));
            return onRailBridge ? switches.Enabled(go) : ProgressionEnabled(go);
        }

        internal static bool? ProgressionEnabled(GameObject go) => go == null ? null : switches?.ProgressionEnabled(go);

        // Routes marker and icon activity through the shared arbitration.
        internal static bool ReadActivity(GameObject go, bool follower) =>
            switches?.ReadActivity(go, go.activeSelf, follower) ?? go.activeSelf;

        // Returns false when the caller should switch the object directly.
        internal static bool SetActivity(GameObject go, bool active, bool follower) =>
            go != null && switches != null && switches.SetActivity(go, active, follower);

        internal static void HoldFollower(GameObject go, bool hold) {
            if (go != null) switches?.HoldFollower(go, hold);
        }

        // True when the object is off only because of a progression or feature switch; own-culled top objects don't count.
        internal static bool OffThroughProgression(GameObject go) => ProgressionEnabled(go) == true && !Serialized(go);

        // The amber warning when an explicit disable holds against a game switch; clearOnly when Enable is refused.
        internal static string HoldWarning(GameObject go, bool clearOnly = false) {
            if (go == null || switches == null) return null;
            return GameSwitchActivity.HoldWarning(switches.HeldAgainst(go), clearOnly);
        }

        // Resolves a switch stand-in to the object it holds, so dependency scans keep the real referrers.
        internal static GameObject HeldThrough(UnityEngine.Object standIn) =>
            standIn is GameObject go && go != null ? switchHost?.HeldBy(go) : null;

        // The serialized activity, which counts culler-hidden objects as active; listingRoot overrides the top object
        // whose cullers list the object, such as a crossing controller.
        internal static bool Serialized(GameObject go, GameObject listingRoot = null) {
            // The effective state of a diverted game switch and the desired state of own culling come before activeSelf.
            var shared = switches?.Effective(go);
            if (shared != null) return shared.Value;
            var desired = culling?.Desired(go);
            if (desired != null) return desired.Value;
            if (go.activeSelf) return true;
            var group = GroupCullers.SimpleGroup(go);
            if (SerializedActivity.Enabled(false, GroupCullers.Switching(group), GroupCullers.Showing(group))) return true;
            var culler = GroupCullers.ListingCuller(go, listingRoot ?? SceneVerdicts.TopObjectOf(go) ?? go);
            return culler != null && SerializedActivity.Enabled(false, true, CullingAccess.IsVisible(culler));
        }

        // True when the object is off only because of own culling, its SimpleCuller or a GameObjectCuller that lists it.
        internal static bool OffThroughCuller(GameObject go) {
            var group = GroupCullers.SimpleGroup(go);
            var cullers = new List<GameObjectCuller>();
            for (var t = go.transform; t != null; t = t.parent) cullers.AddRange(t.GetComponents<GameObjectCuller>());
            var root = SceneVerdicts.TopObjectOf(go);
            if (root != null) cullers.AddRange(root.GetComponentsInChildren<GameObjectCuller>(true));
            var listing = new List<KeyValuePair<bool, bool>>();
            foreach (var culler in cullers.Distinct()) {
                if (culler == null) continue;
                var lists = GroupCullers.ListedBy(culler).Contains(go);
                listing.Add(new KeyValuePair<bool, bool>(lists, CullingAccess.IsVisible(culler)));
            }
            var desired = culling?.Desired(go);
            return CullingActivity.OffThroughCuller(desired, GroupCullers.Switching(group), GroupCullers.Showing(group), listing);
        }
    }
}
