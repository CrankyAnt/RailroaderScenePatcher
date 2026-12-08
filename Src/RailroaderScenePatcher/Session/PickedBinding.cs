// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.Session {
    // The track location that the player picked in the world for the inspected object's track binding. The pick
    // fills the binding fields; the player still applies or cancels it.
    internal sealed class PickedBinding {
        const string PickAction = "Select track location";

        readonly PatcherBehaviour host;

        internal PickedBinding(PatcherBehaviour host) {
            this.host = host;
        }

        // The picked point on the track; null when the click couldn't be located on it.
        internal TrackLocation Location { get; private set; }
        internal ConfirmedSelection Selection { get; private set; }
        // True while the pick is still the confirmed choice in the world.
        internal bool Shown => Selection != null && ReferenceEquals(Selection, host.Input.Selection?.Confirmed);

        internal void Clear() {
            Location = null;
            Selection = null;
        }

        // The player cancels the pick: the fields show the object's binding again.
        internal void Cancel() {
            Clear();
            host.Input.Selection?.Consume();
            host.Fields.ReadBinding();
            host.WorldEdit.End();
        }

        // Takes a confirmed track pick as the binding of the inspected object. Returns false when the pick isn't one.
        internal bool TryFill(SpatialCandidate candidate, ConfirmedSelection picked) {
            if (!IsBindingPick(picked)) return false;
            Selection = picked;
            host.Fields.Binding[0] = picked.Identity.Identifier;
            host.PadBinding.UseFields();
            PlaceAtClick(candidate, picked);
            return true;
        }

        // A track segment picked on the Connections tab for an inspected object that binds to track.
        bool IsBindingPick(ConfirmedSelection picked) {
            var selected = host.Inspected.Row;
            var onConnections = host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
            if (picked?.Identity.Kind != SelectionKind.TrackSegment || !onConnections || selected == null) return false;
            var structure = selected.Identity.Structure;
            var bindsToTrack = host.Inspected.IsStarter || structure == TrackMarkerScene.Structure
                || structure == CrossingPadScene.Structure || structure == MilepostScene.Structure;
            if (!bindsToTrack || picked.Source == null) return false;
            return picked.Source.Equals(SelectionIdentity.SceneObject(selected.Identity));
        }

        // Fills the end and distance fields from the clicked point on the picked segment.
        void PlaceAtClick(SpatialCandidate candidate, ConfirmedSelection picked) {
            var poses = host.World.TrackPoses;
            if (poses == null) {
                Refuse($"the track graph is unavailable in this game build. {WindowGuidance.EnterByHand}");
                return;
            }
            try {
                var point = host.Input.Selection.ClickedPoint(candidate);
                if (point == null) {
                    Refuse($"the patcher couldn't find the clicked point on the track segment. {WindowGuidance.EnterByHand}");
                    return;
                }
                var at = poses.Nearest(picked.Identity.Identifier, SceneCoordinates.ToScene(point.Value));
                if (!EnteredEditValues.FillTrackLocation(host.Fields.Binding, at)) {
                    Refuse($"The track location has an invalid segment ID, end, or distance. {WindowGuidance.EnterTrackLocation}");
                    return;
                }
                Location = at;
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                Refuse($"{reason}. {WindowGuidance.EnterByHand}");
            }
        }

        void Refuse(string reason) => host.Feedback.Refuse(FeedbackPlace.Binding, PickAction, reason);
    }
}
