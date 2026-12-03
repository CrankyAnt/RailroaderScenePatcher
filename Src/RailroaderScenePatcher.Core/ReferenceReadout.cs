// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    public enum ReferenceStatus { Unverified, Observed, Missing, Ambiguous }
    public enum ReferenceKind { Node, Segment, Span, Marker }

    public sealed class ReferenceCheckException : InvalidOperationException {
        public ReferenceCheckException(string diagnostic, string windowMessage, Exception inner = null) : base(diagnostic, inner) { WindowMessage = windowMessage; }
        public string WindowMessage { get; }
    }

    public static class ReferenceReadout {
        public static string WindowReason(Exception exception) {
            for (var cause = exception; cause != null; cause = cause.InnerException) {
                var message = (cause as ReferenceCheckException)?.WindowMessage ?? (cause as InvalidPatchDefinitionException)?.WindowMessage
                    ?? (cause as RefusalException)?.WindowMessage ?? (cause as AttemptFailure)?.WindowMessage;
                if (message != null) return message;
            }
            return null;
        }

        public static string Id(ReferenceKind kind, string id, ReferenceStatus status, bool captionNamesKind = false) {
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

        public static string Location(TrackLocation value, ReferenceStatus status, bool captionNamesSegment = false) =>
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
            if (target.MapPosition != null) name += " (at " + TargetKeys.Number(target.MapPosition[0]) + ", " + TargetKeys.Number(target.MapPosition[1]) + ")";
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

        public static string Anchor(TrackAnchor anchor, ReferenceStatus status) =>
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

        public static ReferenceStatus Membership(string id, ISet<string> observedIds) =>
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
}
