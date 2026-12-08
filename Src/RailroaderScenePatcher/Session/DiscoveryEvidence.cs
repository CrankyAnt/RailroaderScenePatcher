// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // What one discovery reads about the whole scene before it observes single objects: direct references from a single
    // field walk, game culler lists, starter setups, marker IDs and track segments.
    internal sealed class DiscoveryEvidence {
        ReferenceScan.Walk walk;
        Component lastOwner;
        TargetIdentity lastOwnerIdentity;
        readonly Dictionary<Transform, GradeCrossingController> crossingControllers = new Dictionary<Transform, GradeCrossingController>();
        readonly Dictionary<GameObject, Refusal> groupRefusals = new Dictionary<GameObject, Refusal>();
        Dictionary<string, List<Component>> markerIds;
        string markerIdsError;
        int markerIdsAt = -1;

        internal DiscoveryEvidence(Func<bool> locationSignAvailable) {
            LocationSignAvailable = locationSignAvailable;
            walk = Families.MarkerReferrers.Walk(RecordField);
        }

        internal Func<bool> LocationSignAvailable { get; }
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Incoming { get; } =
            new Dictionary<UnityEngine.Object, List<HierarchyReference>>();
        // Non-serialized fields hold transient runtime manager state (culling/audio lists).
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Working { get; } =
            new Dictionary<UnityEngine.Object, List<HierarchyReference>>();
        // Objects listed by game cullers, with the culler's label.
        internal Dictionary<GameObject, string> Culled { get; } = new Dictionary<GameObject, string>();
        // Objects listed by cullers that are currently hidden or uninitialized.
        internal HashSet<GameObject> Hidden { get; } = new HashSet<GameObject>();
        internal int ScanErrors { get; private set; }
        internal ReferenceScan MarkerReferrers { get; private set; }
        internal string ReferrerError { get; private set; }
        internal HolderIndex Setups { get; private set; }
        internal HashSet<string> SegmentIds { get; private set; }
        internal string GraphError { get; private set; }

        // Includes ListedTransforms because top scene objects and parts may carry no MonoBehaviour.
        internal static IEnumerable<Component> Candidates() =>
            Resources.FindObjectsOfTypeAll<MonoBehaviour>().Cast<Component>().Concat(NativeSceneObjects.ListedTransforms());

        internal bool ReadOwner(Component owner) {
            if (owner is GradeCrossingController crossingController) crossingControllers[crossingController.transform] = crossingController;
            if (!(owner is MonoBehaviour) || OwnedByPatcher(owner)) return true;
            try {
                walk.Add(owner);
                return true;
            } catch (Exception e) {
                // Incomplete field walk also makes dependency strings partial.
                ReferrerError = PatcherLog.Reason(e, useBaseException: true);
                ScanErrors++;
                walk = null;
                return false;
            }
        }

        internal void FinishWalk() {
            if (walk != null) MarkerReferrers = walk.Finish();
            // Re-include objects moved out of GameObjectCuller lists by own culling.
            foreach (var (item, culler, shows) in WorldActivity.HandedOver()) RecordCulled(item, culler, shows);
        }

        internal void ReadSetups() => Setups = StarterSetupReader.LoadedHolders();

        internal void ReadSegmentIds() {
            try {
                var lookup = TrackGraphAccess.SegmentsLookup();
                if (lookup == null) throw new InvalidOperationException("Track segment lookup unavailable");
                SegmentIds = new HashSet<string>(lookup.Keys.Cast<object>().Select(SceneObservationRead.Text), StringComparer.Ordinal);
            } catch (Exception e) { GraphError = PatcherLog.Reason(e, useBaseException: true); }
        }

        // Cached until TrackMarkerWorld.IdWrites increments; a read error is logged once and thrown on every later read.
        internal Dictionary<string, List<Component>> MarkerIds() {
            if (markerIds != null && markerIdsAt == TrackMarkerWorld.IdWrites) return markerIds;
            if (markerIdsError == null) {
                try {
                    markerIdsAt = TrackMarkerWorld.IdWrites;
                    return markerIds = MarkerIdRegistry.MarkerIds();
                } catch (Exception e) {
                    markerIdsError = $"The patcher couldn't read the scene's marker IDs: {PatcherLog.Reason(e, useBaseException: true)}";
                    PatcherLog.Warning($"{markerIdsError}. {PatcherLog.ReportToAuthor}");
                }
            }
            throw new InvalidOperationException(markerIdsError);
        }

        // The crossing controller on the component's object or its nearest ancestor, from the controllers this walk read.
        internal GradeCrossingController ControllerOf(Component c) {
            if (crossingControllers.Count == 0) return null;
            for (var t = c.transform; t != null; t = t.parent) {
                if (crossingControllers.TryGetValue(t, out var found) && found != null) return found;
            }
            return null;
        }

        internal Refusal GroupRefusal(GameObject root) {
            if (root == null) return GroupRefusals.ForGroup(null);
            if (!groupRefusals.TryGetValue(root, out var refusal)) groupRefusals[root] = refusal = GroupRefusals.ForGroup(root);
            return refusal;
        }

        static bool OwnedByPatcher(object owner) => owner.GetType().Assembly == typeof(DiscoveryEvidence).Assembly;

        void RecordField(object owner, ReferenceField field, object value, Exception error) {
            if (error != null) {
                ScanErrors++;
                return;
            }
            // Ignore references held by this patcher's own assemblies.
            if (OwnedByPatcher(owner)) return;
            if (field.Name == "gameObjects" && owner is GameObjectCuller culler && value is IList listed) {
                var shows = false;
                try { shows = CullingAccess.IsVisible(culler); } catch { }
                foreach (var item in listed) {
                    if (item is GameObject culled && culled != null) RecordCulled(culled, culler, shows);
                }
            }
            if (value == null) return;
            try {
                foreach (var reference in References(value)) RecordReference(owner, field, reference);
            } catch { ScanErrors++; }
        }

        void RecordCulled(GameObject item, Component culler, bool shows) {
            Culled[item] = SceneObservationRead.Label(culler);
            if (!shows) Hidden.Add(item);
        }

        void RecordReference(object owner, ReferenceField field, UnityEngine.Object reference) {
            // Unwrap switch stand-ins back to the real target object so dependencies remain unchanged.
            var target = (UnityEngine.Object)WorldActivity.HeldThrough(reference) ?? reference;
            var held = field.Serialized ? Incoming : Working;
            if (!held.TryGetValue(target, out var references)) held.Add(target, references = new List<HierarchyReference>());
            var ownerComponent = (Component)owner;
            if (!ReferenceEquals(ownerComponent, lastOwner)) {
                lastOwner = ownerComponent;
                lastOwnerIdentity = SceneObservationRead.Identity(ownerComponent);
            }
            var before = field.Serialized ? "Referenced by " : "Referenced at runtime by ";
            references.Add(new HierarchyReference(lastOwnerIdentity, before, field: field.Name));
        }

        static IEnumerable<UnityEngine.Object> References(object value) {
            if (value is GameObject || value is Component) {
                if (Referenced(value) is UnityEngine.Object single) yield return single;
            } else if (value is IList list) {
                for (var i = 0; i < list.Count; i++) {
                    if (Referenced(list[i]) is UnityEngine.Object element) yield return element;
                }
            }
        }

        // Null for anything but a live game object or component.
        static UnityEngine.Object Referenced(object value) => value switch {
            GameObject go when go != null => go,
            Component component when component != null => component,
            _ => null,
        };
    }
}
