// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The values of one group of fields that the player typed but didn't apply.
    internal sealed class FieldDraft {
        internal readonly string Label;
        // The fields of the window that the values go back into.
        internal readonly string[] Fields;
        internal readonly string[] Values;

        internal FieldDraft(string label, string[] fields) {
            Label = label;
            Fields = fields;
            Values = (string[])fields.Clone();
        }
    }

    // What the player typed for an object without applying it, set aside while an edit reads the object again.
    internal sealed class EditDrafts {
        internal readonly SceneObservation Target;
        internal readonly IReadOnlyList<FieldDraft> Groups;

        internal EditDrafts(SceneObservation target, IReadOnlyList<FieldDraft> groups) {
            Target = target;
            Groups = groups;
        }
    }

    // The text of the fields in which the player types values for the inspected object, and the values the object
    // has now. A field shows the object's value until the player types another one.
    internal sealed class EditFields {
        const int PlacementCount = 6;
        const int BindingCount = 3;

        readonly PatcherBehaviour host;

        internal EditFields(PatcherBehaviour host) {
            this.host = host;
        }

        // Position x, y, z and rotation x, y, z.
        internal string[] Placement { get; } = { "", "", "", "", "", "" };
        // Segment ID, end and distance of a track location.
        internal string[] Binding { get; } = { "", "a", "" };
        internal string[] Segments { get; } = { "" };
        internal string[] PadLength { get; } = { "" };

        // Shows the object's values in every field; an object without a placement keeps what the fields show.
        internal void ReadPlacement() {
            if (ShowCurrentPlacement()) ReadBinding();
        }

        // Returns false when the inspected object has no placement to show.
        internal bool ShowCurrentPlacement() {
            var current = CurrentPlacement();
            if (current == null) return false;
            Array.Copy(current, Placement, PlacementCount);
            return true;
        }

        // The player leaves a placement field without applying: the fields show the object's values again.
        internal void ReadNumericPlacement() {
            host.WorldEdit.End();
            host.Window.Presentation?.ClearFocus();
            ReadPlacement();
        }

        internal void ReadBinding() {
            Array.Copy(CurrentBinding(), Binding, BindingCount);
            Segments[0] = CommandBand.SegmentText(CurrentSegments());
            host.MarkerIds.Fields[0] = host.MarkerIds.CurrentMarkerId();
            PadLength[0] = PadLengthText();
        }

        internal string[] CurrentPlacement() => PlacementValues()?.Select(CommandBand.Number).ToArray();

        // Position and rotation in degrees; a group shows the position of its middle. Null without a whole placement.
        internal double[] PlacementValues() {
            var selected = host.Selected;
            if (selected == null || selected.Position.Count != 3 || selected.Rotation.Count != 4) return null;
            var rotation = selected.Rotation;
            var angles = new Quaternion((float)rotation[0], (float)rotation[1], (float)rotation[2], (float)rotation[3]).eulerAngles;
            var position = selected.Position;
            var middle = host.GroupPiece.Inspected(selected)?.Center;
            if (middle.HasValue) {
                var placement = new Placement(selected.Position.ToArray(), selected.Rotation.ToArray());
                position = GizmoDrag.AtMiddle(placement, middle.Value).Position;
            }
            return new[] { position[0], position[1], position[2], angles.x, angles.y, angles.z };
        }

        internal string[] CurrentBinding() {
            var at = host.Selected?.MarkerLocation;
            if (at == null) return new[] { "", "a", "" };
            return new[] { at.Segment ?? "", at.End, CommandBand.Number(at.Distance) };
        }

        internal IReadOnlyList<string> CurrentSegments() {
            var attachment = host.Editor.Attachment;
            if (!host.Kind.HoldsConstructionSegments || attachment == null) return Array.Empty<string>();
            try {
                var segments = attachment.Session.ConstructionSegmentsOf(host.Selected.Identity);
                return segments?.Ids ?? (IReadOnlyList<string>)Array.Empty<string>();
            } catch {
                return Array.Empty<string>();
            }
        }

        string PadLengthText() => host.Selected?.PadLength is double length ? CrossingPadScene.DisplayLength(length) : "";

        // Sets aside what the player typed and didn't apply. submitted are the fields that the running edit applies.
        internal EditDrafts ReadDrafts(string[] submitted = null) {
            if (host.Selected == null) return null;
            var drafts = new List<FieldDraft>();

            void Add(string label, string[] fields, string[] observed) {
                if (EnteredEditValues.IsDraft(fields, observed, submitted)) drafts.Add(new FieldDraft(label, fields));
            }

            Add("Placement", Placement, CurrentPlacement());
            Add("Track location", Binding, CurrentBinding());
            Add("Segments", Segments, new[] { CommandBand.SegmentText(CurrentSegments()) });
            Add("Replacement ID", host.MarkerIds.Fields, new[] { host.MarkerIds.CurrentMarkerId() });
            Add("Pad length", PadLength, new[] { PadLengthText() });
            return new EditDrafts(host.Selected, drafts);
        }

        // Puts the drafts back into their fields; when another object is inspected by now, tells what was dropped.
        internal void RestoreDrafts(EditDrafts drafts) {
            if (drafts == null) return;
            var selected = host.Selected;
            var target = drafts.Target;
            var sameTarget = selected != null && ReferenceEquals(target.Handle, selected.Handle)
                && TargetIdentity.SameObject(target.Identity, selected.Identity);
            host.Feedback.Inspecting(selected?.Handle, preserve: true);
            foreach (var draft in drafts.Groups) {
                if (sameTarget) {
                    Array.Copy(draft.Values, draft.Fields, draft.Fields.Length);
                } else {
                    var values = String.Join(" / ", draft.Values);
                    host.Feedback.AddNotice(FeedbackPlace.Modification, $"Cleared unapplied values for {draft.Label} ({values}).");
                }
            }
        }
    }
}
