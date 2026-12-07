// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The checks that decide whether the patcher may edit a track marker: its type, shape, listeners, track group and users.
    internal static class MarkerRefusals {
        const string ForeignListener =
            "Another object switches this object on and off with the track group. The patcher can't update the marker safely";
        const string ForeignTargetTransform =
            "Another component took over switching this object on and off with the track group. " +
            "The patcher can't update the marker safely";
        const string ForeignActivityCallback =
            "Another component took over switching this object on and off with the track group. " +
            "The patcher can't edit activity through that component";

        internal static Refusal Kind(string kind) {
            if (kind == "Generic") return null;
            var subject = kind == null ? "track markers of an unknown type" : $"track markers of type {kind}";
            return new Refusal(RefusalCode.Family, CommandBand.NotYetSupported(subject));
        }

        internal static Refusal ReferrerError(string error) =>
            new Refusal(RefusalCode.References, $"the patcher couldn't check which objects use this marker: {error}");

        internal static Refusal GenericShape(GameObject go, out TrackMarker marker) {
            var markers = go.GetComponents<TrackMarker>();
            marker = markers.Length == 1 ? markers[0] : null;
            var shape = new MarkerShape(
                markers.Length,
                go.GetComponents<Component>().Any(c => c == null),
                go.GetComponent<MilePost>() != null,
                go.GetComponent<TrackCurveMeshBuilder>() != null,
                marker == null ? null : marker.type.ToString());
            return MarkerPattern.RefusalDetail(shape);
        }

        // The full check for a Generic track marker.
        internal static Refusal GenericMarker(GameObject go, ReferenceScan references, HolderIndex setups,
            bool enabling = false, bool placementOnly = false) {
            var enablingInScene = enabling && go != null && go.scene.IsValid();
            if (!SceneHierarchy.Loaded(go) && !enablingInScene) {
                return new Refusal(RefusalCode.Scene, "The track marker's scene isn't loaded");
            }
            var shapeRefusal = GenericShape(go, out var marker);
            if (shapeRefusal != null) return shapeRefusal;
            bool Allowed(object owner, string field) => IsOwnTrackPosition(go, owner, field);
            return Consumers(go, marker, references, setups, Allowed, placementOnly);
        }

        // The marker's own TrackRelativePosition refers to it through its _marker field.
        internal static bool IsOwnTrackPosition(GameObject go, object owner, string field) =>
            owner is TrackRelativePosition c && c.gameObject == go && field == "_marker";

        // Refuses a marker that other objects use in a way the patcher can't keep up to date.
        internal static Refusal Consumers(GameObject go, Component markerComponent, ReferenceScan references, HolderIndex setups,
            Func<object, string, bool> allowed, bool placementOnly = false, Func<Delegate, bool> allowedListener = null,
            string groupActivityRefusal = null, Func<TrackMarker, Refusal> setupCheck = null) {
            var m = markerComponent as TrackMarker ?? throw new InvalidOperationException("The object has no track marker");
            if (String.IsNullOrWhiteSpace(m.id)) {
                const string noId = "The marker has no ID, so the patcher cannot find its track location";
                return new Refusal(RefusalCode.Structure, noId);
            }
            if (HasForeignListener(m, allowedListener)) return new Refusal(RefusalCode.Structure, ForeignListener);
            var groupRefusal = GroupFollowerRefusal(go, groupActivityRefusal);
            if (groupRefusal != null) return groupRefusal;
            if (placementOnly) return null;
            var setupRefusal = setupCheck != null ? setupCheck(m) : StarterSetupRefusal(m, setups);
            if (setupRefusal != null) return setupRefusal;
            if (references == null) {
                const string notChecked = "The patcher couldn't check which other objects use this marker";
                return new Refusal(RefusalCode.References, notChecked);
            }
            return references.RefusalDetail(m, allowed, MarkerReferrers.Describe);
        }

        static bool HasForeignListener(TrackMarker marker, Func<Delegate, bool> allowedListener) {
            if (!(TrackMarkerAccess.LocationChangedHandlers(marker) is Delegate listeners)) return false;
            return listeners.GetInvocationList().Any(l => allowedListener == null || !allowedListener(l));
        }

        static Refusal GroupFollowerRefusal(GameObject go, string groupActivityRefusal) {
            var relative = go.GetComponent<TrackRelativePosition>();
            if (relative == null || !TrackMarkerAccess.FollowsTrackGroup(relative)) return null;
            if (groupActivityRefusal != null) return new Refusal(RefusalCode.TrackGroupActivity, groupActivityRefusal);
            var ownTarget = ReferenceEquals(TrackMarkerAccess.TargetTransform(relative), go.transform);
            if (!ownTarget) return new Refusal(RefusalCode.TrackGroupActivity, ForeignTargetTransform);
            var callback = TrackMarkerAccess.SetTargetActiveCallback(relative);
            var foreignCallback = callback != null && !MarkerGroupHolds.IsHold(callback);
            return foreignCallback ? new Refusal(RefusalCode.Structure, ForeignActivityCallback) : null;
        }

        static Refusal StarterSetupRefusal(TrackMarker marker, HolderIndex setups) {
            if (!(setups ?? StarterSetupReader.LoadedHolders()).Holds(marker)) return null;
            return new Refusal(RefusalCode.Structure, StarterPlacements.MarkerCapabilityRefusal);
        }
    }
}
