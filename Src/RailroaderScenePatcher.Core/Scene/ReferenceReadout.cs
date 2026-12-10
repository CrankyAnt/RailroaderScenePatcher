// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Stored: a value the scene patch file holds, named as it is without a check; the tab that edits it shows the check.
    public enum ReferenceStatus { Unverified, Observed, Missing, Ambiguous, Stored }
    public enum ReferenceKind { Node, Segment, Span, Marker }

    public static class ReferenceReadout {
        public static string Id(ReferenceKind kind, string? id, ReferenceStatus status, bool captionNamesKind = false) {
            if (String.IsNullOrEmpty(id)) return "None";
            return (captionNamesKind ? "" : Prefix(kind)) + id + Suffix(status);
        }

        static string Prefix(ReferenceKind kind) {
            switch (kind) {
                case ReferenceKind.Node: return "Track node ";
                case ReferenceKind.Segment: return "Track segment ";
                case ReferenceKind.Span: return "Span ID ";
                case ReferenceKind.Marker: return "Marker ID ";
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        public static string Location(TrackLocation? value, ReferenceStatus status, bool captionNamesSegment = false) =>
            value == null ? "Unknown" : Location(value.Segment, value.End, value.Distance, status, captionNamesSegment);

        public static string Location(string segment, string end, double? distance, ReferenceStatus status, bool captionNamesSegment = false) {
            if (String.IsNullOrEmpty(segment) && String.IsNullOrEmpty(end) && !distance.HasValue) return "Unknown";
            return Segment(segment, captionNamesSegment) + " / " + End(end) + " / " + (distance.HasValue ? Metres(distance.Value) : "Unknown") + Suffix(status);
        }

        static string Segment(string id, bool captionNamesSegment) => (captionNamesSegment ? "" : "Segment ") + (String.IsNullOrEmpty(id) ? "Unknown" : id);
        static string End(string end) => String.IsNullOrEmpty(end) ? "Unknown" : "end " + end.ToLowerInvariant();
        public static string Metres(double distance) => ShownNumber.Text(distance) + " m";

        public static string Range(TrackLocation from, ReferenceStatus fromStatus, TrackLocation to, ReferenceStatus toStatus) {
            if (from != null && to != null && from.Segment == to.Segment && fromStatus == toStatus) {
                var segment = Segment(from.Segment, false) + " / ";
                if (String.Equals(from.End, to.End, StringComparison.OrdinalIgnoreCase))
                    return segment + End(from.End) + " / " + ShownNumber.Text(from.Distance) + " to " + Metres(to.Distance) + Suffix(fromStatus);
                return segment + End(from.End) + " / " + Metres(from.Distance) + " to " + End(to.End) + " / " + Metres(to.Distance) + Suffix(fromStatus);
            }
            return Location(from, fromStatus) + " to " + Location(to, toStatus);
        }

        public static string Target(TargetIdentity target, ReferenceStatus status, string field = null) {
            if (target == null) return "Unknown";
            var name = Component(target.Scene + "/" + target.Path, target.Component, field);
            if (target.PadMarkerId != null) name += " (pad marker ID " + target.PadMarkerId + ")";
            if (target.MarkerId != null) name += " (" + Id(ReferenceKind.Marker, target.MarkerId, ReferenceStatus.Observed) + ")";
            if (target.MapPosition != null) name += " (at " + ShownNumber.Text(target.MapPosition[0]) + ", " + ShownNumber.Text(target.MapPosition[1]) + ")";
            return name + Suffix(status);
        }

        internal static string RelativeTarget(string relative, string component, ReferenceStatus status, string field) =>
            Component(relative.Length == 0 ? "this object" : relative, component, field) + Suffix(status);

        internal static string HierarchyObject(string relative, ReferenceStatus status) =>
            (relative.Length == 0 ? "This object" : relative) + Suffix(status);

        public static string TargetPath(string sceneAndPath, string component, ReferenceStatus status) =>
            Component(sceneAndPath, component, null) + Suffix(status);

        static string Component(string path, string component, string field) => path
            + (String.IsNullOrEmpty(component) ? "" : " [" + component + "]")
            + (String.IsNullOrEmpty(field) ? "" : "." + field);

        public static string FollowAnchor(FollowAnchor anchor, ReferenceStatus status) =>
            anchor == null ? "None" : anchor.Node != null ? Id(ReferenceKind.Node, anchor.Node, status) : Location(anchor.Location, status);

        public static string Selection(SelectionIdentity selection, ReferenceStatus status) {
            if (selection == null) return "None";
            return selection.Target != null ? Target(selection.Target, status)
                : Id(selection.Kind == SelectionKind.TrackNode ? ReferenceKind.Node : ReferenceKind.Segment, selection.Identifier, status);
        }

        public static string Binding(MarkerBinding binding, ReferenceStatus status) =>
            binding == null ? "Unknown" : binding.IsDetached ? "Detached" : Location(binding.Location, status);

        public static string Circuit(string key, ReferenceStatus status) {
            var addition = DetectionAddition.Id(key);
            return addition == null ? "Circuit " + Id(ReferenceKind.Span, key, status) : "Detection addition " + addition;
        }

        public static string Circuit(string key, ReferenceStatus status, string islandName, string qualifier = null, int? number = null) {
            if (DetectionAddition.Id(key) != null) return Circuit(key, status);
            if (String.IsNullOrWhiteSpace(islandName))
                return number.HasValue ? "Circuit " + number.Value + Suffix(status) : Circuit(key, status);
            return "Circuit at " + islandName + (qualifier == null ? "" : " (" + qualifier + ")") + Suffix(status);
        }

        public static string Segments(ConstructionSegments value, ReferenceStatus status) {
            if (value == null) return "Unknown";
            if (value.IsDetached) return "Detached";
            return value.Ids.Count == 0 ? "None" : String.Join(", ", value.Sorted.Select(id => Id(ReferenceKind.Segment, id, status, captionNamesKind: true)));
        }

        public static string Coverage(CircuitCoverage value, Func<string, ReferenceStatus> segmentStatus, Func<string, ReferenceStatus> spanStatus) {
            if (value == null) return "Unknown";
            if (value.Kind == CircuitKind.Detached) return "Detached. It does not trigger the crossing";
            var roles = CircuitCoverage.Roles.Select((role, i) => {
                var caption = CircuitCoverage.RoleCaption(role);
                if (value.Kind == CircuitKind.Native) return caption + " " + Id(ReferenceKind.Span, value.SpanIds[i], spanStatus(value.SpanIds[i]));
                var range = value.Ranges[i];
                return caption + " " + Range(range.From, segmentStatus(range.From.Segment), range.To, segmentStatus(range.To.Segment));
            });
            var prefix = value.Kind == CircuitKind.Native ? "The map's own detection spans: " : value.Kind == CircuitKind.Added ? "Added for tracks: " : "Selected tracks: ";
            return prefix + String.Join("; ", roles);
        }

        public static ReferenceStatus Membership(string? id, ISet<string>? observedIds) =>
            observedIds == null || String.IsNullOrEmpty(id) ? ReferenceStatus.Unverified : observedIds.Contains(id) ? ReferenceStatus.Observed : ReferenceStatus.Missing;

        public static ReferenceStatus Current(ReferenceStatus status, bool stale) => stale ? ReferenceStatus.Unverified : status;

        static string Suffix(ReferenceStatus status) {
            switch (status) {
                case ReferenceStatus.Missing: return " (missing)";
                case ReferenceStatus.Ambiguous: return " (ambiguous)";
                case ReferenceStatus.Unverified: return " (unverified)";
                default: return "";
            }
        }
    }

    public sealed class HierarchyReference {
        public HierarchyReference(TargetIdentity target, string before = "", string after = "", string field = null, string componentState = null) {
            Target = target; Before = before; After = after; Field = field; ComponentState = componentState;
        }

        public TargetIdentity Target { get; }
        public string Before { get; }
        public string After { get; }
        public string Field { get; }
        // Empty for an ordinary component; null for a reference that keeps its own line.
        public string ComponentState { get; }
        internal JArray Fingerprint => new JArray(Target.Text, Before, After, Field, ComponentState);
        internal bool SameFingerprint(HierarchyReference other) =>
            other != null && TargetIdentity.SameText(Target, other.Target)
            && Before == other.Before && After == other.After && Field == other.Field && ComponentState == other.ComponentState;

        string RelativeTo(TargetIdentity root) {
            if (Target.Scene != root.Scene) return null;
            if (Target.Path == root.Path) return "";
            var prefix = root.Path + "/";
            return Target.Path.StartsWith(prefix, StringComparison.Ordinal) ? Target.Path.Substring(prefix.Length) : null;
        }

        string Render(ReferenceStatus status, string relative = null) => Before
            + (relative == null ? ReferenceReadout.Target(Target, status, Field) : ReferenceReadout.RelativeTarget(relative, Target.Component, status, Field))
            + After;

        public static IEnumerable<string> Describe(IReadOnlyList<HierarchyReference> references, TargetIdentity root, bool shortForm, bool stale) {
            var status = ReferenceReadout.Current(ReferenceStatus.Observed, stale);
            var grouped = new List<KeyValuePair<string, HierarchyReference>>();
            foreach (var reference in references) {
                var relative = shortForm ? reference.RelativeTo(root) : null;
                if (relative != null && reference.ComponentState != null) grouped.Add(new KeyValuePair<string, HierarchyReference>(relative, reference));
                else yield return reference.Render(status, relative);
            }
            foreach (var group in grouped.OrderBy(pair => pair.Key.Length == 0 ? 0 : 1).GroupBy(pair => pair.Key)) {
                var entries = group.Select(pair => {
                    var component = pair.Value.Target.Component;
                    return component.Substring(component.LastIndexOf('.') + 1) + pair.Value.ComponentState;
                });
                yield return ReferenceReadout.HierarchyObject(group.Key, status) + ": " + String.Join(", ", entries);
            }
        }
    }

    public sealed class ObservedReference {
        ObservedReference(string caption, ReferenceStatus status) { Caption = caption; Status = status; }

        public string Caption { get; }
        public ReferenceStatus Status { get; }
        public ReferenceKind Kind { get; private set; }
        public string Id { get; private set; }
        public TrackLocation Location { get; private set; }
        public TargetIdentity? Target { get; private set; }
        public string Empty { get; private set; }
        public bool IsBinding { get; private set; }
        public int? Circuit { get; private set; }

        public static ObservedReference ForId(string caption, ReferenceKind kind, string id, ReferenceStatus status, bool isBinding = false) =>
            new ObservedReference(caption, status) { Kind = kind, Id = id, Empty = "None", IsBinding = isBinding };
        public static ObservedReference ForLocation(string caption, TrackLocation location, ReferenceStatus status, string empty = "Unknown", bool isBinding = false) =>
            new ObservedReference(caption, status) { Location = location, Empty = empty, IsBinding = isBinding };
        public static ObservedReference ForTarget(string caption, TargetIdentity target, ReferenceStatus status, string empty = "None") =>
            new ObservedReference(caption, status) { Target = target, Empty = empty };
        public static ObservedReference ForCircuitSpan(int circuit, CircuitRole role, TargetIdentity? span) =>
            new ObservedReference("Circuit " + circuit + " " + CircuitCoverage.RoleCaption(CircuitCoverage.Roles[(int)role]), span == null ? ReferenceStatus.Missing : ReferenceStatus.Observed) {
                Target = span, Empty = "None", Circuit = circuit };

        public string Display(bool stale = false) {
            var current = ReferenceReadout.Current(Status, stale);
            if (Location != null) return ReferenceReadout.Location(Location, current);
            if (Target != null) return ReferenceReadout.Target(Target, current);
            if (Id != null) return ReferenceReadout.Id(Kind, Id, current, captionNamesKind: true);
            return Empty;
        }

        internal JArray Fingerprint => new JArray(Caption, (int)Status, (int)Kind, Id, Location?.ToString(), Target?.Text, Empty, IsBinding);
        internal bool SameFingerprint(ObservedReference other) =>
            other != null && Caption == other.Caption && Status == other.Status && Kind == other.Kind
            && Id == other.Id && Empty == other.Empty && IsBinding == other.IsBinding
            && SameLocation(Location, other.Location) && TargetIdentity.SameText(Target, other.Target);
        internal static bool SameLocation(TrackLocation? a, TrackLocation? b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            return (a.Segment ?? "") == (b.Segment ?? "") && (a.End ?? "") == (b.End ?? "") && a.Distance.Equals(b.Distance);
        }
        internal string SearchText => Id ?? Location?.Segment ?? Target?.Path;

        public static ObservedReference StoredMarkerBinding(TrackLocation? location, ISet<string>? loadedSegments) =>
            ForLocation("Track binding", String.IsNullOrWhiteSpace(location?.Segment) ? null : location,
                ReferenceReadout.Membership(location?.Segment, loadedSegments), location == null ? "Unknown" : "Detached");

        public static IEnumerable<ObservedReference> MarkerRegistrations(IReadOnlyList<MarkerRegistration>? registrations, ISet<string>? loadedSegments) {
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
