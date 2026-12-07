// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // The edits to where an object stands and whether it is active: a fixed placement, a placement that follows a
    // track, and the change from one to the other.
    internal sealed class PlacementEdits {
        readonly PatchEditingSession session;
        readonly PatchEngine engine;
        readonly SceneTargetHandler scene;

        internal PlacementEdits(PatchEditingSession session) {
            this.session = session;
            engine = session.Engine;
            scene = session.Scene;
        }

        // placement is in map coordinates; null leaves the placement alone. A null active leaves the activity alone.
        internal Outcome Edit(
            TargetIdentity target, Placement placement, bool? active, InspectedTarget inspected = null,
            Action validateBeforeMutation = null) {
            return session.Steps.Change("Edit scene object", target, inspected, existing => {
                if (placement == null && active == null) throw new InvalidOperationException("Nothing to change");
                if (placement != null) Placement.Checked(placement.Position, placement.Rotation);
                var following = FollowingIn(existing);
                var edited = placement == null
                    ? (JObject)existing?["placement"]?.DeepClone()
                    : PlacementJson(target, following, placement);
                return ModificationJson.WithPlacement(target, existing, edited, active, preserveStarter: true);
            }, validateBeforeMutation);
        }

        // An object that follows a track keeps following it: the new placement is recorded relative to its anchor.
        JObject PlacementJson(TargetIdentity target, FollowingPlacement following, Placement placement) {
            if (following == null) return ModificationJson.Fixed(Recorded(target, placement));
            var anchor = following.Anchor;
            var relative = FollowingPlacement.Relative(anchor, TrackPose(anchor), placement.Position, placement.Rotation);
            return ModificationJson.Following(relative);
        }

        internal Outcome Follow(
            TargetIdentity target, FollowAnchor anchor, InspectedTarget inspected = null, Action validateBeforeMutation = null) {
            return session.Steps.Change("Follow track", target, inspected, existing => {
                if (anchor == null) throw new InvalidOperationException("Select a track or endpoint to follow.");
                if (existing != null) ModificationParser.Parse(existing);
                var current = CurrentInMap(target);
                Placement.Checked(current?.Position, current?.Rotation);
                var following = FollowingPlacement.Relative(anchor, TrackPose(anchor), current.Position, current.Rotation);
                return ModificationJson.WithPlacement(target, existing, ModificationJson.Following(following));
            }, validateBeforeMutation, "follow-");
        }

        internal Outcome StopFollowing(TargetIdentity target, InspectedTarget inspected = null) {
            return session.Steps.Change("Stop following track", target, inspected, existing => {
                if (FollowingIn(existing) == null) {
                    throw new InvalidOperationException("The edited mod doesn't set a following placement for this object");
                }
                var current = CurrentInMap(target);
                var where = Recorded(target, Placement.Checked(current.Position, current.Rotation));
                return ModificationJson.WithPlacement(target, existing, ModificationJson.Fixed(where));
            });
        }

        // The following placement the file records for the object; null when it records none.
        internal FollowingPlacement FollowingOf(TargetIdentity target) {
            if (session.Document == null) return null;
            try {
                var own = session.Entries.Own(engine.ResolveUnique(target));
                return own.Count == 1 ? FollowingIn(own[0]) : null;
            } catch (InvalidOperationException) {
                return null;
            }
        }

        static FollowingPlacement FollowingIn(JObject existing) =>
            existing == null ? null : ModificationParser.Parse(existing).State.Placement?.Following;

        // Converts map coordinates to the frame-relative coordinates the file records.
        Placement Recorded(TargetIdentity target, Placement inMap) => scene.Recorded(engine.ResolveUnique(target), inMap);

        Placement CurrentInMap(TargetIdentity target) {
            var resolved = engine.ResolveUnique(target);
            return scene.InMap(resolved, scene.Read(resolved).Placement);
        }

        TrackPose TrackPose(FollowAnchor anchor) {
            var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
            if (tracks == null) throw new InvalidOperationException("Following placement is unavailable in this scene");
            return tracks.TrackPose(anchor);
        }
    }
}
