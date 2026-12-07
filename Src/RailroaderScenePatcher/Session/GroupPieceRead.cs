// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The frame and middle of a group of scene objects. The inspected group's piece is kept, because its placement
    // fields show the group's middle: a middle that moved under a typed value would move the group on Apply.
    internal sealed class GroupPieceRead {
        readonly PatcherBehaviour host;
        // The row the kept piece was read for.
        SceneObservation keptFor;
        GroupPlacement.KeptPiece kept;

        internal GroupPieceRead(PatcherBehaviour host) {
            this.host = host;
        }

        // The piece of any row: the kept piece for the inspected object, a new reading for another.
        internal ObjectMarkingGroupPiece Of(SceneObservation row) {
            var selected = host.Selected;
            var inspected = row != null && selected != null && ReferenceEquals(row.Handle, selected.Handle)
                && TargetIdentity.SameObject(row.Identity, selected.Identity);
            return inspected ? Inspected(selected) : Read(row);
        }

        internal ObjectMarkingGroupPiece Inspected(SceneObservation row) {
            if (ReferenceEquals(keptFor, row)) return kept.Piece;
            var sameObject = row != null && keptFor != null && ReferenceEquals(row.Handle, keptFor.Handle)
                && TargetIdentity.SameObject(row.Identity, keptFor.Identity);
            var keptCurrent = kept?.Current != false;
            if (!EnteredEditValues.CarriesGroupPiece(sameObject, keptCurrent)) kept = Keep(row);
            keptFor = row;
            return kept.Piece;
        }

        // The inspected group's frame and middle change when one of its props loads or unloads its model near the
        // camera. Runs every frame: reads the piece again only while no entry depends on the old middle, and shows
        // the placement from the new one.
        internal void FollowModels() {
            var row = host.Selected;
            if (row == null || kept == null || !ReferenceEquals(keptFor, row) || kept.Current) return;
            // Check the flags first; reading the shown placement allocates, and a blocked follow repeats every frame.
            var editing = host.WorldEdit.EditingNumber;
            var gizmoShown = host.PlacementGizmo.Controller != null;
            var guided = host.Guided.Enabled;
            var pending = host.Requests.Pending || host.AfterEdit.Pending;
            if (editing || gizmoShown || guided || pending) return;
            var fields = host.Fields;
            var shown = fields.CurrentPlacement();
            if (!EnteredEditValues.MayFollowGroupMiddle(fields.Placement, shown, editing, gizmoShown, guided, pending)) return;
            kept = Keep(row);
            host.Input.Selection?.ForgetGroupPiece(row.Handle);
            fields.ShowCurrentPlacement();
            // The fields take their text only when the panel is built, so rebuild it; else a typed value would start from the old middle.
            host.Window.RequestRefresh();
        }

        GroupPlacement.KeptPiece Keep(SceneObservation row) => new GroupPlacement.KeptPiece(row?.Handle as GameObject, () => Read(row));

        ObjectMarkingGroupPiece Read(SceneObservation row) {
            return GroupPlacement.Read(row?.Handle as GameObject, row?.Identity, host.World.TrackPlaced);
        }
    }
}
