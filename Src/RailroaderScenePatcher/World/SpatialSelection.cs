// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class SpatialSelection {
        readonly WorldSelectionOverlay overlay;
        readonly SpatialSelectionScene scene;
        readonly SelectionSession session;
        SpatialCandidate[] candidates = Array.Empty<SpatialCandidate>();
        SpatialCandidate source;
        SpatialCandidate confirmedMark;
        IReadOnlyList<SelectionIdentity> excluded;
        Vector2? lastPointer;
        object followedFor, boundFor;
        TrackMark followed, entered;
        TrackMark[] bound = new TrackMark[0];
        // Suppress earlier confirmation after Cancel so cleared fields do not show a stale confirmed target.
        bool withdrawn;

        internal SpatialSelection(IInspectionScene inventory, Func<IReadOnlyList<SceneObservation>> entries = null,
            Func<SceneObservation, ObjectMarkingGroupPiece> groupPlacement = null) {
            scene = new SpatialSelectionScene(inventory, entries);
            session = new SelectionSession(scene);
            IReadOnlyList<SceneObservation> known = null;
            HashSet<object> handles = null;
            var counted = -1;
            overlay = new WorldSelectionOverlay(entries, groupPlacement, go => {
                var now = entries?.Invoke();
                if (now == null) return false;
                // Rebuild the handle set when the snapshot instance or count changes (entries can share one GameObject).
                if (!ReferenceEquals(now, known) || handles == null || counted != now.Count) {
                    known = now;
                    counted = now.Count;
                    handles = new HashSet<object>(now.Select(e => e.Handle));
                }
                return handles.Contains(go);
            });
        }

        internal PendingSelection Pending => session.Pending;
        internal WorldPickShield WorldInput => session.WorldInput;
        internal ConfirmedSelection Confirmed => withdrawn ? null : session.Confirmed;
        internal Rect ChoiceListBounds => Pending?.ListOpen == true ? overlay.ChoiceList.Bounds : default;
        internal void ScrollChoiceList(float wheel) => overlay.ChoiceList.Scroll(wheel);
        internal static void HideMarks(OverlayCanvas canvas) => WorldSelectionOverlay.Hide(canvas);
        internal void ClearSurface() => overlay.ClearSurface();
        internal void ForgetGroupPiece(object handle) => overlay.ForgetGroupPiece(handle);

        internal void Binds(object owner, SelectionIdentity[] identities) {
            boundFor = owner;
            bound = (identities ?? new SelectionIdentity[0]).Select(identity => new TrackMark(identity)).ToArray();
        }

        internal void Follows(object owner, SelectionIdentity identity) {
            followedFor = owner;
            followed = identity == null ? null : new TrackMark(identity);
        }

        // The mark of one track graph element. It is rebuilt every RereadFrames frames, so it follows graph edits without a
        // lookup each frame. An element that is missing is not searched again until the relation is reassigned.
        sealed class TrackMark {
            const int RereadFrames = 20;
            readonly SelectionIdentity identity;
            object member;
            SpatialCandidate mark;
            bool missing;
            int readAt;

            internal TrackMark(SelectionIdentity identity) { this.identity = identity; }

            internal string Identifier => identity.Identifier;

            internal SpatialCandidate Current {
                get {
                    if (missing || mark != null && Time.frameCount < readAt + RereadFrames) return mark;
                    try {
                        if (member == null) member = SpatialSelectionScene.Member(identity);
                        mark = SpatialSelectionScene.Of(identity.Kind, member);
                    } catch { mark = null; }
                    missing = mark == null;
                    readAt = Time.frameCount;
                    return mark;
                }
            }
        }

        internal void Begin(SelectionKind kind, SceneObservation origin, bool inspectOnly = false,
            IReadOnlyList<SelectionIdentity> excluded = null, string purpose = null) {
            if (Pending != null) return;
            if (Camera.main == null)
                throw new InvalidOperationException("The Map Editor camera is unavailable. " + PatcherLog.ReportToAuthor);
            SceneCoordinates.Offset();
            this.excluded = excluded;
            var current = Offered(kind, inspectOnly);
            var newSource = origin == null ? null : SpatialSelectionScene.Observe(origin);
            if (current.Length == 0) {
                throw new InvalidOperationException(
                    "Nothing in the loaded map matches this selection. Check the outliner for scene objects or the Map Editor for tracks.");
            }
            session.Begin(kind, purpose ?? Purpose(kind, origin), newSource?.Choice, inspectOnly);
            overlay.ClearInteraction();
            lastPointer = null;
            candidates = current;
            source = newSource;
            // Keep confirmed mark visible when opening a choice for the same object; clear it for a different object.
            if (!ConfirmedFor(origin)) confirmedMark = null;
        }

        static string Purpose(SelectionKind kind, SceneObservation origin) {
            switch (kind) {
                case SelectionKind.SceneObject: return origin == null ? "Select scene object" : "Select replacement scene object";
                case SelectionKind.TrackSegment: return "Select replacement track segment";
                default: return "Select replacement track node";
            }
        }

        internal void Pick(Vector2 pointer, IReadOnlyList<Rect> covered) {
            var pending = Pending;
            if (pending == null || pending.InspectOnly) return;
            // Ignore clicks over UI even if bounds shifted this frame.
            if (covered.Any(rect => rect.Contains(pointer))) return;
            if (pending.ListOpen && overlay.ChoiceList.IsChromeAt(pointer)) {
                overlay.ChoiceList.PressChrome(pointer);
                return;
            }
            var camera = Camera.main;
            if (camera == null) {
                pending.Offer(Array.Empty<SelectionCandidate>());
                return;
            }
            var pick = ResolvePick(pending, camera, pointer, covered);
            // A click matching nothing offered may have hit the slot's excluded current binding.
            var bindingHits = pick.Hit.Choices.Length == 0 && excluded != null && excluded.Count != 0
                ? CurrentBindingHits(camera, pointer, covered)
                : null;
            AcceptPick(pending, pointer, pick, bindingHits);
        }

        internal (bool Hit, Action Apply) ResolveInspectionClick(Vector2 pointer, IReadOnlyList<Rect> covered) {
            var pending = Pending;
            if (pending?.InspectOnly != true || covered.Any(rect => rect.Contains(pointer))) return default;
            if (pending.ListOpen && overlay.ChoiceList.IsChromeAt(pointer)) {
                overlay.ChoiceList.PressChrome(pointer);
                return (true, null);
            }
            var camera = Camera.main;
            if (camera == null) return (false, () => pending.Offer(Array.Empty<SelectionCandidate>()));
            var pick = ResolvePick(pending, camera, pointer, covered);
            return (pick.Hit.Choices.Length != 0, () => AcceptPick(pending, pointer, pick, null));
        }

        SpatialCandidate[] Offered(SelectionKind kind, bool inspectOnly) {
            var all = scene.Scan(kind, inspectOnly).Where(c => c.Points.Length != 0).ToArray();
            if (inspectOnly) return all;
            var offered = new HashSet<SelectionCandidate>(SelectionOffers.For(all.Select(c => c.Choice), false, excluded));
            return all.Where(c => offered.Contains(c.Choice)).ToArray();
        }

        SelectionCandidate[] CurrentBindingHits(Camera camera, Vector2 pointer, IReadOnlyList<Rect> covered) {
            var left = new HashSet<SelectionIdentity>(excluded.Where(identity => identity != null));
            var current = scene.Scan(Pending.Kind)
                .Where(c => c.Points.Length != 0 && left.Contains(c.Choice.Identity))
                .ToArray();
            if (current.Length == 0) return null;
            return overlay.Pick(current, new PassView(camera, SceneCoordinates.Offset()), pointer, covered).Choices;
        }

        sealed class PickResult {
            internal SpatialCandidate[] Candidates;
            internal OverlayPick Hit;
        }

        PickResult ResolvePick(PendingSelection pending, Camera camera, Vector2 pointer, IReadOnlyList<Rect> covered) {
            var current = Offered(pending.Kind, pending.InspectOnly);
            var view = new PassView(camera, SceneCoordinates.Offset());
            return new PickResult {
                Candidates = current,
                Hit = overlay.Pick(current, view, pointer, covered, pending.Candidate, pending.ListOpen)
            };
        }

        void AcceptPick(PendingSelection pending, Vector2 pointer, PickResult pick, SelectionCandidate[] bindingHits) {
            if (!ReferenceEquals(Pending, pending)) return;
            var hits = pick.Hit.Choices;
            var offered = pick.Hit.ListRow && hits.Length == 1 ? pending.Offers.FirstOrDefault(offer => offer.Matches(hits[0])) : null;
            if (offered != null) {
                pending.Choose(offered);
                return;
            }
            candidates = pick.Candidates;
            lastPointer = pointer;
            overlay.ChoiceList.PlaceAt(pointer);
            pending.Offer(hits, pick.Hit.IsCrossingSetup, bindingHits);
        }

        // The map point of the track segment nearest to where the last click landed on the screen.
        internal Vector3? ClickedPoint(SpatialCandidate candidate) {
            var camera = Camera.main;
            var curve = candidate?.ControlPoints;
            if (curve?.Length != 4 || lastPointer == null || camera == null) return null;
            var origin = SceneCoordinates.Offset();
            Vector3? best = null;
            var nearest = float.PositiveInfinity;
            for (var i = 0; i <= 400; i++) {
                var point = SpatialSelectionScene.CurvePoint(curve, i / 400f);
                var screen = camera.WorldToScreenPoint(SceneCoordinates.ToScene(point, origin));
                if (screen.z <= 0) continue;
                // IMGUI Y runs top-down.
                var distance = (new Vector2(screen.x, Screen.height - screen.y) - lastPointer.Value).sqrMagnitude;
                if (distance < nearest) {
                    nearest = distance;
                    best = point;
                }
            }
            return best;
        }

        internal SpatialCandidate Find(SelectionCandidate candidate) =>
            candidates.FirstOrDefault(c => ReferenceEquals(c.Choice, candidate));

        internal SpatialCandidate Confirm() {
            var selected = Find(Pending?.Candidate);
            if (selected == null || !session.Confirm()) return null;
            withdrawn = false;
            ClearMarks();
            confirmedMark = selected;
            return selected;
        }

        internal void Cancel(bool windowClosed = false) {
            if (session.Pending != null) {
                withdrawn = true;
                confirmedMark = null;
            }
            session.Cancel(windowClosed);
            ClearMarks();
        }

        internal void Clear() {
            session.Clear();
            confirmedMark = null;
            withdrawn = false;
            lastPointer = null;
            ClearMarks();
        }

        internal void Consume() {
            session.Consume();
            confirmedMark = null;
        }

        internal void Inspect(SceneObservation entry) {
            if (session.Inspect(entry?.Handle, IdentityOf(entry))) confirmedMark = null;
        }

        internal bool ConfirmedFor(SceneObservation entry) =>
            entry != null && Confirmed?.AppliesTo(entry.Handle, IdentityOf(entry)) == true;
        bool ConfirmedFor(SelectionCandidate choice) => choice != null && Confirmed?.AppliesTo(choice.Handle, choice.Identity) == true;

        static SelectionIdentity IdentityOf(SceneObservation entry) {
            var target = entry?.Identity;
            var incomplete = target == null || new[] { target.Scene, target.Path, target.Component }.Any(String.IsNullOrWhiteSpace);
            return incomplete ? null : SelectionIdentity.SceneObject(target);
        }

        internal void Release() {
            Cancel();
            overlay.Release();
        }

        void ClearMarks() {
            overlay.ClearInteraction();
            source = null;
            candidates = Array.Empty<SpatialCandidate>();
            excluded = null;
        }

        // Map position of the middle of the object's gold frame, or null when it has no measured geometry.
        internal Vector3? FrameMiddle(SceneObservation entry) {
            var middle = overlay.FrameMiddle(SpatialSelectionScene.Observe(entry), SceneCoordinates.Offset());
            return middle.HasValue ? SceneCoordinates.CheckedMap(middle.Value) : (Vector3?)null;
        }

        // Fills the overlay canvas for this frame. Call once the camera has moved. trackPoint and cut are drawn apart from
        // the object position, because car placements read the track point.
        internal void Draw(SceneObservation inspected, IReadOnlyList<Rect> covered, OverlayCanvas canvas, double[] trackPoint = null,
            IReadOnlyList<double[]> cut = null, SpatialCandidate node = null, BindingEnds ends = null, CoverageRoutes routes = null) {
            if (Pending == null && inspected == null && node == null) return;
            var camera = Camera.main;
            if (camera == null) return;
            var forInspected = inspected != null;
            var marks = new InspectedMarks(
                source: source ?? (forInspected ? SpatialSelectionScene.Observe(inspected) : node),
                isSelectionSource: source != null,
                trackPoint: forInspected && trackPoint?.Length == 3 ? TrackPointMark(inspected, trackPoint, cut) : null,
                ends: forInspected ? EndMarks(ends) : null,
                confirmed: ConfirmedRelation(inspected),
                followed: forInspected && ReferenceEquals(followedFor, inspected.Handle) ? followed?.Current : null,
                bound: Bound(inspected),
                quietBound: CommandBand.EditsCoverage(inspected?.Identity),
                entered: forInspected ? EnteredSegment(ends) : null,
                routes: routes);
            overlay.Draw(candidates, Pending, marks, new PassView(camera, SceneCoordinates.Offset()), covered, canvas);
        }

        // The confirmed relation shows only for the object it was chosen for, never as the inspected object itself.
        SpatialCandidate ConfirmedRelation(SceneObservation inspected) {
            if (Confirmed?.Source == null || !ConfirmedFor(inspected) || confirmedMark == null) return null;
            if (Pending != null && !ConfirmedFor(source?.Choice)) return null;
            return ReferenceEquals(confirmedMark.Choice.Handle, inspected.Handle) ? null : confirmedMark;
        }

        static SpatialCandidate TrackPointMark(SceneObservation inspected, double[] trackPoint, IReadOnlyList<double[]> cut) {
            var label = ReferenceReadout.Target(inspected.Identity, ReferenceStatus.Observed);
            var choice = new SelectionCandidate(inspected.Handle, SelectionIdentity.SceneObject(inspected.Identity), label, "track point");
            var path = cut != null && cut.Count >= 2 ? cut.Select(p => WorldSpace.Vector(p)).ToArray() : null;
            return new SpatialCandidate(choice, new[] { WorldSpace.Vector(trackPoint) }, null, path: path);
        }

        SpatialCandidate[] Bound(SceneObservation inspected) {
            if (inspected == null || !ReferenceEquals(boundFor, inspected.Handle)) return new SpatialCandidate[0];
            return bound
                .Select(mark => mark.Current)
                .Where(mark => mark != null)
                .ToArray();
        }

        SpatialCandidate EnteredSegment(BindingEnds ends) {
            if (ends == null) return null;
            if (entered?.Identifier != ends.Segment) {
                entered = new TrackMark(SelectionIdentity.Graph(SelectionKind.TrackSegment, ends.Segment));
            }
            return entered.Current;
        }

        SpatialCandidate[] EndMarks(BindingEnds ends) {
            if (ends == null) return null;
            var identity = SelectionIdentity.Graph(SelectionKind.TrackSegment, ends.Segment);
            SpatialCandidate Mark(string end, double[] at) =>
                new SpatialCandidate(new SelectionCandidate(ends, identity, CommandBand.EndMark(end, ends.Segment), "segment end " + end),
                    new[] { WorldSpace.Vector(at) }, null);
            return new[] { Mark("a", ends.A), Mark("b", ends.B) };
        }
    }
}
