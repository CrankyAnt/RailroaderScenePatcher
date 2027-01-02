// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
using UnityEngine;
using UnityEngine.Rendering;
using static RailroaderScenePatcher.Session.SceneHierarchy;
using MarkingPoint = RailroaderScenePatcher.Core.Scene.ScreenPoint;

namespace RailroaderScenePatcher.World;

internal sealed class PickedComplex(object key, SelectionCandidate choice, SceneObservation? partInstead)
{
    internal object Key { get; } = key;
    internal SelectionCandidate Choice { get; } = choice;
    internal SceneObservation? PartInstead { get; } = partInstead;
}

internal sealed class WorldSelectionOverlay(
    Func<ShownInWorld> shownInWorld,
    Func<SceneObservation, ObjectMarkingGroupPiece?> groupMarkingPiece,
    UnfoldedComplex unfolded
)
{
    const float MarkerSize = (float)ObjectMarkingGeometry.MarkerSize;
    const float TrackMinimumRadius = 10f;

    abstract class Shape
    {
        private protected Shape(Rect marker, IReadOnlyList<MarkingPoint>? outline)
        {
            Marker = marker;
            Outline = outline;
        }

        internal Rect Marker { get; }
        internal IReadOnlyList<MarkingPoint>? Outline { get; }

        internal bool InFrame(Vector2 pointer) =>
            Outline != null && ObjectMarkingGeometry.Contains(Outline, pointer.x, pointer.y);

        internal virtual bool Covers(Vector2 pointer) => InFrame(pointer);

        internal bool Contains(Vector2 pointer) => Marker.Contains(pointer) || Covers(pointer);

        internal abstract Shape MovedTo(Vector2 center);
    }

    sealed class ObjectShape(
        Rect marker,
        IReadOnlyList<MarkingPoint>? outline,
        HelperIcon? icon,
        ProjectedWorldRibbon? track
    ) : Shape(marker, outline)
    {
        internal HelperIcon? Icon { get; } = icon;
        internal ProjectedWorldRibbon? Track { get; } = track;

        internal override bool Covers(Vector2 pointer) =>
            InFrame(pointer) || (Track != null && Track.Contains(new MarkingPoint(pointer.x, pointer.y)));

        internal override Shape MovedTo(Vector2 center) => new ObjectShape(MarkerAt(center), Outline, Icon, Track);
    }

    sealed class GroupShape(Rect marker, IReadOnlyList<MarkingPoint>? outline) : Shape(marker, outline)
    {
        internal override Shape MovedTo(Vector2 center) => new GroupShape(MarkerAt(center), Outline);
    }

    readonly struct ScreenFrame(Rect bounds, IReadOnlyList<MarkingPoint> outline)
    {
        internal Rect Bounds { get; } = bounds;
        internal IReadOnlyList<MarkingPoint> Outline { get; } = outline;
    }

    enum Emphasis
    {
        Plain,
        Detailed,
        Strong,
    }

    sealed class MarkLabel(string text)
    {
        internal string Text { get; } = text;
    }

    abstract class Mark
    {
        private protected Mark(Shape shape, Color color, Emphasis emphasis, MarkLabel? label)
        {
            Shape = shape;
            Color = color;
            Emphasis = emphasis;
            Label = label;
        }

        internal Shape Shape { get; }
        internal Color Color { get; }
        internal Emphasis Emphasis { get; }
        internal bool Detailed => Emphasis != Emphasis.Plain;
        internal MarkLabel? Label { get; }
    }

    sealed class CandidateMark(
        SpatialCandidate candidate,
        Shape shape,
        Color color,
        Emphasis emphasis,
        MarkLabel? label,
        bool labelClearsTrack = false
    ) : Mark(shape, color, emphasis, label)
    {
        internal SpatialCandidate Candidate { get; } = candidate;
        internal bool LabelClearsTrack { get; } = labelClearsTrack;
    }

    sealed class GroupMark(GroupShape shape, Color color, Emphasis emphasis, MarkLabel? label)
        : Mark(shape, color, emphasis, label);

    sealed class ChoiceRow(SpatialCandidate candidate, Shape? shape, Color color, string text)
    {
        internal SpatialCandidate Candidate { get; } = candidate;
        internal Shape? Shape { get; } = shape;
        internal Color Color { get; } = color;
        internal string Text { get; } = text;
        internal Rect Bounds { get; set; }
    }

    sealed class PlacedLabel(Mark mark, Rect bounds, string text)
    {
        internal Mark Mark { get; } = mark;
        internal Rect Bounds { get; } = bounds;
        internal string Text { get; } = text;
    }

    sealed class FrameMarks(IReadOnlyList<SpatialCandidate> highlighted)
    {
        internal readonly List<Mark> Drawn = new List<Mark>();
        internal readonly List<ChoiceRow> Rows = new List<ChoiceRow>();

        internal bool Shows(SelectionCandidate choice) =>
            highlighted.Any(candidate => candidate.Choice.Identity.Equals(choice.Identity))
            || Rows.Any(row => row.Candidate.Choice.Matches(choice))
            || Drawn.Any(mark =>
                mark is CandidateMark { Label: not null } labelled && labelled.Candidate.Choice.Matches(choice)
            );
    }

    readonly List<PlacedLabel> labels = new List<PlacedLabel>();
    IReadOnlyList<Rect> covered = Array.Empty<Rect>();
    float trackRadius;
    readonly Dictionary<Renderer, ObjectMarkingBoxKind> kinds = new Dictionary<Renderer, ObjectMarkingBoxKind>();

    readonly Dictionary<long, double?> grounds = new Dictionary<long, double?>();
    Vector3 groundOrigin;
    int terrainLayer = -2,
        trackLayer = -2;
    const double WarmBudgetMs = 4;
    static readonly System.Diagnostics.Stopwatch readClock = System.Diagnostics.Stopwatch.StartNew();
    readonly ReadBudget budget = new ReadBudget(WarmBudgetMs, () => readClock.Elapsed.TotalMilliseconds);
    double passStart;
    bool BudgetExhausted => budget.Exhausted || (readClock.Elapsed.TotalMilliseconds - passStart > WarmBudgetMs);
    IReadOnlyList<SceneObservation>? inventoryKnown;
    HashSet<object>? inventoryHandles;
    int inventoryCounted = -1;

    bool IsInventory(GameObject go)
    {
        var now = shownInWorld().Entries;
        if (now == null)
            return false;
        if (!ReferenceEquals(now, inventoryKnown) || inventoryHandles == null || inventoryCounted != now.Count)
        {
            inventoryKnown = now;
            inventoryCounted = now.Count;
            inventoryHandles = new HashSet<object>(now.Select(e => e.Handle));
        }
        return inventoryHandles.Contains(go);
    }

    readonly Dictionary<GameObject, GameObject[]> controlled = new Dictionary<GameObject, GameObject[]>();

    sealed class Listed(Renderer[] renderers, bool[] outlines, bool moves, int until)
    {
        internal readonly Renderer[] Renderers = renderers;
        internal readonly bool[] Outlines = outlines;
        internal readonly bool Moves = moves;
        internal readonly int Until = until;
    }

    readonly Dictionary<GameObject, Listed> listed = new Dictionary<GameObject, Listed>();

    static int CacheUntil(GameObject go) => Time.frameCount + 600 + (go.GetInstanceID() & 255);

    static List<MarkingLink> AncestorChain(Transform t)
    {
        var chain = new List<MarkingLink>();
        for (; t != null; t = t.parent)
            chain.Add(Link(t.gameObject));
        return chain;
    }

    static WorldPoint[] TransformBoxCorners(Matrix4x4 matrix, Vector3 centre, Vector3 half)
    {
        var corners = new WorldPoint[8];
        for (var i = 0; i < 8; i++)
            corners[i] = Point(
                matrix.MultiplyPoint3x4(
                    centre
                        + Vector3.Scale(
                            half,
                            new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)
                        )
                )
            );
        return corners;
    }

    static Bounds BoundsOf(WorldPoint[] corners)
    {
        var bounds = new Bounds(Vector(corners[0]), Vector3.zero);
        foreach (var corner in corners)
            bounds.Encapsulate(Vector(corner));
        return bounds;
    }

    static ScreenRect ToScreenRect(Rect r) => ScreenRect.FromEdges(r.xMin, r.yMin, r.xMax, r.yMax);

    static Rect ToUnityRect(ScreenRect r) => Rect.MinMaxRect((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);

    Renderer[] Renderers(GameObject go, out bool[] outlines, out bool moves)
    {
        if (listed.TryGetValue(go, out var kept) && Time.frameCount < kept.Until)
        {
            outlines = kept.Outlines;
            moves = kept.Moves;
            return kept.Renderers;
        }
        var built = budget.Read(() =>
        {
            var list = ListRenderers(go);
            var flags = new bool[list.Length];
            var anim = false;
            for (var i = 0; i < list.Length; i++)
            {
                flags[i] = OutlinesObject(list[i]);
                if (!anim && list[i] != null && NativeSceneObjects.MovesWhileRunning(list[i].transform))
                    anim = true;
            }
            return new Listed(list, flags, anim, CacheUntil(go));
        });
        listed[go] = built;
        outlines = built.Outlines;
        moves = built.Moves;
        return built.Renderers;
    }

    static bool HeldByCuller(Renderer renderer)
    {
        for (var t = renderer.transform; t != null; t = t.parent)
            foreach (var behaviour in t.GetComponents<MonoBehaviour>())
            {
                if (behaviour == null)
                    continue;
                var held =
                    behaviour is RendererCuller rc ? CullingAccess.Renderers(rc)
                    : behaviour is CurveMeshBuilderBase cb ? CrossingAccess.Renderers(cb)
                    : null;
                if (held != null && Array.IndexOf(held, renderer) >= 0)
                    return true;
            }
        return false;
    }

    static readonly Dictionary<GameObject, bool> throughCuller = new Dictionary<GameObject, bool>();
    static int throughCullerFrame = -1;

    static MarkingLink Link(GameObject go)
    {
        if (go.activeSelf)
            return new MarkingLink(true, false);
        if (throughCullerFrame != Time.frameCount)
        {
            throughCuller.Clear();
            throughCullerFrame = Time.frameCount;
        }
        if (!throughCuller.TryGetValue(go, out var off))
            throughCuller[go] = off = GroupWorld.OffThroughCuller(go);
        return new MarkingLink(false, off);
    }

    static bool OutlinesObject(Renderer renderer)
    {
        if (renderer == null)
            return false;
        try
        {
            return ObjectMarkingGeometry.Outlines(
                renderer.enabled,
                !renderer.enabled && HeldByCuller(renderer),
                AncestorChain(renderer.transform)
            );
        }
        catch
        {
            return renderer.enabled && renderer.gameObject.activeInHierarchy;
        }
    }

    readonly Dictionary<GameObject, KeyValuePair<int, BulkScenery[]>> piles =
        new Dictionary<GameObject, KeyValuePair<int, BulkScenery[]>>();

    IEnumerable<BulkScenery> Piles(GameObject go)
    {
        if (!piles.TryGetValue(go, out var kept) || Time.frameCount >= kept.Key)
            piles[go] = kept = new KeyValuePair<int, BulkScenery[]>(
                CacheUntil(go),
                go.GetComponentsInChildren<Pile>(true)
                    .Cast<BulkScenery>()
                    .Concat(go.GetComponentsInChildren<LogPond>(true))
                    .ToArray()
            );
        return kept.Value.Where(pile =>
        {
            if (pile == null)
                return false;
            try
            {
                return ObjectMarkingGeometry.Outlines(
                    pile.enabled || HiddenMembers.Holds(pile),
                    false,
                    AncestorChain(pile.transform)
                );
            }
            catch
            {
                return pile.gameObject.activeInHierarchy;
            }
        });
    }

    internal static WorldPoint[]? PileBox(Component component)
    {
        if (component is LogPond pond)
            return PondBox(pond);
        if (!(component is Pile pile))
            return null;
        try
        {
            var profile = CullingAccess.BulkProfile(pile);
            if (profile == null || !CullingAccess.HasPileDimensions)
                return null;
            var d = CullingAccess.PileDimensions(pile);
            return TransformBoxCorners(
                pile.transform.localToWorldMatrix,
                new Vector3(0, d.MaxHeight / 2 + profile.EffectiveRadius, 0),
                new Vector3(d.Width / 2, d.MaxHeight / 2, profile.EffectiveLength / 2)
            );
        }
        catch
        {
            return null;
        }
    }

    static WorldPoint[]? PondBox(LogPond pond)
    {
        try
        {
            var profile = CullingAccess.BulkProfile(pond);
            if (profile == null || !CullingAccess.HasLogPondDimensions)
                return null;
            var d = CullingAccess.LogPondDimensions(pond);
            var box = SceneObjectRules.LogPondBox(d.Width, d.Length, profile.EffectiveRadius);
            return TransformBoxCorners(
                pond.transform.localToWorldMatrix,
                new Vector3((float)box.Item1[0], (float)box.Item1[1], (float)box.Item1[2]),
                new Vector3((float)box.Item2[0], (float)box.Item2[1], (float)box.Item2[2])
            );
        }
        catch
        {
            return null;
        }
    }

    const string TerrainColliderType = "UnityEngine.TerrainCollider";

    sealed class Framed(Collider[] all, IReadOnlyList<int> framing, bool light, int until)
    {
        internal readonly Collider[] All = all;
        internal readonly IReadOnlyList<int> Framing = framing;
        internal readonly bool Light = light;
        internal readonly int Until = until;
    }

    readonly Dictionary<GameObject, Framed> colliders = new Dictionary<GameObject, Framed>();

    IReadOnlyList<ObjectMarkingBox> Colliders(GameObject go, Matrix4x4 shift)
    {
        if (
            !colliders.TryGetValue(go, out var kept)
            || Time.frameCount >= kept.Until && !(passBudgeted && BudgetExhausted)
        )
        {
            var all = go.GetComponentsInChildren<Collider>(true);
            var facts = all.Select(collider =>
                {
                    if (collider == null)
                        return new HelperCollider(false, false, false, null);
                    try
                    {
                        return new HelperCollider(
                            collider.enabled,
                            collider.isTrigger,
                            collider.GetType().FullName == TerrainColliderType,
                            AncestorChain(collider.transform)
                        );
                    }
                    catch
                    {
                        return new HelperCollider(false, false, false, null);
                    }
                })
                .ToArray();
            colliders[go] = kept = new Framed(
                all,
                HelperMarkers.Framing(facts),
                go.GetComponentInChildren<Light>(true) != null,
                CacheUntil(go)
            );
        }
        return HelperMarkers.ColliderBoxes(kept.Framing, i =>
            kept.All[i] == null
                ? null
                : GroupWorld.Corners(kept.All[i]).Select(corner => Point(shift.MultiplyPoint3x4(corner))).ToArray()
        );
    }

    static Matrix4x4 ShiftBetween(Transform from, Transform to) =>
        from == to
            ? Matrix4x4.identity
            : Matrix4x4.TRS(to.position, to.rotation, Vector3.one)
                * Matrix4x4.TRS(from.position, from.rotation, Vector3.one).inverse;

    HelperIcon IconOf(FamilyId family, GameObject go)
    {
        var kept = colliders[go];
        return HelperIcons.For(family, kept.Light, kept.Framing.Count != 0);
    }

    static Vector3 Live(SpatialCandidate candidate, Vector3 origin) =>
        !candidate.MarksPosition
        && candidate.Observation != null
        && candidate.Choice.Handle is GameObject go
        && go != null
            ? go.transform.position
            : SceneCoordinates.ToScene(candidate.Position, origin);

    object? familiesFrom;
    readonly Dictionary<GameObject, List<FamilyId>> families = new Dictionary<GameObject, List<FamilyId>>();

    List<FamilyId>? FamiliesOf(GameObject go)
    {
        var snapshot = shownInWorld().Entries;
        if (!ReferenceEquals(snapshot, familiesFrom))
        {
            familiesFrom = snapshot;
            families.Clear();
            if (snapshot != null)
                foreach (var o in snapshot)
                    if (o?.Handle is GameObject owner && owner != null)
                    {
                        if (!families.TryGetValue(owner, out var list))
                            families[owner] = list = new List<FamilyId>();
                        list.Add(o.FamilyId);
                    }
        }
        return go != null && families.TryGetValue(go, out var found) ? found : null;
    }

    IEnumerable<FamilyId> FamiliesBetween(Renderer renderer, GameObject go)
    {
        for (var t = renderer.transform; t != null && t != go.transform; t = t.parent)
        {
            var on = FamiliesOf(t.gameObject);
            if (on != null)
                foreach (var family in on)
                    yield return family;
        }
    }

    static bool Under(Renderer renderer, IReadOnlyList<GameObject> parts)
    {
        foreach (var part in parts)
            if (part != null && renderer.transform.IsChildOf(part.transform))
                return true;
        return false;
    }

    static Renderer[] PartsOnly(Renderer[] renderers, ref bool[] outlines, IReadOnlyList<GameObject> parts)
    {
        var kept = new List<Renderer>();
        var keptOutlines = new List<bool>();
        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null || !Under(renderer, parts))
                continue;
            kept.Add(renderer);
            keptOutlines.Add(i < outlines.Length && outlines[i]);
        }
        outlines = keptOutlines.ToArray();
        return kept.ToArray();
    }

    Renderer[] ListRenderers(GameObject go)
    {
        var own = go.GetComponentsInChildren<Renderer>(true);
        var whole = FamiliesOf(go)?.FirstOrDefault(ObjectMarkingGeometry.FramesWhole) ?? FamilyId.None;
        if (whole != FamilyId.None)
            own = own.Where(renderer =>
                    renderer != null && ObjectMarkingGeometry.BelongsInWholeFrame(whole, FamiliesBetween(renderer, go))
                )
                .ToArray();
        if (!controlled.TryGetValue(go, out var targets))
        {
            var found = new List<GameObject>();
            try
            {
                foreach (var scenery in go.GetComponents<TrackConstructionScenery>())
                {
                    if (scenery == null || scenery.entries == null)
                        continue;
                    foreach (var entry in scenery.entries)
                        if (entry.targets != null)
                            foreach (var target in entry.targets)
                                if (
                                    target != null
                                    && !target.transform.IsChildOf(go.transform)
                                    && !found.Contains(target)
                                )
                                    found.Add(target);
                }
            }
            catch { }
            controlled[go] = targets = found.ToArray();
        }
        if (targets.Length == 0)
            return own;
        var all = new List<Renderer>(own);
        foreach (var target in targets)
        {
            if (target == null)
                continue;
            var listed = false;
            for (var parent = target.transform; parent != null && !listed; parent = parent.parent)
                listed = IsInventory(parent.gameObject);
            if (!listed)
                all.AddRange(target.GetComponentsInChildren<Renderer>(true));
        }
        return all.ToArray();
    }

    double? GroundAt(double x, double z)
    {
        if (terrainLayer == -2)
        {
            terrainLayer = LayerMask.NameToLayer("Terrain");
            trackLayer = LayerMask.NameToLayer("Track");
            if (terrainLayer < 0)
                PatcherLog.Debug("Object frames won't clip against the ground because the Terrain layer is missing.");
            else if (trackLayer < 0)
                PatcherLog.Debug("Object frames clip against terrain only because the Track layer is missing.");
        }
        if (terrainLayer < 0)
            return null;
        long key = ((long)Math.Floor(x * 2) << 32) ^ ((long)Math.Floor(z * 2) & 0xFFFFFFFFL);
        if (grounds.TryGetValue(key, out var known))
            return known;
        if (passBudgeted && BudgetExhausted)
            return null;
        var height = budget.Read(() =>
        {
            try
            {
                var mask = (1 << terrainLayer) | (trackLayer >= 0 ? 1 << trackLayer : 0);
                double? terrain = null;
                List<double>? track = null;
                foreach (
                    var hit in Physics.RaycastAll(new Vector3((float)x, 5000f, (float)z), Vector3.down, 10000f, mask)
                )
                {
                    var kind = ObjectMarkingGeometry.HitKind(
                        hit.collider.gameObject.layer == terrainLayer,
                        OfInventory(hit.collider.transform)
                    );
                    if (kind == ObjectMarkingGeometry.SurfaceHit.Terrain)
                        terrain = terrain.HasValue ? Math.Max(terrain.Value, hit.point.y) : hit.point.y;
                    else if (kind == ObjectMarkingGeometry.SurfaceHit.Ballast)
                        (track ?? (track = new List<double>())).Add(hit.point.y);
                }
                return ObjectMarkingGeometry.Surface(terrain, track);
            }
            catch
            {
                return (double?)null;
            }
        });
        if (grounds.Count > 50000)
            grounds.Clear();
        grounds[key] = height;
        return height;
    }

    bool OfInventory(Transform t)
    {
        for (; t != null; t = t.parent)
            if (IsInventory(t.gameObject))
                return true;
        return false;
    }

    internal void ClearSurface()
    {
        grounds.Clear();
        listed.Clear();
        colliders.Clear();
        controlled.Clear();
        piles.Clear();
        groupedFrom = null;
        groupedCandidates = null;
        ForgetGeometry();
    }

    void ForgetGeometry()
    {
        geometry.Clear();
        lodsOf.Clear();
        groupMarkingPieces.Clear();
        groupMarkingsFrom = null;
        waitingGroupPieces.Clear();
        reuse.Forget();
        drawnView = null;
    }

    static void PruneNullKeys<TKey, TVal>(Dictionary<TKey, TVal> map)
        where TKey : UnityEngine.Object
    {
        foreach (var gone in map.Keys.Where(key => key == null).ToArray())
            map.Remove(gone);
    }

    int prunedAt;

    void Prune()
    {
        if (prunedAt == 0)
        {
            prunedAt = Time.frameCount;
            return;
        }
        if (Time.frameCount - prunedAt < 600)
            return;
        prunedAt = Time.frameCount;
        PruneNullKeys(listed);
        PruneNullKeys(colliders);
        PruneNullKeys(controlled);
        PruneNullKeys(piles);
        PruneNullKeys(kinds);
        PruneNullKeys(keptBoxes);
        PruneNullKeys(lodsOf);
        geometry.RemoveWhere(handle => !(handle is GameObject go) || go == null);
        rendererBoxes?.Prune();
    }

    readonly Dictionary<Renderer, WorldPoint[]> keptBoxes = new Dictionary<Renderer, WorldPoint[]>();
    RendererBoxes? rendererBoxes;
    RendererBoxes Boxes => rendererBoxes ??= new RendererBoxes(budget);

    internal static WorldPoint[] BoxCorners(Bounds b) => TransformBoxCorners(Matrix4x4.identity, b.center, b.extents);

    internal void Release()
    {
        frameChecks.Clear();
        writtenCameraLine = null;
        trackViews = null;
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

    internal void ClearInteraction()
    {
        inspectedMark = null;
        drawnView = null;
        passProjected = null;
        mappedFor = null;
        groupedCandidates = null;
        Array.Clear(passInputs, 0, passInputs.Length);
        reuse.Forget();
        labels.Clear();
        ResetChoiceList();
    }

    internal SelectionCandidate[] Pick(
        SpatialCandidate[] candidates,
        Camera camera,
        Vector3 origin,
        Vector2 pointer,
        IReadOnlyList<Rect> uiBounds,
        out bool listRow,
        out IReadOnlyList<PickedComplex> complexes,
        bool choiceListOpen = false
    )
    {
        listRow = false;
        complexes = Array.Empty<PickedComplex>();
        covered = uiBounds;
        if (covered.Any(r => r.Contains(pointer)))
            return Array.Empty<SelectionCandidate>();
        if (choiceListOpen && ChoiceBounds.Contains(pointer))
        {
            var row = ChoiceRowAt(pointer);
            listRow = row != null;
            return row == null ? Array.Empty<SelectionCandidate>() : new[] { row.Candidate.Choice };
        }
        var view =
            drawnView is { } drawn && Time.frameCount - drawnFrame <= 1 ? drawn : ViewAt(candidates, camera, origin);
        SelectionCandidate[] Current(IEnumerable<SpatialCandidate> hits) =>
            hits.Select(hit => candidates.FirstOrDefault(c => hit.Choice.Matches(c.Choice)))
                .OfType<SpatialCandidate>()
                .Select(c => c.Choice)
                .ToArray();
        if (LabelAt(pointer) is { } labelled && !OnShownMarker(view, camera, origin, pointer))
            return Current(new[] { labelled });
        var result = Resolve(view, camera, origin, pointer);
        var picked = new List<PickedComplex>();
        var hits = Current(
                result
                    .Objects.SelectMany(i =>
                        view.Groups.Sharing.TryGetValue(i, out var sharing) ? sharing.Prepend(i) : new[] { i }
                    )
                    .Select(i => view.Candidates[i])
            )
            .ToList();
        foreach (var group in result.Groups.Select(g => view.Groups.Shown[g]))
            if (group.Group.StandIn is { } standIn)
            {
                hits.Add(standIn.Choice);
                picked.Add(new PickedComplex(group.Group.Key, standIn.Choice, standIn.Observation));
            }
            else if (group.Choice is { } whole && hits.Find(whole.Matches) is { } choice)
                picked.Add(new PickedComplex(group.Group.Key, choice, null));
        complexes = picked;
        return hits.ToArray();
    }

    internal bool HoldsUnfolded(IReadOnlyList<SceneObservation> selected, IReadOnlyList<GameObject>? selectedParts) =>
        inventoryGroups.FirstOrDefault(group => unfolded.Is(group.Key)) is { } open
        && open.Members.Any(member =>
            selected.Any(entry => ReferenceEquals(member.Row.Handle, entry.Handle))
            || selectedParts?.Any(part => ReferenceEquals(part, member.Row.Handle)) == true
        );

    readonly List<Rect> complexMarkers = new List<Rect>();

    IReadOnlyList<Mark> drawnMarks = Array.Empty<Mark>();

    internal float MarkerDistance(Vector2 pointer)
    {
        var nearest = Single.PositiveInfinity;
        if (Time.frameCount - drawnFrame <= 1)
            foreach (var mark in drawnMarks)
            {
                var marker = mark.Shape.Marker;
                var beside = new Vector2(
                    Mathf.Max(marker.xMin - pointer.x, pointer.x - marker.xMax, 0),
                    Mathf.Max(marker.yMin - pointer.y, pointer.y - marker.yMax, 0)
                );
                nearest = Mathf.Min(nearest, beside.magnitude);
            }
        return nearest;
    }

    internal bool OnComplexMarker(Vector2 pointer) =>
        Time.frameCount - drawnFrame <= 1 && complexMarkers.Any(marker => marker.Contains(pointer));

    (object Key, Rect Marker)? selectedComplex;

    internal object? SelectedComplexAt(Vector2 pointer) =>
        Time.frameCount - drawnFrame <= 1 && selectedComplex is { } selected && selected.Marker.Contains(pointer)
            ? selected.Key
            : null;

    object? ComplexOf(SpatialCandidate candidate) =>
        inventoryGroups
            .FirstOrDefault(group =>
                group.Whole >= 0 && Same(group.Members[group.Whole].Candidate, candidate.Choice)
                || candidate.Parts?.Any(part => group.Members.Any(member => ReferenceEquals(member.Row.Handle, part)))
                    == true
            )
            ?.Key;

    readonly struct MarkedView(
        SpatialCandidate[] candidates,
        Shape?[] shapes,
        ObjectMarkingFrame?[] measured,
        GroupLayout groups
    )
    {
        internal readonly SpatialCandidate[] Candidates = candidates;
        internal readonly Shape?[] Shapes = shapes;
        internal readonly ObjectMarkingFrame?[] Measured = measured;
        internal readonly GroupLayout Groups = groups;
    }

    MarkedView? drawnView;
    int drawnFrame;

    MarkedView ViewAt(SpatialCandidate[] candidates, Camera camera, Vector3 origin)
    {
        budget.Begin();
        var pass = BeginPass(camera, origin, budgeted: false);
        var shapes = ProjectAll(candidates, pass, origin, out var measured);
        passProjected = shapes;
        var groups = Groups(candidates, measured, pass, origin, inspectedMark);
        return new MarkedView(candidates, shapes, measured, groups);
    }

    SpatialCandidate? LabelAt(Vector2 pointer) =>
        labels
            .Where(label => label.Bounds.Contains(pointer))
            .Select(label => label.Mark)
            .OfType<CandidateMark>()
            .FirstOrDefault()
            ?.Candidate;

    static bool OnShownMarker(MarkedView view, Camera camera, Vector3 origin, Vector2 pointer) =>
        Enumerable
            .Range(0, view.Shapes.Length)
            .Any(i =>
                view.Shapes[i] is { } shape
                && !view.Groups.Hidden[i]
                && Marked(shape, view.Candidates[i], camera, origin)
                && shape.Marker.Contains(pointer)
            ) || view.Groups.Shown.Any(group => group.Shape is { } shape && shape.Marker.Contains(pointer));

    Vector2 lastPick;
    readonly List<ChoiceRow> choiceRows = new List<ChoiceRow>();
    (OverlayCanvas On, OverlayChoiceList List)? choiceList;
    internal Rect ChoiceBounds => choiceRows.Count == 0 || choiceList is not { } shown ? default : shown.List.Bounds;

    internal void PlaceChoiceListAt(Vector2 pointer)
    {
        lastPick = pointer;
        choiceHeld = null;
        ResetChoiceList();
    }

    SelectionCandidate? choiceHeld;
    bool choiceHeldMarker;
    int choiceHeldPoint;
    Vector2 choiceOffset;

    static bool PointOf(SpatialCandidate candidate, int index, Camera camera, Vector3 origin, out Vector2 at)
    {
        var projected = ScreenPoint(camera, candidate.Points[index], origin);
        at = projected;
        return InFront(camera, projected);
    }

    void HoldChoiceList(ChoiceRow[] rows, Camera camera, Vector3 origin)
    {
        var best = Single.PositiveInfinity;
        foreach (var row in rows)
        {
            var candidate = row.Candidate;
            var marker = candidate.Observation != null ? row.Shape?.Marker : null;
            var marked = marker.HasValue;
            for (var i = marked ? candidate.Points.Length - 1 : 0; i < candidate.Points.Length; i++)
            {
                Vector2 at;
                if (marker is { } shown)
                    at = shown.center;
                else if (!PointOf(candidate, i, camera, origin, out at))
                    continue;
                var distance = (at - lastPick).sqrMagnitude;
                if (!(distance < best))
                    continue;
                best = distance;
                choiceHeld = candidate.Choice;
                choiceHeldMarker = marked;
                choiceHeldPoint = i;
                choiceOffset = lastPick - at;
            }
        }
    }

    bool ChoiceAnchor(ChoiceRow[] rows, Camera camera, Vector3 origin, out Vector2 anchor)
    {
        anchor = lastPick;
        if (choiceHeld == null)
            HoldChoiceList(rows, camera, origin);
        if (choiceHeld == null)
            return true;
        ChoiceRow? held = null;
        foreach (var row in rows)
            if (ReferenceEquals(row.Candidate.Choice, choiceHeld))
            {
                held = row;
                break;
            }
        if (held == null)
            return false;
        Vector2 now;
        if (choiceHeldMarker && held.Shape is { } heldShape)
            now = heldShape.Marker.center;
        else
        {
            var heldCandidate = held.Candidate;
            var points = heldCandidate.Points;
            if (
                !PointOf(heldCandidate, choiceHeldMarker ? points.Length / 2 : choiceHeldPoint, camera, origin, out now)
            )
                return false;
            if (now.x < 0 || now.x > Screen.width || now.y < 0 || now.y > Screen.height)
                return false;
        }
        anchor = now + choiceOffset;
        return true;
    }

    void HideChoiceList()
    {
        choiceRows.Clear();
        choiceList?.List.Hide();
    }

    void ResetChoiceList()
    {
        choiceRows.Clear();
        choiceList?.List.Reset();
    }

    ChoiceRow? ChoiceRowAt(Vector2 pointer) => choiceRows.FirstOrDefault(row => row.Bounds.Contains(pointer));

    internal bool OverChoiceChrome(Vector2 pointer) => ChoiceBounds.Contains(pointer) && ChoiceRowAt(pointer) == null;

    internal void PressChoiceChrome(Vector2 pointer) => choiceList?.List.Press(pointer);

    internal void ScrollChoiceList(float wheel) => choiceList?.List.Scroll(wheel);

    PickTarget[] pickTargets = Array.Empty<PickTarget>();

    WorldPickResult Resolve(MarkedView view, Camera camera, Vector3 origin, Vector2 pointer)
    {
        var (candidates, shapes, groups) = (view.Candidates, view.Shapes, view.Groups);
        PickTarget Target(Shape? shape, bool marked) =>
            shape == null
                ? new PickTarget(0, 0, false, false)
                : new PickTarget(shape.Marker.center.x, shape.Marker.center.y, marked, shape.Covers(pointer));
        if (pickTargets.Length != shapes.Length)
            pickTargets = new PickTarget[shapes.Length];
        for (var i = 0; i < shapes.Length; i++)
            pickTargets[i] =
                !groups.Hidden[i] && shapes[i] is { } shape
                    ? Target(shape, Marked(shape, candidates[i], camera, origin))
                    : Target(null, false);
        if (candidates.Length != 0 && candidates[0].Choice.Identity.Kind != SelectionKind.SceneObject)
            return WorldPick.ResolveTracks(pointer.x, pointer.y, pickTargets);
        return WorldPick.Resolve(
            pointer.x,
            pointer.y,
            pickTargets,
            groups
                .Shown.Select(group => new PickGroup(Target(group.Shape, true), group.Whole, group.Unfolded))
                .ToArray()
        );
    }

    sealed class ShownGroup(
        InventoryGroup group,
        int whole,
        SelectionCandidate? choice,
        bool unfolded,
        GroupShape? shape,
        string text
    )
    {
        internal readonly InventoryGroup Group = group;
        internal readonly int Whole = whole;
        internal readonly SelectionCandidate? Choice = choice;
        internal readonly bool Unfolded = unfolded;
        internal readonly GroupShape? Shape = shape;
        internal readonly string Text = text;
    }

    sealed class GroupLayout(int candidates)
    {
        internal ShownGroup[] Shown = Array.Empty<ShownGroup>();
        internal readonly bool[] Hidden = new bool[candidates];
        internal readonly Dictionary<int, IReadOnlyList<int>> Sharing = new Dictionary<int, IReadOnlyList<int>>();
        internal readonly Dictionary<int, Vector2> Beside = new Dictionary<int, Vector2>();
    }

    ShownInWorld? groupMarkingsFrom;
    readonly Dictionary<SceneObservation, GroupMarkingGeometry.KeptPiece> groupMarkingPieces =
        new Dictionary<SceneObservation, GroupMarkingGeometry.KeptPiece>();

    internal void ForgetGroupPiece(object handle)
    {
        foreach (var key in groupMarkingPieces.Keys.Where(key => ReferenceEquals(key.Handle, handle)).ToArray())
            groupMarkingPieces.Remove(key);
        reuse.Forget();
    }

    bool TryGroupPieceOf(
        SceneObservation? observation,
        bool budgeted,
        out ObjectMarkingGroupPiece? piece,
        out bool waits
    )
    {
        piece = null;
        waits = false;
        if (observation == null || !GroupMarkingGeometry.Supports(observation.Identity))
            return true;
        var live = GizmoController.GroupPieceFor(observation);
        var inWorld = shownInWorld();
        if (live != null && !inWorld.HidesAPartOf(observation))
        {
            piece = live;
            return true;
        }
        if (groupMarkingsFrom?.IsSameAs(inWorld) != true)
            groupMarkingPieces.Clear();
        groupMarkingsFrom = inWorld;
        if (groupMarkingPieces.TryGetValue(observation, out var kept))
        {
            piece = kept.Piece;
            if (kept.Current)
                return true;
        }
        if (budgeted && BudgetExhausted)
        {
            passIncomplete = waits = true;
            return kept != null;
        }
        GroupMarkingGeometry.KeptPiece Read() =>
            new GroupMarkingGeometry.KeptPiece(observation.Handle as GameObject, () => groupMarkingPiece(observation));
        var read = budgeted ? budget.Read(Read) : Read();
        groupMarkingPieces[observation] = read;
        piece = read.Piece;
        return true;
    }

    readonly struct GroupMember(SpatialCandidate candidate, SceneObservation row, bool listed, bool hiddenInView)
    {
        internal bool HiddenInView { get; } = hiddenInView;
        internal SpatialCandidate Candidate { get; } = candidate;
        internal SceneObservation Row { get; } = row;
        internal bool Listed { get; } = listed;
    }

    sealed class InventoryGroup(
        object key,
        GameObject root,
        GroupMember[] members,
        int stands,
        int choiceRoot,
        ComplexKind kind,
        SceneObservation? placementTarget
    )
    {
        internal readonly object Key = key;
        internal readonly GameObject Root = root;
        internal readonly GroupMember[] Members = members;
        internal readonly int Stands = stands;
        internal readonly int ChoiceRoot = choiceRoot;
        internal readonly ComplexKind Kind = kind;
        internal readonly SceneObservation? PlacementTarget = placementTarget;
        internal readonly int Whole = choiceRoot >= 0 ? choiceRoot : stands;
        internal bool WholeIsHidden => Whole >= 0 && Members[Whole].HiddenInView;

        bool[]? listed;
        internal bool[] Listed =>
            listed ??= Members.Select(member => member.Listed && (!member.HiddenInView || WholeIsHidden)).ToArray();

        internal readonly SpatialCandidate? StandIn =
            choiceRoot < 0 && stands < 0
                ? StandInFor(root, members.OrderBy(member => member.HiddenInView).First().Candidate)
                : null;

        static SpatialCandidate StandInFor(GameObject root, SpatialCandidate part) =>
            new SpatialCandidate(
                new SelectionCandidate(
                    part.Choice.Handle,
                    part.Choice.Identity,
                    root.name + " (" + InventoryPresentationState.GroupFamily + ")",
                    part.Choice.Evidence,
                    standsForGroup: true
                ),
                part.Points,
                "",
                part.Observation
            );
    }

    ShownInWorld? groupedFrom;
    SpatialCandidate[]? groupedCandidates;
    InventoryGroup[] inventoryGroups = Array.Empty<InventoryGroup>();
    ObjectMarkingGroupPiece?[] groupPieces = Array.Empty<ObjectMarkingGroupPiece?>();
    SpatialCandidate[]? mappedFor;
    int[][] mapped = Array.Empty<int[]>();

    InventoryGroup[] GroupsOf(SpatialCandidate[] candidates)
    {
        var inWorld = shownInWorld();
        var listed = inWorld.Entries is { Count: > 0 } known ? known : null;
        var isGrouped =
            listed == null ? ReferenceEquals(candidates, groupedCandidates) : groupedFrom?.IsSameAs(inWorld) == true;
        if (groupedFrom?.HidesSameAs(inWorld) == false)
            geometry.Clear();
        groupedFrom = inWorld;
        groupedCandidates = listed == null ? candidates : null;
        if (isGrouped)
            return inventoryGroups;
        mappedFor = null;
        inventoryGroups = Array.Empty<InventoryGroup>();
        groupPieces = Array.Empty<ObjectMarkingGroupPiece?>();
        crossingFrames = Array.Empty<CrossingFrame?>();
        crossingOf.Clear();
        try
        {
            var byObservation = new Dictionary<SceneObservation, SpatialCandidate>(candidates.Length);
            for (var i = 0; i < candidates.Length; i++)
            {
                var obs = candidates[i].Observation;
                if (obs != null && !IsOtherPlace(candidates[i]) && !byObservation.ContainsKey(obs))
                    byObservation[obs] = candidates[i];
            }
            SpatialCandidate CandidateFor(SceneObservation row) =>
                byObservation.TryGetValue(row, out var existing) ? existing : SpatialSelectionScene.Observe(row);
            var observations = listed ?? candidates.Select(c => c.Observation).OfType<SceneObservation>().ToArray();
            var found = new List<InventoryGroup>();
            foreach (var group in NativeSceneObjects.ComplexesOf(observations))
            {
                var read = NativeSceneObjects.ReadGroup(group.Anchor, () =>
                {
                    var placed = new List<(
                        SpatialCandidate Object,
                        SceneObservation Row,
                        bool Listed,
                        bool Stands,
                        bool ChoiceRoot
                    )>(group.Members.Count + 1);
                    for (var m = 0; m < group.Members.Count; m++)
                    {
                        var member = group.Members[m];
                        var obj = CandidateFor(member.Row);
                        if (obj.Points.Length != 0)
                            placed.Add((obj, member.Row, true, member.Stands, member.ChoiceRoot));
                    }
                    if (placed.Count == 0)
                    {
                        NativeSceneObjects.SkipGroup(group.Anchor, "none of its objects has a usable position");
                        return null;
                    }
                    var choiceRoot = -1;
                    var stands = -1;
                    for (var p = 0; p < placed.Count; p++)
                    {
                        if (choiceRoot < 0 && placed[p].ChoiceRoot)
                            choiceRoot = p;
                        if (stands < 0 && placed[p].Stands)
                            stands = p;
                    }
                    if (choiceRoot < 0 && group.WholeCrossing != null)
                    {
                        choiceRoot = placed.Count;
                        placed.Add((CandidateFor(group.WholeCrossing), group.WholeCrossing, false, false, false));
                    }
                    var placementTarget = choiceRoot < 0 ? null : placed[choiceRoot].Row;
                    var members = placed
                        .Select(member => new GroupMember(
                            member.Object,
                            member.Row,
                            member.Listed,
                            inWorld.Hides(member.Row)
                        ))
                        .ToArray();
                    return new InventoryGroup(
                        group.Key,
                        group.Anchor,
                        members,
                        stands,
                        choiceRoot,
                        group.Kind,
                        placementTarget
                    );
                });
                if (read != null)
                    found.Add(read);
            }
            inventoryGroups = found.ToArray();
            crossingFrames = new CrossingFrame?[inventoryGroups.Length];
            var shared = new HashSet<GameObject>();
            for (var g = 0; g < inventoryGroups.Length; g++)
            {
                if (
                    inventoryGroups[g].Kind != ComplexKind.GradeCrossingSetup
                    || !(inventoryGroups[g].PlacementTarget?.Handle is GameObject whole)
                    || whole == null
                )
                    continue;
                if (crossingOf.ContainsKey(whole))
                    shared.Add(whole);
                else
                    crossingOf[whole] = g;
            }
            foreach (var whole in shared)
                crossingOf.Remove(whole);
        }
        catch (Exception e)
        {
            PatcherLog.Warning(
                "The patcher couldn't read the groups used to select scene objects.",
                ReportTo.PatcherAuthor,
                e
            );
        }
        return inventoryGroups;
    }

    sealed class CrossingFrame(int parts)
    {
        internal ObjectMarkingGroupPiece? Piece;
        internal readonly IReadOnlyList<ObjectMarkingBox>?[] Boxes = new IReadOnlyList<ObjectMarkingBox>?[parts];
        internal readonly Vector3[] Anchors = new Vector3[parts];
        internal bool HasPad;
        internal Vector3 Along;
    }

    CrossingFrame?[] crossingFrames = Array.Empty<CrossingFrame?>();
    readonly Dictionary<GameObject, int> crossingOf = new Dictionary<GameObject, int>();

    IReadOnlyList<ObjectMarkingBox>? PartBoxes(SpatialCandidate candidate, Vector3 origin, bool measure, bool budgeted)
    {
        if (
            candidate.Observation is not { } observation
            || candidate.Points.Length == 0
            || !(candidate.Choice.Handle is GameObject go)
            || go == null
        )
            return null;
        var near = (passAt - SceneCoordinates.ToScene(candidate.Position, origin)).sqrMagnitude <= 500f * 500f;
        var boxes = GeometryOf(candidate, observation, go, origin, measure || near, budgeted, out _)?.Piece.Boxes;
        return boxes == null || boxes.Count == 0 ? null : boxes;
    }

    ObjectMarkingGroupPiece? CrossingPieceOf(int g, Vector3 origin, bool measure, bool budgeted)
    {
        var group = inventoryGroups[g];
        var members = group.Members;
        var frame = crossingFrames[g] ??= new CrossingFrame(members.Length);
        var piece = frame.Piece;
        var same = piece != null;
        var hasPad = false;
        var along = Vector3.zero;
        for (var k = 0; k < members.Length; k++)
        {
            if (!group.Listed[k] || k == group.ChoiceRoot)
                continue;
            var member = members[k].Candidate;
            var boxes = PartBoxes(member, origin, measure, budgeted);
            var anchor = boxes == null ? Live(member, origin) : Vector3.zero;
            if (!ReferenceEquals(boxes, frame.Boxes[k]) || !anchor.Equals(frame.Anchors[k]))
            {
                same = false;
                frame.Boxes[k] = boxes;
                frame.Anchors[k] = anchor;
            }
            if (
                !hasPad
                && members[k].Row.FamilyId == FamilyId.CrossingPad
                && member.Choice.Handle is GameObject pad
                && pad != null
            )
            {
                hasPad = true;
                along = pad.transform.forward;
            }
        }
        if (piece == null || !same || hasPad != frame.HasPad || !along.Equals(frame.Along))
        {
            frame.HasPad = hasPad;
            frame.Along = along;
            var parts = new List<IReadOnlyList<WorldPoint>>();
            for (var k = 0; k < members.Length; k++)
            {
                if (!group.Listed[k] || k == group.ChoiceRoot)
                    continue;
                if (frame.Boxes[k] is not { } boxes)
                    parts.Add(new[] { Point(frame.Anchors[k]) });
                else
                    foreach (var box in boxes)
                        parts.Add(ObjectMarkingGeometry.CornersOf(box));
            }
            frame.Piece = piece = ObjectMarkingGeometry.CrossingPiece(parts, hasPad ? Point(along) : (WorldPoint?)null);
        }
        return piece.Box == null || piece.Spread ? null : piece;
    }

    int[][] Mapped(SpatialCandidate[] candidates, InventoryGroup[] groups)
    {
        if (ReferenceEquals(candidates, mappedFor))
            return mapped;
        var byHandle = new Dictionary<object, List<int>>();
        for (var i = 0; i < candidates.Length; i++)
        {
            if (candidates[i].Observation == null)
                continue;
            if (!byHandle.TryGetValue(candidates[i].Choice.Handle, out var list))
                byHandle[candidates[i].Choice.Handle] = list = new List<int>();
            list.Add(i);
        }
        mapped = groups
            .Select(group =>
                group
                    .Members.Select(member =>
                    {
                        if (byHandle.TryGetValue(member.Candidate.Choice.Handle, out var list))
                            foreach (var i in list)
                                if (Same(candidates[i], member.Candidate.Choice))
                                    return i;
                        return -1;
                    })
                    .ToArray()
            )
            .ToArray();
        mappedFor = candidates;
        return mapped;
    }

    static bool IsOtherPlace(SpatialCandidate candidate) => candidate.Choice.Identity.OtherPlace != null;

    static bool OfferedOnlyByGroup(SpatialCandidate candidate) =>
        !IsOtherPlace(candidate) && NativeSceneObjects.OfferedOnlyByGroup(candidate.Observation);

    static bool IsMeasuredWithPads(SpatialCandidate candidate) =>
        IsOtherPlace(candidate) && ModObjects.HasCrossingPads(candidate.Observation?.Identity.Structure);

    static bool Same(SpatialCandidate candidate, SelectionCandidate? other) =>
        other != null
        && ReferenceEquals(candidate.Choice.Handle, other.Handle)
        && candidate.Choice.Identity.Equals(other.Identity);

    GroupLayout Groups(
        SpatialCandidate[] candidates,
        ObjectMarkingFrame?[] measured,
        ScreenPass pass,
        Vector3 origin,
        SpatialCandidate? inspected
    )
    {
        var camera = pass.Camera;
        var layout = new GroupLayout(candidates.Length);
        for (var i = 0; i < candidates.Length; i++)
            if (OfferedOnlyByGroup(candidates[i]))
                layout.Hidden[i] = true;
        var groups = GroupsOf(candidates);
        if (groups.Length == 0)
            return layout;
        var map = Mapped(candidates, groups);
        var shown = new List<ShownGroup>();
        var cameraPosition = camera.transform.position;
        var eye = Point(cameraPosition);
        bool Inspected(SpatialCandidate member) => inspected != null && Same(member, inspected.Choice);
        for (var g = 0; g < groups.Length; g++)
        {
            var groupMembers = groups[g].Members;
            var indices = map[g];
            var listed = groups[g].Listed;
            var hasListed = false;
            var anyProjected = false;
            var anySpecial = false;
            for (var k = 0; k < indices.Length; k++)
            {
                var idx = indices[k];
                if (idx < 0)
                    continue;
                if (listed[k])
                    hasListed = true;
                if (passProjected != null && idx < passProjected.Length && passProjected[idx] != null)
                    anyProjected = true;
                if (Inspected(candidates[idx]))
                    anySpecial = true;
            }
            if (!hasListed || groups[g].WholeIsHidden)
                continue;
            var whole = groups[g].Whole < 0 ? -1 : indices[groups[g].Whole];
            var open = unfolded.Is(groups[g].Key);
            foreach (var m in indices)
                if (m >= 0 && (!open || m == whole))
                    layout.Hidden[m] = true;
            var root = groups[g].Root;
            if (
                !anyProjected
                && !anySpecial
                && root != null
                && (root.transform.position - cameraPosition).sqrMagnitude > 750f * 750f
            )
            {
                var rootScreen = ScreenPoint(camera, root.transform.position, Vector3.zero);
                if (
                    !InFront(camera, rootScreen)
                    || rootScreen.x < -ScreenEdge
                    || rootScreen.x > Screen.width + ScreenEdge
                    || rootScreen.y < -ScreenEdge
                    || rootScreen.y > Screen.height + ScreenEdge
                )
                    continue;
            }
            var crossing =
                groups[g].Kind == ComplexKind.GradeCrossingSetup
                    ? CrossingPieceOf(g, origin, false, passBudgeted)
                    : null;
            ObjectMarkingGroupPiece? fixedPiece = null;
            if (crossing == null && groups[g].PlacementTarget is { } target && root != null)
            {
                var usable = TryGroupPieceOf(target, passBudgeted, out fixedPiece, out var waits);
                if (waits)
                    waitingGroupPieces.Add(target);
                if (!usable)
                    continue;
            }
            ObjectMarkingGroupPiece piece;
            if (crossing != null)
                piece = crossing;
            else if (fixedPiece != null && root != null)
            {
                piece = GroupMarkingGeometry.InScene(fixedPiece, root.transform, origin);
            }
            else
            {
                if (passBudgeted && BudgetExhausted && (groupPieces.Length != groups.Length || groupPieces[g] == null))
                {
                    passIncomplete = true;
                    deferredGroupPieces = true;
                    continue;
                }
                var frames = new ObjectMarkingFrame?[groupMembers.Length];
                for (var k = 0; k < groupMembers.Length; k++)
                {
                    if (indices[k] >= 0)
                        frames[k] = measured[indices[k]];
                    else if (listed[k])
                        Project(
                            groupMembers[k].Candidate,
                            pass,
                            origin,
                            ObjectMarkingGeometry.FrameDistance,
                            out frames[k]
                        );
                }
                var anchors = new WorldPoint[groupMembers.Length];
                for (var k = 0; k < groupMembers.Length; k++)
                    anchors[k] = Point(Live(groupMembers[k].Candidate, origin));
                var orientation = root != null ? Basis(root.transform) : (WorldBasis?)null;
                if (groupPieces.Length != groups.Length)
                    groupPieces = new ObjectMarkingGroupPiece?[groups.Length];
                var keptPiece = groupPieces[g];
                if (keptPiece == null || !keptPiece.Holds(anchors, frames, orientation, listed))
                    groupPieces[g] = keptPiece = ObjectMarkingGeometry.GroupPieceOf(
                        anchors,
                        frames,
                        orientation,
                        listed
                    );
                piece = keptPiece;
            }
            var marking = ObjectMarkingGeometry.GroupFrame(
                piece,
                eye,
                crossing != null ? null : (Func<double, double, double?>)GroundAt,
                pass.SceneToClip,
                pass.View
            );
            var shape = ProjectGroup(marking, camera);
            if (open)
                ThinParts(layout, candidates, measured, indices, marking, shape, inspected, origin);
            var top = groups[g].Stands < 0 ? null : groupMembers[groups[g].Stands].Candidate.Observation;
            var text = InventoryPresentationState.GroupMarkerText(
                top?.DisplayName ?? (root != null ? root.name : null),
                InventoryPresentationState.TrackSide(groups[g].Kind, top?.Category, top?.Bridge ?? BridgeKind.None),
                open
            );
            var choice = whole >= 0 ? candidates[whole].Choice : groups[g].StandIn?.Choice;
            shown.Add(new ShownGroup(groups[g], whole, choice, open, shape, text));
        }
        layout.Shown = shown.ToArray();
        return layout;
    }

    Shape?[] ProjectAll(
        SpatialCandidate[] candidates,
        ScreenPass pass,
        Vector3 origin,
        out ObjectMarkingFrame?[] measured,
        List<int>? moving = null,
        List<int>? waiting = null
    )
    {
        var camera = pass.Camera;
        var shapes = new Shape?[candidates.Length];
        measured = new ObjectMarkingFrame?[candidates.Length];
        GroupsOf(candidates);
        for (var i = 0; i < candidates.Length; i++)
        {
            if (OfferedOnlyByGroup(candidates[i]))
                continue;
            shapes[i] = Project(candidates[i], pass, origin, ObjectMarkingGeometry.FrameDistance, out measured[i]);
            if (lastMoves)
                moving?.Add(i);
            else if (lastWaits)
                waiting?.Add(i);
        }
        return shapes;
    }

    void ThinParts(
        GroupLayout layout,
        SpatialCandidate[] candidates,
        ObjectMarkingFrame?[] measured,
        int[] parts,
        GroupMarking marking,
        GroupShape? whole,
        SpatialCandidate? inspected,
        Vector3 origin
    )
    {
        if (passProjected is not { } shapes)
            return;
        static MarkingPoint Center(Shape shape) => new MarkingPoint(shape.Marker.center.x, shape.Marker.center.y);
        var markers = new List<PartMarker>();
        foreach (var m in parts)
        {
            if (m < 0 || layout.Hidden[m] || shapes[m] is not { } shape)
                continue;
            layout.Hidden[m] = true;
            markers.Add(
                new PartMarker(
                    m,
                    measured[m]?.Marker ?? Point(Live(candidates[m], origin)),
                    Center(shape),
                    Same(candidates[m], inspected?.Choice)
                )
            );
        }
        foreach (
            var shown in PartMarkers.Shown(
                markers,
                whole == null ? ((WorldPoint, MarkingPoint)?)null : (marking.Marker, Center(whole))
            )
        )
        {
            layout.Hidden[shown.Index] = false;
            if (shown.Sharing.Count != 0)
                layout.Sharing[shown.Index] = shown.Sharing;
            if (shown.MovedTo is not { } at)
                continue;
            layout.Beside[shown.Index] = new Vector2((float)at.X, (float)at.Y);
            KeepBeside(layout, shapes, shown.Index);
        }
    }

    static void KeepBeside(GroupLayout layout, Shape?[] shapes, int index)
    {
        if (layout.Beside.TryGetValue(index, out var center))
            shapes[index] = shapes[index]?.MovedTo(center);
    }

    readonly struct ScreenPass(Camera camera, Vector3 origin)
    {
        internal Camera Camera { get; } = camera;
        internal Func<WorldPoint, ClipPoint> SceneToClip { get; } = Projection(camera);
        internal ScreenRect View { get; } = ViewOf(camera);
        internal ClipView MapToClip { get; } = MapView(camera, origin);
        internal OutsideView Outside { get; } = new OutsideView(camera);
    }

    const float ScreenEdge = 64f;

    sealed class OutsideView(Camera camera)
    {
        const float Slack = 32f,
            Margin = ScreenEdge + Slack;
        readonly Matrix4x4 clip = camera.projectionMatrix * camera.worldToCameraMatrix;
        readonly Vector4 back = camera.worldToCameraMatrix.GetRow(2);
        readonly float near = camera.nearClipPlane;
        readonly float far = camera.farClipPlane;
        readonly Rect view = camera.pixelRect;
        readonly Vector2 screen = new Vector2(Screen.width + Margin, Screen.height + Margin);

        internal bool Surely(Vector3 point)
        {
            var depth = -(back.x * point.x + back.y * point.y + back.z * point.z + back.w);
            if (depth < near - 1f || depth > far + 1f)
                return true;
            if (depth <= near + 1f)
                return false;
            var at = clip.MultiplyPoint(point);
            var x = view.x + (at.x + 1) / 2 * view.width;
            var y = view.y + (at.y + 1) / 2 * view.height;
            return x < -Margin || x > screen.x || y < -Margin || y > screen.y;
        }
    }

    WorldPoint passEye;
    Vector3 passAt;
    bool passBudgeted = true;
    bool deferredGroupPieces;
    Shape?[]? passProjected;

    ScreenPass BeginPass(Camera camera, Vector3 origin, bool budgeted = true)
    {
        passAt = camera.transform.position;
        passEye = Point(passAt);
        passBudgeted = budgeted;
        passProjected = null;
        passStart = readClock.Elapsed.TotalMilliseconds;
        return new ScreenPass(camera, origin);
    }

    static Func<WorldPoint, ClipPoint> Projection(Camera camera)
    {
        var toClip = camera.projectionMatrix * camera.worldToCameraMatrix;
        return p =>
        {
            var clip = toClip * new Vector4((float)p.X, (float)p.Y, (float)p.Z, 1);
            return new ClipPoint(clip.x, clip.y, clip.z, clip.w);
        };
    }

    static ClipView MapView(Camera camera, Vector3 origin)
    {
        var toClip = camera.projectionMatrix * camera.worldToCameraMatrix;
        var rows = new double[16];
        for (var row = 0; row < 4; row++)
        {
            double x = toClip[row, 0],
                y = toClip[row, 1],
                z = toClip[row, 2];
            rows[4 * row] = x;
            rows[4 * row + 1] = y;
            rows[4 * row + 2] = z;
            rows[4 * row + 3] = x * origin.x + y * origin.y + z * origin.z + toClip[row, 3];
        }
        return new ClipView(rows, ViewOf(camera));
    }

    static ScreenRect ViewOf(Camera camera)
    {
        var view = camera.pixelRect;
        return ScreenRect.FromEdges(view.xMin, Screen.height - view.yMax, view.xMax, Screen.height - view.yMin);
    }

    internal static WorldBasis Basis(Transform transform) =>
        new WorldBasis(Point(transform.right), Point(transform.up), Point(transform.forward));

    static (Vector3 Anchor, ScreenFrame Frame) VisibleFrame(
        ScreenRect rawFrame,
        IReadOnlyList<MarkingPoint> outline,
        Camera camera,
        WorldPoint? marker,
        bool clipOutline = true
    )
    {
        var rect = ToUnityRect(ObjectMarkingGeometry.VisibleFrame(rawFrame));
        var frame = new ScreenFrame(rect, clipOutline ? ObjectMarkingGeometry.VisibleOutline(outline) : outline);
        return (MarkerOn(camera, marker, rect), frame);
    }

    static ScreenFrame MarkerFrame(Vector3 anchor)
    {
        var outline = ObjectMarkingGeometry.MarkerOutline(anchor.x, anchor.y);
        var half = (float)(ObjectMarkingGeometry.MarkerSize / 2 + ObjectMarkingGeometry.MarkerMargin);
        return new ScreenFrame(new Rect(anchor.x - half, anchor.y - half, 2 * half, 2 * half), outline);
    }

    static Rect MarkerAt(Vector3 anchor) =>
        new Rect(anchor.x - MarkerSize / 2, anchor.y - MarkerSize / 2, MarkerSize, MarkerSize);

    static bool OnScreen(Rect marker, ScreenFrame? frame, ProjectedWorldRibbon? track)
    {
        var screen = new Rect(0, 0, Screen.width, Screen.height);
        return screen.Overlaps(marker)
            || (frame is { } framed && screen.Overlaps(framed.Bounds))
            || (track != null && track.Ribbon.Count != 0);
    }

    static ObjectShape? ObjectAt(
        Vector3 anchor,
        ScreenFrame? frame = null,
        HelperIcon? icon = null,
        ProjectedWorldRibbon? track = null
    )
    {
        var marker = MarkerAt(anchor);
        return OnScreen(marker, frame, track) ? new ObjectShape(marker, frame?.Outline, icon, track) : null;
    }

    static GroupShape? ProjectGroup(GroupMarking marking, Camera camera, bool showDetails = false)
    {
        var anchor = ScreenPoint(camera, Vector(marking.Marker), Vector3.zero);
        ScreenFrame? frame = null;
        if (marking.Frame is { } groupFrame && marking.Outline is { } groupOutline)
        {
            var visible = VisibleFrame(groupFrame, groupOutline, camera, marking.Marker);
            anchor = visible.Anchor;
            frame = visible.Frame;
        }
        else if (!InFront(camera, anchor))
            return null;
        else if (showDetails || ObjectMarkingGeometry.FramesMarker(marking.Distance))
            frame = MarkerFrame(anchor);
        var marker = MarkerAt(anchor);
        return OnScreen(marker, frame, null) ? new GroupShape(marker, frame?.Outline) : null;
    }

    SpatialCandidate? inspectedMark;

    static bool Marked(Shape shape, SpatialCandidate candidate, Camera camera, Vector3 origin) =>
        shape is not ObjectShape { Track: not null }
        || (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude
            <= TrackMarkerDistance;

    internal enum WorldMark
    {
        Inspected,
        Marker,
        CandidateHover,
        CandidateSelected,
        Relation,
        RelationHover,
    }

    const double TrackMarkerDistance = 500;

    internal static Color Tone(WorldMark mark) =>
        mark switch
        {
            WorldMark.Inspected => new Color(1f, .8f, 0f),
            WorldMark.CandidateHover => new Color(.1f, .6f, 1f),
            WorldMark.CandidateSelected => new Color(.3f, .8f, 1f),
            WorldMark.Relation => new Color(.498f, .722f, .42f),
            WorldMark.RelationHover => new Color(.3f, .78f, .2f),
            _ => new Color(.8156863f, .7950737f, .746353f),
        };

    static int DrawRank(Mark mark) =>
        mark.Emphasis switch
        {
            Emphasis.Strong => 2,
            Emphasis.Detailed => 1,
            _ => 0,
        };

    internal static readonly Color Gold = Tone(WorldMark.Inspected);

    void Relation(
        FrameMarks marks,
        SpatialCandidate? relation,
        string label,
        ScreenPass pass,
        Vector3 origin,
        Vector2 pointer,
        bool quietLabel = false
    )
    {
        var camera = pass.Camera;
        if (relation == null || relation.Points.Length == 0 || marks.Shows(relation.Choice))
            return;
        var shape = Project(relation, pass, origin);
        if (shape == null)
            return;
        var hovered = shape.Contains(pointer);
        marks.Drawn.Add(
            new CandidateMark(
                relation,
                shape,
                Tone(hovered ? WorldMark.RelationHover : WorldMark.Relation),
                Emphasis.Detailed,
                !quietLabel || hovered ? new MarkLabel(label + relation.Choice.Label) : null
            )
        );
    }

    const int ReuseFrames = 30;
    const int IncompleteFrames = 4;
    readonly MarkingReuse reuse = new MarkingReuse(ReuseFrames, IncompleteFrames);
    readonly ObservationPace pace = new ObservationPace();
    readonly double[] viewKey = new double[33];
    ClipView? drawnMap;
    readonly object?[] passInputs = new object?[4];
    SpatialCandidate? keptSource;
    readonly List<int> moving = new List<int>(),
        waiting = new List<int>();
    readonly List<SceneObservation> waitingGroupPieces = new List<SceneObservation>();

    void FillViewKey(Camera camera, Vector3 origin, int inventoryCount)
    {
        var t = camera.transform;
        var p = t.position;
        var r = t.rotation;
        var m = camera.projectionMatrix;
        var view = camera.pixelRect;
        var k = 0;
        void Set(double value)
        {
            if (viewKey[k] != value)
            {
                viewKey[k] = value;
                drawnMap = null;
            }
            k++;
        }
        Set(p.x);
        Set(p.y);
        Set(p.z);
        Set(r.x);
        Set(r.y);
        Set(r.z);
        Set(r.w);
        for (var i = 0; i < 16; i++)
            Set(m[i]);
        Set(view.x);
        Set(view.y);
        Set(view.width);
        Set(view.height);
        Set(Screen.width);
        Set(Screen.height);
        Set(origin.x);
        Set(origin.y);
        Set(origin.z);
        Set(inventoryCount);
    }

    internal void Draw(
        SpatialCandidate[] candidates,
        PendingSelection? pending,
        SpatialCandidate? source,
        SpatialCandidate? followed,
        IReadOnlyList<SpatialCandidate>? bound,
        Camera camera,
        Vector3 origin,
        IReadOnlyList<Rect> uiBounds,
        OverlayCanvas canvas,
        SpatialCandidate? trackPoint = null,
        SpatialCandidate? entered = null,
        IReadOnlyList<SpatialCandidate>? ends = null,
        CoverageRoutes? routes = null,
        bool quietBound = false,
        IReadOnlyList<(SpatialCandidate? Mark, bool Linked)>? links = null,
        bool highlightCandidates = false,
        IReadOnlyList<SpatialCandidate>? selected = null
    )
    {
        covered = uiBounds;
        inspectedMark = source;
        budget.Begin();
        Prune();
        var pass = BeginPass(camera, origin);
        var inWorld = shownInWorld();
        FillViewKey(camera, origin, inWorld.Entries?.Count ?? -1);
        try
        {
            var marks = new FrameMarks(highlightCandidates ? candidates : Array.Empty<SpatialCandidate>());
            var mouse = Input.mousePosition;
            var pointer = new Vector2(mouse.x, Screen.height - mouse.y);
            var overUi = covered.Any(r => r.Contains(pointer));
            var listOpen = pending is { ListOpen: true } ? pending : null;
            bool several = listOpen != null;
            var overChoice = several && ChoiceBounds.Contains(pointer);
            var labelHit =
                overUi ? null
                : overChoice ? ChoiceRowAt(pointer)?.Candidate
                : LabelAt(pointer);
            labels.Clear();
            if (source == null || keptSource == null || !source.Choice.Matches(keptSource.Choice))
                keptSource = source;
            passInputs[0] = candidates;
            passInputs[1] = keptSource;
            passInputs[2] = inWorld;
            passInputs[3] = unfolded.Key;
            Shape?[] projected;
            ObjectMarkingFrame?[] measured;
            GroupLayout groups;
            if (drawnView is { } reused && reuse.Reuses(viewKey, passInputs, Time.frameCount))
            {
                (projected, measured, groups) = (reused.Shapes, reused.Measured, reused.Groups);
                foreach (var i in moving)
                {
                    if (projected[i] == null)
                        continue;
                    projected[i] = Project(
                        candidates[i],
                        pass,
                        origin,
                        ObjectMarkingGeometry.FrameDistance,
                        out measured[i]
                    );
                    KeepBeside(groups, projected, i);
                }
                var hadWaiting = waiting.Count != 0 || waitingGroupPieces.Count != 0 || deferredGroupPieces;
                if (waiting.Count != 0)
                {
                    for (var w = waiting.Count - 1; w >= 0; w--)
                    {
                        if (BudgetExhausted)
                            break;
                        var i = waiting[w];
                        projected[i] = Project(
                            candidates[i],
                            pass,
                            origin,
                            ObjectMarkingGeometry.FrameDistance,
                            out measured[i]
                        );
                        KeepBeside(groups, projected, i);
                        if (!lastWaits)
                            waiting.RemoveAt(w);
                    }
                }
                if (waitingGroupPieces.Count != 0)
                {
                    for (var w = waitingGroupPieces.Count - 1; w >= 0; w--)
                    {
                        if (BudgetExhausted)
                            break;
                        TryGroupPieceOf(waitingGroupPieces[w], true, out _, out var waits);
                        if (!waits)
                            waitingGroupPieces.RemoveAt(w);
                    }
                }
                if (hadWaiting && waiting.Count == 0 && waitingGroupPieces.Count == 0)
                {
                    deferredGroupPieces = false;
                    reuse.Forget();
                }
            }
            else
            {
                passIncomplete = false;
                deferredGroupPieces = false;
                moving.Clear();
                waiting.Clear();
                waitingGroupPieces.Clear();
                projected = ProjectAll(candidates, pass, origin, out measured, moving, waiting);
                passProjected = projected;
                groups = Groups(candidates, measured, pass, origin, source);
                reuse.Keep(viewKey, passInputs, Time.frameCount, !passIncomplete && !budget.Exhausted);
            }
            var view = new MarkedView(candidates, projected, measured, groups);
            drawnView = view;
            drawnFrame = Time.frameCount;
            if (labelHit != null && !overChoice && OnShownMarker(view, camera, origin, pointer))
                labelHit = null;
            complexMarkers.Clear();
            selectedComplex = null;
            foreach (var group in groups.Shown)
                if (group.Shape is { } shape)
                    complexMarkers.Add(shape.Marker);
            var overHandle =
                pending is { InspectOnly: true }
                && !overChoice
                && !overUi
                && !OnComplexMarker(pointer)
                && WorldInputHooks.PlacementHandleTakesPress();
            if (overHandle)
                labelHit = null;
            var pointed =
                pending == null || overUi || overChoice || overHandle || labelHit != null
                    ? null
                    : Resolve(view, camera, origin, pointer);
            var under = pointed?.HoveredObjects ?? Array.Empty<int>();
            var offers = listOpen?.Offers;
            var nothingOffered = pending == null || pending.Offers.Count == 0;
            for (var index = 0; index < candidates.Length; index++)
            {
                if (nothingOffered && projected[index] == null)
                    continue;
                var candidate = candidates[index];
                var shape = projected[index];
                bool offered = listOpen != null && listOpen.Offers.Contains(candidate.Choice);
                bool rowHovered =
                    offered
                    && (
                        overUi && ReferenceEquals(candidate.Choice, listOpen?.Highlight)
                        || overChoice && ReferenceEquals(candidate.Choice, labelHit?.Choice)
                    );
                if (groups.Hidden[index])
                {
                    if (!offered)
                        continue;
                    shape = rowHovered ? Project(candidate, pass, origin, Double.PositiveInfinity, out _) : null;
                }
                bool hovered = under.Contains(index) || rowHovered;
                var color = Tone(hovered || highlightCandidates ? WorldMark.CandidateHover : WorldMark.Marker);
                var emphasis =
                    rowHovered || hovered && highlightCandidates ? Emphasis.Strong
                    : hovered ? Emphasis.Detailed
                    : Emphasis.Plain;
                if (offered && listOpen != null)
                {
                    marks.Rows.Add(
                        new ChoiceRow(
                            candidate,
                            shape,
                            color,
                            ObjectLabel(candidate, listOpen.Number(candidate.Choice) + "  ", listOpen.Offers)
                        )
                    );
                    if (shape != null)
                        marks.Drawn.Add(new CandidateMark(candidate, shape, color, emphasis, null));
                }
                else if (shape != null && (emphasis != Emphasis.Plain || Marked(shape, candidate, camera, origin)))
                    marks.Drawn.Add(new CandidateMark(candidate, shape, color, emphasis, null));
            }
            for (var index = 0; index < groups.Shown.Length; index++)
            {
                var group = groups.Shown[index];
                if (group.Shape is not { } groupShape)
                    continue;
                bool hovered = pointed != null && pointed.Groups.Contains(index);
                var offer = offers?.FirstOrDefault(choice =>
                    choice.StandsForGroup == group.Choice?.StandsForGroup && choice.Matches(group.Choice)
                );
                bool open = offer != null;
                if (listOpen != null && offer != null && group.Group.StandIn is { } standIn)
                    marks.Rows.Add(
                        new ChoiceRow(
                            standIn,
                            groupShape,
                            Tone(WorldMark.Marker),
                            ObjectLabel(standIn, listOpen.Number(offer) + "  ", listOpen.Offers)
                        )
                    );
                marks.Drawn.Add(
                    new GroupMark(
                        groupShape,
                        Tone(
                            hovered ? WorldMark.CandidateHover
                            : open ? WorldMark.CandidateSelected
                            : WorldMark.Marker
                        ),
                        open || hovered ? Emphasis.Detailed : Emphasis.Plain,
                        hovered && !open ? new MarkLabel(group.Text) : null
                    )
                );
            }
            foreach (var entry in selected ?? Array.Empty<SpatialCandidate>())
            {
                if (entry.Points.Length == 0 || marks.Rows.Any(row => row.Candidate.Choice.Matches(entry.Choice)))
                    continue;
                var shape = Project(entry, pass, origin);
                foreach (var moved in groups.Beside)
                    if (Same(candidates[moved.Key], entry.Choice))
                        shape = shape?.MovedTo(moved.Value);
                if (shape != null)
                    marks.Drawn.Add(new CandidateMark(entry, shape, Gold, Emphasis.Detailed, null));
            }
            if (source != null && source.Points.Length > 0)
            {
                var listedSource = marks.Rows.Any(row => row.Candidate.Choice.Matches(source.Choice));
                var shape = Project(
                    source,
                    pass,
                    origin,
                    Double.PositiveInfinity,
                    out _,
                    fresh: GizmoController.IsShown
                );
                foreach (var moved in groups.Beside)
                    if (Same(candidates[moved.Key], source.Choice))
                        shape = shape?.MovedTo(moved.Value);
                if (shape != null && ComplexOf(source) is { } complex)
                {
                    complexMarkers.Add(shape.Marker);
                    selectedComplex = (complex, shape.Marker);
                }
                if (!listedSource && shape != null)
                    marks.Drawn.Add(new CandidateMark(source, shape, Gold, Emphasis.Detailed, null));
            }
            if (trackPoint != null)
            {
                var cut = trackPoint.Path != null;
                AddGoldMark(
                    marks,
                    trackPoint,
                    Project(trackPoint, pass, origin),
                    (cut ? "Front of the car cut: " : "Track point: ")
                        + ReferenceReadout.SceneObjectName(trackPoint.Choice.Identity.Target, ReferenceStatus.Observed),
                    cut
                );
            }
            if (ends != null)
                foreach (var end in ends)
                    AddGoldMark(
                        marks,
                        end,
                        Project(end, pass, origin, Double.PositiveInfinity, out _),
                        end.Choice.Label
                    );
            void Links(bool linked, string label)
            {
                foreach (var link in links ?? Array.Empty<(SpatialCandidate? Mark, bool Linked)>())
                    if (link.Linked == linked)
                        Relation(marks, link.Mark, label, pass, origin, pointer);
            }
            Links(linked: true, "Linked: ");
            Relation(marks, followed, "Follows: ", pass, origin, pointer);
            Links(linked: false, "Selected: ");
            if (bound != null)
                foreach (var relation in bound)
                    Relation(marks, relation, "Bound: ", pass, origin, pointer, quietBound);
            Relation(marks, entered, "Entered segment: ", pass, origin, pointer);
            var zones = VisibleWorld(uiBounds);
            var listed =
                listOpen == null
                    ? Array.Empty<ChoiceRow>()
                    : marks.Rows.OrderBy(row => listOpen.Number(row.Candidate.Choice)).ToArray();
            var drawn = marks.Drawn;
            drawnMarks = drawn;
            foreach (var mark in drawn)
            {
                if (mark.Label is not { Text: var text })
                    continue;
                var placed = PlaceLabel(mark, text, drawn, (canvas, uiBounds, zones));
                if (placed.width > 0)
                    labels.Add(new PlacedLabel(mark, placed, text));
            }
            DrawTracks(drawn, canvas, highlightCandidates ? projected : null, routes, pass);
            DrawOutlines(drawn, canvas.Layer(OverlayLayerId.Frames));
            DrawIcons(drawn, canvas);
            var markers = canvas.Layer(OverlayLayerId.Markers);
            markers.Show();
            markers.Shapes.Clear();
            for (var rank = 0; rank <= 2; rank++)
                foreach (var mark in drawn)
                    if (DrawRank(mark) == rank)
                        DrawShape(mark, markers.Shapes);
            markers.Shapes.Apply();
            var labelLayer = canvas.Layer(OverlayLayerId.Labels);
            if (labelViews is not { } views || !ReferenceEquals(views.On, canvas))
                labelViews = views = (canvas, labelLayer.Pool((host, parent) => new OverlayLabel(host, parent)));
            labelLayer.Show();
            views.Pool.Begin();
            foreach (var label in labels)
                views.Pool.Next().Set(label.Bounds, label.Mark.Color, label.Text);
            views.Pool.End();
            if (listed.Length == 0 || zones.Count == 0)
                ResetChoiceList();
            else if (!ChoiceAnchor(listed, camera, origin, out var listAt))
                HideChoiceList();
            else
                DrawChoiceList(listed, zones, canvas, listAt, pointer, !overUi);
            ObserveFocus(candidates, under, pending, source, pass, origin);
        }
        finally
        {
            observing = false;
        }
    }

    (OverlayCanvas On, OverlayIcons Icons)? iconViews;
    (OverlayCanvas On, OverlayPool<OverlayLabel> Pool)? labelViews;

    void DrawIcons(List<Mark> marks, OverlayCanvas canvas)
    {
        OverlayIcons? drawn = null;
        foreach (var mark in marks)
        {
            if (mark.Shape is not ObjectShape { Icon: { } icon } shape)
                continue;
            if (drawn == null)
            {
                var layer = canvas.Layer(OverlayLayerId.HelperIcons);
                if (iconViews is not { } views || !ReferenceEquals(views.On, canvas))
                    iconViews = views = (canvas, new OverlayIcons(canvas, layer.Root));
                layer.Show();
                drawn = views.Icons;
                drawn.Clear();
            }
            drawn.Add(icon, shape.Marker.center);
        }
        drawn?.Apply();
    }

    internal static void Hide(OverlayCanvas canvas)
    {
        foreach (
            var id in new[]
            {
                OverlayLayerId.Ribbons,
                OverlayLayerId.Frames,
                OverlayLayerId.HelperIcons,
                OverlayLayerId.Markers,
                OverlayLayerId.Labels,
                OverlayLayerId.ChoiceList,
            }
        )
            canvas.Layer(id).Hide();
    }

    static void AddGoldMark(
        FrameMarks marks,
        SpatialCandidate candidate,
        Shape? shape,
        string text,
        bool labelClearsTrack = false
    )
    {
        if (shape == null)
            return;
        marks.Drawn.Add(
            new CandidateMark(candidate, shape, Gold, Emphasis.Detailed, new MarkLabel(text), labelClearsTrack)
        );
    }

    void DrawChoiceList(
        ChoiceRow[] rows,
        List<Rect> zones,
        OverlayCanvas canvas,
        Vector2 anchor,
        Vector2 pointer,
        bool hovering
    )
    {
        if (choiceList is not { } shown || !ReferenceEquals(shown.On, canvas))
            choiceList = shown = (canvas, new OverlayChoiceList(canvas, canvas.Layer(OverlayLayerId.ChoiceList)));
        var list = shown.List;
        choiceRows.Clear();
        var texts = new string[rows.Length];
        var stripes = new Color[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            texts[i] = rows[i].Text;
            stripes[i] = rows[i].Color;
        }
        if (!list.Draw(anchor, texts, stripes, zones, covered, LabelMaximumWidth, pointer, hovering))
            return;
        for (var i = 0; i < rows.Length; i++)
        {
            var clickable = list.RowRect(i);
            if (clickable.height <= 0)
                continue;
            rows[i].Bounds = clickable;
            choiceRows.Add(rows[i]);
        }
    }

    sealed class Geometry(
        ObjectMarkingPiece piece,
        bool waits,
        bool moves,
        int unseen,
        int until,
        Transform at,
        Vector3 origin,
        Vector3 anchor
    )
    {
        internal readonly ObjectMarkingPiece Piece = piece;
        internal readonly bool Waits = waits,
            Moves = moves;
        internal readonly int Unseen = unseen;
        readonly Vector3 Position = at.position,
            Scale = at.lossyScale,
            Origin = origin,
            Anchor = anchor;
        readonly Quaternion Rotation = at.rotation;

        internal bool Old => Moves || Time.frameCount >= until;

        internal bool Fits(GameObject go, Vector3 origin, Vector3 anchor)
        {
            if (origin != Origin || anchor != Anchor)
                return false;
            var t = go.transform;
            return t.position == Position && t.rotation == Rotation && t.lossyScale == Scale;
        }
    }

    const int GeometryLimit = 20000;
    readonly KeptGeometry<Geometry> geometry = new KeptGeometry<Geometry>(GeometryLimit);

    static MarkingKey KeyOf(SpatialCandidate candidate, GameObject go, FamilyId family) =>
        new MarkingKey(go, candidate.Parts, candidate.UncutParts, family);

    bool lastMoves;
    bool lastWaits;
    bool passIncomplete;

    Geometry? GeometryOf(
        SpatialCandidate candidate,
        SceneObservation observation,
        GameObject go,
        Vector3 origin,
        bool measure,
        bool budgeted,
        out bool waits,
        bool fresh = false,
        FrameDecisions? decisions = null
    )
    {
        waits = false;
        var key = KeyOf(candidate, go, observation.FamilyId);
        var usable = geometry.TryGet(key, out var kept) && kept.Fits(go, origin, candidate.Position) ? kept : null;
        if (!measure || !fresh && decisions == null && usable is { Old: false })
            return usable;
        if (!(budgeted && BudgetExhausted))
        {
            Dictionary<Renderer, KeyValuePair<LODGroup, int>>? lods = null;
            var read = Measure(candidate, observation, go, origin, decisions, out var renderers, ref lods);
            if (decisions != null)
                decisions.Renderers = renderers;
            if (!read.Waits)
            {
                if (!fresh)
                    geometry.Keep(key, read);
                return read;
            }
            usable ??= read;
        }
        passIncomplete = waits = true;
        return usable;
    }

    bool TryReadKind(
        Renderer renderer,
        GameObject go,
        ref Dictionary<Renderer, KeyValuePair<LODGroup, int>>? lods,
        out ObjectMarkingBoxKind kind
    )
    {
        if (kinds.TryGetValue(renderer, out kind))
            return true;
        if (passBudgeted && BudgetExhausted)
            return false;
        var known = lods;
        kind = budget.Read(() => Kind(renderer, go, ref known));
        lods = known;
        return true;
    }

    sealed class FrameDecisions
    {
        readonly List<(int Renderer, string Text)> measured = new List<(int Renderer, string Text)>(),
            skipped = new List<(int Renderer, string Text)>();
        readonly Dictionary<ObjectMarkingBox, int> boxes = new Dictionary<ObjectMarkingBox, int>();
        internal Renderer[] Renderers = Array.Empty<Renderer>();
        internal readonly List<BoxDecision> Framed = new List<BoxDecision>();

        internal void Measured(int renderer, string text) => measured.Add((renderer, text));

        internal void Skipped(int renderer, string text) => skipped.Add((renderer, text));

        internal ObjectMarkingBox Boxed(int renderer, ObjectMarkingBox box)
        {
            boxes[box] = renderer;
            return box;
        }

        internal List<(int Renderer, string Text)> All() =>
            measured
                .Concat(
                    Framed
                        .Where(decision => boxes.ContainsKey(decision.Box))
                        .Select(decision => (boxes[decision.Box], decision.Text))
                )
                .Concat(skipped)
                .ToList();
    }

    Geometry Measure(
        SpatialCandidate candidate,
        SceneObservation observation,
        GameObject go,
        Vector3 origin,
        FrameDecisions? decisions,
        out Renderer[] renderers,
        ref Dictionary<Renderer, KeyValuePair<LODGroup, int>>? lods
    )
    {
        renderers = Renderers(go, out var outlines, out var moves);
        if (candidate.Parts != null)
            renderers = PartsOnly(renderers, ref outlines, candidate.Parts);
        var ground =
            observation.FamilyId == FamilyId.CrossingPad
            || NativeSceneObjects.OfferedOnlyByGroup(observation)
            || IsMeasuredWithPads(candidate)
                ? null
                : (Func<double, double, double?>)GroundAt;
        var boxes = new List<ObjectMarkingBox>();
        var waits = false;
        var unseen = 0;
        var inWorld = shownInWorld();
        for (int index = 0; index < renderers.Length; index++)
        {
            var renderer = renderers[index];
            if (renderer == null)
                continue;
            if (inWorld.HidesPartOf(observation, renderer.gameObject))
            {
                decisions?.Skipped(index, "Not used for the frame because the feature view hides it.");
                continue;
            }
            if (index >= outlines.Length || !outlines[index])
            {
                decisions?.Skipped(index, "Not used for the frame because it is switched off.");
                continue;
            }
            var shows = renderer.enabled && renderer.gameObject.activeInHierarchy;
            if (!Boxes.Own(renderer, out var ownCorners, out var ownSource))
            {
                waits = true;
                break;
            }
            decisions?.Measured(
                index,
                "The box for this drawing component was " + RendererBoxes.Describe(ownSource) + "."
            );
            var worldBounds = shows ? renderer.bounds : default;
            var visible = shows ? BoxCorners(worldBounds) : null;
            if (visible != null && ownCorners == null)
            {
                var toLocal = renderer.transform.worldToLocalMatrix;
                var local = new WorldPoint[visible.Length];
                for (var i = 0; i < visible.Length; i++)
                    local[i] = Point(toLocal.MultiplyPoint3x4(Vector(visible[i])));
                keptBoxes[renderer] = local;
            }
            keptBoxes.TryGetValue(renderer, out var keptBox);
            var toWorld = renderer.transform.localToWorldMatrix;
            var box = ObjectMarkingGeometry.RendererBox(shows, visible, ownCorners, keptBox, p =>
                Point(toWorld.MultiplyPoint3x4(Vector(p)))
            );
            if (box == null)
            {
                decisions?.Skipped(index, "Not used for the frame because it is hidden and its box is unknown.");
                if (!TryReadKind(renderer, go, ref lods, out var hiddenKind))
                {
                    waits = true;
                    break;
                }
                if (hiddenKind == ObjectMarkingBoxKind.Mesh)
                    unseen++;
                continue;
            }
            WorldPoint[]? oriented;
            Bounds bounds;
            if (shows)
            {
                oriented = renderer is MeshRenderer ? ownCorners : null;
                bounds = worldBounds;
            }
            else
            {
                var hidden = box.ToArray();
                oriented = hidden;
                bounds = BoundsOf(hidden);
            }
            if (bounds.size.sqrMagnitude < .000001f)
            {
                decisions?.Skipped(index, "Not used for the frame because its box is empty.");
                continue;
            }
            if (!TryReadKind(renderer, go, ref lods, out var kind))
            {
                waits = true;
                break;
            }
            var cut =
                ground != null && candidate.UncutParts != null && Under(renderer, candidate.UncutParts) ? null : ground;
            var counted = new ObjectMarkingBox(Point(bounds.center), Point(bounds.extents), oriented, kind, cut);
            boxes.Add(decisions == null ? counted : decisions.Boxed(index, counted));
        }
        if (!waits)
            foreach (var pile in Piles(go).Where(pile => !inWorld.HidesPartOf(observation, pile.gameObject)))
            {
                var oriented = PileBox(pile);
                if (oriented == null)
                    continue;
                var bounds = BoundsOf(oriented);
                boxes.Add(
                    new ObjectMarkingBox(
                        Point(bounds.center),
                        Point(bounds.extents),
                        oriented,
                        ObjectMarkingBoxKind.Mesh,
                        ground
                    )
                );
            }
        if (waits)
            boxes.Clear();
        var t = go.transform;
        return new Geometry(
            ObjectMarkingGeometry.PieceOf(
                Point(SceneCoordinates.ToScene(candidate.Position, origin)),
                boxes,
                Basis(t),
                ObjectMarkingGeometry.FramesWhole(observation.FamilyId)
            ),
            waits,
            moves,
            unseen,
            CacheUntil(go),
            t,
            origin,
            candidate.Position
        );
    }

    internal Vector3? FrameMiddle(SpatialCandidate candidate, Vector3 origin)
    {
        if (
            candidate?.Observation is not { } observation
            || candidate.Points.Length == 0
            || !(candidate.Choice.Handle is GameObject go)
            || go == null
        )
            return null;
        if (!TryGroupPieceOf(observation, false, out var groupPiece, out _))
            return null;
        if (groupPiece != null)
        {
            var whole = crossingOf.TryGetValue(go, out var crossing)
                ? CrossingPieceOf(crossing, origin, true, false)
                : null;
            var world = whole ?? GroupMarkingGeometry.InScene(groupPiece, go.transform, origin);
            return world?.Box == null ? (Vector3?)null : Vector(world.Center);
        }
        Dictionary<Renderer, KeyValuePair<LODGroup, int>>? lods = null;
        var kept = Measure(candidate, observation, go, origin, null, out _, ref lods);
        if (kept.Waits || kept.Piece.Boxes == null)
            return null;
        var middle = kept.Piece.Uncut();
        return middle.HasValue ? Vector(middle.Value) : (Vector3?)null;
    }

    Shape? Project(SpatialCandidate candidate, ScreenPass pass, Vector3 origin) =>
        Project(candidate, pass, origin, ObjectMarkingGeometry.FrameDistance, out _);

    Shape? Project(
        SpatialCandidate candidate,
        ScreenPass pass,
        Vector3 origin,
        double frameDistance,
        out ObjectMarkingFrame? measured,
        bool fresh = false
    )
    {
        var camera = pass.Camera;
        measured = null;
        lastMoves = false;
        lastWaits = false;
        if (candidate.Points.Length == 0 || OutOfView(candidate, pass))
            return null;
        if (origin != groundOrigin)
        {
            grounds.Clear();
            groundOrigin = origin;
        }
        var allowBudget = passBudgeted && !fresh && !observing && !Double.IsPositiveInfinity(frameDistance);
        var scene = SceneCoordinates.ToScene(candidate.Position, origin);
        var far =
            !fresh
            && !observing
            && !Double.IsPositiveInfinity(frameDistance)
            && (passAt - scene).sqrMagnitude > 500f * 500f;
        var farMarker = far && candidate.ControlPoints == null && (candidate.Path == null || candidate.Path.Length < 2);
        if (farMarker && pass.Outside.Surely(scene))
            return null;
        var anchor = ScreenPoint(camera, candidate.Position, origin);
        if (farMarker)
        {
            if (!InFront(camera, anchor))
                return null;
            if (
                anchor.x < -ScreenEdge
                || anchor.x > Screen.width + ScreenEdge
                || anchor.y < -ScreenEdge
                || anchor.y > Screen.height + ScreenEdge
            )
                return null;
        }
        if (candidate.Choice.Handle is GameObject root && root != null && !IsOtherPlace(candidate))
        {
            if (!TryGroupPieceOf(candidate.Observation, allowBudget, out var groupPiece, out lastWaits))
                return InFront(camera, anchor) ? ObjectAt(anchor) : null;
            if (groupPiece != null)
            {
                if (far && !InFront(camera, anchor))
                    return null;
                var details = fresh || Double.IsPositiveInfinity(frameDistance);
                var whole = crossingOf.TryGetValue(root, out var crossing)
                    ? CrossingPieceOf(crossing, origin, details, allowBudget)
                    : null;
                var world = whole ?? GroupMarkingGeometry.InScene(groupPiece, root.transform, origin);
                var marking = ObjectMarkingGeometry.GroupFrame(
                    world,
                    passEye,
                    whole != null ? null : (Func<double, double, double?>)GroundAt,
                    pass.SceneToClip,
                    pass.View,
                    details
                );
                return ProjectGroup(marking, camera, details);
            }
        }
        ScreenFrame? frame = null;
        HelperIcon? icon = null;
        if (candidate.Observation is { } observation && candidate.Choice.Handle is GameObject go && go != null)
        {
            if (far)
            {
                if (!InFront(camera, anchor))
                    return null;
                if (!OnScreen(MarkerAt(anchor), null, null))
                    return null;
            }
            var decisions = observing ? new FrameDecisions() : null;
            var kept = GeometryOf(
                candidate,
                observation,
                go,
                origin,
                measure: !far,
                allowBudget,
                out var waits,
                fresh,
                decisions
            );
            lastWaits |= waits;
            if (kept == null)
            {
                if (far)
                    return ObjectAt(anchor, icon: HelperIcons.ForFamily(observation.FamilyId));
                return InFront(camera, anchor) ? ObjectAt(anchor) : null;
            }
            lastMoves = kept.Moves && !far;
            var view = camera.pixelRect;
            var result = ObjectMarkingGeometry.Frame(
                kept.Piece,
                passEye,
                pass.SceneToClip,
                pass.View,
                decisions?.Framed,
                frameDistance
            );
            measured = result;
            if (HelperMarkers.Shows(result, kept.Waits, kept.Unseen))
            {
                var own = IsOtherPlace(candidate) && observation.Handle is GameObject from && from != null ? from : go;
                if (allowBudget && BudgetExhausted && !colliders.ContainsKey(own))
                {
                    passIncomplete = true;
                    lastWaits = true;
                }
                else
                {
                    var pivot = Live(candidate, origin);
                    var helper = HelperMarkers.Mark(
                        Point(pivot),
                        passEye,
                        Colliders(own, ShiftBetween(own.transform, go.transform)),
                        pass.SceneToClip,
                        pass.View,
                        frameDistance,
                        Basis(go.transform)
                    );
                    icon = IconOf(observation.FamilyId, own);
                    anchor = ScreenPoint(camera, pivot, Vector3.zero);
                    if (helper.Frame is { } helperFrame && helper.Outline is { } helperOutline)
                        (anchor, frame) = VisibleFrame(
                            helperFrame,
                            helperOutline,
                            camera,
                            Point(pivot),
                            clipOutline: false
                        );
                }
            }
            else if (result.Frame is { } objectFrame && result.Outline is { } objectOutline)
            {
                (anchor, frame) = VisibleFrame(objectFrame, objectOutline, camera, result.Marker);
            }
            else if (
                result.Marker.HasValue
                && InFront(camera, ScreenPoint(camera, Vector(result.Marker.Value), Vector3.zero))
            )
            {
                anchor = ScreenPoint(camera, Vector(result.Marker.Value), Vector3.zero);
                if (
                    frameDistance > ObjectMarkingGeometry.FrameDistance
                    || ObjectMarkingGeometry.FramesMarker(
                        (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude
                    )
                )
                    frame = MarkerFrame(anchor);
            }
            else if (
                InFront(camera, anchor)
                && (
                    frameDistance > ObjectMarkingGeometry.FrameDistance
                    || ObjectMarkingGeometry.FramesMarker(
                        (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude
                    )
                )
            )
            {
                frame = MarkerFrame(anchor);
            }
            if (decisions != null && !(result.Distance > ObservationRange))
                Observe(
                    candidate,
                    decisions.Renderers,
                    LodsOf(go),
                    decisions,
                    result,
                    view,
                    Basis(go.transform),
                    (camera.transform.position - SceneCoordinates.ToScene(candidate.Position, origin)).magnitude
                );
        }
        var track = TrackOf(candidate, pass);
        if (!InFront(camera, anchor))
        {
            if (track == null || track.Ribbon.Count == 0)
                return null;
            anchor = new Vector3((float)track.Middle.X, (float)track.Middle.Y, camera.nearClipPlane);
        }
        return ObjectAt(anchor, frame, icon, track);
    }

    readonly WorldRibbonProjector ribbons = new WorldRibbonProjector();

    ProjectedWorldRibbon? TrackOf(SpatialCandidate candidate, ScreenPass pass)
    {
        if (candidate.Path is { Length: >= 2 } path)
            return ribbons.Path(path.Select(Point).ToArray(), StarterCutRule.CarHalfWidth, pass.MapToClip, 2);
        return candidate.ControlPoints is { } curve
            ? ribbons.Curve(
                Point(curve[0]),
                Point(curve[1]),
                Point(curve[2]),
                Point(curve[3]),
                TrackRadius,
                pass.MapToClip,
                TrackMinimumRadius
            )
            : null;
    }

    bool OutOfView(SpatialCandidate candidate, ScreenPass pass) =>
        candidate.Extent is { } extent
        && pass.MapToClip.Outside(Point(extent.Center), extent.Radius + 2 * TrackRadius, ScreenEdge);

    float TrackRadius
    {
        get
        {
            if (trackRadius != 0)
                return trackRadius;
            var radius = MapEditorAccess.TrackClickSnapRadius();
            if (Single.IsNaN(radius) || Single.IsInfinity(radius) || radius <= 0)
                throw new ReportedException(
                    "The game returned an invalid track selection radius.",
                    ReportTo.PatcherAuthorWithPlayerLog
                );
            return trackRadius = radius;
        }
    }

    static string ObjectLabel(SpatialCandidate candidate, string prefix, IEnumerable<SelectionCandidate> offers) =>
        prefix
        + SelectionOffers.ChoiceLabel(candidate.Choice, offers, length: null, observation: candidate.Observation);

    static Vector3 ScreenPoint(Camera camera, Vector3 point, Vector3 origin)
    {
        var projected = camera.WorldToScreenPoint(SceneCoordinates.ToScene(point, origin));
        projected.y = Screen.height - projected.y;
        return projected;
    }

    static Vector3 MarkerOn(Camera camera, WorldPoint? marker, Rect rect)
    {
        var point = marker.HasValue ? ScreenPoint(camera, Vector(marker.Value), Vector3.zero) : Vector3.zero;
        var inFront = marker.HasValue && InFront(camera, point);
        var at = ObjectMarkingGeometry.MarkerScreen(inFront, point.x, point.y, ToScreenRect(rect));
        return new Vector3((float)at.X, (float)at.Y, inFront ? point.z : camera.nearClipPlane);
    }

    readonly Dictionary<GameObject, Dictionary<Renderer, KeyValuePair<LODGroup, int>>> lodsOf =
        new Dictionary<GameObject, Dictionary<Renderer, KeyValuePair<LODGroup, int>>>();

    Dictionary<Renderer, KeyValuePair<LODGroup, int>> LodsOf(GameObject go)
    {
        if (!lodsOf.TryGetValue(go, out var lods))
            lodsOf[go] = lods = Lods(go);
        return lods;
    }

    static Dictionary<Renderer, KeyValuePair<LODGroup, int>> Lods(GameObject go)
    {
        var lods = new Dictionary<Renderer, KeyValuePair<LODGroup, int>>();
        foreach (var group in go.GetComponentsInChildren<LODGroup>(true))
        {
            var levels = group.GetLODs();
            for (int level = 0; level < levels.Length; level++)
                foreach (var renderer in levels[level].renderers)
                    if (renderer != null && !lods.ContainsKey(renderer))
                        lods.Add(renderer, new KeyValuePair<LODGroup, int>(group, level));
        }
        return lods;
    }

    ObjectMarkingBoxKind Kind(
        Renderer renderer,
        GameObject go,
        ref Dictionary<Renderer, KeyValuePair<LODGroup, int>>? lods
    )
    {
        if (kinds.TryGetValue(renderer, out var known))
            return known;
        if (lods == null)
            lods = LodsOf(go);
        var effect =
            renderer
                is ParticleSystemRenderer
                    or UnityEngine.VFX.VFXRenderer
                    or LineRenderer
                    or TrailRenderer
                    or BillboardRenderer
            || renderer.GetComponent<VLB.BeamGeometryAbstractBase>() != null;
        var kind = ObjectMarkingGeometry.KindOf(
            effect,
            renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly,
            lods.TryGetValue(renderer, out var lod) ? lod.Value : 0
        );
        kinds[renderer] = kind;
        return kind;
    }

    const double ObservationRange = 1500;
    bool observing;
    string? cameraLine,
        writtenCameraLine;
    readonly LogOnChange frameChecks = new LogOnChange();
    readonly List<KeyValuePair<SpatialCandidate, double>> focus = new List<KeyValuePair<SpatialCandidate, double>>();
    readonly List<object> focusHandles = new List<object>();

    void ObserveFocus(
        SpatialCandidate[] candidates,
        IReadOnlyList<int> hovered,
        PendingSelection? pending,
        SpatialCandidate? source,
        ScreenPass pass,
        Vector3 origin
    )
    {
        var camera = pass.Camera;
        if (!PatcherLog.DebugEnabled)
            return;
        focus.Clear();
        focusHandles.Clear();
        for (var i = 0; i < candidates.Length; i++)
        {
            var choice = candidates[i].Choice;
            if (hovered.Contains(i) || pending != null && ReferenceEquals(choice, pending.Highlight))
                AddFocus(candidates[i], ObjectMarkingGeometry.FrameDistance);
        }
        if (source != null)
            AddFocus(source, Double.PositiveInfinity);
        if (focus.Count == 0 || !pace.Due(viewKey, focusHandles))
            return;
        cameraLine =
            "Frame check. Camera position: "
            + VectorText(camera.transform.position)
            + ". View size: "
            + Number(camera.pixelRect.width)
            + "x"
            + Number(camera.pixelRect.height)
            + " pixels. Near view limit: "
            + Number(camera.nearClipPlane)
            + " m. Far view limit: "
            + Number(camera.farClipPlane)
            + " m. Maximum frame distance: "
            + Number(ObjectMarkingGeometry.FrameDistance)
            + " m.";
        bool moves = lastMoves,
            waits = lastWaits,
            incomplete = passIncomplete;
        observing = true;
        try
        {
            foreach (var entry in focus)
                Project(entry.Key, pass, origin, entry.Value, out _);
        }
        finally
        {
            observing = false;
            lastMoves = moves;
            lastWaits = waits;
            passIncomplete = incomplete;
        }
    }

    void AddFocus(SpatialCandidate candidate, double frameDistance)
    {
        var handle = candidate.Choice.Handle;
        if (handle == null || focusHandles.Contains(handle))
            return;
        focusHandles.Add(handle);
        focus.Add(new KeyValuePair<SpatialCandidate, double>(candidate, frameDistance));
    }

    static void Corners(IEnumerable<WorldPoint> corners, System.Text.StringBuilder text)
    {
        foreach (var corner in corners)
            text.Append(Math.Round(corner.X, 2).ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(Math.Round(corner.Y, 2).ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(Math.Round(corner.Z, 2).ToString(CultureInfo.InvariantCulture))
                .Append(';');
    }

    static string BoxSignature(ObjectMarkingFrame result, Renderer[] renderers)
    {
        var text = new System.Text.StringBuilder();
        var moving = renderers.Where(r => r != null && NativeSceneObjects.MovesWhileRunning(r.transform)).ToArray();
        if (moving.Length == 0)
        {
            if (result.Box == null)
                return "no box/" + renderers.Length;
            Corners(result.Box, text);
            return text.Append(renderers.Length).ToString();
        }
        text.Append("moving parts ").Append(moving.Length).Append('/');
        foreach (var renderer in renderers.Where(r => r != null && !moving.Contains(r)))
            Corners(BoxCorners(renderer.bounds), text);
        return text.Append(renderers.Length).ToString();
    }

    void Observe(
        SpatialCandidate candidate,
        Renderer[] renderers,
        Dictionary<Renderer, KeyValuePair<LODGroup, int>> lods,
        FrameDecisions decisions,
        ObjectMarkingFrame result,
        Rect view,
        WorldBasis objectAxes,
        double positionDistance
    )
    {
        var go = candidate.Choice.Handle as GameObject;
        if (go != null && NativeSceneObjects.MovesWhileRunning(go.transform))
            return;
        var key = LogOnChange.ObjectKey(
            go != null ? SceneHierarchy.PathOf(go.transform) : "",
            candidate.Choice.Label,
            go != null
                ? go.GetInstanceID()
                : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(candidate.Choice.Handle)
        );
        if (!frameChecks.Changed(key, BoxSignature(result, renderers)))
            return;
        if (cameraLine != null && cameraLine != writtenCameraLine)
        {
            PatcherLog.Debug(cameraLine);
            writtenCameraLine = cameraLine;
        }
        var text = new System.Text.StringBuilder();
        text.Append("Frame check for ")
            .Append(candidate.Choice.Label)
            .Append(
                Double.IsNaN(result.Distance)
                    ? ". No usable box was measured. Distance to the object's position: "
                        + Number(positionDistance)
                        + " m"
                    : ". Distance: " + Number(result.Distance) + " m"
            )
            .Append(
                result.Frame.HasValue
                    ? ". Frame width and height as fractions of the view: "
                        + Number(result.Frame.Value.Width / view.width)
                        + "x"
                        + Number(result.Frame.Value.Height / view.height)
                        + "."
                    : ". Only the marker is shown."
            );
        var lines = decisions.All();
        if (result.Box != null)
            text.Append(" The frame combines ")
                .Append(result.Boxes)
                .Append(result.Boxes == 1 ? " box" : " boxes")
                .Append(". Object rotation about the vertical axis: ")
                .Append(ObjectMarkingGeometry.Yaw(objectAxes.X, objectAxes.Z))
                .Append(". Frame box rotation about the vertical axis: ")
                .Append(ObjectMarkingGeometry.Yaw(result.Box))
                .Append('.');
        var entries = new List<string> { text.ToString() };
        entries.AddRange(
            WorldMarkingDiagnostics.RendererLines(
                renderers,
                renderer => renderer != null,
                (renderer, index) =>
                {
                    var name = "#" + index;
                    var decision = String.Join(
                        " / ",
                        lines.Where(line => line.Renderer == index).Select(line => line.Text)
                    );
                    var lod =
                        lods.TryGetValue(renderer, out var level) && level.Key != null
                            ? SceneHierarchy.PathOf(level.Key.transform) + ", level " + level.Value
                            : "none";
                    text.Clear();
                    text.Append("Frame check for ")
                        .Append(candidate.Choice.Label)
                        .Append(", renderer ")
                        .Append(name)
                        .Append(' ')
                        .Append(SceneHierarchy.PathOf(renderer.transform))
                        .Append(". Drawing component: ")
                        .Append(renderer.GetType().Name)
                        .Append(". Box width/height/depth in metres: ")
                        .Append(VectorText(renderer.bounds.size))
                        .Append(". Drawn together with other scenery: ")
                        .Append(renderer.isPartOfStaticBatch)
                        .Append(". Distance-based detail group and level: ")
                        .Append(lod)
                        .Append(". Drawing component switched on: ")
                        .Append(renderer.enabled && renderer.gameObject.activeInHierarchy)
                        .Append(". Frame decision: ")
                        .Append(decision.Length == 0 ? "No decision recorded." : decision);
                    return text.ToString();
                }
            )
        );
        foreach (var entry in entries)
            PatcherLog.Debug(entry);
    }

    static string Number(double value) => DisplayText.InvariantNumber(value);

    static string VectorText(Vector3 v) => Number(v.x) + "/" + Number(v.y) + "/" + Number(v.z);

    static bool InFront(Camera camera, Vector3 point) =>
        point.z >= camera.nearClipPlane && point.z <= camera.farClipPlane;

    static List<Rect> VisibleWorld(IReadOnlyList<Rect> exclusions)
    {
        var zones = new List<Rect> { new Rect(0, 0, Screen.width, Screen.height) };
        foreach (var block in exclusions)
        {
            var next = new List<Rect>();
            foreach (var rect in zones)
            {
                if (!rect.Overlaps(block))
                {
                    next.Add(rect);
                    continue;
                }
                var cut = Rect.MinMaxRect(
                    Mathf.Max(rect.xMin, block.xMin),
                    Mathf.Max(rect.yMin, block.yMin),
                    Mathf.Min(rect.xMax, block.xMax),
                    Mathf.Min(rect.yMax, block.yMax)
                );
                if (cut.yMin > rect.yMin)
                    next.Add(Rect.MinMaxRect(rect.xMin, rect.yMin, rect.xMax, cut.yMin));
                if (cut.yMax < rect.yMax)
                    next.Add(Rect.MinMaxRect(rect.xMin, cut.yMax, rect.xMax, rect.yMax));
                if (cut.xMin > rect.xMin)
                    next.Add(Rect.MinMaxRect(rect.xMin, cut.yMin, cut.xMin, cut.yMax));
                if (cut.xMax < rect.xMax)
                    next.Add(Rect.MinMaxRect(cut.xMax, cut.yMin, rect.xMax, cut.yMax));
            }
            zones = next;
        }
        return zones;
    }

    Rect PlaceLabel(
        Mark mark,
        string text,
        List<Mark> marks,
        (OverlayCanvas Canvas, IReadOnlyList<Rect> Panels, List<Rect> Zones) layout
    )
    {
        if (layout.Zones.Count == 0)
            return default;
        var marker = mark.Shape.Marker;
        var size = OverlayLabel.Size(layout.Canvas, text, LabelMaximumWidth);
        var placed = labels.Select(label => ToScreenRect(label.Bounds)).ToArray();
        var blocked = layout
            .Panels.Select(ToScreenRect)
            .Concat(
                marks
                    .Where(other =>
                        !ReferenceEquals(other, mark)
                        && (other.Shape.Marker.center - marker.center).sqrMagnitude
                            >= WorldPick.SameSpot * WorldPick.SameSpot
                    )
                    .Select(other => ToScreenRect(other.Shape.Marker))
            )
            .Concat(
                mark is CandidateMark { LabelClearsTrack: true } && mark.Shape is ObjectShape { Track: { } track }
                    ? WorldStrokeGeometry.ClipTriangles(track.Ribbon, WholeScreen()).Select(TriangleBounds)
                    : Enumerable.Empty<ScreenRect>()
            )
            .ToArray();
        return ToUnityRect(
            ObjectMarkingGeometry.LabelUnder(
                ToScreenRect(marker),
                size.x,
                size.y,
                ScreenRect.FromEdges(0, 0, Screen.width, Screen.height),
                placed,
                blocked
            )
        );
    }

    static ScreenRect TriangleBounds(ScreenTriangle t) =>
        ScreenRect.FromEdges(
            (float)Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)),
            (float)Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)),
            (float)Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)),
            (float)Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y))
        );

    static float LabelMaximumWidth => Mathf.Min(480, Screen.width);

    static ScreenRect[] WholeScreen() => new[] { ScreenRect.FromEdges(0, 0, Screen.width, Screen.height) };

    static void DrawOutlines(List<Mark> marks, OverlayLayer layer)
    {
        var outlined = new List<(Mark Mark, IReadOnlyList<MarkingPoint> Outline)>();
        foreach (var mark in marks)
            if (mark.Emphasis == Emphasis.Strong && HoverFrame(mark) is { } hovered)
                outlined.Add((mark, hovered));
            else if (mark.Detailed && Finite(mark.Shape.Outline) is { } outline)
                outlined.Add((mark, outline));
        var framed = outlined.OrderBy(entry => entry.Mark.Emphasis == Emphasis.Strong ? 1 : 0).ToArray();
        if (framed.Length == 0)
            return;
        var visible = WholeScreen();
        layer.Show();
        layer.Shapes.Clear();
        foreach (var entry in framed)
            layer.Shapes.Triangles(
                WorldStrokeGeometry.ClipTriangles(
                    ObjectMarkingGeometry.OutlineStroke(
                        entry.Outline,
                        entry.Mark.Emphasis == Emphasis.Strong ? StrongFrame : 2
                    ),
                    visible
                ),
                entry.Mark.Color
            );
        layer.Shapes.Apply();
    }

    const float StrongFrame = 5f,
        HoverGap = 3f;

    static IReadOnlyList<MarkingPoint>? Finite(IReadOnlyList<MarkingPoint>? outline) =>
        outline is { Count: >= 3 }
        && outline.All(q =>
            !Double.IsNaN(q.X) && !Double.IsInfinity(q.X) && !Double.IsNaN(q.Y) && !Double.IsInfinity(q.Y)
        )
            ? outline
            : null;

    static IReadOnlyList<MarkingPoint>? HoverFrame(Mark mark)
    {
        var marker = mark.Shape.Marker;
        if (marker.width <= 0 || marker.height <= 0)
            return null;
        var outline = Finite(mark.Shape.Outline);
        var reach = StrongGrowth + HoverGap + StrongFrame;
        return ObjectMarkingGeometry.HoverFrame(
            outline,
            ScreenRect.FromEdges(marker.xMin - reach, marker.yMin - reach, marker.xMax + reach, marker.yMax + reach)
        );
    }

    OverlayTracks? trackViews;

    void DrawTracks(List<Mark> marks, OverlayCanvas canvas, Shape?[]? offered, CoverageRoutes? routes, ScreenPass pass)
    {
        if (routes == null && offered == null && !marks.Any(mark => HighlightedTrack(mark) != null))
            return;
        if (trackViews?.On(canvas) != true)
            trackViews = new OverlayTracks(canvas);
        trackViews.Begin();
        trackViews.Offer(offered, shape => (shape as ObjectShape)?.Track, Tone(WorldMark.CandidateHover));
        foreach (var mark in marks)
            if (HighlightedTrack(mark) is { } track)
                trackViews.Mark(track, mark.Color);
        trackViews.Route(routes, drawnMap ??= pass.MapToClip);
        trackViews.End();
    }

    static ProjectedWorldRibbon? HighlightedTrack(Mark mark) =>
        mark.Detailed && mark.Shape is ObjectShape { Track: { Ribbon.Count: not 0 } track } ? track : null;

    const float MarkerEdge = 2f,
        StrongGrowth = 2f;
    static readonly Color MarkerDark = new Color(.08f, .08f, .08f, 1f);

    static void DrawShape(Mark mark, OverlayShapes mesh)
    {
        var marker = mark.Shape.Marker;
        var strong = mark.Emphasis == Emphasis.Strong;
        if (strong)
            marker = new Rect(
                marker.x - StrongGrowth,
                marker.y - StrongGrowth,
                marker.width + 2 * StrongGrowth,
                marker.height + 2 * StrongGrowth
            );
        mesh.Quad(marker, strong ? Color.white : mark.Color);
        mesh.Quad(
            new Rect(
                marker.x + MarkerEdge,
                marker.y + MarkerEdge,
                marker.width - 2 * MarkerEdge,
                marker.height - 2 * MarkerEdge
            ),
            strong ? mark.Color : MarkerDark
        );
        var symbol = strong ? MarkerDark : mark.Color;
        var bars = ObjectMarkingGeometry.MarkerSymbol(mark.Shape is GroupShape);
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            mesh.Quad(
                new Rect(
                    marker.center.x + (float)bar.X,
                    marker.center.y + (float)bar.Y,
                    (float)bar.Width,
                    (float)bar.Height
                ),
                symbol
            );
        }
    }
}
