// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AssetPack.Runtime;
using BezierCurveMesh;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class PlacingGhost(OtherPlace? standing = null)
{
    const float SmallestShown = 0.01f;
    GameObject? root;
    GameObject? source;
    readonly List<IDisposable> loaded = new List<IDisposable>();
    readonly List<Mesh> generated = new List<Mesh>();
    int loading;

    bool Lasting => standing != null;
    internal bool IsLoaded => loading == 0;
    internal GameObject? Root => root;

    internal bool Shows(GameObject from) => root != null && ReferenceEquals(source, from);

    internal void Show(GameObject from, double[] map, Quaternion rotation)
    {
        if (from == null || map == null || map.Length != 3)
        {
            Hide();
            return;
        }
        var built = !Shows(from);
        if (built)
            Build(from);
        var ghost = root;
        if (ghost == null)
            return;
        var scene = SceneCoordinates.ToScene(
            new Vector3((float)map[0], (float)map[1], (float)map[2]),
            SceneCoordinates.MovesWithOrigin(from.transform)
        );
        ghost.transform.SetPositionAndRotation(scene, rotation);
        if (!ghost.activeSelf)
            ghost.SetActive(true);
        if (built)
            HideWhenSmall(ghost);
    }

    void HideWhenSmall(GameObject ghost)
    {
        var shown = Lasting ? ghost.GetComponentsInChildren<Renderer>() : Array.Empty<Renderer>();
        if (shown.Length == 0)
            return;
        if (!ghost.TryGetComponent<LODGroup>(out var levels))
            levels = ghost.AddComponent<LODGroup>();
        levels.SetLODs(new[] { new LOD(SmallestShown, shown) });
        levels.RecalculateBounds();
    }

    internal void Hide()
    {
        var ghost = root;
        if (ghost != null && ghost.activeSelf)
            ghost.SetActive(false);
    }

    internal void Clear()
    {
        var ghost = root;
        if (ghost != null)
            UnityEngine.Object.Destroy(ghost);
        root = null;
        source = null;
        loading = 0;
        foreach (var reference in loaded)
            try
            {
                reference.Dispose();
            }
            catch { }
        loaded.Clear();
        foreach (var mesh in generated)
            UnityEngine.Object.Destroy(mesh);
        generated.Clear();
    }

    void Build(GameObject from)
    {
        Clear();
        source = from;
        var ghost = new GameObject("CrankyAnt Scene Patcher placing ghost") { hideFlags = HideFlags.HideAndDontSave };
        root = ghost;
        ghost.SetActive(false);
        var frame = PlaceOf(from).inverse;
        var parts = PlacedParts(from);
        var left = ModObjectWorld
            .NotHeld(from, includePadMeshes: true)
            .Concat(standing == null ? Array.Empty<GameObject>() : Absent(standing))
            .Where(go => go != null)
            .Select(go => go.transform)
            .ToArray();
        var props = Lasting ? Props(from).Select(prop => prop.transform).ToArray() : Array.Empty<Transform>();
        bool Kept(Transform t) =>
            !left.Any(gone => t.IsChildOf(gone))
            && !(standing?.LeavesSeparateParts == true && NativeSceneObjects.SeparateFrom(from.transform, t));
        Matrix4x4 FrameOf(Transform t)
        {
            for (var at = t; at != null && at != from.transform; at = at.parent)
                if (parts.TryGetValue(at, out var shift))
                    return shift * frame;
            return frame;
        }
        bool LoadedAgain(Transform t) => props.Any(prop => t != prop && t.IsChildOf(prop));
        var culled = Culled(from);
        culled.UnionWith(parts.Keys);
        var count = Add(
            ghost,
            from.transform,
            renderer =>
                Kept(renderer.transform)
                && !LoadedAgain(renderer.transform)
                && ShownWhenPlaced(renderer.transform, from.transform, culled),
            renderer => FrameOf(renderer.transform) * renderer.transform.localToWorldMatrix
        );
        foreach (var pad in from.GetComponentsInChildren<TrackCurveMeshBuilder>(true))
        {
            if (
                Kept(pad.transform)
                && ShownWhenPlaced(pad.transform, from.transform, culled)
                && AddUngeneratedPad(pad, FrameOf(pad.transform), ghost)
            )
                count++;
        }
        var loads = 0;
        foreach (
            var prop in Props(from)
                .Where(p => Kept(p.transform) && Active(p, from.transform, culled) && (Lasting || Unloaded(p)))
        )
            if (Load(prop, FrameOf(prop.transform), ghost))
                loads++;
        if (Lasting)
            return;
        if (count == 0 && loads == 0)
            PatcherLog.Debug(
                "The placing ghost for " + from.name + " has no mesh to show. Only the pointer marker appears."
            );
        else if (count != 0)
            PatcherLog.Debug(() =>
                "The placing ghost for "
                + from.name
                + " shows "
                + count
                + (count == 1 ? " mesh" : " meshes")
                + ", at most "
                + DisplayText.InvariantNumber(Reach(ghost))
                + " m across the ground from the pointer."
            );
    }

    static Matrix4x4 PlaceOf(GameObject from)
    {
        var track = from.GetComponent<TrackCurveMeshBuilder>() == null ? null : NativeTrackPoses.MarkerPose(from);
        if (track is not { Position: var at, Rotation: var turn })
            return Matrix4x4.TRS(from.transform.position, from.transform.rotation, Vector3.one);
        return Matrix4x4.TRS(
            SceneCoordinates.ToScene(
                new Vector3((float)at[0], (float)at[1], (float)at[2]),
                SceneCoordinates.MovesWithOrigin(from.transform)
            ),
            new Quaternion((float)turn[0], (float)turn[1], (float)turn[2], (float)turn[3]),
            Vector3.one
        );
    }

    static IEnumerable<GameObject> Absent(OtherPlace place) =>
        place.Parts.Where(part => part.Shift == null).Select(part => part.Target).OfType<GameObject>();

    Dictionary<Transform, Matrix4x4> PlacedParts(GameObject from)
    {
        var placed = new Dictionary<Transform, Matrix4x4>();
        foreach (var part in standing?.Parts ?? Array.Empty<PlacedPart>())
        {
            if (part.Target is not GameObject go || go == null || part.Shift is not { } shift || go == from)
                continue;
            var (at, turn) = (shift.Position, shift.Rotation);
            var matrix = Matrix4x4.TRS(
                new Vector3((float)at[0], (float)at[1], (float)at[2]),
                new Quaternion((float)turn[0], (float)turn[1], (float)turn[2], (float)turn[3]),
                Vector3.one
            );
            placed[go.transform] = matrix;
            if (CrossingAccess.MeshContainer(go.GetComponent<TrackCurveMeshBuilder>()) is var mesh && mesh != null)
                placed[mesh] = matrix;
        }
        return placed;
    }

    bool AddUngeneratedPad(TrackCurveMeshBuilder pad, Matrix4x4 frame, GameObject ghost)
    {
        try
        {
            var container = CrossingAccess.MeshContainer(pad);
            if (container == null || container.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh != null))
                return false;
            var profile = CrossingAccess.MeshProfile(pad);
            if (profile == null)
                return false;
            var filter = profile.meshFilter;
            if (filter == null)
                return false;
            var shape = filter.sharedMesh;
            if (shape == null)
                return false;
            var curves = CrossingAccess.GetCurves(pad);
            if (curves == null || curves.Count == 0)
                return false;
            var offset = -SceneCoordinates.MapPosition(pad.transform);
            for (var i = 0; i < curves.Count; i++)
                curves[i] = curves[i].OffsetBy(offset);
            var mesh = CurveMeshGenerator.GenerateMeshAlongCurves(
                shape,
                curves,
                profile.forwardAxis,
                profile.vertexScale
            );
            if (mesh == null)
                return false;
            generated.Add(mesh);
            mesh.hideFlags = HideFlags.HideAndDontSave;
            var part = new GameObject("Crossing pad ghost") { hideFlags = HideFlags.HideAndDontSave };
            var relative = frame * Matrix4x4.TRS(container.position, Quaternion.identity, container.lossyScale);
            part.transform.SetParent(ghost.transform, false);
            part.transform.localPosition = relative.GetColumn(3);
            part.transform.localRotation = relative.rotation;
            part.transform.localScale = relative.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = filter.GetComponent<MeshRenderer>();
            part.AddComponent<MeshRenderer>().sharedMaterial = look != null ? look.sharedMaterial : null;
            return true;
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The placing ghost couldn't build the crossing pad mesh: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return false;
        }
    }

    static double Reach(GameObject ghost)
    {
        var reach = 0.0;
        for (var i = 0; i < ghost.transform.childCount; i++)
        {
            var at = ghost.transform.GetChild(i).localPosition;
            reach = Math.Max(reach, Math.Sqrt(at.x * at.x + at.z * at.z));
        }
        return reach;
    }

    Mesh MeshFor(Mesh mesh, Renderer renderer)
    {
        if (
            !Lasting
            || (mesh.hideFlags & HideFlags.DontSave) == 0
                && renderer.GetComponentInParent<CurveMeshBuilderBase>(true) == null
        )
            return mesh;
        var copy = UnityEngine.Object.Instantiate(mesh);
        copy.hideFlags = HideFlags.HideAndDontSave;
        generated.Add(copy);
        return copy;
    }

    int Add(GameObject ghost, Transform model, Func<MeshRenderer, bool> keep, Func<MeshRenderer, Matrix4x4> place)
    {
        var farther = new HashSet<Renderer>();
        foreach (var group in model.GetComponentsInChildren<LODGroup>(true))
        foreach (var level in group.GetLODs().Skip(1))
        foreach (var renderer in level.renderers ?? Array.Empty<Renderer>())
            if (renderer != null)
                farther.Add(renderer);
        var count = 0;
        foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null || farther.Contains(renderer) || !keep(renderer))
                continue;
            var filter = renderer.GetComponent<MeshFilter>();
            var mesh = filter == null ? null : filter.sharedMesh;
            if (mesh == null)
                continue;
            var relative = place(renderer);
            var part = new GameObject(renderer.name) { hideFlags = HideFlags.HideAndDontSave };
            part.layer = renderer.gameObject.layer;
            part.transform.SetParent(ghost.transform, false);
            part.transform.localPosition = relative.GetColumn(3);
            part.transform.localRotation = relative.rotation;
            part.transform.localScale = relative.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = MeshFor(mesh, renderer);
            var shown = part.AddComponent<MeshRenderer>();
            shown.sharedMaterials = renderer.sharedMaterials;
            shown.shadowCastingMode = renderer.shadowCastingMode;
            shown.receiveShadows = renderer.receiveShadows;
            count++;
        }
        return count;
    }

    static IEnumerable<PropInstance> Props(GameObject from) =>
        from.GetComponentsInChildren<PropInstance>(true).Where(c => c != null);

    static bool Active(PropInstance prop, Transform source, ICollection<Transform> culled) =>
        prop.enabled && ShownWhenPlaced(prop.transform, source, culled);

    static bool ShownWhenPlaced(Transform t, Transform source, ICollection<Transform> culled) =>
        PlacingGhostRules.ShownWhenPlaced(t, source, at => at.parent, at => at.gameObject.activeSelf, culled);

    static HashSet<Transform> Culled(GameObject from)
    {
        var culled = new HashSet<Transform>();
        foreach (var culler in from.GetComponentsInChildren<GameObjectCuller>(true))
        {
            if (culler == null || culler.gameObjects == null)
                continue;
            foreach (var go in culler.gameObjects)
                if (go != null && go.transform.IsChildOf(from.transform))
                    culled.Add(go.transform);
        }
        foreach (var culler in from.GetComponentsInChildren<SimpleCuller>(true))
            if (culler != null)
                culled.Add(culler.transform);
        return culled;
    }

    static bool ActiveBelow(Transform t, Transform model)
    {
        for (; t != null && t != model; t = t.parent)
            if (!t.gameObject.activeSelf)
                return false;
        return true;
    }

    static bool Unloaded(PropInstance prop)
    {
        try
        {
            return SceneryAccess.PropModel(prop) == null;
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The placing ghost can't read the model of "
                    + prop.name
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return false;
        }
    }

    static bool Shows(MeshRenderer renderer, Transform model) =>
        renderer.enabled && ActiveBelow(renderer.transform, model);

    bool Load(PropInstance prop, Matrix4x4 frame, GameObject ghost)
    {
        try
        {
            var identifier = prop.identifier;
            if (String.IsNullOrEmpty(identifier))
                return false;
            var manager = PropManager.Shared;
            if (manager == null)
                throw new InvalidOperationException("The prop manager is unavailable");
            var definition = SceneryAccess.PropDefinition(prop);
            if (
                definition == null
                && (!manager.TryGetPropDefinition(identifier, prop, out definition) || definition == null)
            )
                return false;
            if (SynchronizationContext.Current == null)
                throw new InvalidOperationException("The model must be loaded on the game's main thread");
            var task = manager.LoadProp(definition.ModelIdentifier, identifier);
            var at = frame * prop.transform.localToWorldMatrix;
            var name = prop.name;
            loading++;
            task.ContinueWith(
                t => Loaded(t, ghost, at, name),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.FromCurrentSynchronizationContext()
            );
            return true;
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The placing ghost can't load the model of "
                    + prop.name
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return false;
        }
    }

    void Loaded(Task<LoadedAssetReference<GameObject>> task, GameObject ghost, Matrix4x4 at, string name)
    {
        if (ghost != null && ReferenceEquals(ghost, root))
            loading--;
        var result = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
        if (result == null)
        {
            PatcherLog.Debug(
                "The placing ghost can't load the model of "
                    + name
                    + ": "
                    + (PatcherLog.Reason(task.Exception, useBaseException: true) ?? "no model was returned")
            );
            return;
        }
        if (ghost == null || !ReferenceEquals(ghost, root))
        {
            try
            {
                result.Dispose();
            }
            catch { }
            return;
        }
        loaded.Add(result);
        try
        {
            var model = result.Asset;
            if (model == null)
                throw new InvalidOperationException("the loaded model is missing");
            var instance = at * Matrix4x4.Scale(model.transform.localScale) * model.transform.worldToLocalMatrix;
            var count = Add(
                ghost,
                model.transform,
                renderer => Shows(renderer, model.transform),
                renderer => instance * renderer.transform.localToWorldMatrix
            );
            HideWhenSmall(ghost);
            if (count == 0)
                PatcherLog.Debug("The model for " + name + " has no mesh for the placing ghost.");
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The placing ghost can't show the model of "
                    + name
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }
}
