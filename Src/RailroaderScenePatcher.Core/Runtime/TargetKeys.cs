// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    public static class TargetKeys {
        public const string RequiredVersion = "0.5.0";
        public const string MarkerComponent = "Track.TrackMarker";

        public static TargetKeyKind KindOf(IEnumerable<string> components, bool crossbuck) {
            if (crossbuck) return TargetKeyKind.PadMarkerId;
            var marker = components != null && components.Contains(MarkerComponent);
            return marker ? TargetKeyKind.MarkerId : TargetKeyKind.MapPosition;
        }

        // An object that shares its path and component with others gets a key: its marker ID, or else its map position.
        public static TargetIdentity For(
            string scene, string path, string component, string markerId, double[] mapPosition, int holders, string structure = null) {
            var identity = new TargetIdentity(scene, path, component, structure);
            if (holders < 2) return identity;
            if (!String.IsNullOrEmpty(markerId)) {
                identity.MarkerId = markerId;
            } else if (mapPosition != null && mapPosition.Length >= 2) {
                identity.MapPosition = new[] { Math.Round(mapPosition[0], 2), Math.Round(mapPosition[1], 2) };
            }
            return identity;
        }

        public static bool Matches(double[] a, double[] b) {
            if (a == null || b == null || a.Length < 2 || b.Length < 2) return false;
            return Near(a[0], b[0]) && Near(a[1], b[1]);
        }

        static bool Near(double a, double b) => Math.Abs(a - b) <= TargetIdentity.MapPositionTolerance;

        // Unreadable keys (null) never match.
        public static bool Matches(TargetIdentity identity, TargetKey key) {
            if (key == null) return false;
            if (ReferenceEquals(key, TargetKey.Any)) return true;
            if (identity.MarkerId != null) return key.MarkerId == identity.MarkerId;
            return identity.MapPosition == null || Matches(identity.MapPosition, key.MapPosition);
        }

        internal static string Number(double value) => ShownNumber.Text(value);
    }
}
