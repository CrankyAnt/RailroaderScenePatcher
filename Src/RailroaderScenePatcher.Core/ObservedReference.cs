// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core {
    // A scan captures the reference and the result of its lookup before a panel renders either.
    public sealed class ObservedReference {
        ObservedReference(string caption, ReferenceStatus status) { Caption = caption; Status = status; }

        public string Caption { get; }
        public ReferenceStatus Status { get; }
        public ReferenceKind Kind { get; private set; }
        public string Id { get; private set; }
        public TrackLocation Location { get; private set; }
        public TargetIdentity Target { get; private set; }
        public string Empty { get; private set; }
        public bool IsBinding { get; private set; }

        public static ObservedReference ForId(string caption, ReferenceKind kind, string id, ReferenceStatus status, bool isBinding = false) =>
            new ObservedReference(caption, status) { Kind = kind, Id = id, Empty = "None", IsBinding = isBinding };
        public static ObservedReference ForLocation(string caption, TrackLocation location, ReferenceStatus status, string empty = "Unknown", bool isBinding = false) =>
            new ObservedReference(caption, status) { Location = location, Empty = empty, IsBinding = isBinding };
        public static ObservedReference ForTarget(string caption, TargetIdentity target, ReferenceStatus status, string empty = "None") =>
            new ObservedReference(caption, status) { Target = target, Empty = empty };

        public string Display(bool stale = false) {
            var current = ReferenceReadout.Current(Status, stale);
            if (Location != null) return ReferenceReadout.Location(Location, current);
            if (Target != null) return ReferenceReadout.Target(Target, current);
            if (Id != null) return ReferenceReadout.Id(Kind, Id, current, captionNamesKind: true);
            return Empty;
        }

        internal JArray Fingerprint => new JArray(Caption, (int)Status, (int)Kind, Id, Location?.ToString(), Target?.Text, Empty, IsBinding);
        internal string SearchText => Id ?? Location?.Segment ?? Target?.Path;

        public static ObservedReference StoredMarkerBinding(TrackLocation location, ISet<string> loadedSegments) =>
            ForLocation("Stored track binding", String.IsNullOrWhiteSpace(location?.Segment) ? null : location,
                ReferenceReadout.Membership(location?.Segment, loadedSegments), location == null ? "Unknown" : "Detached");

        public static IEnumerable<ObservedReference> MarkerRegistrations(IReadOnlyList<MarkerRegistration> registrations, ISet<string> loadedSegments) {
            if (registrations == null || registrations.Count == 0) {
                yield return ForLocation("Registered track location", null, registrations == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                    registrations == null ? "Unknown" : "None");
                yield break;
            }
            foreach (var registration in registrations) {
                var location = registration.Location;
                var status = String.IsNullOrEmpty(location?.Segment) ? ReferenceStatus.Unverified : ReferenceReadout.Membership(location.Segment, loadedSegments);
                yield return ForLocation("Registered track location", location, status);
                if (registration.Bucket != null && !String.Equals(registration.Bucket, location?.Segment, StringComparison.Ordinal))
                    yield return ForId("Registration bucket", ReferenceKind.Segment, registration.Bucket, ReferenceStatus.Observed);
                yield return ForTarget("Registration owner", registration.OwnerIdentity, ReferenceStatus.Observed, "Unknown");
            }
        }
    }
}
