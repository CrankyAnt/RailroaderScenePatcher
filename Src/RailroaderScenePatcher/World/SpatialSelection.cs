// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class SpatialCandidate {
        internal SelectionCandidate Choice { get; }
        internal SceneObservation Observation { get; }
        internal Vector3[] Points { get; }
        internal Vector3[] ControlPoints { get; }
        // A path of straight pieces in map coordinates that the marking draws as a ribbon, such as the track a car cut
        // stands on; null for every other candidate.
        internal Vector3[] Path { get; }
        internal string Details { get; }
        internal Vector3 Position => Points[Points.Length / 2];
        // The objects below the candidate's object whose renderers make up its frame, such as the crossbucks and pad of
        // one crossing without signals where several crossings share their crossing object; null for all of them.
        internal IReadOnlyList<GameObject> Parts { get; }
        // The parts that lie on their track, such as a crossing pad, whose boxes are framed whole and not cut off where
        // they meet the ground; null for none.
        internal IReadOnlyList<GameObject> UncutParts { get; }

        internal SpatialCandidate(SelectionCandidate choice, Vector3[] points, string details, SceneObservation observation = null, Vector3[] controlPoints = null, Vector3[] path = null, IReadOnlyList<GameObject> parts = null, IReadOnlyList<GameObject> uncutParts = null) {
            Parts = parts; UncutParts = uncutParts;
            Choice = choice;
            Points = points;
            Details = details;
            Observation = observation;
            ControlPoints = controlPoints;
            Path = path;
        }
    }

    internal sealed class SpatialSelectionScene : ISelectionScene {
        readonly IInspectionScene inventory;
        // The entries of the inventory snapshot, or null. With them the scene objects offered for a choice are the
        // snapshot's observations and no discovery runs for a choice; confirming reads the chosen object itself.
        readonly Func<IReadOnlyList<SceneObservation>> entries;
        internal SpatialSelectionScene(IInspectionScene inventory, Func<IReadOnlyList<SceneObservation>> entries = null) { this.inventory = inventory; this.entries = entries; }
        // Every current candidate of one identity. A scene object is resolved by its path and observed now, so two
        // objects at one path are both returned and an object that is gone or no longer observed is not. A scene that
        // cannot observe one object, and a track identity, read every candidate of the kind.
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) {
            if (identity.Kind != SelectionKind.SceneObject || !inventory.CanObserveSingle) return Discover(identity.Kind);
            var found = new List<SelectionCandidate>();
            foreach (var target in SceneHierarchy.LoadedAt(identity.Target.Scene, identity.Target.Path)) {
                var observation = inventory.Observe(target, identity.Target);
                if (observation != null) found.Add(Observe(observation).Choice);
            }
            return found;
        }
        public IEnumerable<string> MapIds => inventory.MapIds;
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => Scan(kind, inspectOnly: true).Select(c => c.Choice);

        internal static SpatialCandidate Observe(SceneObservation entry) {
            var position = entry.Position.Count == 3
                ? new[] { new Vector3((float)entry.Position[0], (float)entry.Position[1], (float)entry.Position[2]) }
                : Array.Empty<Vector3>();
            var label = CommandBand.CandidateLabel(entry);
            var details = entry.ConnectionReferences.Select(reference => reference.Caption + ": " + reference.Display()).ToList();
            if (entry.MarkerId != null)
                details.Insert(0, ReferenceReadout.Id(ReferenceKind.Marker, entry.MarkerId, entry.MarkerIdStatus));
            if (entry.MarkerLocation != null)
                details.Insert(0, "Stored track binding: " + (String.IsNullOrWhiteSpace(entry.MarkerLocation.Segment) ? "Detached" : ReferenceReadout.Location(entry.MarkerLocation, entry.MarkerLocationStatus)));
            return new SpatialCandidate(new SelectionCandidate(entry.Handle, SelectionIdentity.SceneObject(entry.Identity), label),
                position, String.Join("\n", details), entry);
        }

        internal IEnumerable<SpatialCandidate> Scan(SelectionKind kind, bool inspectOnly = false) {
            if (kind == SelectionKind.SceneObject) {
                var snapshot = entries?.Invoke();
                // The crossing object of a crossing without signals can be inspected from its complex's choice list.
                // It is not a replacement target picked in the world.
                foreach (var observation in snapshot != null && snapshot.Count != 0 ? snapshot : inventory.Discover())
                    if (inspectOnly || !NativeSceneObjects.OfferedOnlyByGroup(observation)) yield return Observe(observation);
                yield break;
            }

            var graph = Graph.Shared;
            IEnumerable members = graph == null ? null : kind == SelectionKind.TrackSegment ? (IEnumerable)graph.AllSegments : graph.Nodes;
            if (members == null) throw new InvalidOperationException("The patcher can't read the track collection for the loaded map. " + PatcherLog.ReportToAuthor);
            foreach (var member in members) {
                var candidate = Of(kind, member);
                if (candidate != null) yield return candidate;
            }
        }

        // The loaded segment or node with this ID, or null.
        internal static object Member(SelectionIdentity identity) {
            var graph = Graph.Shared;
            if (graph == null) return null;
            if (identity.Kind == SelectionKind.TrackSegment) {
                if (graph.AllSegments == null) return null;
                foreach (var segment in graph.AllSegments) if (segment != null && segment.id == identity.Identifier) return segment;
                return null;
            }
            if (graph.Nodes == null) return null;
            foreach (var node in graph.Nodes) if (node != null && node.id == identity.Identifier) return node;
            return null;
        }
        // One segment or node of the track graph as a candidate with its current geometry, or null without an ID.
        internal static SpatialCandidate Of(SelectionKind kind, object member) {
            if (member == null) return null;
            if (kind == SelectionKind.TrackNode) {
                if (!(member is TrackNode node) || String.IsNullOrWhiteSpace(node.id)) return null;
                var nodeIdentity = SelectionIdentity.Graph(kind, node.id);
                var point = node.Position;
                return new SpatialCandidate(new SelectionCandidate(node, nodeIdentity, ReferenceReadout.Selection(nodeIdentity, ReferenceStatus.Observed), Coordinates(point)),
                    Finite(point) ? new[] { point } : Array.Empty<Vector3>(), "Map position: x=" + ShownNumber.Text(point.x) + ", y=" + ShownNumber.Text(point.y) + ", z=" + ShownNumber.Text(point.z));
            }

            if (!(member is TrackSegment segment) || String.IsNullOrWhiteSpace(segment.id)) return null;
            var identity = SelectionIdentity.Graph(kind, segment.id);
            var a = segment.a;
            var b = segment.b;
            if (a == null || b == null) {
                return new SpatialCandidate(new SelectionCandidate(segment, identity, ReferenceReadout.Selection(identity, ReferenceStatus.Observed), "Missing endpoints"),
                    Array.Empty<Vector3>(), "Endpoints unavailable");
            }
            var endA = a.id;
            var endB = b.id;
            var curve = segment.Curve;
            var p0 = curve.P0;
            var p1 = curve.P1;
            var p2 = curve.P2;
            var p3 = curve.P3;
            var points = Array.Empty<Vector3>();
            bool active = segment.Available && segment.GroupEnabled;
            if (!String.IsNullOrWhiteSpace(endA) && !String.IsNullOrWhiteSpace(endB) &&
                Finite(p0) && Finite(p1) && Finite(p2) && Finite(p3)) {
                points = new Vector3[17];
                for (int i = 0; i < points.Length; i++) {
                    float t = (float)i / (points.Length - 1);
                    float s = 1 - t;
                    points[i] = s * s * s * p0 + 3 * s * s * t * p1 + 3 * s * t * t * p2 + t * t * t * p3;
                }
            }
            var ends = "Endpoints: " + ReferenceReadout.Id(ReferenceKind.Node, endA, ReferenceStatus.Observed) + " / " + ReferenceReadout.Id(ReferenceKind.Node, endB, ReferenceStatus.Observed);
            var evidence = String.Join("|", active.ToString(), endA, endB, Coordinates(p0), Coordinates(p1), Coordinates(p2), Coordinates(p3));
            var label = ReferenceReadout.Selection(identity, ReferenceStatus.Observed) + (active ? "" : " [inactive]");
            return new SpatialCandidate(new SelectionCandidate(segment, identity, label, evidence), points, ends,
                controlPoints: new[] { p0, p1, p2, p3 });
        }

        static bool Finite(Vector3 point) => IsFinite(point.x) && IsFinite(point.y) && IsFinite(point.z);
        static bool IsFinite(float n) => !Single.IsNaN(n) && !Single.IsInfinity(n);
        static string Coordinates(Vector3 point) =>
            String.Format(CultureInfo.InvariantCulture, "{0:R}, {1:R}, {2:R}", point.x, point.y, point.z);
    }

    internal sealed class SpatialSelection {
        readonly WorldSelectionOverlay overlay = new WorldSelectionOverlay();
        readonly SpatialSelectionScene scene;
        readonly SelectionSession session;
        SpatialCandidate[] candidates = Array.Empty<SpatialCandidate>();
        SpatialCandidate source;
        // The confirmed target, kept for its world marking. The confirmation itself knows the inventory entry it was
        // confirmed for.
        SpatialCandidate confirmedMark;
        // The track element the inspected object follows, and the object. Its marking is rebuilt from the element
        // itself a few times a second, so it moves with the track; the element is looked up once.
        SelectionIdentity followed;
        object followedFor, followedMember;
        SpatialCandidate followedMark;
        int followedAt;
        bool followedMissing;
        // What the inspected object is bound to now, while its Connections tab is open: the track elements of its
        // current binding, native or set by a patch. Their markings are rebuilt from the graph elements a few times a
        // second, as the followed track's is.
        SelectionIdentity[] bound = new SelectionIdentity[0];
        object boundFor;
        object[] boundMembers;
        SpatialCandidate[] boundMarks = new SpatialCandidate[0];
        int boundAt;
        internal void Binds(object owner, SelectionIdentity[] identities) {
            boundFor = owner; bound = identities ?? new SelectionIdentity[0]; boundMembers = null; boundMarks = new SpatialCandidate[0];
        }
        SpatialCandidate[] Bound(SceneObservation inspected) {
            if (bound.Length == 0 || inspected == null || !ReferenceEquals(boundFor, inspected.Handle)) return new SpatialCandidate[0];
            if (boundMembers != null && Time.frameCount < boundAt + 20) return boundMarks;
            try {
                if (boundMembers == null) boundMembers = bound.Select(SpatialSelectionScene.Member).ToArray();
                boundMarks = bound.Select((identity, index) => boundMembers[index] == null ? null : SpatialSelectionScene.Of(identity.Kind, boundMembers[index])).Where(mark => mark != null).ToArray();
            } catch { boundMarks = new SpatialCandidate[0]; boundMembers = new object[bound.Length]; }
            boundAt = Time.frameCount;
            return boundMarks;
        }
        internal void Follows(object owner, SelectionIdentity identity) {
            followedFor = owner; followed = identity; followedMember = null; followedMark = null; followedMissing = false;
        }
        SpatialCandidate Followed(SceneObservation inspected) {
            if (followed == null || inspected == null || !ReferenceEquals(followedFor, inspected.Handle) || followedMissing) return null;
            if (followedMark != null && Time.frameCount < followedAt + 20) return followedMark;
            try {
                if (followedMember == null) followedMember = SpatialSelectionScene.Member(followed);
                followedMark = followedMember == null ? null : SpatialSelectionScene.Of(followed.Kind, followedMember);
            } catch { followedMark = null; }
            // An element that is not in the graph is not searched for again until the relation is read again.
            if (followedMark == null) followedMissing = true;
            followedAt = Time.frameCount;
            return followedMark;
        }
        internal PendingSelection Pending => session.Pending;
        internal WorldPickShield WorldInput => session.WorldInput;
        // The last confirmation, until a later choice is cancelled: after Cancel nothing is chosen, so the panel shows no
        // earlier target as confirmed beside fields that were cleared.
        bool withdrawn;
        internal ConfirmedSelection Confirmed => withdrawn ? null : session.Confirmed;

        internal SpatialSelection(IInspectionScene inventory, Func<IReadOnlyList<SceneObservation>> entries = null,
            Func<SceneObservation, ObjectMarkingGroupPiece> groupPlacement = null) {
            scene = new SpatialSelectionScene(inventory, entries);
            session = new SelectionSession(scene);
            // The overlay decides the complexes from the inventory snapshot.
            overlay.Inventory = entries;
            overlay.GroupPlacementPiece = groupPlacement;
            // The overlay asks which objects are inventory objects; the set follows the inventory snapshot.
            IReadOnlyList<SceneObservation> known = null; HashSet<object> handles = null; var counted = -1;
            overlay.IsInventory = go => {
                var now = entries?.Invoke();
                if (now == null) return false;
                // The set is built again when the snapshot is another one or has another number of entries; that
                // number is kept beside the set, because two entries of one object make the set smaller than the list.
                if (!ReferenceEquals(now, known) || handles == null || counted != now.Count) { known = now; counted = now.Count; handles = new HashSet<object>(now.Select(e => e.Handle)); }
                return handles.Contains(go);
            };
        }

        // The candidates a choice shows and offers: every candidate of its kind with a usable position, less those a
        // patch could not name when the choice is for a scene patch file (SelectionOffers).
        SpatialCandidate[] Offered(SelectionKind kind, bool inspectOnly) {
            var all = scene.Scan(kind, inspectOnly).Where(c => c.Points.Length != 0).ToArray();
            if (inspectOnly) return all;
            var offered = new HashSet<SelectionCandidate>(SelectionOffers.For(all.Select(c => c.Choice), false, excluded));
            return all.Where(c => offered.Contains(c.Choice)).ToArray();
        }
        SelectionCandidate[] CurrentBindingHits(Camera camera, Vector2 pointer, IReadOnlyList<Rect> covered) {
            var left = new HashSet<SelectionIdentity>(excluded.Where(identity => identity != null));
            var current = scene.Scan(Pending.Kind).Where(c => c.Points.Length != 0 && left.Contains(c.Choice.Identity)).ToArray();
            return current.Length == 0 ? null : overlay.Pick(current, camera, SceneCoordinates.Offset(), pointer, covered, null, out _, out _);
        }
        IReadOnlyList<SelectionIdentity> excluded;
        internal void Begin(SelectionKind kind, SceneObservation origin, bool inspectOnly = false, IReadOnlyList<SelectionIdentity> excluded = null, string purpose = null) {
            if (Pending != null) return;
            if (Camera.main == null) throw new InvalidOperationException("The Map Editor camera is unavailable. " + PatcherLog.ReportToAuthor);
            SceneCoordinates.Offset();
            this.excluded = excluded;
            var current = Offered(kind, inspectOnly);
            var newSource = origin == null ? null : SpatialSelectionScene.Observe(origin);
            if (current.Length == 0) throw new InvalidOperationException("No eligible objects or tracks were found in the loaded map. " + WindowGuidance.CheckOutlinerOrTracks);
            purpose = purpose ?? (kind == SelectionKind.SceneObject
                ? (origin == null ? "Select scene object" : "Select replacement scene object")
                : (kind == SelectionKind.TrackSegment ? "Select replacement track segment" : "Select replacement track node"));
            session.Begin(kind, purpose, newSource?.Choice, inspectOnly);
            overlay.ClearInteraction();
            lastPointer = null;
            candidates = current;
            source = newSource;
            // A choice for the same object keeps that object's confirmed relation in view, so the track it follows
            // stays green beside the blue candidate. A choice for another object starts without one.
            if (!ConfirmedFor(origin)) confirmedMark = null;
        }

        internal void Pick(Vector2 pointer, IReadOnlyList<Rect> covered) {
            var pending = Pending;
            if (pending == null || pending.InspectOnly) return;
            // A UI click never replaces the pending offers, even if input bounds changed this frame.
            if (covered.Any(rect => rect.Contains(pointer)) || (pending.ListOpen && overlay.OverChoiceChrome(pointer))) return;
            var camera = Camera.main;
            if (camera == null) {
                pending.Offer(Array.Empty<SelectionCandidate>());
                return;
            }
            var pick = ResolvePick(pending, camera, pointer, covered);
            // A click that met nothing offered may have met the slot's current binding, which the choice leaves out.
            var bound = pick.Hits.Length == 0 && excluded != null && excluded.Count != 0 ? CurrentBindingHits(camera, pointer, covered) : null;
            AcceptPick(pending, pointer, pick, bound);
        }

        internal (bool Hit, Action Apply) ResolveInspectionClick(Vector2 pointer, IReadOnlyList<Rect> covered) {
            var pending = Pending;
            if (pending?.InspectOnly != true || covered.Any(rect => rect.Contains(pointer))) return default;
            if (pending.ListOpen && overlay.OverChoiceChrome(pointer)) return (true, null);
            var camera = Camera.main;
            if (camera == null) return (false, () => pending.Offer(Array.Empty<SelectionCandidate>()));
            var pick = ResolvePick(pending, camera, pointer, covered);
            return (pick.Hits.Length != 0, () => AcceptPick(pending, pointer, pick, null));
        }

        readonly struct PickResult {
            internal readonly SpatialCandidate[] Candidates;
            internal readonly SelectionCandidate[] Hits;
            internal readonly bool HitChoiceListRow, IsCrossingSetup;

            internal PickResult(SpatialCandidate[] candidates, SelectionCandidate[] hits, bool hitChoiceListRow, bool isCrossingSetup) {
                Candidates = candidates;
                Hits = hits;
                HitChoiceListRow = hitChoiceListRow;
                IsCrossingSetup = isCrossingSetup;
            }
        }

        PickResult ResolvePick(PendingSelection pending, Camera camera, Vector2 pointer, IReadOnlyList<Rect> covered) {
            var current = Offered(pending.Kind, pending.InspectOnly);
            var hits = overlay.Pick(current, camera, SceneCoordinates.Offset(), pointer, covered, pending.Candidate, out var listRow, out var isCrossingSetup, pending.ListOpen);
            return new PickResult(current, hits, listRow, isCrossingSetup);
        }

        void AcceptPick(PendingSelection pending, Vector2 pointer, PickResult pick, SelectionCandidate[] bound) {
            if (!ReferenceEquals(Pending, pending)) return;
            if (pick.HitChoiceListRow && pick.Hits.Length == 1) {
                var offered = pending.Offers.FirstOrDefault(offer => offer.Matches(pick.Hits[0]));
                if (offered != null) { pending.Choose(offered); return; }
            }
            candidates = pick.Candidates;
            lastPointer = pointer;
            overlay.PlaceChoiceListAt(pointer);
            pending.Offer(pick.Hits, pick.IsCrossingSetup, bound);
        }
        // The pointer of the last click that offered candidates, in GUI coordinates.
        Vector2? lastPointer;
        // The point of a confirmed track segment nearest to the click that offered it, in map coordinates: where on the
        // track the click was. Null for a candidate without a curve or without a click.
        internal Vector3? ClickedPoint(SpatialCandidate candidate) {
            var camera = Camera.main;
            if (candidate?.ControlPoints == null || candidate.ControlPoints.Length != 4 || lastPointer == null || camera == null) return null;
            var origin = SceneCoordinates.Offset();
            Vector3 p0 = candidate.ControlPoints[0], p1 = candidate.ControlPoints[1], p2 = candidate.ControlPoints[2], p3 = candidate.ControlPoints[3];
            Vector3? best = null; var nearest = float.PositiveInfinity;
            for (var i = 0; i <= 400; i++) {
                float t = i / 400f, s = 1 - t;
                var point = s * s * s * p0 + 3 * s * s * t * p1 + 3 * s * t * t * p2 + t * t * t * p3;
                var screen = camera.WorldToScreenPoint(SceneCoordinates.ToScene(point, origin));
                if (screen.z <= 0) continue;
                // GUI coordinates run down from the top of the screen.
                var gui = new Vector2(screen.x, Screen.height - screen.y);
                var distance = (gui - lastPointer.Value).sqrMagnitude;
                if (distance < nearest) { nearest = distance; best = point; }
            }
            return best;
        }

        internal SpatialCandidate Find(SelectionCandidate candidate) => candidates.FirstOrDefault(c => ReferenceEquals(c.Choice, candidate));

        internal SpatialCandidate Confirm() {
            var selected = Find(Pending?.Candidate);
            if (selected == null || !session.Confirm()) return null;
            withdrawn = false;
            ClearMarks();
            confirmedMark = selected;
            return selected;
        }

        internal void Cancel(bool windowClosed = false) {
            if (session.Pending != null) { withdrawn = true; confirmedMark = null; }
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

        // An edit used the confirmed target: nothing is confirmed any more, and its marking goes.
        internal void Consume() { session.Consume(); confirmedMark = null; }
        internal void Inspect(SceneObservation entry) { if (session.Inspect(entry?.Handle, IdentityOf(entry))) confirmedMark = null; }
        // Whether the confirmed choice belongs to this inventory entry, and not to another entry of the same object.
        internal bool ConfirmedFor(SceneObservation entry) => entry != null && Confirmed?.AppliesTo(entry.Handle, IdentityOf(entry)) == true;
        bool ConfirmedFor(SelectionCandidate choice) => choice != null && Confirmed?.AppliesTo(choice.Handle, choice.Identity) == true;
        static SelectionIdentity IdentityOf(SceneObservation entry) {
            var target = entry?.Identity;
            return target == null || new[] { target.Scene, target.Path, target.Component }.Any(String.IsNullOrWhiteSpace) ? null : SelectionIdentity.SceneObject(target);
        }

        // The surface under the objects may have changed; their frames are cut at it anew.
        internal void ClearSurface() { overlay.ClearSurface(); }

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

        internal Rect ChoiceListBounds => Pending?.ListOpen == true ? overlay.ChoiceBounds : default;
        internal void ScrollChoiceList(float wheel) => overlay.ScrollChoiceList(wheel);
        internal void DrawChoiceScrollbar() {
            if (Pending?.ListOpen == true) overlay.DrawChoiceScrollbar();
        }

        // trackPoint is the inspected starter placement marker's track point in map coordinates, or null; cut is the track
        // its car cut stands on from that point back, in map coordinates, or null.
        // node is the crossing node the outliner has selected while no object is inspected, framed as the inspected object is.
        // ends is the segment the binding fields name with its two ends while a binding field is edited, or null.
        internal void Draw(SceneObservation inspected, IReadOnlyList<Rect> covered, Texture2D backing, double[] trackPoint = null, IReadOnlyList<double[]> cut = null, SpatialCandidate node = null, BindingEnds ends = null, CoverageRoutes routes = null) {
            if (Event.current.type != EventType.Repaint || (Pending == null && inspected == null && node == null)) return;
            var camera = Camera.main;
            if (camera == null) return;
            var original = source ?? (inspected == null ? node : SpatialSelectionScene.Observe(inspected));
            // The confirmed relation belongs to the object it was chosen for, and is not the inspected object itself.
            var confirmed = Confirmed;
            var relation = confirmed?.Source != null && ConfirmedFor(inspected) && confirmedMark != null &&
                (Pending == null || ConfirmedFor(source?.Choice)) && !ReferenceEquals(confirmedMark.Choice.Handle, inspected.Handle) ? confirmedMark : null;
            // The track point is its own marking, apart from the object's: a car placement reads that point, not the
            // object position. Its evidence tells it from the object's own candidate.
            var point = inspected != null && trackPoint != null && trackPoint.Length == 3
                ? new SpatialCandidate(new SelectionCandidate(inspected.Handle, SelectionIdentity.SceneObject(inspected.Identity),
                    ReferenceReadout.Target(inspected.Identity, ReferenceStatus.Observed), "track point"),
                    new[] { new Vector3((float)trackPoint[0], (float)trackPoint[1], (float)trackPoint[2]) }, null,
                    path: cut != null && cut.Count >= 2 ? cut.Select(p => new Vector3((float)p[0], (float)p[1], (float)p[2])).ToArray() : null)
                : null;
            overlay.Draw(candidates, Pending, original, source != null, relation, Followed(inspected), Bound(inspected), camera, SceneCoordinates.Offset(), covered, backing, point,
                inspected == null ? null : EnteredSegment(ends), inspected == null ? null : EndMarks(ends), routes,
                quietBound: CommandBand.EditsCoverage(inspected?.Identity));
        }
        // The marking of the segment the binding fields name, rebuilt from the graph a few times a second, as the bound
        // track's is.
        string enteredId; SpatialCandidate enteredMark; int enteredAt = -100;
        SpatialCandidate EnteredSegment(BindingEnds ends) {
            if (ends == null) return null;
            if (ends.Segment == enteredId && Time.frameCount < enteredAt + 20) return enteredMark;
            enteredId = ends.Segment; enteredAt = Time.frameCount;
            try {
                var identity = SelectionIdentity.Graph(SelectionKind.TrackSegment, ends.Segment);
                enteredMark = SpatialSelectionScene.Of(identity.Kind, SpatialSelectionScene.Member(identity));
            } catch { enteredMark = null; }
            return enteredMark;
        }
        // The two ends of that segment as points, each named by its end.
        SpatialCandidate[] EndMarks(BindingEnds ends) {
            if (ends == null) return null;
            var identity = SelectionIdentity.Graph(SelectionKind.TrackSegment, ends.Segment);
            SpatialCandidate Mark(string end, double[] at) => new SpatialCandidate(new SelectionCandidate(ends, identity, CommandBand.EndMark(end, ends.Segment), "segment end " + end),
                new[] { new Vector3((float)at[0], (float)at[1], (float)at[2]) }, null);
            return new[] { Mark("a", ends.A), Mark("b", ends.B) };
        }
    }

    internal sealed class NativeSnapScene : ISnapScene {
        readonly SpatialSelectionScene selection;
        internal NativeSnapScene(IInspectionScene inventory) { selection = new SpatialSelectionScene(inventory); }
        public IEnumerable<string> MapIds => selection.MapIds;
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => selection.Discover(kind);
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => selection.Find(identity);
        public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind) {
            foreach (var item in selection.Scan(kind)) {
                var points = kind == SelectionKind.TrackSegment ? item.ControlPoints : item.Points;
                yield return new SnapGeometry(item.Choice, (points ?? new Vector3[0]).Select(p => new[] { (double)p.x, p.y, p.z }));
            }
        }
    }
}
