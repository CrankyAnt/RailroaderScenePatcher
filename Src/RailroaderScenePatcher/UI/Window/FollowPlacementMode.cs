// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Follow placement: the object keeps its placement relative to a track or an endpoint that the user picks in the world.
    internal sealed class FollowPlacementMode : IPlacementMode {
        const string NotPicked = "Choose a track or endpoint and confirm it first.";
        const string StartTip = "Keep the current placement relative to the selected track or endpoint.";
        const string MapChanged = "The map context changed after the track was selected. Select the track again.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;

        internal FollowPlacementMode(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        public string Name => "Follow";
        public string Tip => "Keep the object's placement relative to a chosen track or endpoint.";

        public void Draw(UIPanelBuilder builder, string block) {
            var following = Following(Unavailable(block));
            var picked = PickedAnchor();
            if (following != null) {
                var status = NativeTrackPoses.FollowAnchorStatus(following.Anchor);
                ui.Field(builder, "Following", ScenePatcherUi.Breakable(ReferenceReadout.FollowAnchor(following.Anchor, status)));
                ui.Field(builder, "Offset", String.Join(", ", following.Offset.Select(CommandBand.Number)));
            }
            if (picked != null) {
                var pickedText = ReferenceReadout.Selection(picked.Identity, ReferenceStatus.Observed);
                ui.Field(builder, "Picked", ScenePatcherUi.Breakable(pickedText));
            }
            if (following == null && picked == null) ui.Field(builder, "Following", "Nothing");
            ScenePatcherUi.WrappedLine(builder, $"<style=Footnote>{NextStep(picked != null, following != null)}</style>");
        }

        public UiAct[] Acts(string block) {
            var selected = host.Inspected.Row;
            var identity = selected?.Identity;
            var unavailable = Unavailable(block);
            var picked = PickedAnchor();
            var following = Following(unavailable);
            var cannotStart = unavailable ?? (picked == null ? NotPicked : null);
            var cannotStop = unavailable ?? (following == null ? "This object does not follow a track." : null);
            var cancelPick = ScenePatcherUi.Slot("Cancel", "Cancel the confirmed track or endpoint.", null, CancelPick);
            var stop = ScenePatcherUi.Slot(
                "Stop", "Stop following and keep the current placement.", cannotStop, () => Stop(identity), "Stop following");
            return new[] {
                ScenePatcherUi.Slot("Track", "Choose the track to follow.", unavailable, () => PickTrack(selected)),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to follow.", unavailable, () => PickNode(selected)),
                ScenePatcherUi.Slot("Start", StartTip, cannotStart, () => Start(selected, picked), "Start following"),
                picked != null ? cancelPick : stop,
            };
        }

        static string NextStep(bool picked, bool following) {
            if (picked) return "Click Start to keep the object's placement relative to the selected track or endpoint.";
            if (following) return "Click Stop to end following, or click Track or Node to select a new follow anchor.";
            return "Click Track or Node and select it in the world. Click Confirm, then Start.";
        }

        string Unavailable(string block) => block ?? (host.World.TrackPoses == null ? "Follow is unavailable in this game build." : null);

        // What the object follows now; null when it follows nothing or the session can't say.
        FollowingPlacement Following(string unavailable) {
            if (unavailable != null) return null;
            try {
                return host.Editor.Attachment.Session.Placements.FollowingOf(host.Inspected.Row.Identity);
            } catch {
                return null;
            }
        }

        // The confirmed track or endpoint that was picked for the inspected object, or for no object in particular.
        ConfirmedSelection PickedAnchor() {
            var confirmed = host.Input.Selection?.Confirmed;
            if (confirmed == null || host.Inspected.Row == null || confirmed.Identity.Kind == SelectionKind.SceneObject) return null;
            var inspected = SelectionIdentity.SceneObject(host.Inspected.Row.Identity);
            return confirmed.Source == null || confirmed.Source.Equals(inspected) ? confirmed : null;
        }

        void PickTrack(SceneObservation selected) =>
            host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.Follow);

        void PickNode(SceneObservation selected) => host.Choice.Begin(SelectionKind.TrackNode, selected);

        void CancelPick() {
            host.Input.Selection.Consume();
            host.WorldEdit.End();
        }

        void Start(SceneObservation selected, ConfirmedSelection picked) {
            var identity = selected.Identity;
            var maps = picked.MapIds.ToArray();
            host.Edits.Edit(FeedbackPlace.Follow, "Follow", (session, inspection) => {
                if (!maps.SequenceEqual(host.World.Capabilities.MapIds)) throw new InvalidOperationException(MapChanged);
                return session.Placements.Follow(identity, AnchorOn(picked, selected), inspection, null);
            }, consumes: true);
        }

        // A track anchors the object at the point nearest to it; an endpoint anchors it by its ID.
        FollowAnchor AnchorOn(ConfirmedSelection picked, SceneObservation selected) {
            var id = picked.Identity.Identifier;
            if (picked.Identity.Kind == SelectionKind.TrackNode) return FollowAnchor.Endpoint(id);
            var position = ((GameObject)selected.Handle).transform.position;
            return FollowAnchor.At(host.World.TrackPoses.Nearest(id, position));
        }

        void Stop(TargetIdentity identity) {
            host.Edits.Edit(
                FeedbackPlace.Follow,
                "Stop following",
                (session, inspection) => session.Placements.StopFollowing(identity, inspection));
        }
    }
}
