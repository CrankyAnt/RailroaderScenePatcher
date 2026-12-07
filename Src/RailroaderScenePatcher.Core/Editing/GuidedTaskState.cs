// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal enum GuidedTaskKind { Placement, Snap, Activity, Binding, DetachBinding, StarterPlacement, Wreck, MarkerId }
    internal enum GuidedTaskStep { Target, Values, Review, Applied }
    internal sealed class GuidedTaskState {
        internal static readonly IReadOnlyList<GuidedTaskKind> Tasks =
            Array.AsReadOnly((GuidedTaskKind[])Enum.GetValues(typeof(GuidedTaskKind)));
        internal static string BindingTaskBlock(SceneObservation target, Func<string> unavailable) =>
            SupportedEdits.EditsBinding(target.Identity.Structure) ? null : unavailable();
        internal static string TargetBlock(GuidedTaskKind kind, TargetIdentity identity) {
            var coverage = identity != null && (identity.Structure == CrossingCoverageScene.Structure
                || (identity.Structure == null && identity.Component == CrossingCoverageScene.ComponentType));
            if (coverage && kind == GuidedTaskKind.Activity) return SupportedEdits.CrossingNoActivity;
            if (identity?.Structure != ConstructionSceneryScene.Structure) return null;
            return kind == GuidedTaskKind.Activity ? CommandBand.ControllerNoActivity : ControllerTaskBlock(kind);
        }
        static string ControllerTaskBlock(GuidedTaskKind kind) {
            switch (kind) {
                case GuidedTaskKind.Binding:
                case GuidedTaskKind.DetachBinding:
                    return "To change which track the construction controller uses, set its construction segments on the Connections tab.";
                case GuidedTaskKind.StarterPlacement:
                case GuidedTaskKind.Wreck: return "The construction controller isn't a starter placement marker.";
                case GuidedTaskKind.MarkerId: return "The construction controller has no marker ID to replace.";
                default: return null;
            }
        }
        string[] draft = Array.Empty<string>();
        internal bool Enabled { get; private set; }
        internal GuidedTaskStep Step { get; private set; }
        internal GuidedTaskKind? Kind { get; private set; }
        internal SceneObservation Target { get; private set; }
        internal string[] Draft => (string[])draft.Clone();
        internal string Message { get; private set; }
        internal string Recovery { get; private set; }
        internal bool Success { get; private set; }
        bool Underway => Step == GuidedTaskStep.Values || Step == GuidedTaskStep.Review;
        internal void SetValues(string[] values) {
            if (Step == GuidedTaskStep.Values) draft = (string[])values.Clone();
        }
        internal bool Select(SceneObservation target) {
            if (Underway && !SameTarget(Target, target)) {
                Message = "Finish this guided task or return to Inspector before clearing the selection or selecting another object.";
                return false;
            }
            if (Step == GuidedTaskStep.Target) Target = target;
            Message = null;
            return true;
        }
        static bool SameTarget(SceneObservation a, SceneObservation b) {
            if (a == null || b == null || !ReferenceEquals(a.Handle, b.Handle)) return false;
            var x = a.Identity;
            var y = b.Identity;
            return x.Scene == y.Scene && x.Path == y.Path && x.Component == y.Component && x.Structure == y.Structure;
        }
        internal void Review(string refusal = null, string recovery = null) {
            if (!Underway) return;
            Step = GuidedTaskStep.Review;
            ClearOutcome();
            Message = refusal;
            Recovery = recovery;
        }
        void ClearOutcome() {
            Message = null;
            Recovery = null;
            Success = false;
            reviewRefusal = null;
        }
        string reviewRefusal;
        internal string ApplyBlock => Step == GuidedTaskStep.Review ? reviewRefusal : null;
        internal string CheckReview(Func<TargetIdentity, string, string> markerIdRefusal, string recovery) {
            if (Step != GuidedTaskStep.Review || Kind != GuidedTaskKind.MarkerId || Target == null || markerIdRefusal == null) return null;
            var refusal = markerIdRefusal(Target.Identity, draft.Length == 0 ? null : draft[0]);
            if (refusal == null) return null;
            Recovery = recovery;
            reviewRefusal = refusal;
            return refusal;
        }
        internal void Back() {
            if (Step == GuidedTaskStep.Review) Step = GuidedTaskStep.Values;
            else if (Step == GuidedTaskStep.Values) ToTarget();
            else return;
            ClearOutcome();
        }
        void ToTarget() {
            Step = GuidedTaskStep.Target;
            Target = null;
            Kind = null;
            draft = Array.Empty<string>();
        }
        internal void Open() {
            Cancel();
            Enabled = true;
        }
        internal void Cancel() {
            appliedStep = null;
            Enabled = false;
            ToTarget();
            ClearOutcome();
        }
        internal void AnotherTask() {
            if (Step == GuidedTaskStep.Applied) Open();
        }
        internal SceneObservation BackToInspector() {
            if (Step != GuidedTaskStep.Applied) return null;
            var target = Target;
            Cancel();
            return target;
        }
        long? appliedStep;
        internal void Complete(bool applied, string message, string recovery, long? step = null) {
            if (Step != GuidedTaskStep.Review) return;
            Success = applied;
            Message = message;
            Recovery = recovery;
            if (!applied) return;
            Step = GuidedTaskStep.Applied;
            appliedStep = step;
        }
        internal const string AppliedComplete = "The edit is complete. Save when you're done.",
            AppliedUndone = "You undid this edit. Click Redo in the Map Editor to apply it again.",
            AppliedDiscarded = "You undid this edit. A later edit removed it from Redo.";
        internal string AppliedText(Func<long, HistoryStep> stepOf) {
            if (Step != GuidedTaskStep.Applied) return null;
            if (appliedStep == null || stepOf == null) return AppliedComplete;
            switch (stepOf(appliedStep.Value)) {
                case HistoryStep.Undone: return AppliedUndone;
                case HistoryStep.Discarded: return AppliedDiscarded;
                default: return AppliedComplete;
            }
        }
        internal void Start(GuidedTaskKind kind, SceneObservation target, string[] values) {
            var copiedValues = (string[])values.Clone();
            Enabled = true;
            Step = GuidedTaskStep.Values;
            Kind = kind;
            Target = target;
            ClearOutcome();
            draft = copiedValues;
        }
    }
}
