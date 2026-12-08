// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class BindingEnds {
        internal BindingEnds(string segment, double[] a, double[] b, int read) { Segment = segment; A = a; B = b; Read = read; }
        internal string Segment { get; }
        internal double[] A { get; }
        internal double[] B { get; }
        internal int Read { get; }
    }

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
        internal void BindInput(int index, TMP_InputField field) {
            if (index >= 0 && index < bindingInputs.Length) bindingInputs[index] = field;
        }
        internal void SetSegmentLengthText(TMP_Text text) { segmentLengthText = text; }
        internal void SetPadEndNote(TMP_Text text) { padEndNote = text; }

        internal void Arm() {
            if (padGizmo != null && padGizmo.Closed) padGizmo = null;
            if (Dragging) return;
            var wanted = CommandBand.ShowsPadGizmo(host.Inspected.IsPad, host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab,
                host.Blocks.EditBlock() == null, host.Input.Selection?.Pending != null, host.Guided.Enabled)
                && host.Editor.Attachment != null && host.World.TrackPoses != null && !host.Requests.Busy;
            if (wanted && (host.EditRefresh.Pending || host.Replay.Pending)) return;
            TrackLocation start = null;
            if (wanted) {
                try {
                    start = PadDistance.Start(
                        host.World.TrackPoses, host.Fields.Binding[0], EnteredEditValues.TrackLocation(host.Fields.Binding));
                } catch { start = null; }
            }
            if (start == null) { Cancel(); return; }
            var key = $"{RuntimeHelpers.GetHashCode(host.Inspected.Row)}|{host.Editor.ChangeStamp()}|{start.Segment}";
            if (key == padGizmoKey) {
                if (padGizmo != null && !TrackLocation.Same(padGizmo.Location, start)) try { padGizmo.Retarget(start); } catch { Cancel(); }
                return;
            }
            Cancel();
            padGizmoKey = key;
            try {
                var root = new GameObject("CrankyAnt Scene Patcher pad distance gizmo");
                root.transform.SetParent(host.transform, false);
                padGizmo = root.AddComponent<PadDistanceGizmo>();
                padGizmo.Initialize(
                    host.Editor.Attachment, host.World.TrackPoses, host.Inspected.Row.Identity, start, BeginDrag, Moved, Released,
                    Cancelled);
            } catch (Exception e) { padGizmo = null; host.PlacementGizmo.Unavailable(e); }
        }

        internal void Cancel() {
            var standing = padGizmo; padGizmo = null; padGizmoKey = null;
            standing?.Close();
        }

        internal void CancelDrag() => padGizmo?.Cancel();

        PadBindingGesture BeginDrag(TrackLocation start) {
            var inspected = host.Inspected.Row;
            var world = ((ModObjectWorld)host.World.Capabilities.ModObjectWorld).PadWorld;
            return new PadBindingGesture(start, () => {
                var guard = host.Editor.Attachment.Session.GuardOutcome(inspected.Identity);
                if (guard != null) throw new EditRefusal(guard.Error);
                var observed = host.World.Capabilities.Observe(inspected.Handle, inspected.Identity);
                if (!inspected.Matches(observed)) throw new EditRefusal(InspectedTarget.Changed(inspected, observed));
                return world.Preview(inspected.Handle);
            });
        }

        void Moved(TrackLocation location) {
            if (padDragFields == null) padDragFields = (string[])host.Fields.Binding.Clone();
            if (!EnteredEditValues.FillTrackLocation(host.Fields.Binding, location)) return;
            ShowFields();
        }

        void Released(TrackLocation start, TrackLocation location) {
            var before = padDragFields;
            padDragFields = null; padGizmoKey = null; host.PlacementGizmo.MarkEnded();
            CommandBand.ReleasePad(host.Fields.Binding, before, start, location, host.Inspector.ConnectionsTab.ApplyBinding);
            ShowFields();
            host.Window.Presentation?.RequestRefresh();
        }

        internal bool EditBlocks() => CommandBand.PadGizmoBlocks(padGizmo?.HandleUnderPointer == true, Dragging,
            host.Inspected.IsPad && host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab && FieldEdited);

        void Cancelled(Exception problem) {
            if (padDragFields != null) {
                Array.Copy(padDragFields, host.Fields.Binding, host.Fields.Binding.Length);
                padDragFields = null;
                ShowFields();
            }
            padGizmoKey = null; host.PlacementGizmo.MarkEnded();
            if (problem != null)
                host.Feedback.Refuse(FeedbackPlace.Binding, "Track binding", problem.Message);
            host.Window.Presentation?.RequestRefresh();
        }

        internal TrackLocation StoredBinding(TrackLocation entered) {
            if (entered == null) return null;
            return CommandBand.StoredBinding(entered, host.Inspected.IsPad, host.Inspected.IsPad ? LengthOf(entered.Segment) : null);
        }

        internal void UseFields() { if (CommandBand.DefaultEnd(host.Fields.Binding)) ShowFields(); }

        void ShowFields() {
            for (var i = 0; i < bindingInputs.Length; i++) {
                if (bindingInputs[i] != null && bindingInputs[i].text != host.Fields.Binding[i])
                    bindingInputs[i].SetTextWithoutNotify(host.Fields.Binding[i]);
            }
            ShowSegmentLength();
        }

        internal string SegmentLengthNow() => CommandBand.SegmentLength(host.Fields.Binding[0], LengthOf(host.Fields.Binding[0]));

        double? LengthOf(string segment) {
            try { return host.World.TrackPoses == null ? null : PadDistance.Length(host.World.TrackPoses, segment); } catch { return null; }
        }

        internal void ShowSegmentLength() {
            ShowPadEndNote();
            if (segmentLengthText == null) return;
            var text = "<style=FieldLabel>" + ScenePatcherUi.Literal(SegmentLengthNow() ?? "") + "</style>";
            if (segmentLengthText.text != text) segmentLengthText.text = text;
        }

        internal string PadEndNoteNow() => CommandBand.PadEndNote(host.Fields.Binding, LengthOf(host.Fields.Binding[0]));

        void ShowPadEndNote() {
            if (padEndNote == null) return;
            var text = "<style=Footnote>" + ScenePatcherUi.Literal(PadEndNoteNow()) + "</style>";
            if (padEndNote.text != text) padEndNote.text = text;
        }

        internal BindingEnds MarkedEnds() {
            if (endsFrame == Time.frameCount) return ends;
            endsFrame = Time.frameCount;
            var segment = host.Inspected.IsPad && host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab
                ? CommandBand.MarkedEnds(FieldEdited, Dragging, host.Fields.Binding[0]) : null;
            if (segment == null || host.World.TrackPoses == null) return ends = null;
            if (ends != null && ends.Segment == segment && Time.frameCount < ends.Read + 20) return ends;
            try {
                if (PadDistance.Length(host.World.TrackPoses, segment) == null) return ends = null;
                double[] End(string end) => host.World.TrackPoses.TrackPose(FollowAnchor.At(new TrackLocation(segment, end, 0))).Position;
                ends = new BindingEnds(segment, End("a"), End("b"), Time.frameCount);
            } catch { ends = null; }
            return ends;
        }
    }
}
