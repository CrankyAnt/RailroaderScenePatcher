// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    internal static class EnteredEditValues {
        // Keep an unsubmitted draft together, including the unchanged fields that give it meaning.
        internal static bool IsDraft(string[] fields, string[] observed, string[] submitted) =>
            fields != null && observed != null && !ReferenceEquals(fields, submitted) && !fields.SequenceEqual(observed);
        // A group's middle moves when one of its props loads or unloads its model. The placement fields may take the new middle only
        // while nothing entered depends on the old one; otherwise an unchanged field would move the group on Apply.
        internal static bool MayFollowGroupMiddle(
            string[] fields, string[] observed, bool editing, bool gizmo, bool guided, bool pending) =>
            fields != null && observed != null && !editing && !gizmo && !guided && !pending && !IsDraft(fields, observed, null);
        // A new observation of the same object (Refresh, or another edit) keeps a piece whose props loaded or unloaded their
        // models since it was read, so its middle changes only through MayFollowGroupMiddle and never under a typed value.
        internal static bool CarriesGroupPiece(bool sameObject, bool keptCurrent) => sameObject && !keptCurrent;
        internal static Placement Placement(
            string[] entered, double[] own, IReadOnlyList<double> ownRotation, Func<double, double, double, double[]> rotationFromEuler) {
            if (entered?.Length != 6 || own?.Length != 6 || ownRotation?.Count != 4 || rotationFromEuler == null) return null;
            var values = new double[6];
            for (var i = 0; i < 6; i++)
                if (!Finite(own[i]) || !CommandBand.Entered(entered[i], own[i], out values[i]) || !Finite(values[i])) return null;
            if (ownRotation.Any(v => !Finite(v))) return null;
            var turned = values[3] != own[3] || values[4] != own[4] || values[5] != own[5];
            var rotation = turned ? rotationFromEuler(values[3], values[4], values[5]) : ownRotation.ToArray();
            if (rotation == null || rotation.Length != 4 || rotation.Any(v => !Finite(v))) return null;
            return new Placement(new[] { values[0], values[1], values[2] }, rotation);
        }
        internal static TrackLocation TrackLocation(IReadOnlyList<string> fields) {
            if (fields == null || fields.Count != 3 || String.IsNullOrWhiteSpace(fields[0]) || fields[1] == null) return null;
            var end = fields[1].Trim().ToLowerInvariant();
            if (end != "a" && end != "b") return null;
            var parsed = Double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var distance);
            if (!parsed || !Finite(distance)) return null;
            return new TrackLocation(fields[0].Trim(), end, distance);
        }
        internal static bool FillTrackLocation(string[] fields, TrackLocation location) {
            if (fields == null || fields.Length != 3 || location == null || !Finite(location.Distance)) return false;
            var parsed = TrackLocation(new[] { location.Segment, location.End, CommandBand.Number(location.Distance) });
            if (parsed == null) return false;
            fields[0] = parsed.Segment;
            fields[1] = parsed.End;
            fields[2] = CommandBand.Number(parsed.Distance);
            return true;
        }
        static bool Finite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);
    }
}
