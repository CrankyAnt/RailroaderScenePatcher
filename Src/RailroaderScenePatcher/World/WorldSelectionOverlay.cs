// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using BezierCurveMesh;
using Game.Mow;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World.Overlay;
using Scenery;
using UnityEngine.Rendering;
using UnityEngine;
using MarkingPoint = RailroaderScenePatcher.Core.Scene.ScreenPoint;

namespace RailroaderScenePatcher.World {
    // Shares projected screen shapes between the overlay canvas and Pick, including labels and track ribbons.
    internal sealed class WorldSelectionOverlay {
        const float MarkerSize = (float)ObjectMarkingGeometry.MarkerSize;
        const float TrackMinimumRadius = 10f;
        sealed class Shape {
            internal SpatialCandidate Candidate;
            internal Rect Marker;
            // Group markings render a group symbol instead of a '+'.
            internal bool Group;
            // The helper marker icon of an invisible object, painted under its square marker.
            internal HelperIcon? Icon;
            internal readonly List<Rect> Objects = new List<Rect>();
            internal IReadOnlyList<MarkingPoint> Outline;
            internal bool InFrame(Vector2 pointer) => Outline != null && ObjectMarkingGeometry.Contains(Outline, pointer.x, pointer.y);
            internal ProjectedWorldRibbon Track;
            internal Rect Label;
            internal string Text;
            internal Color Color;
            internal bool Detailed;
            internal bool Listed;
            internal bool Strong;
            // The starter's cut-front label keeps its own direction ribbon readable.
            internal bool LabelClearsTrack;
            internal bool Contains(Vector2 pointer) =>
                Marker.Contains(pointer) || InFrame(pointer) ||
                (Track != null && Track.Contains(new MarkingPoint(pointer.x, pointer.y)));
        }
        readonly List<Shape> labels = new List<Shape>();
        IReadOnlyList<Rect> covered = Array.Empty<Rect>();
        float trackRadius;
        // Cached per renderer because its components, shadow mode, and LOD never change at runtime.
        readonly Dictionary<Renderer, ObjectMarkingBoxKind> kinds = new Dictionary<Renderer, ObjectMarkingBoxKind>();

        // Surface height (terrain or ground-level ballast, excluding elevated bridge track) sampled on a 0.5 m grid.
        // Cleared on floating-origin shift, ClearSurface, or release.
        readonly Dictionary<long, double?> grounds = new Dictionary<long, double?>();
        Vector3 groundOrigin;
        int terrainLayer = -2, trackLayer = -2;
        // Per-pass time budget (ms) for one-time reads (renderer kinds, surface raycasts) so warm caches never stall.
        const double WarmBudgetMs = 4;
        static readonly System.Diagnostics.Stopwatch readClock = System.Diagnostics.Stopwatch.StartNew();
        readonly ReadBudget budget = new ReadBudget(WarmBudgetMs, () => readClock.Elapsed.TotalMilliseconds);
        double passStart;
        bool BudgetExhausted => budget.Exhausted || (readClock.Elapsed.TotalMilliseconds - passStart > WarmBudgetMs);
        internal Func<GameObject, bool> IsInventory;
        // Includes TrackConstructionScenery targets that are not inventory objects (inventory targets own their own frames).
        // Controllers with no non-inventory renderers fall back to helper markers on colliders/pivots.
        readonly Dictionary<GameObject, GameObject[]> controlled = new Dictionary<GameObject, GameObject[]>();
        // Staggered per-object renderer cache (90-153 frames) avoids per-frame array allocations and GC pauses.
        // Outlines include culled renderers so frames stay stable across camera distance.
        sealed class Listed { internal Renderer[] Renderers; internal bool[] Outlines; internal bool Moves; internal int Until; }
        readonly Dictionary<GameObject, Listed> listed = new Dictionary<GameObject, Listed>();
        static int CacheUntil(GameObject go) => Time.frameCount + 600 + (go.GetInstanceID() & 255);
        static List<MarkingLink> AncestorChain(Transform t) {
            var chain = new List<MarkingLink>();
            for (; t != null; t = t.parent) chain.Add(Link(t.gameObject));
            return chain;
        }
        static WorldPoint[] TransformBoxCorners(Matrix4x4 matrix, Vector3 centre, Vector3 half) {
            var corners = new WorldPoint[8];
            for (var i = 0; i < 8; i++)
                corners[i] = Point(matrix.MultiplyPoint3x4(centre + Vector3.Scale(half, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            return corners;
        }
        static Bounds BoundsOf(WorldPoint[] corners) {
            var bounds = new Bounds(Vector(corners[0]), Vector3.zero);
            foreach (var corner in corners) bounds.Encapsulate(Vector(corner));
            return bounds;
        }
        static ScreenRect ToScreenRect(Rect r) => ScreenRect.FromEdges(r.xMin, r.yMin, r.xMax, r.yMax);
        static Rect ToUnityRect(ScreenRect r) => Rect.MinMaxRect((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);

        Renderer[] Renderers(GameObject go, out bool[] outlines, out bool moves) {
            if (listed.TryGetValue(go, out var kept) && Time.frameCount < kept.Until) { outlines = kept.Outlines; moves = kept.Moves; return kept.Renderers; }
            var built = budget.Read(() => {
                var list = ListRenderers(go);
                var flags = new bool[list.Length]; var anim = false;
                for (var i = 0; i < list.Length; i++) {
                    flags[i] = OutlinesObject(list[i]);
                    if (!anim && list[i] != null && NativeSceneObjects.MovesWhileRunning(list[i].transform)) anim = true;
                }
                return new Listed { Renderers = list, Outlines = flags, Moves = anim, Until = CacheUntil(go) };
            });
            listed[go] = built;
            outlines = built.Outlines; moves = built.Moves;
            return built.Renderers;
        }
        static bool HeldByCuller(Renderer renderer) {
            for (var t = renderer.transform; t != null; t = t.parent)
                foreach (var behaviour in t.GetComponents<MonoBehaviour>()) {
                    if (behaviour == null) continue;
                    var held = behaviour is RendererCuller rc ? CullingAccess.Renderers(rc)
                        : behaviour is CurveMeshBuilderBase cb ? CrossingAccess.Renderers(cb) : null;
                    if (held != null && Array.IndexOf(held, renderer) >= 0) return true;
                }
            return false;
        }
        static readonly Dictionary<GameObject, bool> throughCuller = new Dictionary<GameObject, bool>();
        static int throughCullerFrame = -1;
        static MarkingLink Link(GameObject go) {
            if (go.activeSelf) return new MarkingLink(true, false);
            if (throughCullerFrame != Time.frameCount) { throughCuller.Clear(); throughCullerFrame = Time.frameCount; }
            if (!throughCuller.TryGetValue(go, out var off)) throughCuller[go] = off = GroupWorld.OffThroughCuller(go);
            return new MarkingLink(false, off);
        }
        static bool OutlinesObject(Renderer renderer) {
            if (renderer == null) return false;
            try { return ObjectMarkingGeometry.Outlines(renderer.enabled, !renderer.enabled && HeldByCuller(renderer), AncestorChain(renderer.transform)); }
            catch { return renderer.enabled && renderer.gameObject.activeInHierarchy; }
        }
        readonly Dictionary<GameObject, KeyValuePair<int, BulkScenery[]>> piles = new Dictionary<GameObject, KeyValuePair<int, BulkScenery[]>>();
        IEnumerable<BulkScenery> Piles(GameObject go) {
            if (!piles.TryGetValue(go, out var kept) || Time.frameCount >= kept.Key)
                piles[go] = kept = new KeyValuePair<int, BulkScenery[]>(CacheUntil(go),
                    go.GetComponentsInChildren<Pile>(true).Cast<BulkScenery>().Concat(go.GetComponentsInChildren<LogPond>(true)).ToArray());
            return kept.Value.Where(pile => {
                if (pile == null) return false;
                try { return ObjectMarkingGeometry.Outlines(pile.enabled, false, AncestorChain(pile.transform)); }
                catch { return pile.gameObject.activeInHierarchy; }
            });
        }
        internal static WorldPoint[] PileBox(Component component) {
            if (component is LogPond pond) return PondBox(pond);
            if (!(component is Pile pile)) return null;
            try {
                var profile = CullingAccess.BulkProfile(pile);
                if (profile == null || !CullingAccess.HasPileDimensions) return null;
                var d = CullingAccess.PileDimensions(pile);
                return TransformBoxCorners(pile.transform.localToWorldMatrix, new Vector3(0, d.MaxHeight / 2 + profile.EffectiveRadius, 0), new Vector3(d.Width / 2, d.MaxHeight / 2, profile.EffectiveLength / 2));
            } catch { return null; }
        }
        static WorldPoint[] PondBox(LogPond pond) {
            try {
                var profile = CullingAccess.BulkProfile(pond);
                if (profile == null || !CullingAccess.HasLogPondDimensions) return null;
                var d = CullingAccess.LogPondDimensions(pond);
                var box = SceneObjectRules.LogPondBox(d.Width, d.Length, profile.EffectiveRadius);
                return TransformBoxCorners(pond.transform.localToWorldMatrix,
                    new Vector3((float)box.Item1[0], (float)box.Item1[1], (float)box.Item1[2]),
                    new Vector3((float)box.Item2[0], (float)box.Item2[1], (float)box.Item2[2]));
            } catch { return null; }
        }
        const string TerrainColliderType = "UnityEngine.TerrainCollider";
        sealed class Framed { internal Collider[] All; internal IReadOnlyList<int> Framing; internal bool Light; internal int Until; }
        readonly Dictionary<GameObject, Framed> colliders = new Dictionary<GameObject, Framed>();
        IReadOnlyList<ObjectMarkingBox> Colliders(GameObject go) {
            if (!colliders.TryGetValue(go, out var kept) || Time.frameCount >= kept.Until) {
                var all = go.GetComponentsInChildren<Collider>(true);
                var facts = all.Select(collider => {
                    if (collider == null) return new HelperCollider(false, false, false, null);
                    try { return new HelperCollider(collider.enabled, collider.isTrigger, collider.GetType().FullName == TerrainColliderType, AncestorChain(collider.transform)); }
                    catch { return new HelperCollider(false, false, false, null); }
                }).ToArray();
                colliders[go] = kept = new Framed { All = all, Framing = HelperMarkers.Framing(facts), Light = go.GetComponentInChildren<Light>(true) != null, Until = CacheUntil(go) };
            }
            return HelperMarkers.ColliderBoxes(kept.Framing, i => kept.All[i] == null ? null : GroupWorld.Corners(kept.All[i]).Select(Point).ToArray());
        }
        // Reads the colliders and lights that Colliders(go) cached.
        HelperIcon IconOf(SpatialCandidate candidate, GameObject go) {
            var kept = colliders[go];
            return HelperIcons.For(candidate.Observation.Family, kept.Light, kept.Framing.Count != 0);
        }
        // Prefer live transform position so gizmo previews and Undo update without waiting for re-observation.
        static Vector3 Live(SpatialCandidate candidate, Vector3 origin) =>
            candidate.Observation != null && candidate.Choice.Handle is GameObject go && go != null ? go.transform.position : SceneCoordinates.ToScene(candidate.Position, origin);
        // Map GameObjects to inventory families per snapshot so FramesWhole objects can exclude child-family renderers.
        object familiesFrom;
        readonly Dictionary<GameObject, List<string>> families = new Dictionary<GameObject, List<string>>();
        List<string> FamiliesOf(GameObject go) {
            var snapshot = Inventory?.Invoke();
            if (!ReferenceEquals(snapshot, familiesFrom)) {
                familiesFrom = snapshot; families.Clear();
                if (snapshot != null)
                    foreach (var o in snapshot)
                        if (o?.Handle is GameObject owner && owner != null && o.Family != null) {
                            if (!families.TryGetValue(owner, out var list)) families[owner] = list = new List<string>();
                            list.Add(o.Family);
                        }
            }
            return go != null && families.TryGetValue(go, out var found) ? found : null;
        }
        IEnumerable<string> FamiliesBetween(Renderer renderer, GameObject go) {
            for (var t = renderer.transform; t != null && t != go.transform; t = t.parent) {
                var on = FamiliesOf(t.gameObject);
                if (on != null) foreach (var family in on) yield return family;
            }
        }
        static bool Under(Renderer renderer, IReadOnlyList<GameObject> parts) {
            foreach (var part in parts) if (part != null && renderer.transform.IsChildOf(part.transform)) return true;
            return false;
        }
        static Renderer[] PartsOnly(Renderer[] renderers, ref bool[] outlines, IReadOnlyList<GameObject> parts) {
            var kept = new List<Renderer>(); var keptOutlines = new List<bool>();
            for (var i = 0; i < renderers.Length; i++) {
                var renderer = renderers[i];
                if (renderer == null || !Under(renderer, parts)) continue;
                kept.Add(renderer); keptOutlines.Add(i < outlines.Length && outlines[i]);
            }
            outlines = keptOutlines.ToArray();
            return kept.ToArray();
        }
        Renderer[] ListRenderers(GameObject go) {
            var own = go.GetComponentsInChildren<Renderer>(true);
            // Crossing controllers frame their whole setup excluding whistle signs and detection spans.
            var whole = FamiliesOf(go)?.FirstOrDefault(ObjectMarkingGeometry.FramesWhole);
            if (whole != null) own = own.Where(renderer => renderer != null && ObjectMarkingGeometry.WholeCounts(whole, FamiliesBetween(renderer, go))).ToArray();
            if (!controlled.TryGetValue(go, out var targets)) {
                var found = new List<GameObject>();
                try {
                    foreach (var scenery in go.GetComponents<TrackConstructionScenery>()) {
                        if (scenery == null || scenery.entries == null) continue;
                        foreach (var entry in scenery.entries)
                            if (entry.targets != null)
                                // Skip targets under the controller itself; their renderers were already collected above.
                                foreach (var target in entry.targets) if (target != null && !target.transform.IsChildOf(go.transform) && !found.Contains(target)) found.Add(target);
                    }
                } catch { }
                controlled[go] = targets = found.ToArray();
            }
            if (targets.Length == 0) return own;
            var all = new List<Renderer>(own);
            foreach (var target in targets) {
                if (target == null) continue;
                var listed = false;
                if (IsInventory != null)
                    for (var parent = target.transform; parent != null && !listed; parent = parent.parent) listed = IsInventory(parent.gameObject);
                if (!listed) all.AddRange(target.GetComponentsInChildren<Renderer>(true));
            }
            return all.ToArray();
        }
        double? GroundAt(double x, double z) {
            if (terrainLayer == -2) {
                terrainLayer = LayerMask.NameToLayer("Terrain"); trackLayer = LayerMask.NameToLayer("Track");
                // Missing Terrain/Track layers disable the corresponding clipping step; logged once.
                if (terrainLayer < 0) PatcherLog.Debug("Object frames won't clip against the ground because the Terrain layer is missing.");
                else if (trackLayer < 0) PatcherLog.Debug("Object frames clip against terrain only because the Track layer is missing.");
            }
            if (terrainLayer < 0) return null;
            long key = ((long)Math.Floor(x * 2) << 32) ^ ((long)Math.Floor(z * 2) & 0xFFFFFFFFL);
            if (grounds.TryGetValue(key, out var known)) return known;
            // Defer uncached ground reads once the frame budget is spent; pieces stay unclipped until read.
            if (passBudgeted && BudgetExhausted) return null;
            var height = budget.Read(() => {
                try {
                    var mask = (1 << terrainLayer) | (trackLayer >= 0 ? 1 << trackLayer : 0);
                    double? terrain = null; List<double> track = null;
                    foreach (var hit in Physics.RaycastAll(new Vector3((float)x, 5000f, (float)z), Vector3.down, 10000f, mask)) {
                        var kind = ObjectMarkingGeometry.HitKind(hit.collider.gameObject.layer == terrainLayer, OfInventory(hit.collider.transform));
                        if (kind == ObjectMarkingGeometry.SurfaceHit.Terrain) terrain = terrain.HasValue ? Math.Max(terrain.Value, hit.point.y) : hit.point.y;
                        else if (kind == ObjectMarkingGeometry.SurfaceHit.Ballast) (track ?? (track = new List<double>())).Add(hit.point.y);
                    }
                    return ObjectMarkingGeometry.Surface(terrain, track);
                } catch { return (double?)null; }
            });
            if (grounds.Count > 50000) grounds.Clear();
            grounds[key] = height;
            return height;
        }
        bool OfInventory(Transform t) {
            if (IsInventory == null) return false;
            for (; t != null; t = t.parent) if (IsInventory(t.gameObject)) return true;
            return false;
        }
        // Invalidate cached ground heights, renderers, colliders, and geometry after scene/terrain edits.
        internal void ClearSurface() { grounds.Clear(); listed.Clear(); colliders.Clear(); controlled.Clear(); piles.Clear(); groupedFrom = null; ForgetGeometry(); }
        void ForgetGeometry() { geometry.Clear(); lodsOf.Clear(); groupPlacementPieces.Clear(); groupPlacementSnapshot = null; waitingGroupPieces.Clear(); reuse.Forget(); keptShapes = null; keptMeasured = null; keptGroups = null; }
        static void PruneNullKeys<TKey, TVal>(Dictionary<TKey, TVal> map) where TKey : UnityEngine.Object {
            foreach (var gone in map.Keys.Where(key => key == null).ToArray()) map.Remove(gone);
        }
        int prunedAt;
        void Prune() {
            if (prunedAt == 0) { prunedAt = Time.frameCount; return; }
            if (Time.frameCount - prunedAt < 600) return;
            prunedAt = Time.frameCount;
            PruneNullKeys(listed); PruneNullKeys(colliders); PruneNullKeys(controlled);
            PruneNullKeys(piles); PruneNullKeys(kinds); PruneNullKeys(keptBoxes); PruneNullKeys(lodsOf);
            geometry.RemoveWhere(handle => !(handle is GameObject go) || go == null);
            rendererBoxes?.Prune();
        }
        readonly Dictionary<Renderer, WorldPoint[]> keptBoxes = new Dictionary<Renderer, WorldPoint[]>();
        RendererBoxes rendererBoxes;
        RendererBoxes Boxes => rendererBoxes ?? (rendererBoxes = new RendererBoxes(budget));
        internal static WorldPoint[] BoxCorners(Bounds b) => TransformBoxCorners(Matrix4x4.identity, b.center, b.extents);

        internal void Release() {
            frameChecks.Clear(); writtenCameraLine = null;
            keptBoxes.Clear();
            rendererBoxes?.Clear();
            ClearInteraction();
            kinds.Clear();
            grounds.Clear();
            controlled.Clear();
            listed.Clear();
            colliders.Clear();
            ForgetGeometry();
        }

        internal void ClearInteraction() {
            inspectedMark = null;
            labels.Clear();
            ResetChoiceList();
        }

        internal SelectionCandidate[] Pick(SpatialCandidate[] candidates, Camera camera, Vector3 origin, Vector2 pointer,
            IReadOnlyList<Rect> uiBounds, SelectionCandidate chosen, out bool listRow, out bool isCrossingSetup, bool choiceListOpen = false) {
            listRow = false;
            isCrossingSetup = false;
            // Refresh covered UI bounds because native windows can move between Repaint and Click.
            covered = uiBounds;
            budget.Begin();
            BeginPass(camera, budgeted: false);
            if (covered.Any(r => r.Contains(pointer))) return Array.Empty<SelectionCandidate>();
            if (choiceListOpen && ChoiceBounds.Contains(pointer)) {
                var row = ChoiceRowAt(pointer);
                listRow = row != null;
                return row == null ? Array.Empty<SelectionCandidate>()
                    : candidates.Where(c => row.Candidate.Choice.Matches(c.Choice)).Select(c => c.Choice).ToArray();
            }
            var labelHits = labels.Where(s => s.Candidate != null && s.Label.Contains(pointer)).ToArray();
            var shapes = ProjectAll(candidates, camera, origin, chosen, out var measured);
            passProjected = shapes;
            var groups = Groups(candidates, measured, camera, origin, chosen, inspectedMark);
            OwnFrames(candidates, shapes, measured, groups, camera, origin);
            // Shown square markers take priority over ordinary object labels.
            if (Enumerable.Range(0, shapes.Length).Any(i => shapes[i] != null && !groups.Hidden[i] && Marked(shapes[i], candidates[i], camera, origin) && shapes[i].Marker.Contains(pointer))
                || groups.Shown.Any(group => group.Shape != null && group.Shape.Marker.Contains(pointer))) labelHits = new Shape[0];
            if (labelHits.Length != 0)
                return candidates.Where(c => labelHits.Any(s => s.Candidate.Choice.Matches(c.Choice))).Select(c => c.Choice).ToArray();
            var result = Resolve(candidates, shapes, groups, camera, origin, pointer);
            isCrossingSetup = result.IsCrossingSetup;
            return result.Objects.Select(i => candidates[i].Choice).ToArray();
        }
        Vector2 lastPick;
        // The rows shown in the choice list, each with the part of the screen that takes its clicks in Label.
        readonly List<Shape> choiceRows = new List<Shape>();
        OverlayChoiceList choiceList;
        OverlayCanvas choiceListOn;
        internal Rect ChoiceBounds => choiceRows.Count == 0 || choiceList == null ? default : choiceList.Bounds;
        internal void PlaceChoiceListAt(Vector2 pointer) { lastPick = pointer; choiceHeld = null; ResetChoiceList(); }
        // The choice list stays beside the object it opened at: the offered object nearest the pick, which keeps the
        // offset the pick had from it while the camera turns or pans.
        SelectionCandidate choiceHeld;
        bool choiceHeldMarker;
        int choiceHeldPoint;
        Vector2 choiceOffset;
        static bool PointOf(SpatialCandidate candidate, int index, Camera camera, Vector3 origin, out Vector2 at) {
            var projected = ScreenPoint(camera, candidate.Points[index], origin);
            at = projected;
            return InFront(camera, projected);
        }
        void HoldChoiceList(Shape[] rows, Camera camera, Vector3 origin) {
            var best = Single.PositiveInfinity;
            foreach (var row in rows) {
                var candidate = row.Candidate;
                // An object is held by its marker, a track by its point nearest the pick.
                var marked = candidate.Observation != null && row.Marker.width > 0;
                for (var i = marked ? candidate.Points.Length - 1 : 0; i < candidate.Points.Length; i++) {
                    Vector2 at = row.Marker.center;
                    if (!marked && !PointOf(candidate, i, camera, origin, out at)) continue;
                    var distance = (at - lastPick).sqrMagnitude;
                    if (!(distance < best)) continue;
                    best = distance; choiceHeld = candidate.Choice; choiceHeldMarker = marked; choiceHeldPoint = i; choiceOffset = lastPick - at;
                }
            }
        }
        // Where the list belongs this frame; false while its object is out of view, so the list stays open but unseen.
        bool ChoiceAnchor(Shape[] rows, Camera camera, Vector3 origin, out Vector2 anchor) {
            anchor = lastPick;
            if (choiceHeld == null) HoldChoiceList(rows, camera, origin);
            // Nothing offered was in view at the pick: the list waits at the pick.
            if (choiceHeld == null) return true;
            Shape held = null;
            foreach (var row in rows) if (ReferenceEquals(row.Candidate.Choice, choiceHeld)) { held = row; break; }
            if (held == null) return false;
            Vector2 now;
            if (choiceHeldMarker && held.Marker.width > 0) now = held.Marker.center;
            else {
                // A group that closed over the object hides its marker; its position stands in.
                var points = held.Candidate.Points;
                if (!PointOf(held.Candidate, choiceHeldMarker ? points.Length / 2 : choiceHeldPoint, camera, origin, out now)) return false;
                if (now.x < 0 || now.x > Screen.width || now.y < 0 || now.y > Screen.height) return false;
            }
            anchor = now + choiceOffset;
            return true;
        }
        void HideChoiceList() {
            choiceRows.Clear();
            choiceList?.Hide();
        }
        void ResetChoiceList() {
            choiceRows.Clear();
            choiceList?.Reset();
        }
        Shape ChoiceRowAt(Vector2 pointer) => choiceRows.FirstOrDefault(row => row.Label.Contains(pointer));
        internal bool OverChoiceChrome(Vector2 pointer) => ChoiceBounds.Contains(pointer) && ChoiceRowAt(pointer) == null;
        internal void PressChoiceChrome(Vector2 pointer) => choiceList?.Press(pointer);
        internal void ScrollChoiceList(float wheel) => choiceList?.Scroll(wheel);
        // Hit-test candidates and grouped complexes using the same screen shapes as Repaint.
        WorldPickResult Resolve(SpatialCandidate[] candidates, Shape[] shapes, GroupLayout groups, Camera camera, Vector3 origin, Vector2 pointer) {
            PickTarget Target(Shape shape, bool marked) => shape == null ? new PickTarget(0, 0, false, false)
                : new PickTarget(shape.Marker.center.x, shape.Marker.center.y, marked, shape.InFrame(pointer) || (shape.Track != null && shape.Track.Contains(new MarkingPoint(pointer.x, pointer.y))));
            var targets = new PickTarget[shapes.Length];
            // Near-group roots hide their own shape so only their parts pick.
            for (var i = 0; i < shapes.Length; i++) targets[i] = groups.Absent[i] ? Target(null, false) : Target(shapes[i], shapes[i] != null && Marked(shapes[i], candidates[i], camera, origin));
            return WorldPick.Resolve(pointer.x, pointer.y, targets, groups.Shown.Select(group => new PickGroup(Target(group.Shape, true), group.Members, group.Own, group.Kind, group.ChoiceRoot)).ToArray());
        }

        sealed class ShownGroup { internal int[] Members; internal int[] Own; internal int ChoiceRoot; internal GroupShows Shows; internal Shape Shape; internal ComplexKind Kind; internal string Text; }
        // Visibility layout for grouped complexes at this camera distance (inspected objects always keep own frames).
        sealed class GroupLayout {
            internal ShownGroup[] Shown = new ShownGroup[0]; internal bool[] Hidden; internal readonly List<int> OwnAtGroupDistance = new List<int>();
            internal bool[] Absent;
        }
        sealed class Measured { internal ObjectMarkingFrame Frame; }
        // Inventory snapshot builds groups uniformly across world-select and file-choice modes.
        internal Func<IReadOnlyList<SceneObservation>> Inventory;
        internal Func<SceneObservation, ObjectMarkingGroupPiece> GroupPlacementPiece;
        object groupPlacementSnapshot;
        readonly Dictionary<SceneObservation, GroupPlacement.KeptPiece> groupPlacementPieces = new Dictionary<SceneObservation, GroupPlacement.KeptPiece>();
        // The inspector read a new piece for this object; drop the kept ones so the next pass asks again.
        internal void ForgetGroupPiece(object handle) {
            foreach (var key in groupPlacementPieces.Keys.Where(key => ReferenceEquals(key.Handle, handle)).ToArray()) groupPlacementPieces.Remove(key);
            reuse.Forget();
        }
        bool TryPlacementPieceOf(SceneObservation observation, bool budgeted, out ObjectMarkingGroupPiece piece) {
            piece = null;
            if (observation == null || !GroupPlacement.Supports(observation.Identity)) return true;
            var live = GizmoController.GroupPieceFor(observation);
            if (live != null) { piece = live; return true; }
            var snapshot = Inventory?.Invoke();
            if (!ReferenceEquals(snapshot, groupPlacementSnapshot)) { groupPlacementSnapshot = snapshot; groupPlacementPieces.Clear(); }
            if (groupPlacementPieces.TryGetValue(observation, out var kept)) {
                piece = kept.Piece;
                if (kept.Current) return true;
            }
            // A stale piece counts as unread, so callers queue it with the waiting reads instead of keeping it for good.
            if (budgeted && BudgetExhausted) return false;
            GroupPlacement.KeptPiece Read() => new GroupPlacement.KeptPiece(observation.Handle as GameObject, () => GroupPlacementPiece?.Invoke(observation));
            var read = budgeted ? budget.Read(Read) : Read();
            groupPlacementPieces[observation] = read;
            piece = read.Piece;
            return true;
        }
        // Stands = group root candidate index (-1 if none); ChoiceRoot = complex observation index (may differ from Stands).
        sealed class InventoryGroup {
            internal SpatialCandidate[] Objects; internal bool[] Listed; internal GameObject Root;
            internal int Stands; internal int ChoiceRoot; internal ComplexKind Kind;
            internal SceneObservation PlacementTarget;
        }
        // Rebuild groups when snapshot instance/count changes or after scene edits (ClearSurface).
        object groupedFrom;
        int groupedCount;
        InventoryGroup[] inventoryGroups = new InventoryGroup[0];
        // Camera-invariant group geometry cached between camera moves.
        ObjectMarkingGroupPiece[] groupPieces = new ObjectMarkingGroupPiece[0];
        // Candidate index per group member (-1 if excluded from choice).
        SpatialCandidate[] mappedFor;
        int[][] mapped = new int[0][];
        InventoryGroup[] GroupsOf(SpatialCandidate[] candidates) {
            var snapshot = Inventory?.Invoke();
            var listed = snapshot != null && snapshot.Count != 0;
            object from = listed ? (object)snapshot : candidates;
            var count = listed ? snapshot.Count : candidates.Length;
            if (ReferenceEquals(from, groupedFrom) && count == groupedCount) return inventoryGroups;
            groupedFrom = from; groupedCount = count; mappedFor = null; inventoryGroups = new InventoryGroup[0]; groupPieces = new ObjectMarkingGroupPiece[0];
            crossingFrames = new CrossingFrame[0]; crossingOf.Clear();
            try {
                var byObservation = new Dictionary<SceneObservation, SpatialCandidate>(candidates.Length);
                for (var i = 0; i < candidates.Length; i++) {
                    var obs = candidates[i].Observation;
                    if (obs != null && !byObservation.ContainsKey(obs)) byObservation[obs] = candidates[i];
                }
                SpatialCandidate CandidateFor(SceneObservation row) =>
                    byObservation.TryGetValue(row, out var existing) ? existing : SpatialSelectionScene.Observe(row);
                var observations = listed ? snapshot : candidates.Where(c => c.Observation != null).Select(c => c.Observation).ToArray();
                var found = new List<InventoryGroup>();
                foreach (var group in NativeSceneObjects.ComplexesOf(observations)) {
                    var read = NativeSceneObjects.ReadGroup(group.Anchor, () => {
                        var placed = new List<(SpatialCandidate Object, bool Listed, bool Stands, bool ChoiceRoot)>(group.Members.Count + 1);
                        for (var m = 0; m < group.Members.Count; m++) {
                            var member = group.Members[m];
                            var obj = CandidateFor(member.Row);
                            if (obj.Points.Length != 0) placed.Add((obj, true, member.Stands, member.ChoiceRoot));
                        }
                        if (placed.Count == 0) {
                            NativeSceneObjects.SkipGroup(group.Anchor, "none of its objects has a usable position");
                            return null;
                        }
                        var choiceRoot = -1;
                        var stands = -1;
                        for (var p = 0; p < placed.Count; p++) {
                            if (choiceRoot < 0 && placed[p].ChoiceRoot) choiceRoot = p;
                            if (stands < 0 && placed[p].Stands) stands = p;
                        }
                        if (choiceRoot < 0 && group.WholeCrossing != null) {
                            choiceRoot = placed.Count;
                            placed.Add((CandidateFor(group.WholeCrossing), false, false, false));
                        }
                        var placementTarget = choiceRoot < 0 ? null : placed[choiceRoot].Object.Observation;
                        var objs = new SpatialCandidate[placed.Count];
                        var flags = new bool[placed.Count];
                        for (var p = 0; p < placed.Count; p++) { objs[p] = placed[p].Object; flags[p] = placed[p].Listed; }
                        return new InventoryGroup {
                            Root = group.Anchor,
                            Objects = objs,
                            Listed = flags,
                            Stands = stands,
                            ChoiceRoot = choiceRoot,
                            Kind = group.Kind,
                            PlacementTarget = placementTarget
                        };
                    });
                    if (read != null) found.Add(read);
                }
                inventoryGroups = found.ToArray();
                crossingFrames = new CrossingFrame[inventoryGroups.Length];
                // Crossings that share one holder have no object that stands for one of them alone.
                var shared = new HashSet<GameObject>();
                for (var g = 0; g < inventoryGroups.Length; g++) {
                    if (inventoryGroups[g].Kind != ComplexKind.GradeCrossingSetup || !(inventoryGroups[g].PlacementTarget?.Handle is GameObject whole) || whole == null) continue;
                    if (crossingOf.ContainsKey(whole)) shared.Add(whole); else crossingOf[whole] = g;
                }
                foreach (var whole in shared) crossingOf.Remove(whole);
            } catch (Exception e) { PatcherLog.Warning("The patcher couldn't read the groups used to select scene objects. " + PatcherLog.ReportToAuthor, e); }
            return inventoryGroups;
        }
        // The frame of a grade crossing holds every part the outliner lists for it, in one box along its crossing pad.
        // The crossing's own frame and the frame of its group are this same box, so both keep one shape at any distance.
        sealed class CrossingFrame {
            internal ObjectMarkingGroupPiece Piece;
            internal IReadOnlyList<ObjectMarkingBox>[] Boxes; internal Vector3[] Anchors;
            internal bool HasPad; internal Vector3 Along;
        }
        CrossingFrame[] crossingFrames = new CrossingFrame[0];
        // The group a crossing controller or an unprotected crossing stands for.
        readonly Dictionary<GameObject, int> crossingOf = new Dictionary<GameObject, int>();
        // The boxes a part's own frame is built from; null for a part without any and while its reading waits.
        IReadOnlyList<ObjectMarkingBox> PartBoxes(SpatialCandidate candidate, Vector3 origin, bool measure, bool budgeted) {
            if (candidate.Observation == null || candidate.Points.Length == 0 || !(candidate.Choice.Handle is GameObject go) || go == null) return null;
            var key = KeyOf(candidate, go);
            if (!geometry.TryGet(key, out var kept) || !kept.Holds(go, origin, candidate.Position)) {
                if (!measure && (passAt - SceneCoordinates.ToScene(candidate.Position, origin)).sqrMagnitude > 500f * 500f) return null;
                if (budgeted && BudgetExhausted) { passIncomplete = true; return null; }
                Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods = null;
                kept = Measure(candidate, go, origin, null, null, out _, ref lods);
                if (!kept.Waits && !kept.Moves) geometry.Keep(key, kept); else geometry.Remove(key);
            }
            if (kept.Waits) { passIncomplete = true; return null; }
            var boxes = kept.Piece.Boxes;
            return boxes == null || boxes.Count == 0 ? null : boxes;
        }
        // Null for a crossing whose parts lie too far apart for one frame, and for one without a part to frame.
        // measure reads parts at any distance, for the inspected crossing; otherwise far parts count by their position.
        ObjectMarkingGroupPiece CrossingPieceOf(int g, Vector3 origin, bool measure, bool budgeted) {
            var group = inventoryGroups[g];
            var objects = group.Objects;
            var frame = crossingFrames[g] ?? (crossingFrames[g] = new CrossingFrame { Boxes = new IReadOnlyList<ObjectMarkingBox>[objects.Length], Anchors = new Vector3[objects.Length] });
            var same = frame.Piece != null; var hasPad = false; var along = Vector3.zero;
            for (var k = 0; k < objects.Length; k++) {
                // The crossing itself has no form: its pivot would only stretch the frame away from its parts.
                if (!group.Listed[k] || k == group.ChoiceRoot) continue;
                var member = objects[k];
                var boxes = PartBoxes(member, origin, measure, budgeted);
                var anchor = boxes == null ? Live(member, origin) : Vector3.zero;
                if (!ReferenceEquals(boxes, frame.Boxes[k]) || !anchor.Equals(frame.Anchors[k])) { same = false; frame.Boxes[k] = boxes; frame.Anchors[k] = anchor; }
                if (!hasPad && PadFamilies.Contains(member.Observation.Family) && member.Choice.Handle is GameObject pad && pad != null) { hasPad = true; along = pad.transform.forward; }
            }
            if (!same || hasPad != frame.HasPad || !along.Equals(frame.Along)) {
                frame.HasPad = hasPad; frame.Along = along;
                var parts = new List<IReadOnlyList<WorldPoint>>();
                for (var k = 0; k < objects.Length; k++) {
                    if (!group.Listed[k] || k == group.ChoiceRoot) continue;
                    if (frame.Boxes[k] == null) parts.Add(new[] { Point(frame.Anchors[k]) });
                    else foreach (var box in frame.Boxes[k]) parts.Add(ObjectMarkingGeometry.CornersOf(box));
                }
                frame.Piece = ObjectMarkingGeometry.CrossingPiece(parts, hasPad ? Point(along) : (WorldPoint?)null);
            }
            return frame.Piece.Box == null || frame.Piece.Spread ? null : frame.Piece;
        }
        int[][] Mapped(SpatialCandidate[] candidates, InventoryGroup[] groups) {
            if (ReferenceEquals(candidates, mappedFor)) return mapped;
            var byHandle = new Dictionary<object, List<int>>();
            for (var i = 0; i < candidates.Length; i++) {
                if (candidates[i].Observation == null) continue;
                if (!byHandle.TryGetValue(candidates[i].Choice.Handle, out var list)) byHandle[candidates[i].Choice.Handle] = list = new List<int>();
                list.Add(i);
            }
            mapped = groups.Select(group => group.Objects.Select(member => {
                if (byHandle.TryGetValue(member.Choice.Handle, out var list)) foreach (var i in list) if (Same(candidates[i], member.Choice)) return i;
                return -1;
            }).ToArray()).ToArray();
            mappedFor = candidates;
            return mapped;
        }
        static bool Same(SpatialCandidate candidate, SelectionCandidate other) =>
            other != null && ReferenceEquals(candidate.Choice.Handle, other.Handle) && candidate.Choice.Identity.Equals(other.Identity);
        // Computes group visibility from camera; chosen and inspected candidates always keep their own markers/frames.
        GroupLayout Groups(SpatialCandidate[] candidates, Measured[] measured, Camera camera, Vector3 origin, SelectionCandidate chosen, SpatialCandidate inspected) {
            var layout = new GroupLayout { Hidden = new bool[candidates.Length], Absent = new bool[candidates.Length] };
            for (var i = 0; i < candidates.Length; i++)
                if (NativeSceneObjects.OfferedOnlyByGroup(candidates[i].Observation) && !Same(candidates[i], chosen)) layout.Hidden[i] = layout.Absent[i] = true;
            var groups = GroupsOf(candidates);
            if (groups.Length == 0) return layout;
            var map = Mapped(candidates, groups);
            var shown = new List<ShownGroup>();
            var cameraPosition = camera.transform.position;
            var eye = Point(cameraPosition);
            bool Inspected(SpatialCandidate member) => inspected != null && Same(member, inspected.Choice);
            for (var g = 0; g < groups.Length; g++) {
                var objects = groups[g].Objects; var indices = map[g];
                var listed = groups[g].Listed;
                var memberCount = 0;
                var hasListed = false;
                var anyProjected = false;
                var anySpecial = false;
                for (var k = 0; k < indices.Length; k++) {
                    var idx = indices[k];
                    if (idx < 0) continue;
                    memberCount++;
                    if (listed[k]) hasListed = true;
                    if (passProjected != null && idx < passProjected.Length && passProjected[idx] != null) anyProjected = true;
                    if (Same(candidates[idx], chosen) || Inspected(candidates[idx])) anySpecial = true;
                }
                // Skip groups with no listed candidates offered.
                if (!hasListed) continue;
                var root = groups[g].Root;
                // Distant groups off-screen with no projected or active member cannot appear on screen.
                if (!anyProjected && !anySpecial && root != null
                    && (root.transform.position - cameraPosition).sqrMagnitude > 750f * 750f) {
                    var rootScreen = ScreenPoint(camera, root.transform.position, Vector3.zero);
                    if (!InFront(camera, rootScreen) || rootScreen.x < -64f || rootScreen.x > Screen.width + 64f || rootScreen.y < -64f || rootScreen.y > Screen.height + 64f) continue;
                }
                var members = new int[memberCount];
                var mPos = 0;
                for (var k = 0; k < indices.Length; k++) if (indices[k] >= 0) members[mPos++] = indices[k];
                var crossing = groups[g].Kind == ComplexKind.GradeCrossingSetup ? CrossingPieceOf(g, origin, false, passBudgeted) : null;
                ObjectMarkingGroupPiece fixedPiece = null;
                if (crossing == null && groups[g].PlacementTarget != null && root != null) {
                    if (!TryPlacementPieceOf(groups[g].PlacementTarget, passBudgeted, out fixedPiece)) {
                        passIncomplete = true;
                        if (passBudgeted) { waitingGroupPieces.Add(groups[g].PlacementTarget); continue; }
                    }
                }
                ObjectMarkingGroupPiece piece;
                if (crossing != null) piece = crossing;
                else if (fixedPiece != null && root != null) {
                    piece = GroupPlacement.InScene(fixedPiece, root.transform, origin);
                } else {
                    if (passBudgeted && BudgetExhausted && (groupPieces.Length != groups.Length || groupPieces[g] == null)) {
                        passIncomplete = true;
                        deferredGroupPieces = true;
                        continue;
                    }
                    // Complexes without a whole placement derive their group box from listed part frames.
                    var parts = new Measured[objects.Length];
                    for (var k = 0; k < objects.Length; k++) {
                        if (indices[k] >= 0) parts[k] = measured[indices[k]];
                        else if (listed[k]) Project(objects[k], camera, origin, ObjectMarkingGeometry.FrameDistance, out parts[k]);
                    }
                    var anchors = new WorldPoint[objects.Length];
                    var frames = new ObjectMarkingFrame[objects.Length];
                    for (var k = 0; k < objects.Length; k++) { anchors[k] = Point(Live(objects[k], origin)); frames[k] = parts[k]?.Frame; }
                    var orientation = root != null ? Basis(root.transform) : (WorldBasis?)null;
                    if (groupPieces.Length != groups.Length) groupPieces = new ObjectMarkingGroupPiece[groups.Length];
                    piece = groupPieces[g];
                    if (piece == null || !piece.Holds(anchors, frames, orientation, listed))
                        groupPieces[g] = piece = ObjectMarkingGeometry.GroupPieceOf(anchors, frames, orientation, listed);
                }
                // A crossing's box keeps its whole footprint: its pads lie in the ballast, where a cut at the ground would take pieces out of it.
                var marking = ObjectMarkingGeometry.GroupFrame(piece, eye, crossing != null ? null : (Func<double, double, double?>)GroundAt, passProjection, passView);
                // Spread-out objects (e.g. trackside signs) stay ungrouped.
                if (marking.Spread) continue;
                // Within group distance, hide the group root unless it is chosen or inspected.
                var stands = groups[g].Stands < 0 ? -1 : indices[groups[g].Stands];
                // A crossing controller stands for its crossing as a top scene object stands for its group:
                // near the crossing only its parts show, and no group marker of its own.
                var controller = groups[g].Kind == ComplexKind.GradeCrossingSetup ? groups[g].ChoiceRoot : -1;
                if (stands < 0 && controller >= 0 && listed[controller]) stands = indices[controller];
                // Root offered without parts behaves as a normal standalone object.
                if (!Complexes.RootStands(stands, members)) stands = -1;
                if (marking.Shows == GroupShows.Objects) {
                    if (stands >= 0 && !Complexes.ShowsOwn(marking.Shows, Same(candidates[stands], chosen), Inspected(candidates[stands]), true)) layout.Hidden[stands] = layout.Absent[stands] = true;
                    continue;
                }
                var own = anySpecial ? members.Where(m => Same(candidates[m], chosen) || Inspected(candidates[m])).ToArray() : Array.Empty<int>();
                foreach (var m in members) layout.Hidden[m] = !Complexes.ShowsOwn(marking.Shows, Same(candidates[m], chosen), Inspected(candidates[m]), m == stands);
                var ownDistance = Complexes.OwnFrameDistance(marking.Shows);
                if (own.Length != 0 && ownDistance > ObjectMarkingGeometry.FrameDistance) layout.OwnAtGroupDistance.AddRange(own);
                var choiceRoot = groups[g].ChoiceRoot < 0 ? -1 : indices[groups[g].ChoiceRoot];
                var top = groups[g].Stands < 0 ? null : objects[groups[g].Stands].Observation;
                var text = ObjectLabels.GroupMarkerText(top?.DisplayName ?? (root != null ? root.name : null), ObjectLabels.TrackSide(groups[g].Kind, top?.Category, top?.Bridge ?? BridgeKind.None));
                shown.Add(new ShownGroup { Members = members, Own = own, ChoiceRoot = choiceRoot, Shows = marking.Shows, Shape = GroupShape(marking, camera), Kind = groups[g].Kind, Text = text });
            }
            layout.Shown = shown.ToArray();
            return layout;
        }
        Shape[] ProjectAll(SpatialCandidate[] candidates, Camera camera, Vector3 origin, SelectionCandidate chosen, out Measured[] measured, List<int> moving = null, List<int> waiting = null) {
            var shapes = new Shape[candidates.Length]; measured = new Measured[candidates.Length];
            // A crossing's own frame reads its group, so the groups are current before any candidate is projected.
            GroupsOf(candidates);
            for (var i = 0; i < candidates.Length; i++) {
                if (NativeSceneObjects.OfferedOnlyByGroup(candidates[i].Observation) && !Same(candidates[i], chosen)) continue;
                shapes[i] = Project(candidates[i], camera, origin, ObjectMarkingGeometry.FrameDistance, out measured[i]);
                if (lastMoves) moving?.Add(i);
                if (lastWaits) waiting?.Add(i);
            }
            return shapes;
        }
        // Re-project chosen/inspected group members at infinite frame distance when their own bounds exceed FrameDistance.
        void OwnFrames(SpatialCandidate[] candidates, Shape[] shapes, Measured[] measured, GroupLayout layout, Camera camera, Vector3 origin) {
            foreach (var m in layout.OwnAtGroupDistance) {
                var frame = measured[m]?.Frame;
                if (frame == null || frame.Frame.HasValue) continue;
                var distance = Double.IsNaN(frame.Distance) ? (camera.transform.position - Live(candidates[m], origin)).magnitude : frame.Distance;
                if (distance > ObjectMarkingGeometry.FrameDistance) shapes[m] = Project(candidates[m], camera, origin, Double.PositiveInfinity, out _);
            }
        }
        Func<WorldPoint, ClipPoint> passProjection;
        ScreenRect passView;
        WorldPoint passEye;
        Vector3 passAt;
        bool passBudgeted = true;
        bool deferredGroupPieces;
        Shape[] passProjected;
        void BeginPass(Camera camera, bool budgeted = true) { passProjection = Projection(camera); passView = ViewOf(camera); passAt = camera.transform.position; passEye = Point(passAt); passBudgeted = budgeted; passProjected = null; passStart = readClock.Elapsed.TotalMilliseconds; }
        static Func<WorldPoint, ClipPoint> Projection(Camera camera) {
            var toClip = camera.projectionMatrix * camera.worldToCameraMatrix;
            return p => {
                var clip = toClip * new Vector4((float)p.X, (float)p.Y, (float)p.Z, 1);
                return new ClipPoint(clip.x, clip.y, clip.z, clip.w);
            };
        }
        static ScreenRect ViewOf(Camera camera) {
            var view = camera.pixelRect;
            return ScreenRect.FromEdges(view.xMin, Screen.height - view.yMax, view.xMax, Screen.height - view.yMin);
        }
        internal static WorldBasis Basis(Transform transform) => new WorldBasis(Point(transform.right), Point(transform.up), Point(transform.forward));
        static Vector3 ApplyVisibleFrame(Shape shape, ScreenRect rawFrame, IReadOnlyList<MarkingPoint> outline, Camera camera, WorldPoint? marker, bool clipOutline = true) {
            var rect = ToUnityRect(ObjectMarkingGeometry.VisibleFrame(rawFrame));
            shape.Objects.Add(rect);
            shape.Outline = clipOutline ? ObjectMarkingGeometry.VisibleOutline(outline) : outline;
            return MarkerOn(camera, marker, rect);
        }
        static void ApplyMarkerFallback(Shape shape, Vector3 anchor) {
            shape.Outline = ObjectMarkingGeometry.MarkerOutline(anchor.x, anchor.y);
            var half = (float)(ObjectMarkingGeometry.MarkerSize / 2 + ObjectMarkingGeometry.MarkerMargin);
            shape.Objects.Add(new Rect(anchor.x - half, anchor.y - half, 2 * half, 2 * half));
        }
        static Shape FinalizeMarker(Shape shape, Vector3 anchor) {
            shape.Marker = new Rect(anchor.x - MarkerSize / 2, anchor.y - MarkerSize / 2, MarkerSize, MarkerSize);
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            return screen.Overlaps(shape.Marker) || shape.Objects.Any(screen.Overlaps) || (shape.Track != null && shape.Track.Ribbon.Count != 0) ? shape : null;
        }
        Shape GroupShape(GroupMarking marking, Camera camera, bool showDetails = false) {
            var shape = new Shape { Group = true };
            var anchor = ScreenPoint(camera, Vector(marking.Marker), Vector3.zero);
            if (marking.Frame.HasValue) anchor = ApplyVisibleFrame(shape, marking.Frame.Value, marking.Outline, camera, marking.Marker);
            else if (!InFront(camera, anchor)) return null;
            else if (showDetails || marking.Shows == GroupShows.MarkerAndFrame) ApplyMarkerFallback(shape, anchor);
            return FinalizeMarker(shape, anchor);
        }
        // Preserves inspected object's own marker/frame even inside a collapsed group.
        SpatialCandidate inspectedMark;
        // Tracks show '+' markers only within camera range so distant views stay uncluttered.
        static bool Marked(Shape shape, SpatialCandidate candidate, Camera camera, Vector3 origin) =>
            shape.Track == null || (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude <= TrackMarkerDistance;

        internal enum WorldMark { Inspected, Marker, CandidateHover, CandidateSelected, Relation, RelationHover }
        const double TrackMarkerDistance = 500;
        const float TrackFill = .22f;
        internal static Color Tone(WorldMark mark) => mark switch {
            WorldMark.Inspected => new Color(1f, .8f, 0f),
            WorldMark.CandidateHover => new Color(.1f, .6f, 1f),
            WorldMark.CandidateSelected => new Color(.3f, .8f, 1f),
            WorldMark.Relation => new Color(.498f, .722f, .42f),
            WorldMark.RelationHover => new Color(.3f, .78f, .2f),
            _ => new Color(.8156863f, .7950737f, .746353f)
        };
        static WorldMark CandidateMark(bool clicked, bool hovered) =>
            clicked ? WorldMark.CandidateSelected : hovered ? WorldMark.CandidateHover : WorldMark.Marker;
        static int DrawRank(Shape shape) => shape.Strong ? 2 : shape.Detailed ? 1 : 0;
        internal static readonly Color Gold = Tone(WorldMark.Inspected);
        void Relation(List<Shape> shapes, SpatialCandidate relation, string label, Camera camera, Vector3 origin, Vector2 pointer, bool quietLabel = false) {
            if (relation == null || relation.Points.Length == 0 || shapes.Any(s => s.Text != null && s.Candidate != null && s.Candidate.Choice.Matches(relation.Choice))) return;
            var shape = Project(relation, camera, origin);
            if (shape == null) return;
            var hovered = shape.Contains(pointer);
            shape.Color = Tone(hovered ? WorldMark.RelationHover : WorldMark.Relation);
            shape.Detailed = true;
            shape.Text = !quietLabel || hovered ? ObjectLabel(relation, label) : null;
            shapes.Add(shape);
        }
        // Reuse projected shapes up to ReuseFrames when camera/inputs are unchanged; re-project moving parts each pass.
        const int ReuseFrames = 30;
        // Cap reuse of incomplete passes so budgeted geometry reads finish promptly.
        const int IncompleteFrames = 4;
        readonly MarkingReuse reuse = new MarkingReuse(ReuseFrames, IncompleteFrames);
        readonly ObservationPace pace = new ObservationPace();
        readonly double[] viewKey = new double[33];
        readonly object[] passInputs = new object[4];
        Shape[] keptShapes; Measured[] keptMeasured; GroupLayout keptGroups;
        SpatialCandidate keptSource;
        readonly List<int> moving = new List<int>(), waiting = new List<int>();
        readonly List<SceneObservation> waitingGroupPieces = new List<SceneObservation>();
        void FillViewKey(Camera camera, Vector3 origin, int inventoryCount) {
            var t = camera.transform; var p = t.position; var r = t.rotation; var m = camera.projectionMatrix; var view = camera.pixelRect;
            var k = 0;
            viewKey[k++] = p.x; viewKey[k++] = p.y; viewKey[k++] = p.z;
            viewKey[k++] = r.x; viewKey[k++] = r.y; viewKey[k++] = r.z; viewKey[k++] = r.w;
            for (var i = 0; i < 16; i++) viewKey[k++] = m[i];
            viewKey[k++] = view.x; viewKey[k++] = view.y; viewKey[k++] = view.width; viewKey[k++] = view.height;
            viewKey[k++] = Screen.width; viewKey[k++] = Screen.height;
            viewKey[k++] = origin.x; viewKey[k++] = origin.y; viewKey[k++] = origin.z;
            viewKey[k] = inventoryCount;
        }
        static void Unmark(Shape shape) { shape.Text = null; shape.Label = default; shape.Listed = false; shape.Strong = false; shape.Detailed = false; }
        internal void Draw(SpatialCandidate[] candidates, PendingSelection pending, SpatialCandidate source, bool hasSource, SpatialCandidate confirmed, SpatialCandidate followed,
            IReadOnlyList<SpatialCandidate> bound, Camera camera, Vector3 origin, IReadOnlyList<Rect> uiBounds, OverlayCanvas canvas, SpatialCandidate trackPoint = null,
            SpatialCandidate entered = null, IReadOnlyList<SpatialCandidate> ends = null, CoverageRoutes routes = null, bool quietBound = false) {
            covered = uiBounds;
            surface = canvas;
            inspectedMark = source;
            budget.Begin();
            Prune();
            BeginPass(camera);
            var snapshot = Inventory?.Invoke();
            FillViewKey(camera, origin, snapshot?.Count ?? -1);
            try {
            var shapes = new List<Shape>();
            // Match world-click screen coordinates.
            var mouse = Input.mousePosition;
            var pointer = new Vector2(mouse.x, Screen.height - mouse.y);
            var overUi = covered.Any(r => r.Contains(pointer));
            // Read label hits before Unmark clears kept shapes; group marker labels have no candidate and keep group hover.
            bool several = pending?.ListOpen == true;
            var overChoice = several && ChoiceBounds.Contains(pointer);
            var labelHit = overUi ? null : overChoice ? ChoiceRowAt(pointer)
                : labels.FirstOrDefault(label => label.Candidate != null && label.Label.Contains(pointer));
            var labelHitChoice = labelHit?.Candidate.Choice;
            var labelHitListed = labelHit != null && labelHit.Listed;
            labels.Clear();
            // Keep previous source candidate while it matches the same object so still-camera pass reuse holds.
            if (source == null || keptSource == null || !source.Choice.Matches(keptSource.Choice)) keptSource = source;
            passInputs[0] = candidates; passInputs[1] = pending?.Candidate; passInputs[2] = keptSource; passInputs[3] = snapshot;
            Shape[] projected; Measured[] measured; GroupLayout groups;
            if (keptShapes != null && reuse.Reuses(viewKey, passInputs, Time.frameCount)) {
                projected = keptShapes; measured = keptMeasured; groups = keptGroups;
                var own = false;
                // Re-project animated parts each pass; group frames catch up on the next full pass.
                foreach (var i in moving) {
                    if (projected[i] == null) continue;
                    projected[i] = Project(candidates[i], camera, origin, ObjectMarkingGeometry.FrameDistance, out measured[i]);
                    own |= groups.OwnAtGroupDistance.Contains(i);
                }
                // Advance budgeted reads on waiting objects and groups, then invalidate reuse once all complete.
                var hadWaiting = waiting.Count != 0 || waitingGroupPieces.Count != 0 || deferredGroupPieces;
                if (waiting.Count != 0) {
                    for (var w = waiting.Count - 1; w >= 0; w--) {
                        if (BudgetExhausted) break;
                        var i = waiting[w];
                        projected[i] = Project(candidates[i], camera, origin, ObjectMarkingGeometry.FrameDistance, out measured[i]);
                        own |= groups.OwnAtGroupDistance.Contains(i);
                        if (!lastWaits) waiting.RemoveAt(w);
                    }
                }
                if (waitingGroupPieces.Count != 0) {
                    for (var w = waitingGroupPieces.Count - 1; w >= 0; w--) {
                        if (BudgetExhausted) break;
                        if (TryPlacementPieceOf(waitingGroupPieces[w], true, out _)) waitingGroupPieces.RemoveAt(w);
                    }
                }
                if (hadWaiting && waiting.Count == 0 && waitingGroupPieces.Count == 0) { deferredGroupPieces = false; reuse.Forget(); }
                if (own) OwnFrames(candidates, projected, measured, groups, camera, origin);
            } else {
                passIncomplete = false;
                deferredGroupPieces = false;
                moving.Clear(); waiting.Clear(); waitingGroupPieces.Clear();
                projected = ProjectAll(candidates, camera, origin, pending?.Candidate, out measured, moving, waiting);
                passProjected = projected;
                groups = Groups(candidates, measured, camera, origin, pending?.Candidate, source);
                OwnFrames(candidates, projected, measured, groups, camera, origin);
                reuse.Keep(viewKey, passInputs, Time.frameCount, !passIncomplete && !budget.Exhausted);
                keptShapes = projected; keptMeasured = measured; keptGroups = groups;
            }
            foreach (var kept in projected) if (kept != null) Unmark(kept);
            foreach (var group in groups.Shown) if (group.Shape != null) Unmark(group.Shape);
            var pointed = pending == null || overUi || overChoice || labelHit != null ? null : Resolve(candidates, projected, groups, camera, origin, pointer);
            var under = pointed?.HoveredObjects ?? Array.Empty<int>();
            var offers = several ? pending.Offers : null;
            for (var index = 0; index < candidates.Length; index++) {
                var candidate = candidates[index]; var shape = projected[index];
                bool inOffers = pending != null && pending.Offers.Contains(candidate.Choice);
                bool chosen = pending != null && ReferenceEquals(candidate.Choice, pending.Candidate);
                bool offered = inOffers && (several || chosen);
                bool rowHovered = inOffers && (overUi && ReferenceEquals(candidate.Choice, pending.Highlight) ||
                    ReferenceEquals(candidate.Choice, labelHitChoice) && (chosen || (several && labelHitListed)));
                // Hovering a choice-list row reveals that hidden member's own frame.
                if (groups.Hidden[index]) {
                    if (!offered || !several) continue;
                    shape = rowHovered ? Project(candidate, camera, origin, Double.PositiveInfinity, out _) : null;
                }
                // Keep open choice-list rows visible even when the camera pans their markers off-screen.
                if (shape == null && offered && several) shape = new Shape { Candidate = candidate };
                if (shape == null) continue;
                bool hovered = under.Contains(index) || rowHovered;
                shape.Color = Tone(CandidateMark(chosen, hovered));
                shape.Detailed = chosen || hovered;
                shape.Listed = offered && several;
                shape.Strong = rowHovered;
                if (offered) shape.Text = several ? ObjectLabel(candidate, pending.Number(candidate.Choice) + "  ", offers)
                    : ObjectLabel(candidate, "Candidate: ", kind: true);
                // Scene objects always carry a marker; tracks only within range or when hovered/listed.
                if (shape.Listed || shape.Detailed || Marked(shape, candidate, camera, origin)) shapes.Add(shape);
            }
            // Collapsed group marker: blue on hover, plain blue while its choice list is open.
            for (var index = 0; index < groups.Shown.Length; index++) {
                var group = groups.Shown[index];
                if (group.Shape == null) continue;
                bool hovered = pointed != null && pointed.Groups.Contains(index);
                bool open = pending != null && several && group.Members.Any(m => groups.Hidden[m] && pending.Offers.Contains(candidates[m].Choice));
                group.Shape.Color = Tone(CandidateMark(open && !hovered, hovered));
                group.Shape.Detailed = open || hovered;
                group.Shape.Text = hovered && !open ? group.Text : null;
                shapes.Add(group.Shape);
            }
            if (source != null && source.Points.Length > 0) {
                var marked = shapes.FirstOrDefault(s => s.Text != null && s.Candidate != null && s.Candidate.Choice.Matches(source.Choice));
                // Inspected object keeps its frame regardless of camera distance or culling; bypass cache only while gizmo is shown.
                var shape = Project(source, camera, origin, Double.PositiveInfinity, out _, fresh: GizmoController.IsShown);
                if (marked != null) {
                    if (hasSource) marked.Text = ObjectLabel(source, "Inspected: ");
                } else if (shape != null) {
                    // Omit world label on inspected object so it does not obstruct the gizmo (panel shows its name).
                    shape.Color = Gold;
                    shape.Detailed = true;
                    shapes.Add(shape);
                }
            }
            if (trackPoint != null) {
                var cut = trackPoint.Path != null;
                var mark = Project(trackPoint, camera, origin);
                if (mark != null) mark.LabelClearsTrack = cut;
                AddGoldMark(shapes, mark, (cut ? "Front of the car cut: " : "Track point: ") + Short(trackPoint.Choice.Label));
            }
            if (ends != null) foreach (var end in ends) AddGoldMark(shapes, Project(end, camera, origin, Double.PositiveInfinity, out _), end.Choice.Label);
            Relation(shapes, confirmed, "Confirmed choice: ", camera, origin, pointer);
            if (SelectionOffers.ShowsCurrentRelations(confirmed != null)) {
                Relation(shapes, followed, "Follows: ", camera, origin, pointer);
                if (bound != null) foreach (var relation in bound) Relation(shapes, relation, "Bound: ", camera, origin, pointer, quietBound);
            }
            Relation(shapes, entered, "Entered segment: ", camera, origin, pointer);
            var zones = VisibleWorld(uiBounds);
            var listed = shapes.Where(s => s.Listed).OrderBy(s => pending.Number(s.Candidate.Choice)).ToArray();
            foreach (var shape in shapes.Where(s => s.Text != null && !s.Listed)) {
                shape.Label = PlaceLabel(shape, shapes, uiBounds, zones);
                if (shape.Label.width > 0) labels.Add(shape);
            }
            DrawTracks(shapes, canvas.Layer(OverlayLayerId.Ribbons), routes, origin);
            DrawOutlines(shapes, canvas.Layer(OverlayLayerId.Frames));
            DrawIcons(shapes, canvas);
            var markers = canvas.Layer(OverlayLayerId.Markers);
            markers.Show();
            markers.Shapes.Clear();
            for (var rank = 0; rank <= 2; rank++) foreach (var shape in shapes) if (DrawRank(shape) == rank) DrawShape(shape, markers.Shapes);
            markers.Shapes.Apply();
            var labelLayer = canvas.Layer(OverlayLayerId.Labels);
            if (!ReferenceEquals(labelViewsOn, canvas)) { labelViewsOn = canvas; labelViews = labelLayer.Pool((host, parent) => new OverlayLabel(host, parent)); }
            labelLayer.Show();
            labelViews.Begin();
            foreach (var label in labels) labelViews.Next().Set(label.Label, label.Color, label.Text);
            labelViews.End();
            if (listed.Length == 0 || zones.Count == 0) ResetChoiceList();
            else if (!ChoiceAnchor(listed, camera, origin, out var listAt)) HideChoiceList();
            else DrawChoiceList(listed, zones, canvas, listAt, pointer, !overUi);
            ObserveFocus(candidates, under, pending, source, camera, origin);
            } finally { observing = false; }
        }

        OverlayCanvas surface, labelViewsOn, iconsOn;
        OverlayIcons icons;
        // Icons sit on their own layer under every square marker, so no icon covers another object's marker.
        void DrawIcons(List<Shape> shapes, OverlayCanvas canvas) {
            var shown = false;
            foreach (var shape in shapes) {
                if (!shape.Icon.HasValue || shape.Marker.width == 0) continue;
                if (!shown) {
                    shown = true;
                    var layer = canvas.Layer(OverlayLayerId.HelperIcons);
                    if (!ReferenceEquals(iconsOn, canvas)) { iconsOn = canvas; icons = new OverlayIcons(canvas, layer.Root); }
                    layer.Show();
                    icons.Clear();
                }
                icons.Add(shape.Icon.Value, shape.Marker.center);
            }
            if (shown) icons.Apply();
        }
        OverlayPool<OverlayLabel> labelViews;
        internal static void Hide(OverlayCanvas canvas) {
            foreach (var id in new[] { OverlayLayerId.Ribbons, OverlayLayerId.Frames, OverlayLayerId.HelperIcons, OverlayLayerId.Markers, OverlayLayerId.Labels, OverlayLayerId.ChoiceList }) canvas.Layer(id).Hide();
        }

        static void AddGoldMark(List<Shape> shapes, Shape mark, string text) {
            if (mark == null) return;
            mark.Color = Gold; mark.Detailed = true; mark.Text = text;
            shapes.Add(mark);
        }
        // Paints the choice list on the canvas, inside the world left visible by native UI, and records where its rows take clicks.
        void DrawChoiceList(Shape[] rows, List<Rect> zones, OverlayCanvas canvas, Vector2 anchor, Vector2 pointer, bool hovering) {
            if (!ReferenceEquals(choiceListOn, canvas)) { choiceListOn = canvas; choiceList = new OverlayChoiceList(canvas, canvas.Layer(OverlayLayerId.ChoiceList)); }
            choiceRows.Clear();
            var texts = new string[rows.Length];
            var stripes = new Color[rows.Length];
            for (var i = 0; i < rows.Length; i++) { texts[i] = rows[i].Text; stripes[i] = rows[i].Color; }
            if (!choiceList.Draw(anchor, texts, stripes, zones, LabelMaximumWidth, pointer, hovering)) return;
            for (var i = 0; i < rows.Length; i++) {
                var clickable = choiceList.RowRect(i);
                if (clickable.height <= 0) continue;
                rows[i].Label = clickable;
                choiceRows.Add(rows[i]);
            }
        }

        // Camera-invariant object geometry cached on a staggered beat; moving or incomplete objects are not cached.
        sealed class Geometry {
            internal ObjectMarkingPiece Piece; internal bool Waits, Moves; internal int Unseen, Until;
            internal Vector3 Position, Scale, Origin, Anchor; internal Quaternion Rotation;
            internal bool Holds(GameObject go, Vector3 origin, Vector3 anchor) {
                if (Time.frameCount >= Until || origin != Origin || anchor != Anchor) return false;
                var t = go.transform;
                return t.position == Position && t.rotation == Rotation && t.lossyScale == Scale;
            }
        }
        // Keyed by object identity (not candidate) because repaints/clicks recreate candidate instances.
        const int GeometryLimit = 20000;
        readonly KeptGeometry<Geometry> geometry = new KeptGeometry<Geometry>(GeometryLimit);
        static MarkingKey KeyOf(SpatialCandidate candidate, GameObject go) => new MarkingKey(go, candidate.Parts, candidate.UncutParts, candidate.Observation.Family);
        bool lastMoves;
        bool lastWaits;
        bool passIncomplete;
        bool TryReadKind(Renderer renderer, GameObject go, ref Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods, out ObjectMarkingBoxKind kind) {
            if (kinds.TryGetValue(renderer, out kind)) return true;
            if (passBudgeted && BudgetExhausted) return false;
            var known = lods;
            kind = budget.Read(() => Kind(renderer, go, ref known));
            lods = known;
            return true;
        }
        Geometry Measure(SpatialCandidate candidate, GameObject go, Vector3 origin, List<string> decisions, List<string> skipped, out Renderer[] renderers,
            ref Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods) {
            renderers = Renderers(go, out var outlines, out var moves);
            if (candidate.Parts != null) renderers = PartsOnly(renderers, ref outlines, candidate.Parts);
            var ground = PadFamilies.Contains(candidate.Observation.Family) || NativeSceneObjects.OfferedOnlyByGroup(candidate.Observation) ? null : (Func<double, double, double?>)GroundAt;
            var boxes = new List<ObjectMarkingBox>();
            var waits = false;
            var unseen = 0;
            for (int index = 0; index < renderers.Length; index++) {
                var renderer = renderers[index];
                var name = decisions != null || skipped != null ? "#" + index : "";
                if (renderer == null) continue;
                if (index >= outlines.Length || !outlines[index]) {
                    skipped?.Add(name + ": Not used for the frame because it is switched off.");
                    continue;
                }
                var shows = renderer.enabled && renderer.gameObject.activeInHierarchy;
                if (!Boxes.Own(renderer, out var ownCorners, out var ownSource)) { waits = true; break; }
                decisions?.Add(name + ": The box for this drawing component was " + RendererBoxes.Describe(ownSource) + ".");
                var worldBounds = shows ? renderer.bounds : default;
                WorldPoint[] visible = shows ? BoxCorners(worldBounds) : null;
                if (shows && ownCorners == null) {
                    var toLocal = renderer.transform.worldToLocalMatrix; var local = new WorldPoint[visible.Length];
                    for (var i = 0; i < visible.Length; i++) local[i] = Point(toLocal.MultiplyPoint3x4(Vector(visible[i])));
                    keptBoxes[renderer] = local;
                }
                keptBoxes.TryGetValue(renderer, out var keptBox);
                var toWorld = renderer.transform.localToWorldMatrix;
                var box = ObjectMarkingGeometry.RendererBox(shows, visible, ownCorners, keptBox, p => Point(toWorld.MultiplyPoint3x4(Vector(p))));
                if (box == null) {
                    skipped?.Add(name + ": Not used for the frame because it is hidden and its box is unknown.");
                    if (!TryReadKind(renderer, go, ref lods, out var hiddenKind)) { waits = true; break; }
                    if (hiddenKind == ObjectMarkingBoxKind.Mesh) unseen++;
                    continue;
                }
                var oriented = shows ? (renderer is MeshRenderer ? ownCorners : null) : box.ToArray();
                var bounds = shows ? worldBounds : BoundsOf(oriented);
                if (bounds.size.sqrMagnitude < .000001f) {
                    skipped?.Add(name + ": Not used for the frame because its box is empty.");
                    continue;
                }
                if (!TryReadKind(renderer, go, ref lods, out var kind)) { waits = true; break; }
                var cut = ground != null && candidate.UncutParts != null && Under(renderer, candidate.UncutParts) ? null : ground;
                boxes.Add(new ObjectMarkingBox("#" + index, Point(bounds.center), Point(bounds.extents), oriented, kind, cut));
            }
            if (!waits)
                foreach (var pile in Piles(go)) {
                    var oriented = PileBox(pile);
                    if (oriented == null) continue;
                    var bounds = BoundsOf(oriented);
                    boxes.Add(new ObjectMarkingBox("pile " + pile.name, Point(bounds.center), Point(bounds.extents), oriented, ObjectMarkingBoxKind.Mesh, ground));
                }
            if (waits) boxes.Clear();
            var t = go.transform;
            return new Geometry {
                Piece = ObjectMarkingGeometry.PieceOf(Point(SceneCoordinates.ToScene(candidate.Position, origin)), boxes, Basis(t), ObjectMarkingGeometry.FramesWhole(candidate.Observation.Family)),
                Waits = waits, Moves = moves, Unseen = unseen, Until = CacheUntil(go),
                Position = t.position, Rotation = t.rotation, Scale = t.lossyScale, Origin = origin, Anchor = candidate.Position
            };
        }
        // The middle of what the gold frame encloses, in scene space; null when the object has no measured geometry.
        // Focus uses it, because a pivot can lie hundreds of metres from what the object draws.
        internal Vector3? FrameMiddle(SpatialCandidate candidate, Vector3 origin) {
            if (candidate?.Observation == null || candidate.Points.Length == 0 || !(candidate.Choice.Handle is GameObject go) || go == null) return null;
            if (!TryPlacementPieceOf(candidate.Observation, false, out var groupPiece)) return null;
            if (groupPiece != null) {
                var whole = crossingOf.TryGetValue(go, out var crossing) ? CrossingPieceOf(crossing, origin, true, false) : null;
                var world = whole ?? GroupPlacement.InScene(groupPiece, go.transform, origin);
                return world?.Box == null ? (Vector3?)null : Vector(world.Center);
            }
            Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods = null;
            var kept = Measure(candidate, go, origin, null, null, out _, ref lods);
            if (kept.Waits || kept.Piece.Boxes == null) return null;
            var middle = kept.Piece.Uncut();
            return middle.HasValue ? Vector(middle.Value) : (Vector3?)null;
        }
        Shape Project(SpatialCandidate candidate, Camera camera, Vector3 origin) => Project(candidate, camera, origin, ObjectMarkingGeometry.FrameDistance, out _);
        // fresh bypasses Geometry cache (used for the gizmo-moved inspected object).
        Shape Project(SpatialCandidate candidate, Camera camera, Vector3 origin, double frameDistance, out Measured measured, bool fresh = false) {
            measured = null;
            lastMoves = false; lastWaits = false;
            if (candidate.Points.Length == 0) return null;
            // Ground cache is keyed in scene space and invalidates on origin shift.
            if (origin != groundOrigin) { grounds.Clear(); groundOrigin = origin; }
            var allowBudget = passBudgeted && !fresh && !observing && !Double.IsPositiveInfinity(frameDistance);
            var far = !fresh && !observing && !Double.IsPositiveInfinity(frameDistance)
                && (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).sqrMagnitude > 500f * 500f;
            var anchor = ScreenPoint(camera, candidate.Position, origin);
            if (far && candidate.ControlPoints == null && (candidate.Path == null || candidate.Path.Length < 2)) {
                if (!InFront(camera, anchor)) return null;
                if (anchor.x < -64f || anchor.x > Screen.width + 64f || anchor.y < -64f || anchor.y > Screen.height + 64f) return null;
            }
            if (candidate.Choice.Handle is GameObject root && root != null) {
                if (!TryPlacementPieceOf(candidate.Observation, allowBudget, out var groupPiece)) {
                    passIncomplete = true;
                    lastWaits = true;
                    return InFront(camera, anchor) ? FinalizeMarker(new Shape { Candidate = candidate }, anchor) : null;
                }
                if (groupPiece != null) {
                    if (far && !InFront(camera, anchor)) return null;
                    var details = fresh || Double.IsPositiveInfinity(frameDistance);
                    var whole = crossingOf.TryGetValue(root, out var crossing) ? CrossingPieceOf(crossing, origin, details, allowBudget) : null;
                    var world = whole ?? GroupPlacement.InScene(groupPiece, root.transform, origin);
                    var marking = ObjectMarkingGeometry.GroupFrame(world, passEye, whole != null ? null : (Func<double, double, double?>)GroundAt, passProjection, passView, details);
                    var group = GroupShape(marking, camera, details);
                    if (group != null) group.Candidate = candidate;
                    return group;
                }
            }
            var shape = new Shape { Candidate = candidate };
            if (candidate.Observation != null && candidate.Choice.Handle is GameObject go && go != null) {
                if (far) {
                    if (!InFront(camera, anchor)) return null;
                    if (FinalizeMarker(shape, anchor) == null) return null;
                    var farKey = KeyOf(candidate, go);
                    if (!geometry.TryGet(farKey, out var farKept) || !farKept.Holds(go, origin, candidate.Position)) {
                        // Unmeasured far objects show an icon only where their family is always invisible.
                        shape.Icon = HelperIcons.ForFamily(candidate.Observation.Family);
                        return shape;
                    }
                }
                var decisions = observing ? new List<string>() : null;
                var skipped = observing ? new List<string>() : null;
                Renderer[] renderers = null;
                Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods = null;
                // Measure camera-invariant geometry once; project from cache per camera.
                var key = KeyOf(candidate, go);
                if (fresh || observing || !geometry.TryGet(key, out var kept) || !kept.Holds(go, origin, candidate.Position)) {
                    if (allowBudget && BudgetExhausted) {
                        passIncomplete = true;
                        lastWaits = true;
                        return InFront(camera, anchor) ? FinalizeMarker(shape, anchor) : null;
                    }
                    kept = Measure(candidate, go, origin, decisions, skipped, out renderers, ref lods);
                    // Skip caching fresh gizmo-drag measurements so moving objects stay live.
                    if (!fresh) { if (!kept.Waits && !kept.Moves) geometry.Keep(key, kept); else geometry.Remove(key); }
                }
                if (kept.Waits) passIncomplete = true;
                lastWaits = kept.Waits;
                lastMoves = kept.Moves;
                var view = camera.pixelRect;
                // Multi-box frames follow box axes with the object's orientation as fallback.
                var result = ObjectMarkingGeometry.Frame(kept.Piece, passEye, passProjection, passView, decisions, frameDistance);
                measured = new Measured { Frame = result };
                if (HelperMarkers.Shows(result, kept.Waits, kept.Unseen)) {
                    if (allowBudget && BudgetExhausted && !colliders.ContainsKey(go)) {
                        passIncomplete = true;
                        lastWaits = true;
                    } else {
                        var pivot = go.transform.position;
                        var helper = HelperMarkers.Mark(Point(pivot), passEye, Colliders(go), passProjection, passView, frameDistance, Basis(go.transform));
                        shape.Icon = IconOf(candidate, go);
                        anchor = ScreenPoint(camera, pivot, Vector3.zero);
                        if (helper.Frame.HasValue) anchor = ApplyVisibleFrame(shape, helper.Frame.Value, helper.Outline, camera, Point(pivot), clipOutline: false);
                    }
                } else if (result.Frame.HasValue) {
                    anchor = ApplyVisibleFrame(shape, result.Frame.Value, result.Outline, camera, result.Marker);
                } else if (result.Marker.HasValue && InFront(camera, ScreenPoint(camera, Vector(result.Marker.Value), Vector3.zero))) {
                    anchor = ScreenPoint(camera, Vector(result.Marker.Value), Vector3.zero);
                    if (frameDistance > ObjectMarkingGeometry.FrameDistance || ObjectMarkingGeometry.FramesMarker((camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude))
                        ApplyMarkerFallback(shape, anchor);
                } else if (InFront(camera, anchor) && (frameDistance > ObjectMarkingGeometry.FrameDistance || ObjectMarkingGeometry.FramesMarker((camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude))) {
                    ApplyMarkerFallback(shape, anchor);
                }
                if (observing && !(result.Distance > ObservationRange)) Observe(candidate, renderers, lods ?? LodsOf(go), decisions, skipped, result, view, Basis(go.transform),
                    (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude);
            }
            if (candidate.ControlPoints != null || (candidate.Path != null && candidate.Path.Length >= 2)) {
                var matrix = camera.projectionMatrix * camera.worldToCameraMatrix;
                var viewRect = ViewOf(camera);
                Func<WorldPoint, ClipPoint> clipPoint = p => {
                    var scene = SceneCoordinates.ToScene(p, origin);
                    var clip = matrix * new Vector4(scene.x, scene.y, scene.z, 1);
                    return new ClipPoint(clip.x, clip.y, clip.z, clip.w);
                };
                if (candidate.ControlPoints != null) {
                    if (trackRadius == 0) {
                        trackRadius = MapEditorAccess.TrackClickSnapRadius();
                        if (Single.IsNaN(trackRadius) || Single.IsInfinity(trackRadius) || trackRadius <= 0)
                            throw new InvalidOperationException("The game returned an invalid track selection radius. Include the Player log. " + PatcherLog.ReportToAuthor);
                    }
                    shape.Track = WorldRibbonGeometry.ProjectCurve(candidate.ControlPoints.Select(Point).ToArray(), trackRadius, clipPoint, viewRect, TrackMinimumRadius);
                }
                if (candidate.Path != null && candidate.Path.Length >= 2)
                    shape.Track = WorldRibbonGeometry.ProjectPath(candidate.Path.Select(Point).ToArray(), StarterCutRule.CarHalfWidth, clipPoint, viewRect, 2);
            }
            if (!InFront(camera, anchor)) {
                if (shape.Track == null || shape.Track.Ribbon.Count == 0) return null;
                var triangle = shape.Track.Ribbon[0];
                anchor = new Vector3((float)((triangle.A.X + triangle.B.X + triangle.C.X) / 3),
                    (float)((triangle.A.Y + triangle.B.Y + triangle.C.Y) / 3), camera.nearClipPlane);
            }
            return FinalizeMarker(shape, anchor);
        }

        static string Short(string label) {
            var text = label ?? "";
            var colon = text.IndexOf(": ", StringComparison.Ordinal);
            if (colon >= 0) text = text.Substring(colon + 2);
            var slash = text.LastIndexOf('/');
            return slash >= 0 ? text.Substring(slash + 1) : text;
        }
        // kind adds the object's kind in the inspector's words, so a candidate reads as what it is before Confirm.
        string ObjectLabel(SpatialCandidate candidate, string prefix, IEnumerable<SelectionCandidate> offers = null, bool kind = false) {
            var observation = candidate.Observation;
            if (offers != null) return prefix + SelectionOffers.ChoiceLabel(candidate.Choice, offers, length: null, observation: observation);
            var name = Short(observation?.DisplayName ?? candidate.Choice.Label);
            return prefix + (kind && observation != null ? name + " (" + ObjectLabels.ShownFamily(observation) + ")" : name);
        }
        static Vector3 ScreenPoint(Camera camera, Vector3 point, Vector3 origin) {
            var projected = camera.WorldToScreenPoint(SceneCoordinates.ToScene(point, origin));
            projected.y = Screen.height - projected.y;
            return projected;
        }
        static WorldPoint Point(Vector3 v) => new WorldPoint(v.x, v.y, v.z);
        static Vector3 Vector(WorldPoint p) => new Vector3((float)p.X, (float)p.Y, (float)p.Z);
        // Crossing pad frames are not clipped at the ground.
        static readonly HashSet<string> PadFamilies = new HashSet<string>(StringComparer.Ordinal) { "Crossing pad marker", "Crossing pad" };
        // Place marker at projected world point when in front of camera, else at rect center.
        static Vector3 MarkerOn(Camera camera, WorldPoint? marker, Rect rect) {
            var point = marker.HasValue ? ScreenPoint(camera, Vector(marker.Value), Vector3.zero) : Vector3.zero;
            var inFront = marker.HasValue && InFront(camera, point);
            var at = ObjectMarkingGeometry.MarkerScreen(inFront, point.x, point.y, ToScreenRect(rect));
            return new Vector3((float)at.X, (float)at.Y, inFront ? point.z : camera.nearClipPlane);
        }
        readonly Dictionary<GameObject, Dictionary<Renderer, KeyValuePair<LODGroup, int>>> lodsOf = new Dictionary<GameObject, Dictionary<Renderer, KeyValuePair<LODGroup, int>>>();
        Dictionary<Renderer, KeyValuePair<LODGroup, int>> LodsOf(GameObject go) {
            if (!lodsOf.TryGetValue(go, out var lods)) lodsOf[go] = lods = Lods(go);
            return lods;
        }
        static Dictionary<Renderer, KeyValuePair<LODGroup, int>> Lods(GameObject go) {
            var lods = new Dictionary<Renderer, KeyValuePair<LODGroup, int>>();
            foreach (var group in go.GetComponentsInChildren<LODGroup>(true)) {
                var levels = group.GetLODs();
                for (int level = 0; level < levels.Length; level++)
                    foreach (var renderer in levels[level].renderers)
                        if (renderer != null && !lods.ContainsKey(renderer)) lods.Add(renderer, new KeyValuePair<LODGroup, int>(group, level));
            }
            return lods;
        }
        ObjectMarkingBoxKind Kind(Renderer renderer, GameObject go, ref Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods) {
            if (kinds.TryGetValue(renderer, out var known)) return known;
            if (lods == null) lods = LodsOf(go);
            var components = new List<string>();
            foreach (var behaviour in renderer.GetComponents<MonoBehaviour>())
                for (var type = behaviour == null ? null : behaviour.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                    components.Add(type.FullName);
            var kind = ObjectMarkingGeometry.KindOf(renderer.GetType().FullName, components, renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly,
                lods.TryGetValue(renderer, out var lod) ? lod.Value : 0);
            kinds[renderer] = kind;
            return kind;
        }
        // Debug frame diagnostics cover only the objects in focus: the chosen candidate, hovered objects and list rows, and the inspected object.
        // They run after the drawn pass, once per resting camera and focus set, and log an object again only when its box signature changes.
        // Emits camera line once per camera position before the first changed object block.
        const double ObservationRange = 1500;
        bool observing;
        string cameraLine, writtenCameraLine;
        readonly LogOnChange frameChecks = new LogOnChange();
        readonly List<KeyValuePair<SpatialCandidate, double>> focus = new List<KeyValuePair<SpatialCandidate, double>>();
        readonly List<object> focusHandles = new List<object>();
        void ObserveFocus(SpatialCandidate[] candidates, IReadOnlyList<int> hovered, PendingSelection pending, SpatialCandidate source, Camera camera, Vector3 origin) {
            if (!PatcherLog.DebugEnabled) return;
            focus.Clear(); focusHandles.Clear();
            for (var i = 0; i < candidates.Length; i++) {
                var choice = candidates[i].Choice;
                if (hovered.Contains(i) || pending != null && (ReferenceEquals(choice, pending.Candidate) || ReferenceEquals(choice, pending.Highlight)))
                    AddFocus(candidates[i], ObjectMarkingGeometry.FrameDistance);
            }
            // The inspected object is drawn at any distance, so its check uses no frame distance limit.
            if (source != null) AddFocus(source, Double.PositiveInfinity);
            if (focus.Count == 0 || !pace.Due(viewKey, focusHandles)) return;
            cameraLine = "Frame check. Camera position: " + Vector(camera.transform.position) + ". View size: " + Number(camera.pixelRect.width) + "x" +
                Number(camera.pixelRect.height) + " pixels. Near view limit: " + Number(camera.nearClipPlane) + " m. Far view limit: " + Number(camera.farClipPlane) +
                " m. Maximum frame distance: " + Number(ObjectMarkingGeometry.FrameDistance) + " m.";
            // The check projects again with fresh measurements; keep the drawn pass's state as it was.
            bool moves = lastMoves, waits = lastWaits, incomplete = passIncomplete;
            observing = true;
            try { foreach (var entry in focus) Project(entry.Key, camera, origin, entry.Value, out _); }
            finally { observing = false; lastMoves = moves; lastWaits = waits; passIncomplete = incomplete; }
        }
        void AddFocus(SpatialCandidate candidate, double frameDistance) {
            var handle = candidate.Choice.Handle;
            if (handle == null || focusHandles.Contains(handle)) return;
            focusHandles.Add(handle);
            focus.Add(new KeyValuePair<SpatialCandidate, double>(candidate, frameDistance));
        }
        static void Corners(IEnumerable<WorldPoint> corners, System.Text.StringBuilder text) {
            foreach (var corner in corners) text.Append(Math.Round(corner.X, 2).ToString(CultureInfo.InvariantCulture)).Append(',').Append(Math.Round(corner.Y, 2).ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(Math.Round(corner.Z, 2).ToString(CultureInfo.InvariantCulture)).Append(';');
        }
        // Exclude animated child renderers from BoxSignature so clock hands etc. do not re-trigger logs every second.
        static string BoxSignature(ObjectMarkingFrame result, Renderer[] renderers) {
            var text = new System.Text.StringBuilder();
            var moving = renderers.Where(r => r != null && NativeSceneObjects.MovesWhileRunning(r.transform)).ToArray();
            if (moving.Length == 0) {
                if (result.Box == null) return "no box/" + renderers.Length;
                Corners(result.Box, text);
                return text.Append(renderers.Length).ToString();
            }
            text.Append("moving parts ").Append(moving.Length).Append('/');
            foreach (var renderer in renderers.Where(r => r != null && !moving.Contains(r))) Corners(BoxCorners(renderer.bounds), text);
            return text.Append(renderers.Length).ToString();
        }
        void Observe(SpatialCandidate candidate, Renderer[] renderers, Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods, List<string> decisions,
            List<string> skipped, ObjectMarkingFrame result, Rect view, WorldBasis objectAxes, double positionDistance) {
            // Skip whole-animated objects because their box changes continuously.
            var go = candidate.Choice.Handle as GameObject;
            if (go != null && NativeSceneObjects.MovesWhileRunning(go.transform)) return;
            // Include instance ID in key because sibling objects (e.g. shared-path pads) share path and label.
            var key = LogOnChange.ObjectKey(go != null ? SceneHierarchy.PathOf(go.transform) : "", candidate.Choice.Label,
                go != null ? go.GetInstanceID() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(candidate.Choice.Handle));
            if (!frameChecks.Changed(key, BoxSignature(result, renderers))) return;
            if (cameraLine != null && cameraLine != writtenCameraLine) { PatcherLog.Debug(cameraLine); writtenCameraLine = cameraLine; }
            var text = new System.Text.StringBuilder();
            // Without a usable box the frame distance is NaN; give the distance to the object's position instead.
            text.Append("Frame check for ").Append(candidate.Choice.Label).Append(Double.IsNaN(result.Distance)
                ? ". No usable box was measured. Distance to the object's position: " + Number(positionDistance) + " m"
                : ". Distance: " + Number(result.Distance) + " m")
                .Append(result.Frame.HasValue ? ". Frame width and height as fractions of the view: " + Number(result.Frame.Value.Width / view.width) + "x" + Number(result.Frame.Value.Height / view.height) + "." : ". Only the marker is shown.");
            var lines = decisions.Concat(skipped).ToList();
            if (result.Box != null)
                text.Append(" The frame combines ").Append(result.Boxes).Append(result.Boxes == 1 ? " box" : " boxes").Append(". Object rotation about the vertical axis: ").Append(ObjectMarkingGeometry.Yaw(objectAxes.X, objectAxes.Z))
                    .Append(". Frame box rotation about the vertical axis: ").Append(ObjectMarkingGeometry.Yaw(result.Box)).Append('.');
            var entries = new List<string> { text.ToString() };
            // Keep original renderer indices so diagnostic entries match frame decisions even if a renderer is destroyed.
            entries.AddRange(WorldMarkingDiagnostics.RendererLines(renderers, renderer => renderer != null, (renderer, index) => {
                var name = "#" + index;
                var decision = String.Join(" / ", lines.Where(l => l.StartsWith(name + ":", StringComparison.Ordinal)).Select(l => l.Substring(name.Length + 2)));
                var lod = lods.TryGetValue(renderer, out var level) && level.Key != null ? SceneHierarchy.PathOf(level.Key.transform) + ", level " + level.Value : "none";
                text.Clear();
                text.Append("Frame check for ").Append(candidate.Choice.Label).Append(", renderer ").Append(name).Append(' ').Append(SceneHierarchy.PathOf(renderer.transform)).Append(". Drawing component: ").Append(renderer.GetType().Name)
                    .Append(". Box width/height/depth in metres: ").Append(Vector(renderer.bounds.size)).Append(". Drawn together with other scenery: ").Append(renderer.isPartOfStaticBatch)
                    .Append(". Distance-based detail group and level: ").Append(lod).Append(". Drawing component switched on: ").Append(renderer.enabled && renderer.gameObject.activeInHierarchy)
                    .Append(". Frame decision: ").Append(decision.Length == 0 ? "No decision recorded." : decision);
                return text.ToString();
            }));
            foreach (var entry in entries) PatcherLog.Debug(entry);
        }
        static string Number(double value) => ShownNumber.Text(value);
        static string Vector(Vector3 v) => Number(v.x) + "/" + Number(v.y) + "/" + Number(v.z);
        static bool InFront(Camera camera, Vector3 point) => point.z >= camera.nearClipPlane && point.z <= camera.farClipPlane;

        static List<Rect> VisibleWorld(IReadOnlyList<Rect> exclusions) {
            var zones = new List<Rect> { new Rect(0, 0, Screen.width, Screen.height) };
            foreach (var block in exclusions) {
                var next = new List<Rect>();
                foreach (var rect in zones) {
                    if (!rect.Overlaps(block)) { next.Add(rect); continue; }
                    var cut = Rect.MinMaxRect(Mathf.Max(rect.xMin, block.xMin), Mathf.Max(rect.yMin, block.yMin),
                        Mathf.Min(rect.xMax, block.xMax), Mathf.Min(rect.yMax, block.yMax));
                    if (cut.yMin > rect.yMin) next.Add(Rect.MinMaxRect(rect.xMin, rect.yMin, rect.xMax, cut.yMin));
                    if (cut.yMax < rect.yMax) next.Add(Rect.MinMaxRect(rect.xMin, cut.yMax, rect.xMax, rect.yMax));
                    if (cut.xMin > rect.xMin) next.Add(Rect.MinMaxRect(rect.xMin, cut.yMin, cut.xMin, cut.yMax));
                    if (cut.xMax < rect.xMax) next.Add(Rect.MinMaxRect(cut.xMax, cut.yMin, rect.xMax, cut.yMax));
                }
                zones = next;
            }
            return zones;
        }

        // Place label centered under marker without overlapping panels or other non-coincident square markers.
        Rect PlaceLabel(Shape shape, List<Shape> shapes, IReadOnlyList<Rect> panels, List<Rect> zones) {
            if (zones.Count == 0) return default;
            var marker = shape.Marker;
            var size = LabelSize(shape.Text);
            var placed = labels.Select(s => ToScreenRect(s.Label)).ToArray();
            var blocked = panels.Select(ToScreenRect).Concat(shapes.Where(s => !ReferenceEquals(s, shape) && s.Marker.width > 0 && (s.Marker.center - marker.center).sqrMagnitude >= WorldPick.SameSpot * WorldPick.SameSpot).Select(s => ToScreenRect(s.Marker)))
                .Concat(shape.LabelClearsTrack && shape.Track != null ? WorldStrokeGeometry.ClipTriangles(shape.Track.Ribbon, WholeScreen()).Select(TriangleBounds) : Enumerable.Empty<ScreenRect>()).ToArray();
            return ToUnityRect(ObjectMarkingGeometry.LabelUnder(ToScreenRect(marker), size.x, size.y, ScreenRect.FromEdges(0, 0, Screen.width, Screen.height), placed, blocked));
        }

        static ScreenRect TriangleBounds(ScreenTriangle t) => ScreenRect.FromEdges(
            (float)Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)), (float)Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)),
            (float)Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)), (float)Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)));

        static float LabelMaximumWidth => Mathf.Min(480, Screen.width);
        Vector2 LabelSize(string text) => OverlayLabel.Size(surface, text, LabelMaximumWidth);

        static ScreenRect[] WholeScreen() => new[] { ScreenRect.FromEdges(0, 0, Screen.width, Screen.height) };
        void DrawOutlines(List<Shape> shapes, OverlayLayer layer) {
            var framed = shapes.Where(shape => shape.Detailed && shape.Outline != null && shape.Outline.Count >= 3 && shape.Outline.All(q => !Double.IsNaN(q.X) && !Double.IsInfinity(q.X) && !Double.IsNaN(q.Y) && !Double.IsInfinity(q.Y)))
                .OrderBy(shape => shape.Strong ? 1 : 0).ToArray();
            if (framed.Length == 0) return;
            var visible = WholeScreen();
            layer.Show();
            layer.Shapes.Clear();
            foreach (var shape in framed)
                DrawTriangles(layer.Shapes, WorldStrokeGeometry.ClipTriangles(ObjectMarkingGeometry.OutlineStroke(shape.Outline, shape.Strong ? 5 : 2), visible), shape.Color);
            layer.Shapes.Apply();
        }

        void DrawTracks(List<Shape> shapes, OverlayLayer layer, CoverageRoutes routes, Vector3 origin) {
            if (routes == null && !shapes.Any(shape => shape.Detailed && shape.Track != null && shape.Track.Ribbon.Count != 0)) return;
            var visible = WholeScreen();
            IReadOnlyList<ScreenTriangle> Stroke(IEnumerable<IReadOnlyList<Vector3>> paths, int width) => WorldStrokeGeometry.ClipTriangles(paths.SelectMany(path =>
                WorldRibbonGeometry.ProjectPathStroke(path.Select(point => Point(SceneCoordinates.ToScene(point, origin))).ToArray(), passProjection, passView, width)), visible);
            var routeTriangles = routes == null ? null : Stroke(routes.Paths, 3);
            var islandTriangles = routes == null || routes.IslandPaths.Length == 0 ? null : Stroke(routes.IslandPaths, 5);
            layer.Show();
            layer.Shapes.Clear();
            foreach (var shape in shapes.Where(s => s.Detailed && s.Track != null)) {
                var fill = new Color(shape.Color.r, shape.Color.g, shape.Color.b, TrackFill);
                foreach (var span in WorldStrokeGeometry.Coverage(WorldStrokeGeometry.ClipTriangles(shape.Track.Ribbon, visible)))
                    layer.Shapes.Quad(ToUnityRect(span), fill);
                DrawTriangles(layer.Shapes, WorldStrokeGeometry.ClipTriangles(shape.Track.Centerline, visible), shape.Color);
            }
            if (routeTriangles != null) DrawTriangles(layer.Shapes, routeTriangles, routes.Color);
            if (islandTriangles != null) DrawTriangles(layer.Shapes, islandTriangles, CoverageRoutes.IslandColor);
            if (routes != null)
                foreach (var mark in routes.EndMarks) DrawTriangles(layer.Shapes, Stroke(new[] { mark.Path }, 7), mark.Color);
            layer.Shapes.Apply();
            if (routeTriangles != null) routes.LogDraw(routeTriangles.Count);
        }

        static void DrawTriangles(OverlayShapes mesh, IReadOnlyList<ScreenTriangle> triangles, Color color) {
            foreach (var triangle in triangles)
                mesh.Triangle(new Vector2((float)triangle.A.X, (float)triangle.A.Y), new Vector2((float)triangle.B.X, (float)triangle.B.Y),
                    new Vector2((float)triangle.C.X, (float)triangle.C.Y), color);
        }

        const float MarkerEdge = 2f;
        static readonly Color MarkerDark = new Color(.08f, .08f, .08f, 1f);
        static void DrawShape(Shape shape, OverlayShapes mesh) {
            var marker = shape.Marker;
            if (marker.width == 0) return;
            if (shape.Strong) marker = new Rect(marker.x - 6, marker.y - 6, marker.width + 12, marker.height + 12);
            mesh.Quad(marker, shape.Strong ? Color.white : shape.Color);
            mesh.Quad(new Rect(marker.x + MarkerEdge, marker.y + MarkerEdge, marker.width - 2 * MarkerEdge, marker.height - 2 * MarkerEdge), shape.Strong ? shape.Color : MarkerDark);
            var symbol = shape.Strong ? MarkerDark : shape.Color;
            foreach (var bar in ObjectMarkingGeometry.MarkerSymbol(shape.Group))
                mesh.Quad(new Rect(marker.center.x + (float)bar.X, marker.center.y + (float)bar.Y, (float)bar.Width, (float)bar.Height), symbol);
        }
    }
}
