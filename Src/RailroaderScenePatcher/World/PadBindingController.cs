// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // A segment and the map positions of its two ends, as the world marks them while a binding field is edited.
    internal sealed class BindingEnds {
        internal BindingEnds(string segment, double[] a, double[] b, int read) { Segment = segment; A = a; B = b; Read = read; }
        internal string Segment { get; }
        internal double[] A { get; }
        internal double[] B { get; }
        internal int Read { get; }
    }

    // Manages a crossing pad's distance gizmo on its Connections tab, live binding field updates, segment length,
    // end note, and world end-markers while a binding field is edited.
    internal sealed class PadBindingController {
        readonly PatcherBehaviour host;
        PadDistanceGizmo padGizmo;
        string padGizmoKey;
        string[] padDragFields;
        readonly TMP_InputField[] bindingInputs = new TMP_InputField[3];
        TMP_Text segmentLengthText;
        TMP_Text padEndNote;
        int endsFrame = -1;
        BindingEnds ends;

        internal PadBindingController(PatcherBehaviour host) { this.host = host; }

        internal bool Shown => padGizmo?.Shown == true;
        internal bool Dragging => padGizmo?.Active == true;
        internal bool FieldEdited => bindingInputs.Any(input => input != null && input.isFocused);
        internal void BindInput(int index, TMP_InputField field) { if (index >= 0 && index < bindingInputs.Length) bindingInputs[index] = field; }
        internal void SetSegmentLengthText(TMP_Text text) { segmentLengthText = text; }
        internal void SetPadEndNote(TMP_Text text) { padEndNote = text; }

        internal void Arm() {
            if (padGizmo != null && padGizmo.Closed) padGizmo = null;
            if (Dragging) return;
            var wanted = CommandBand.ShowsPadGizmo(host.IsPad, host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab,
                host.EditBlock() == null, host.Selection?.Pending != null, host.Guided.Enabled)
                && host.Attachment != null && host.TrackPoses != null && !host.Requests.Busy;
            if (wanted && host.HasPendingRefreshOrReplay) return;
            TrackLocation start = null;
            if (wanted) {
                try { start = PadDistance.Start(host.TrackPoses, host.BindingFields[0], EnteredEditValues.TrackLocation(host.BindingFields)); } catch { start = null; }
            }
            if (start == null) { Cancel(); padGizmoKey = null; return; }
            var key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(host.Selected) + "|" + host.ChangeStamp() + "|" + start.Segment;
            if (key == padGizmoKey) {
                if (padGizmo != null && !PadDistance.Same(padGizmo.Location, start)) try { padGizmo.Retarget(start); } catch { Cancel(); }
                return;
            }
            Cancel();
            padGizmoKey = key;
            try {
                var root = new GameObject("CrankyAnt Scene Patcher pad distance gizmo");
                root.transform.SetParent(host.transform, false);
                padGizmo = root.AddComponent<PadDistanceGizmo>();
                padGizmo.Initialize(host.Attachment, host.TrackPoses, host.Selected.Identity, start, BeginDrag, Moved, Released, Cancelled);
            } catch (Exception e) { padGizmo = null; host.GizmoUnavailable(e); }
        }

        internal void Cancel() {
            var standing = padGizmo; padGizmo = null; padGizmoKey = null;
            standing?.Close();
        }

        internal void CancelDrag() => padGizmo?.Cancel();

        PadBindingGesture BeginDrag(TrackLocation start) {
            var inspected = host.Selected;
            var world = ((ModObjectWorld)host.Capabilities.ModObjectWorld).PadWorld;
            return new PadBindingGesture(start, () => {
                var guard = host.Attachment.Session.GuardOutcome(inspected.Identity);
                if (guard != null) throw new EditRefusal(guard.WindowError ?? guard.Error);
                var observed = host.Capabilities.Observe(inspected.Handle, inspected.Identity);
                if (!inspected.Matches(observed)) throw new EditRefusal(InspectedTarget.Changed(inspected, observed));
                return world.Preview(inspected.Handle);
            });
        }

        void Moved(TrackLocation location) {
            if (padDragFields == null) padDragFields = (string[])host.BindingFields.Clone();
            if (!EnteredEditValues.FillTrackLocation(host.BindingFields, location)) return;
            ShowFields();
        }

        void Released(TrackLocation start, TrackLocation location) {
            var before = padDragFields;
            padDragFields = null; padGizmoKey = null; host.MarkGizmoEnded();
            CommandBand.ReleasePad(host.BindingFields, before, start, location, host.Inspector.ApplyBinding);
            ShowFields();
            host.Presentation?.RequestRefresh();
        }

        internal bool EditBlocks() => CommandBand.PadGizmoBlocks(padGizmo?.HandleUnderPointer == true, Dragging,
            host.IsPad && host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab && FieldEdited);

        void Cancelled(Exception problem) {
            if (padDragFields != null) { Array.Copy(padDragFields, host.BindingFields, host.BindingFields.Length); padDragFields = null; ShowFields(); }
            padGizmoKey = null; host.MarkGizmoEnded();
            if (problem != null)
                host.Feedback.Refuse(PatcherBehaviour.BindingPlace, "Track binding", problem.Message, windowReason: ReferenceReadout.WindowReason(problem));
            host.Presentation?.RequestRefresh();
        }

        internal TrackLocation StoredBinding(TrackLocation entered) {
            if (entered == null) return null;
            double? length = null;
            try { if (host.IsPad && host.TrackPoses != null) length = PadDistance.Length(host.TrackPoses, entered.Segment); } catch { length = null; }
            return CommandBand.StoredBinding(entered, host.IsPad, length);
        }

        internal void UseFields() { if (CommandBand.DefaultEnd(host.BindingFields)) ShowFields(); }

        void ShowFields() {
            for (var i = 0; i < bindingInputs.Length; i++)
                if (bindingInputs[i] != null && bindingInputs[i].text != host.BindingFields[i]) bindingInputs[i].SetTextWithoutNotify(host.BindingFields[i]);
            ShowSegmentLength();
        }

        internal string SegmentLengthNow() {
            double? length = null;
            try { if (host.TrackPoses != null) length = PadDistance.Length(host.TrackPoses, host.BindingFields[0]); } catch { length = null; }
            return CommandBand.SegmentLength(host.BindingFields[0], length);
        }

        internal void ShowSegmentLength() {
            ShowPadEndNote();
            if (segmentLengthText == null) return;
            var text = "<style=FieldLabel>" + ScenePatcherUi.Literal(SegmentLengthNow() ?? "") + "</style>";
            if (segmentLengthText.text != text) segmentLengthText.text = text;
        }

        internal string PadEndNoteNow() {
            double? length = null;
            try { if (host.TrackPoses != null) length = PadDistance.Length(host.TrackPoses, host.BindingFields[0]); } catch { length = null; }
            return CommandBand.PadEndNote(host.BindingFields, length);
        }

        void ShowPadEndNote() {
            if (padEndNote == null) return;
            var text = "<style=Footnote>" + ScenePatcherUi.Literal(PadEndNoteNow()) + "</style>";
            if (padEndNote.text != text) padEndNote.text = text;
        }

        internal BindingEnds MarkedEnds() {
            if (endsFrame == Time.frameCount) return ends;
            endsFrame = Time.frameCount;
            var segment = host.IsPad && host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab
                ? CommandBand.MarkedEnds(FieldEdited, Dragging, host.BindingFields[0]) : null;
            if (segment == null || host.TrackPoses == null) return ends = null;
            if (ends != null && ends.Segment == segment && Time.frameCount < ends.Read + 20) return ends;
            try {
                if (PadDistance.Length(host.TrackPoses, segment) == null) return ends = null;
                ends = new BindingEnds(segment, host.TrackPoses.TrackPose(TrackAnchor.At(new TrackLocation(segment, "a", 0))).Position,
                    host.TrackPoses.TrackPose(TrackAnchor.At(new TrackLocation(segment, "b", 0))).Position, Time.frameCount);
            } catch { ends = null; }
            return ends;
        }
    }
}
