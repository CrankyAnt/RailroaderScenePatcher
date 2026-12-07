// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // What one candidate or group takes up on the screen. Draw paints it and Pick tests the pointer against it, so both
    // always agree about where an object is.
    internal sealed class MarkingShape {
        const float MarkerSize = (float)ObjectMarkingGeometry.MarkerSize;

        // Null for the marker of a group.
        internal SpatialCandidate Candidate;
        internal Rect Marker;
        // A group marker shows a group symbol instead of a plus sign.
        internal bool Group;
        // The helper marker icon of an invisible object, painted under its square marker.
        internal HelperIcon? Icon;
        internal readonly List<Rect> Objects = new List<Rect>();
        internal IReadOnlyList<ScreenPoint> Outline;
        internal ProjectedWorldRibbon Track;

        // How the current frame marks the shape. Draw sets these again each frame.
        internal Rect Label;
        internal string Text;
        internal Color Color;
        internal bool Detailed;
        internal bool Listed;
        internal bool Strong;
        // The label of the starter's cut front stays clear of its own direction ribbon.
        internal bool LabelClearsTrack;

        internal bool HasMarker => Marker.width > 0;
        internal bool HasRibbon => Track != null && Track.Ribbon.Count != 0;

        // A scene object always shows its square marker; a track only near the camera, so a distant view stays uncluttered.
        internal bool IsMarked(PassView view) {
            var isTrack = Track != null;
            return CommandBand.ShowsMarker(isTrack, isTrack ? view.DistanceTo(Candidate) : 0, false);
        }

        internal bool Contains(Vector2 pointer) => Marker.Contains(pointer) || InArea(pointer);

        // Inside the frame or on the track ribbon, whatever the marker covers.
        internal bool InArea(Vector2 pointer) {
            var inFrame = Outline != null && ObjectMarkingGeometry.Contains(Outline, pointer.x, pointer.y);
            return inFrame || (Track != null && Track.Contains(new ScreenPoint(pointer.x, pointer.y)));
        }

        // Centres the square marker on the anchor. Null when nothing of the shape is on the screen.
        internal MarkingShape WithMarkerAt(Vector3 anchor) {
            Marker = new Rect(anchor.x - MarkerSize / 2, anchor.y - MarkerSize / 2, MarkerSize, MarkerSize);
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            var onScreen = screen.Overlaps(Marker) || Objects.Exists(screen.Overlaps) || HasRibbon;
            return onScreen ? this : null;
        }

        internal void Unmark() {
            Text = null;
            Label = default;
            Listed = false;
            Strong = false;
            Detailed = false;
        }
    }
}
