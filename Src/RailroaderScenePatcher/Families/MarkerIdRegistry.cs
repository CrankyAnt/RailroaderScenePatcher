// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The track graph's named locations that markers register under their IDs, and the scene markers that hold each ID.
    internal static class MarkerIdRegistry {
        internal static IReadOnlyList<MarkerRegistration> RegistrationsOf(Component markerComponent) {
            var marker = markerComponent as TrackMarker ?? throw new InvalidOperationException("The object has no track marker");
            var id = marker.id;
            var result = new List<MarkerRegistration>();
            foreach (var bucket in SegmentsNaming(id)) result.Add(Registration(bucket.Key, bucket.Value[id], id, marker));
            return result;
        }

        internal static MarkerIdHolders HoldersOf(string id, IEnumerable<Component> markers) {
            var holders = markers
                .OfType<TrackMarker>()
                .Where(c => c != null && c.id == id)
                .GroupBy(c => c.gameObject)
                .Select(Holder);
            return new MarkerIdHolders(id, holders);
        }

        // Every loaded marker with an ID, grouped by that ID.
        internal static Dictionary<string, List<Component>> MarkerIds() {
            var ids = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
            foreach (var marker in Resources.FindObjectsOfTypeAll<TrackMarker>()) {
                if (marker == null || !SceneHierarchy.Loaded(marker.gameObject) || String.IsNullOrEmpty(marker.id)) continue;
                if (!ids.TryGetValue(marker.id, out var holders)) {
                    holders = new List<Component>();
                    ids.Add(marker.id, holders);
                }
                holders.Add(marker);
            }
            return ids;
        }

        // Removes the marker's registrations, and leaves registrations that another owner holds under its ID.
        internal static void RemoveOwn(TrackMarker marker) {
            var id = marker.id;
            foreach (var bucket in SegmentsNaming(id)) {
                var entries = bucket.Value;
                if (ReferenceEquals(entries[id].ObjectValue, marker)) entries.Remove(id);
            }
        }

        // Names of the visible scene markers and the graph owners that use the ID, other than the excluded marker.
        internal static IReadOnlyList<string> Users(string id, TrackMarker excluded) {
            bool OtherHolder(TrackMarker c) =>
                c != null && MarkerCheckScope.Visible(c.gameObject) && !ReferenceEquals(c, excluded) && c.id == id;
            var users = Resources.FindObjectsOfTypeAll<TrackMarker>()
                .Where(OtherHolder)
                .Select(c => c.gameObject)
                .Distinct()
                .Select(g => SceneHierarchy.Label(g))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            foreach (var bucket in SegmentsNaming(id)) {
                var holder = bucket.Value[id].ObjectValue as Component;
                if (holder != null && ReferenceEquals(holder, excluded)) continue;
                var name = holder is TrackMarker ? SceneHierarchy.Label(holder.gameObject) : ReplacementMarkerIds.ForeignOwner;
                if (!users.Contains(name)) users.Add(name);
            }
            return users;
        }

        // The graph's named locations of each segment, keyed by segment ID, that hold an entry for the ID.
        static IEnumerable<KeyValuePair<string, Dictionary<string, Graph.NamedLocation>>> SegmentsNaming(string id) =>
            TrackGraphAccess.NamedLocationsBySegmentId(TrackMarkerWorld.Graph())
                .Where(bucket => bucket.Value.ContainsKey(id));

        static MarkerRegistration Registration(string segmentKey, Graph.NamedLocation named, string id, TrackMarker marker) {
            var at = named.Location;
            var owner = named.ObjectValue;
            var segment = at.segment;
            var holder = owner as TrackMarker;
            var ownerObject = holder != null && holder.id == id ? holder.gameObject : null;
            var location = new TrackLocation(segment == null ? null : segment.id, TrackMarkerWorld.End(at.end), at.distance);
            var ownerName = ownerObject == null ? null : SceneHierarchy.Label(ownerObject);
            var ownerIdentity = ownerObject == null ? null : Identity(ownerObject);
            return new MarkerRegistration(segmentKey, location, ReferenceEquals(owner, marker), ownerObject, ownerName, ownerIdentity);
        }

        static MarkerIdHolder Holder(IGrouping<GameObject, TrackMarker> markers) {
            var holder = markers.Key;
            var registers = markers.Any(c => c.isActiveAndEnabled);
            return new MarkerIdHolder(holder, SceneHierarchy.Label(holder), registers, Identity(holder));
        }

        static TargetIdentity Identity(GameObject marker) =>
            new TargetIdentity(marker.scene.name, SceneHierarchy.PathOf(marker.transform), TrackMarkerWorld.MarkerType);
    }
}
