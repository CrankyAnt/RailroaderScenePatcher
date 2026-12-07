// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // A captioned reference to an ID, a track location or an object, with the status the scene showed for it.
    public sealed class ObservedReference {
        const string RegisteredLocationCaption = "Registered track location";

        ObservedReference(string caption, ReferenceStatus status) {
            Caption = caption;
            Status = status;
        }

        public string Caption { get; }
        public ReferenceStatus Status { get; }
        public ReferenceKind Kind { get; private set; }
        public string Id { get; private set; }
        public TrackLocation Location { get; private set; }
        public TargetIdentity Target { get; private set; }
        public string Empty { get; private set; }
        public bool IsBinding { get; private set; }

        public static ObservedReference ForId(
            string caption, ReferenceKind kind, string id, ReferenceStatus status, bool isBinding = false) =>
            new ObservedReference(caption, status) { Kind = kind, Id = id, Empty = "None", IsBinding = isBinding };

        public static ObservedReference ForLocation(
            string caption, TrackLocation location, ReferenceStatus status, string empty = "Unknown", bool isBinding = false) =>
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

        internal JArray Fingerprint =>
            new JArray(Caption, (int)Status, (int)Kind, Id, Location?.ToString(), Target?.Text, Empty, IsBinding);

        internal bool SameFingerprint(ObservedReference other) =>
            other != null
            && Caption == other.Caption
            && Status == other.Status
            && Kind == other.Kind
            && Id == other.Id
            && Empty == other.Empty
            && IsBinding == other.IsBinding
            && SameLocation(Location, other.Location)
            && TargetIdentity.SameText(Target, other.Target);

        internal static bool SameLocation(TrackLocation a, TrackLocation b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            var sameSegment = (a.Segment ?? "") == (b.Segment ?? "");
            var sameEnd = (a.End ?? "") == (b.End ?? "");
            return sameSegment && sameEnd && a.Distance.Equals(b.Distance);
        }

        internal string SearchText => Id ?? Location?.Segment ?? Target?.Path;

        public static ObservedReference StoredMarkerBinding(TrackLocation location, ISet<string> loadedSegments) {
            var bound = String.IsNullOrWhiteSpace(location?.Segment) ? null : location;
            var status = ReferenceReadout.Membership(location?.Segment, loadedSegments);
            var empty = location == null ? "Unknown" : "Detached";
            return ForLocation("Track binding", bound, status, empty);
        }

        public static IEnumerable<ObservedReference> MarkerRegistrations(
            IReadOnlyList<MarkerRegistration> registrations, ISet<string> loadedSegments) {
            if (registrations == null) {
                yield return ForLocation(RegisteredLocationCaption, null, ReferenceStatus.Unverified, "Unknown");
                yield break;
            }
            if (registrations.Count == 0) {
                yield return ForLocation(RegisteredLocationCaption, null, ReferenceStatus.Observed, "None");
                yield break;
            }
            foreach (var registration in registrations) {
                var location = registration.Location;
                var status = String.IsNullOrEmpty(location?.Segment)
                    ? ReferenceStatus.Unverified
                    : ReferenceReadout.Membership(location.Segment, loadedSegments);
                yield return ForLocation(RegisteredLocationCaption, location, status);
                var separateBucket = registration.Bucket != null
                    && !String.Equals(registration.Bucket, location?.Segment, StringComparison.Ordinal);
                if (separateBucket)
                    yield return ForId("Registration bucket", ReferenceKind.Segment, registration.Bucket, ReferenceStatus.Observed);
                yield return ForTarget("Registration owner", registration.OwnerIdentity, ReferenceStatus.Observed, "Unknown");
            }
        }
    }
}
