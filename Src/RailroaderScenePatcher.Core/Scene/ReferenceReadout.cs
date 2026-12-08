// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Stored: a value the scene patch file holds, named as it is without a check; the tab that edits it shows the check.
    public enum ReferenceStatus { Unverified, Observed, Missing, Ambiguous, Stored }

    public enum ReferenceKind { Node, Segment, Span, Marker }

    // The shown text of a reference to a track node, segment, span, marker, location or object, with its status.
    public static class ReferenceReadout {
        public static string Id(ReferenceKind kind, string id, ReferenceStatus status, bool captionNamesKind = false) {
            if (String.IsNullOrEmpty(id)) return "None";
            var prefix = captionNamesKind ? "" : Prefix(kind);
            return $"{prefix}{id}{Suffix(status)}";
        }

        static string Prefix(ReferenceKind kind) => kind switch {
            ReferenceKind.Node => "Track node ",
            ReferenceKind.Segment => "Track segment ",
            ReferenceKind.Span => "Span ID ",
            ReferenceKind.Marker => "Marker ID ",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        public static string Location(TrackLocation value, ReferenceStatus status, bool captionNamesSegment = false) =>
            value == null ? "Unknown" : Location(value.Segment, value.End, value.Distance, status, captionNamesSegment);

        public static string Location(
            string segment, string end, double? distance, ReferenceStatus status, bool captionNamesSegment = false) {
            if (String.IsNullOrEmpty(segment) && String.IsNullOrEmpty(end) && !distance.HasValue) return "Unknown";
            var shownDistance = distance.HasValue ? Metres(distance.Value) : "Unknown";
            return $"{Segment(segment, captionNamesSegment)} / {End(end)} / {shownDistance}{Suffix(status)}";
        }

        static string Segment(string id, bool captionNamesSegment) {
            var caption = captionNamesSegment ? "" : "Segment ";
            var shownId = String.IsNullOrEmpty(id) ? "Unknown" : id;
            return caption + shownId;
        }

        static string End(string end) => String.IsNullOrEmpty(end) ? "Unknown" : $"end {end.ToLowerInvariant()}";

        public static string Metres(double distance) => $"{ShownNumber.Text(distance)} m";

        public static string Range(TrackLocation from, ReferenceStatus fromStatus, TrackLocation to, ReferenceStatus toStatus) {
            var oneSegment = from != null && to != null && from.Segment == to.Segment && fromStatus == toStatus;
            if (!oneSegment) return $"{Location(from, fromStatus)} to {Location(to, toStatus)}";
            var segment = Segment(from.Segment, false);
            var suffix = Suffix(fromStatus);
            if (String.Equals(from.End, to.End, StringComparison.OrdinalIgnoreCase))
                return $"{segment} / {End(from.End)} / {ShownNumber.Text(from.Distance)} to {Metres(to.Distance)}{suffix}";
            return $"{segment} / {End(from.End)} / {Metres(from.Distance)} to {End(to.End)} / {Metres(to.Distance)}{suffix}";
        }

        public static string Target(TargetIdentity target, ReferenceStatus status, string field = null) {
            if (target == null) return "Unknown";
            var name = Component($"{target.Scene}/{target.Path}", target.Component, field);
            if (target.PadMarkerId != null) name += $" (pad marker ID {target.PadMarkerId})";
            if (target.MarkerId != null) name += $" ({Id(ReferenceKind.Marker, target.MarkerId, ReferenceStatus.Observed)})";
            if (target.MapPosition != null) name += $" (at {MapPoint(target.MapPosition)})";
            return name + Suffix(status);
        }

        static string MapPoint(IReadOnlyList<double> position) =>
            $"{TargetKeys.Number(position[0])}, {TargetKeys.Number(position[1])}";

        internal static string RelativeTarget(string relative, string component, ReferenceStatus status, string field) =>
            Component(relative.Length == 0 ? "this object" : relative, component, field) + Suffix(status);

        internal static string HierarchyObject(string relative, ReferenceStatus status) =>
            (relative.Length == 0 ? "This object" : relative) + Suffix(status);

        public static string TargetPath(string sceneAndPath, string component, ReferenceStatus status) =>
            Component(sceneAndPath, component, null) + Suffix(status);

        static string Component(string path, string component, string field) {
            var shownComponent = String.IsNullOrEmpty(component) ? "" : $" [{component}]";
            var shownField = String.IsNullOrEmpty(field) ? "" : $".{field}";
            return path + shownComponent + shownField;
        }

        public static string FollowAnchor(FollowAnchor anchor, ReferenceStatus status) {
            if (anchor == null) return "None";
            if (anchor.Node != null) return Id(ReferenceKind.Node, anchor.Node, status);
            return Location(anchor.Location, status);
        }

        public static string Selection(SelectionIdentity selection, ReferenceStatus status) {
            if (selection == null) return "None";
            if (selection.Target != null) return Target(selection.Target, status);
            var kind = selection.Kind == SelectionKind.TrackNode ? ReferenceKind.Node : ReferenceKind.Segment;
            return Id(kind, selection.Identifier, status);
        }

        public static string Binding(MarkerBinding binding, ReferenceStatus status) {
            if (binding == null) return "Unknown";
            return binding.IsDetached ? "Detached" : Location(binding.Location, status);
        }

        public static string Circuit(string key, ReferenceStatus status) {
            var addition = DetectionAddition.Id(key);
            return addition == null ? $"Circuit {Id(ReferenceKind.Span, key, status)}" : $"Detection addition {addition}";
        }

        public static string Circuit(string key, ReferenceStatus status, string islandName, string qualifier = null, int? number = null) {
            if (DetectionAddition.Id(key) != null) return Circuit(key, status);
            if (String.IsNullOrWhiteSpace(islandName))
                return number.HasValue ? $"Circuit {number.Value}{Suffix(status)}" : Circuit(key, status);
            var shownQualifier = qualifier == null ? "" : $" ({qualifier})";
            return $"Circuit at {islandName}{shownQualifier}{Suffix(status)}";
        }

        public static string Segments(ConstructionSegments value, ReferenceStatus status) {
            if (value == null) return "Unknown";
            if (value.IsDetached) return "Detached";
            if (value.Ids.Count == 0) return "None";
            var ids = value.Sorted.Select(id => Id(ReferenceKind.Segment, id, status, captionNamesKind: true));
            return String.Join(", ", ids);
        }

        public static string Coverage(
            CircuitCoverage value, Func<string, ReferenceStatus> segmentStatus, Func<string, ReferenceStatus> spanStatus) {
            if (value == null) return "Unknown";
            if (value.Kind == CircuitKind.Detached) return "Detached. It does not trigger the crossing";
            var roles = CircuitCoverage.Roles.Select((role, i) => CoverageRole(value, role, i, segmentStatus, spanStatus));
            var prefix = value.Kind switch {
                CircuitKind.Native => "The map's own detection spans: ",
                CircuitKind.Added => "Added for tracks: ",
                _ => "Selected tracks: "
            };
            return prefix + String.Join("; ", roles);
        }

        static string CoverageRole(
            CircuitCoverage value, string role, int index,
            Func<string, ReferenceStatus> segmentStatus, Func<string, ReferenceStatus> spanStatus) {
            var caption = CircuitCoverage.RoleCaption(role);
            if (value.Kind == CircuitKind.Native) {
                var spanId = value.SpanIds[index];
                return $"{caption} {Id(ReferenceKind.Span, spanId, spanStatus(spanId))}";
            }
            var range = value.Ranges[index];
            var shownRange = Range(range.From, segmentStatus(range.From.Segment), range.To, segmentStatus(range.To.Segment));
            return $"{caption} {shownRange}";
        }

        public static ReferenceStatus Membership(string id, ISet<string> observedIds) {
            if (observedIds == null || String.IsNullOrEmpty(id)) return ReferenceStatus.Unverified;
            return observedIds.Contains(id) ? ReferenceStatus.Observed : ReferenceStatus.Missing;
        }

        public static ReferenceStatus Current(ReferenceStatus status, bool stale) => stale ? ReferenceStatus.Unverified : status;

        static string Suffix(ReferenceStatus status) => status switch {
            ReferenceStatus.Missing => " (missing)",
            ReferenceStatus.Ambiguous => " (ambiguous)",
            ReferenceStatus.Unverified => " (unverified)",
            _ => ""
        };
    }
}
