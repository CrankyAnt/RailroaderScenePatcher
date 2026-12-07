// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Window;

namespace RailroaderScenePatcher.Session {
    // Tells the world selection which track to mark for the inspected object: the track it follows, and on the
    // Connections tab the segments it is bound to. Each is read again only when the object or the scene changed.
    internal sealed class InspectionMarks {
        readonly PatcherBehaviour host;
        object followedOf;
        string followedStamp;
        // The object whose placement mode was last set from whether it follows a track.
        object modeOf;
        string boundKey;

        internal InspectionMarks(PatcherBehaviour host) {
            this.host = host;
        }

        // Runs every frame while the window is open.
        internal void Update() {
            MarkFollowed();
            MarkBound();
        }

        void MarkFollowed() {
            var selected = host.Selected;
            var stamp = selected == null ? null : host.Editor.ChangeStamp();
            if (ReferenceEquals(followedOf, selected?.Handle) && stamp == followedStamp) return;
            followedOf = selected?.Handle;
            followedStamp = stamp;
            var following = FollowingOf(selected);
            // A newly inspected object opens in the placement mode that fits it.
            if (selected != null && !ReferenceEquals(modeOf, selected.Handle)) {
                modeOf = selected.Handle;
                host.Inspector.PlacementTab.Mode = CommandBand.PlacementMode(following != null);
            }
            if (selected == null) modeOf = null;
            host.Input.Selection?.Follows(selected?.Handle, CommandBand.Followed(following));
        }

        // Null when the object doesn't follow a track or the session can't tell.
        FollowingPlacement FollowingOf(SceneObservation selected) {
            var attachment = host.Editor.Attachment;
            if (selected == null || attachment == null) return null;
            try {
                return attachment.Session.Placements.FollowingOf(selected.Identity);
            } catch {
                return null;
            }
        }

        void MarkBound() {
            var selection = host.Input.Selection;
            if (selection == null) return;
            var selected = host.Selected;
            var shown = selected != null && host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
            var circuit = CommandBand.EditsCoverage(selected?.Identity) ? host.CrossingConnections.SelectedCircuit : null;
            var key = shown ? $"{RuntimeHelpers.GetHashCode(selected)}|{host.Editor.ChangeStamp()}|{circuit}" : null;
            if (key == boundKey) return;
            boundKey = key;
            if (shown) {
                selection.Binds(selected.Handle, BoundIdentities(selected));
            } else {
                selection.Binds(null, Array.Empty<SelectionIdentity>());
            }
        }

        // The track segments the object is bound to; a crossing's are the segments its selected circuit covers.
        SelectionIdentity[] BoundIdentities(SceneObservation inspected) {
            try {
                var covers = inspected.Identity.Structure == CrossingCoverageScene.Structure;
                var segments = covers ? CoveredSegments(inspected) : inspected.BoundSegmentIds;
                return segments
                    .Where(id => !String.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.Ordinal)
                    .Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id))
                    .ToArray();
            } catch {
                return Array.Empty<SelectionIdentity>();
            }
        }

        IEnumerable<string> CoveredSegments(SceneObservation crossing) {
            var circuit = host.CrossingConnections.SelectedCircuit;
            return host.World.CrossingCoverageScene?.CoveredSegments(crossing.Handle, circuit) ?? Array.Empty<string>();
        }
    }
}
