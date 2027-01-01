// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Effects;
using Game;
using Game.Mow;
using Game.Progression;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class ModObjectWorld : ModObjectHost
{
    internal CrossingPadWorld? PadWorld { get; set; }
    public override bool SupportsSources => true;
    public override bool SupportsPads => true;
    public override bool SupportsMasts => true;
    public override bool SupportsNames => true;

    sealed class Index
    {
        internal readonly HashSet<GameObject> Standing = new HashSet<GameObject>();
        internal readonly HashSet<GameObject> BridgeCopies = new HashSet<GameObject>();
        internal readonly HashSet<TrackMarker> CrossingSigns = new HashSet<TrackMarker>();
        internal readonly Dictionary<GameObject, GameObject> Sources = new Dictionary<GameObject, GameObject>();
        internal readonly Dictionary<GameObject, string> PathNames = new Dictionary<GameObject, string>();
    }

    static Index? loaded;
    readonly Index index = new Index();
    readonly Dictionary<GameObject, GameObject> mastControllers = new Dictionary<GameObject, GameObject>();

    internal ModObjectWorld() => Enter();

    internal void Enter() => loaded = index;

    internal void Leave()
    {
        if (ReferenceEquals(loaded, index))
            loaded = null;
    }

    internal static void WorldUnloaded() => loaded = null;

    internal static bool IsModObject(GameObject go) => go != null && loaded?.Standing.Contains(go) == true;

    internal static bool IsBridgeCopy(GameObject go) => IsModObject(go) && loaded?.BridgeCopies.Contains(go) == true;

    internal static bool IsCrossingSignWithoutTrack(TrackMarker marker) =>
        loaded?.CrossingSigns.Contains(marker) == true
        && String.IsNullOrEmpty(TrackMarkerAccess.SerializedLocation(marker).segmentId);

    internal static GameObject? SourceOf(GameObject go) =>
        go != null && loaded != null && loaded.Sources.TryGetValue(go, out var source) && source != null
            ? source
            : null;

    void Record(GameObject made, GameObject from)
    {
        foreach (var gone in index.Sources.Keys.Where(go => go == null).ToArray())
            index.Sources.Remove(gone);
        var source = SourceOf(from);
        index.Sources[made] = source != null ? source : from;
    }

    internal static bool Within(GameObject go)
    {
        for (var t = go == null ? null : go.transform; t != null; t = t.parent)
            if (loaded?.Standing.Contains(t.gameObject) == true)
                return true;
        return false;
    }

    internal static string PathName(Transform t) =>
        loaded is { PathNames.Count: not 0 } && loaded.PathNames.TryGetValue(t.gameObject, out var name)
            ? name
            : t.name;

    public override void Name(object modObject, string? name)
    {
        var made = modObject as GameObject;
        if (made == null || !index.Standing.Contains(made))
            throw new InvalidOperationException("The patcher can only rename a mod object it built.");
        index.PathNames.Keys.Where(go => go == null).ToList().ForEach(go => index.PathNames.Remove(go));
        if (!index.PathNames.TryGetValue(made, out var pathName))
            pathName = made.name;
        if (name == null || name == pathName)
        {
            index.PathNames.Remove(made);
            made.name = pathName;
        }
        else
        {
            index.PathNames[made] = pathName;
            made.name = name;
        }
        NativeSceneObjects.Invalidate();
    }

    public override string? NameOf(object modObject)
    {
        var made = modObject as GameObject;
        return made != null ? made.name : null;
    }

    static GameObject? holder;

    static Transform Holder()
    {
        var root = holder;
        if (root == null)
        {
            root = new GameObject("CrankyAnt Scene Patcher mod object build") { hideFlags = HideFlags.HideAndDontSave };
            holder = root;
            root.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(root);
        }
        return root.transform;
    }

    static float Checked(double value) =>
        Math.Abs(value) <= Single.MaxValue && !Double.IsNaN(value)
            ? (float)value
            : throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");

    public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId) =>
        Build(identity, source, placement, markerId, Array.Empty<string>());

    static List<TrackMarker> Pads(GameObject crossing) =>
        crossing
            .GetComponentsInChildren<TrackMarker>(true)
            .Where(m => m != null && m.gameObject != crossing && IsPad(m))
            .ToList();

    static List<TrackMarker> Signs(GameObject crossing) =>
        crossing
            .GetComponentsInChildren<TrackMarker>(true)
            .Where(m => m != null && m.gameObject != crossing && NativeSceneObjects.WhistleSign(m.gameObject))
            .ToList();

    internal static GameObject? CrossingOfSign(GameObject go)
    {
        var parent = go == null ? null : go.transform.parent;
        return go != null && parent != null && IsModObject(parent.gameObject) && NativeSceneObjects.WhistleSign(go)
            ? parent.gameObject
            : null;
    }

    static bool IsPad(TrackMarker marker) => marker.GetComponent<TrackCurveMeshBuilder>() != null;

    public override IReadOnlyList<object> PartMarkers(object source) =>
        source is GameObject go && go != null
            ? Pads(go).Select(m => (object)m.gameObject).ToArray()
            : Array.Empty<object>();

    public override IReadOnlyList<object> WhistleSigns(object crossing) =>
        crossing is GameObject go && go != null
            ? Signs(go).Select(m => (object)m.gameObject).ToArray()
            : Array.Empty<object>();

    public override string? PartPath(object holder, object part)
    {
        if (holder is not GameObject root || root == null || part is not GameObject pad || pad == null)
            return null;
        var above = SceneHierarchy.PathOf(root.transform);
        var path = SceneHierarchy.PathOf(pad.transform);
        return pad.transform.IsChildOf(root.transform) && path.StartsWith(above + "/", StringComparison.Ordinal)
            ? path.Substring(above.Length + 1)
            : null;
    }

    public override double[] PlacedPadPosition(object crossing, object pad, Placement placement)
    {
        var root = ((GameObject)crossing).transform;
        var relative = Quaternion.Inverse(root.rotation) * (((GameObject)pad).transform.position - root.position);
        var rotation = CopyRotation(placement);
        var offset = rotation * relative;
        return new[]
        {
            placement.Position[0] + offset.x,
            placement.Position[1] + offset.y,
            placement.Position[2] + offset.z,
        };
    }

    static Quaternion CopyRotation(Placement placement) =>
        new Quaternion(
            Checked(placement.Rotation[0]),
            Checked(placement.Rotation[1]),
            Checked(placement.Rotation[2]),
            Checked(placement.Rotation[3])
        );

    public override object BuildPad(
        TargetIdentity identity,
        object source,
        Placement placement,
        string id,
        TrackLocation location
    ) => Build(identity, source, placement, id, Array.Empty<string>(), null, Array.Empty<string>(), location);

    public override object BuildCrossing(
        TargetIdentity identity,
        object source,
        Placement placement,
        IReadOnlyList<string> ids,
        IReadOnlyList<TrackLocation>? locations,
        IReadOnlyList<string> whistleSignIds
    ) => Build(identity, source, placement, null, ids, locations, whistleSignIds);

    public override IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers()
    {
        var controllers = Resources
            .FindObjectsOfTypeAll<GradeCrossingController>()
            .Where(c => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded)
            .Select(c => c.gameObject)
            .Distinct()
            .GroupBy(go => (Scene: go.scene.name, Path: SceneHierarchy.PathOf(go.transform)));
        foreach (var group in controllers)
        {
            var count = group.Count();
            foreach (var go in group)
            {
                var key = count > 1 ? TargetKeyCache.Of(go) : null;
                var identity = TargetKeys.For(
                    group.Key.Scene,
                    group.Key.Path,
                    CrossingCoverageScene.ComponentType,
                    key?.MarkerId,
                    key?.MapPosition,
                    count,
                    CrossingCoverageScene.Structure
                );
                var position = SceneCoordinates.MapPosition(go.transform);
                yield return (identity, new double[] { position.x, position.y, position.z });
            }
        }
    }

    public override object BuildMast(TargetIdentity identity, object source, Placement placement, object destination)
    {
        var from = source as GameObject;
        var controller = destination as GameObject;
        if (controller == null || controller.GetComponents<GradeCrossingController>().Length != 1)
            throw new InvalidOperationException("The recorded crossing controller is unavailable.");
        var problem = CrossingEquipmentWorld.MastProblem(from);
        if (problem != null)
            throw new InvalidOperationException(problem);
        if (from == null)
            throw new InvalidOperationException("The source of this mod object is not a scene object.");
        if (SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Count != 0)
            throw new InvalidOperationException(ModObjects.Taken);
        var map = new Vector3(
            Checked(placement.Position[0]),
            Checked(placement.Position[1]),
            Checked(placement.Position[2])
        );
        var at = SceneCoordinates.ToScene(map, SceneCoordinates.MovesWithOrigin(controller.transform));
        var made = UnityEngine.Object.Instantiate(from, Holder(), true);
        try
        {
            made.name = ModObjects.NameOf(identity.Path);
            Prepare(from, made);
            made.SetActive(false);
            if (made.scene != controller.scene)
            {
                made.transform.SetParent(null, true);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(made, controller.scene);
            }
            made.transform.SetParent(controller.transform, true);
            made.transform.SetPositionAndRotation(at, CopyRotation(placement));
            if (
                made.scene.name != identity.Scene
                || SceneHierarchy.PathOf(made.transform) != identity.Path
                || CrossingEquipmentWorld.ControllerOf(made) != controller
            )
                throw new InvalidOperationException("The mod object didn't join the recorded crossing controller.");
            problem = CrossingEquipmentWorld.MastProblem(made);
            if (problem != null)
                throw new InvalidOperationException(problem);
            made.SetActive(GroupWorld.RegisterCrossingMast(controller, made));
            Physics.SyncTransforms();
            index.Standing.RemoveWhere(go => go == null);
            index.Standing.Add(made);
            Record(made, from);
            foreach (var retired in mastControllers.Keys.Where(go => go == null).ToArray())
                mastControllers.Remove(retired);
            mastControllers.Add(made, controller);
            CrossingMastBells.Register(made, controller);
            NativeSceneObjects.Invalidate();
            return made;
        }
        catch
        {
            GroupWorld.UnregisterCrossingMast(controller, made);
            Remove(made);
            throw;
        }
    }

    public override object Build(
        TargetIdentity identity,
        object source,
        Placement placement,
        string? markerId,
        IReadOnlyList<string> partMarkerIds
    ) => Build(identity, source, placement, markerId, partMarkerIds, null, Array.Empty<string>());

    GameObject Build(
        TargetIdentity identity,
        object source,
        Placement placement,
        string? markerId,
        IReadOnlyList<string> partMarkerIds,
        IReadOnlyList<TrackLocation>? locations,
        IReadOnlyList<string> whistleSignIds,
        TrackLocation? padLocation = null
    )
    {
        var from = source as GameObject;
        if (from == null)
            throw new InvalidOperationException("The source of this mod object is not a scene object.");
        if (
            placement?.Position == null
            || placement.Rotation == null
            || placement.Position.Length != 3
            || placement.Rotation.Length != 4
        )
            throw new InvalidOperationException(ModObjects.NeedsPlacement);
        if (SceneHierarchy.LoadedAt(identity.Scene, identity.Path).Count != 0)
            throw new InvalidOperationException(ModObjects.Taken);
        var within = ModObjects.ParentOf(identity.Path);
        var parent = from.transform.parent;
        while (parent != null && SceneHierarchy.PathOf(parent) != within)
            parent = parent.parent;
        var above = parent == null ? null : SceneHierarchy.PathOf(parent);
        if (from.scene.name != identity.Scene || above != within)
            throw new InvalidOperationException(
                "The target path must place the mod object directly below one of the objects above its source, in the same scene. "
                    + ModObjects.TargetShape
            );
        var name = above == null ? identity.Path : identity.Path.Substring(above.Length + 1);
        var map = new Vector3(
            Checked(placement.Position[0]),
            Checked(placement.Position[1]),
            Checked(placement.Position[2])
        );
        var rotation = CopyRotation(placement);
        var bridge = identity.Structure == BridgeScene.Structure;
        var scene = SceneCoordinates.ToScene(
            map,
            SceneCoordinates.MovesWithOrigin(parent != null ? parent : from.transform)
        );
        GameObject? made = null;
        try
        {
            made = UnityEngine.Object.Instantiate(from, Holder(), true);
            made.name = name;
            made.transform.SetPositionAndRotation(scene, rotation);
            if (!made.activeSelf)
                made.SetActive(true);
            var bell = SourceBell(from, made);
            Prepare(from, made);
            StandAlone(made, bell, partMarkerIds ?? Array.Empty<string>(), whistleSignIds);
            index.CrossingSigns.RemoveWhere(sign => sign == null);
            if (whistleSignIds.Count != 0)
                index.CrossingSigns.UnionWith(Signs(made));
            var boundPads = new List<TrackMarker>();
            if (locations != null)
            {
                var pads = Pads(made);
                for (var i = 0; i < pads.Count; i++)
                    if (BindPad(pads[i].gameObject, locations[i]))
                        boundPads.Add(pads[i]);
            }
            OwnGlobalIds(made, identity.Path);
            if (markerId != null)
            {
                var marker = made.GetComponent<TrackMarker>();
                if (marker == null)
                    throw new InvalidOperationException(
                        "The source of this mod object has no track marker for its marker ID."
                    );
                marker.id = markerId;
                if (IsPad(marker))
                {
                    ClearPadMesh(marker);
                    if (padLocation != null)
                        BindPad(made, padLocation);
                    else
                        NativeMarkerLocation.Clear(marker);
                }
            }
            made.transform.SetParent(parent, true);
            if (parent == null)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(made, from.scene);
            foreach (var pad in boundPads)
            {
                var padWorld = PadWorld ?? throw new InvalidOperationException(ModObjects.Unavailable);
                padWorld.Generate(pad.gameObject);
                if (!padWorld.Geometry(pad.gameObject).Generated)
                    throw new InvalidOperationException(
                        "The game couldn't build a crossing pad at its track location."
                    );
            }
            Physics.SyncTransforms();
            if (SceneHierarchy.PathOf(made.transform) != identity.Path)
                throw new InvalidOperationException(
                    "The mod object ended up at a different scene path than requested."
                );
            index.Standing.RemoveWhere(go => go == null);
            index.Standing.Add(made);
            Record(made, from);
            if (bridge)
            {
                index.BridgeCopies.RemoveWhere(go => go == null);
                index.BridgeCopies.Add(made);
            }
            NativeSceneObjects.Invalidate();
            return made;
        }
        catch
        {
            if (made != null)
            {
                made.SetActive(false);
                UnityEngine.Object.Destroy(made);
            }
            throw;
        }
    }

    bool BindPad(GameObject pad, TrackLocation location)
    {
        var world = PadWorld ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var lengths = world.SegmentLengths(location.Segment);
        if (TrackLocationRule.Problem(location, lengths) != null)
        {
            world.SetLocation(pad, location);
            return false;
        }
        var fromA = location.End == "a" ? location.Distance : lengths[0] - location.Distance;
        world.SetLocation(
            pad,
            TrackLocationRule.InGame(PadDistance.Along(location.Segment, fromA, lengths[0]), lengths)
        );
        return true;
    }

    public override string? BuildOf(object source)
    {
        var from = source as GameObject;
        if (from == null)
            return null;
        try
        {
            var text = new StringBuilder();
            var count = Describe(from.transform, 0, text);
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
                return BuildVersion
                    + count.ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + BitConverter.ToString(digest, 0, 16).Replace("-", "").ToLowerInvariant();
            }
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "Couldn't read the model and build of the mod object's source: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return null;
        }
    }

    const string BuildVersion = "v1:";

    static int Describe(Transform t, int depth, StringBuilder text)
    {
        text.Append(depth).Append('|');
        var prop = false;
        foreach (var component in t.GetComponents<Component>())
        {
            if (component == null)
            {
                text.Append("?;");
                continue;
            }
            var type = component.GetType().FullName;
            text.Append(type);
            if (component is MeshFilter filter)
                text.Append('=').Append(AssetName(filter.sharedMesh));
            else if (component is SkinnedMeshRenderer skinned)
                text.Append('=').Append(AssetName(skinned.sharedMesh));
            if (component is Renderer renderer)
            {
                text.Append('=');
                foreach (var material in renderer.sharedMaterials)
                    text.Append(AssetName(material)).Append(',');
            }
            if (component is PropInstance propInstance)
            {
                prop = true;
                text.Append('=').Append(propInstance.identifier);
            }
            text.Append(';');
        }
        text.Append('\n');
        var count = 1;
        if (!prop)
            for (var i = 0; i < t.childCount; i++)
                if (!MadeWhileRunning(t.GetChild(i)))
                    count += Describe(t.GetChild(i), depth + 1, text);
        return count;
    }

    static string AssetName(UnityEngine.Object asset)
    {
        if (asset == null)
            return "";
        if (asset is Mesh && (asset.hideFlags & HideFlags.DontSave) != 0)
            return "runtime";
        var name = asset.name ?? "";
        const string Instance = " (Instance)";
        while (name.EndsWith(Instance, StringComparison.Ordinal))
            name = name.Substring(0, name.Length - Instance.Length);
        return name;
    }

    static bool MadeWhileRunning(Transform child)
    {
        var go = child.gameObject;
        if ((go.hideFlags & HideFlags.DontSave) != 0)
            return true;
        var parent = child.parent;
        var controller = parent == null ? null : parent.GetComponent<GradeCrossingController>();
        if (controller == null)
            return false;
        var player = CrossingAccess.BellPlayer(controller);
        return player != null && player.gameObject == go;
    }

    static int Size(Transform t, Dictionary<Transform, int> sizes)
    {
        var count = 1;
        var prop = t.GetComponent<PropInstance>() != null;
        for (var i = 0; i < t.childCount; i++)
        {
            var below = Size(t.GetChild(i), sizes);
            if (!prop && !MadeWhileRunning(t.GetChild(i)))
                count += below;
        }
        sizes[t] = count;
        return count;
    }

    public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build)
    {
        if (source == null || build == null || !build.StartsWith(BuildVersion, StringComparison.Ordinal))
            return Array.Empty<SourceInstance>();
        var sizeText = build.Substring(BuildVersion.Length).Split(':')[0];
        if (!Int32.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
            return Array.Empty<SourceInstance>();
        return Loaded(source, (go, objects) => objects == size && BuildOf(go) == build);
    }

    public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) =>
        source == null ? Array.Empty<SourceInstance>() : Loaded(source, (go, objects) => true);

    static SourceInstance[] Loaded(TargetIdentity source, Func<GameObject, int, bool> keep)
    {
        var found = new List<KeyValuePair<Transform, string>>();
        var component = SceneryAccess.ResolveComponentType(source.Component);
        if (component == null)
            return Array.Empty<SourceInstance>();
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (!loaded.IsValid() || !loaded.isLoaded || loaded.name != source.Scene)
                continue;
            var sizes = new Dictionary<Transform, int>();
            foreach (var root in loaded.GetRootGameObjects())
                if (root != null)
                    Size(root.transform, sizes);
            foreach (var pair in sizes)
            {
                var go = pair.Key.gameObject;
                if (go.GetComponent(component) == null || IsModObject(go))
                    continue;
                var path = SceneHierarchy.PathOf(pair.Key);
                if (ModObjects.Within(path) || !NativeSceneObjects.InScope(go) || !keep(go, pair.Value))
                    continue;
                found.Add(new KeyValuePair<Transform, string>(pair.Key, path));
            }
        }
        return found
            .OrderBy(p => p.Value, StringComparer.Ordinal)
            .ThenBy(p => p.Key.GetSiblingIndex())
            .Select(p => new SourceInstance(p.Value, p.Key.gameObject))
            .ToArray();
    }

    static void ClearPadMesh(TrackMarker marker) =>
        CrossingPadWorld.ClearMesh(marker.GetComponent<TrackCurveMeshBuilder>());

    static Transform? TwinOf(Transform root, Transform item, Transform copy)
    {
        var steps = new List<int>();
        for (var t = item; t != root; t = t.parent)
        {
            if (t == null)
                return null;
            steps.Add(t.GetSiblingIndex());
        }
        var at = copy;
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            if (steps[i] >= at.childCount)
                return null;
            at = at.GetChild(steps[i]);
        }
        return at;
    }

    static GameObject? SourceBell(GameObject from, GameObject made)
    {
        var controller = from.GetComponent<GradeCrossingController>();
        if (controller == null)
            return null;
        var player = CrossingAccess.BellPlayer(controller);
        if (player == null || !player.transform.IsChildOf(from.transform) || player.transform == from.transform)
            return null;
        var twin = TwinOf(from.transform, player.transform, made.transform);
        return twin == null || twin.name != player.name ? null : twin.gameObject;
    }

    internal static List<GameObject> NotHeld(GameObject root, bool includePadMeshes = false)
    {
        var left = new List<GameObject>();
        if (root == null)
            return left;
        var markers = root.GetComponentsInChildren<TrackMarker>(true).Where(m => m != null).ToArray();
        var pads = markers.Where(IsPad).ToArray();
        if (root.GetComponent<GradeCrossingController>() == null && pads.Length == 0)
            return left;
        foreach (var marker in markers)
            if (marker.gameObject != root && !IsPad(marker) && !NativeSceneObjects.WhistleSign(marker.gameObject))
                left.Add(marker.gameObject);
        foreach (var node in root.GetComponentsInChildren<Transform>(true))
            if (node != root.transform && ModObjects.IsRootPath(node.name))
                left.Add(node.gameObject);
        if (includePadMeshes)
            return left;
        foreach (var pad in pads)
        {
            var builder = pad.GetComponent<TrackCurveMeshBuilder>();
            var container = CrossingAccess.MeshContainer(builder);
            if (container != null)
                for (var child = 0; child < container.childCount; child++)
                    left.Add(container.GetChild(child).gameObject);
        }
        return left;
    }

    static void StandAlone(
        GameObject made,
        GameObject? sourceBell,
        IReadOnlyList<string> partMarkerIds,
        IReadOnlyList<string> whistleSignIds
    )
    {
        var controller = made.GetComponent<GradeCrossingController>();
        if (controller == null && Pads(made).Count == 0)
        {
            if (partMarkerIds.Count != 0)
                throw new InvalidOperationException(ModObjects.PartMarkerIdCount(0, partMarkerIds.Count));
            return;
        }
        if (controller != null)
            controller.circuitSets = new List<GradeCrossingController.CircuitSet>();
        var leaving = new List<GameObject>();
        foreach (var span in made.GetComponentsInChildren<TrackSpan>(true))
        {
            var go = span.gameObject;
            if (go == made || go.transform.childCount != 0 || go.GetComponents<Component>().Length != 2)
                UnityEngine.Object.DestroyImmediate(span);
            else
                leaving.Add(go);
        }
        leaving.AddRange(NotHeld(made));
        var signs = Signs(made);
        if (whistleSignIds.Count == 0)
            leaving.AddRange(signs.Select(sign => sign.gameObject));
        else if (signs.Count != whistleSignIds.Count)
            throw new InvalidOperationException(ModObjects.WhistleSignMarkerIdCount(signs.Count, whistleSignIds.Count));
        if (sourceBell != null)
            leaving.Add(sourceBell);
        foreach (var go in leaving)
            if (go != null)
                UnityEngine.Object.DestroyImmediate(go);
        foreach (var culler in made.GetComponentsInChildren<GameObjectCuller>(true))
            culler.gameObjects?.RemoveAll(item => item == null);
        var pads = Pads(made);
        if (pads.Count != partMarkerIds.Count)
            throw new InvalidOperationException(ModObjects.PartMarkerIdCount(pads.Count, partMarkerIds.Count));
        for (var i = 0; i < pads.Count; i++)
        {
            if (!pads[i].gameObject.activeSelf)
                pads[i].gameObject.SetActive(true);
            pads[i].id = partMarkerIds[i];
            NativeMarkerLocation.Clear(pads[i]);
            ClearPadMesh(pads[i]);
        }
        for (var i = 0; i < whistleSignIds.Count; i++)
        {
            if (!signs[i].gameObject.activeSelf)
                signs[i].gameObject.SetActive(true);
            signs[i].id = whistleSignIds[i];
            NativeMarkerLocation.Clear(signs[i]);
        }
    }

    static void OwnGlobalIds(GameObject made, string path)
    {
        foreach (var global in made.GetComponentsInChildren<GlobalKeyValueObject>(true))
            global.globalObjectId = ModObjects.OwnGlobalId(global.globalObjectId, path);
    }

    const string OriginTargetType = "Helpers.WorldTransformerTarget";

    static void Prepare(GameObject from, GameObject made)
    {
        var sources = from.GetComponentsInChildren<Component>(true);
        var copies = made.GetComponentsInChildren<Component>(true);
        var paired = sources.Length == copies.Length;
        for (var i = 0; paired && i < sources.Length; i++)
            paired =
                (sources[i] == null) == (copies[i] == null)
                && (sources[i] == null || sources[i].GetType() == copies[i].GetType());
        Component? Twin(Component? source)
        {
            var at = paired && source != null ? Array.IndexOf(sources, source) : -1;
            return at < 0 ? null : copies[at];
        }
        void Step(string what, Action run)
        {
            try
            {
                run();
            }
            catch (Exception e)
            {
                PatcherLog.Debug(
                    "The patcher couldn't prepare this mod object ("
                        + what
                        + "): "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
        string? TypeOf(Component? component) => component == null ? null : component.GetType().FullName;
        Step("hidden members", () =>
        {
            for (var i = 0; paired && i < copies.Length; i++)
                if (copies[i] != null)
                    HiddenMembers.ShowCopy(sources[i], copies[i]);
        });
        Step("renderer cullers", () =>
        {
            void Restore(RendererCuller culler)
            {
                var held = CullingAccess.Renderers(culler);
                if (held == null)
                    return;
                foreach (var renderer in held)
                    if (Twin(renderer) is Renderer twin)
                        twin.enabled = true;
            }
            for (var i = 0; i < copies.Length; i++)
            {
                if (!(copies[i] is RendererCuller))
                    continue;
                if (paired)
                    Restore((RendererCuller)sources[i]);
                else
                    foreach (var renderer in copies[i].GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = true;
            }
            if (paired)
                for (var parent = from.transform.parent; parent != null; parent = parent.parent)
                    foreach (var culler in parent.GetComponents<RendererCuller>())
                        Restore(culler);
        });
        Step("object cullers", () =>
        {
            foreach (var culler in copies)
            {
                if (culler is GameObjectCuller switcher && switcher.gameObjects != null)
                    foreach (var switched in switcher.gameObjects)
                        if (switched != null && switched.transform.IsChildOf(made.transform))
                            switched.SetActive(true);
                if (culler is SimpleCuller)
                    culler.gameObject.SetActive(true);
            }
        });
        Step("night lights", () =>
        {
            for (var i = 0; paired && i < copies.Length; i++)
            {
                if (!(copies[i] is NightLightController copyLight) || !(sources[i] is NightLightController sourceLight))
                    continue;
                var light = copyLight.light;
                if (light != null && SceneryAccess.TryLightIntensityMultiplier(sourceLight, out var full))
                    light.intensity = full;
            }
        });
        Step("game roles", () =>
        {
            foreach (var copy in copies)
                SceneryAccess.ClearNotCopiedRoleFlags(copy);
        });
        Step("origin targets", () =>
        {
            foreach (var target in copies)
                if (TypeOf(target) == OriginTargetType)
                    UnityEngine.Object.DestroyImmediate(target);
        });
        Step("prop instances", () =>
        {
            for (var i = 0; i < copies.Length; i++)
            {
                if (!(copies[i] is PropInstance copyProp))
                    continue;
                if (paired && sources[i] is PropInstance sourceProp)
                    copyProp.PlacementStyles = sourceProp.PlacementStyles;
                var prop = copyProp.transform;
                for (var child = prop.childCount - 1; child >= 0; child--)
                    UnityEngine.Object.DestroyImmediate(prop.GetChild(child).gameObject);
            }
        });
        GameObject? CopyOf(GameObject source)
        {
            var copy = Twin(source.transform);
            return copy != null ? copy.gameObject : null;
        }
        StandBuilt(from, made, CopyOf);
    }

    static void StandBuilt(GameObject from, GameObject made, Func<GameObject, GameObject?> twin)
    {
        GameObject? Copied(GameObject? target, bool inside)
        {
            if (target == null)
                return null;
            if (inside)
                return target.transform.IsChildOf(made.transform) ? target : null;
            if (!target.transform.IsChildOf(from.transform))
                return null;
            var copy = twin(target);
            if (copy == null)
                throw new InvalidOperationException("Couldn't find a match for " + target.name + " in the mod object.");
            return copy;
        }
        void Set(IEnumerable<GameObject>? list, bool inside, bool active)
        {
            if (list == null)
                return;
            foreach (var item in list)
            {
                var copy = Copied(item, inside);
                if (copy != null)
                    copy.SetActive(active);
            }
        }
        IEnumerable<T> Switches<T>(bool inside)
            where T : Component =>
            inside
                ? made.GetComponentsInChildren<T>(true)
                : Resources
                    .FindObjectsOfTypeAll<T>()
                    .Where(c =>
                        c != null
                        && c.gameObject.scene.IsValid()
                        && c.gameObject.scene.isLoaded
                        && !c.transform.IsChildOf(made.transform)
                    );
        foreach (var inside in new[] { false, true })
        {
            foreach (var controller in Switches<TrackConstructionScenery>(inside))
                if (controller.entries != null)
                    foreach (var entry in controller.entries)
                        Set(
                            entry.targets,
                            inside,
                            ConstructionSegmentRule.ShownWhenComplete(
                                SceneryAccess.ConditionOf(entry.condition),
                                (int)entry.trackConstructionState
                            )
                        );
            foreach (var feature in Switches<MapFeature>(inside))
                Set(feature.gameObjectsEnableOnUnlock, inside, true);
            foreach (var controller in Switches<ProgressionEntityObjectController>(inside))
            {
                if (!SceneryAccess.HasProgressionLists)
                    throw new MissingFieldException(
                        typeof(ProgressionEntityObjectController).FullName,
                        "activeOnProgressionEnabled"
                    );
                Set(SceneryAccess.ActiveOnProgressionEnabled(controller), inside, true);
                Set(SceneryAccess.InactiveOnProgressionEnabled(controller), inside, false);
            }
        }
        foreach (var own in Switches<TrackConstructionScenery>(true))
            UnityEngine.Object.DestroyImmediate(own);
        foreach (var own in Switches<MapFeature>(true))
            UnityEngine.Object.DestroyImmediate(own);
        foreach (var own in Switches<ProgressionEntityObjectController>(true))
            UnityEngine.Object.DestroyImmediate(own);
        foreach (var own in Switches<MapObjectActivation>(true))
            UnityEngine.Object.DestroyImmediate(own);
        if (!made.activeSelf)
            made.SetActive(true);
    }

    public override void Remove(object modObject)
    {
        if (modObject is GameObject held)
        {
            index.Standing.Remove(held);
            index.BridgeCopies.Remove(held);
        }
        var made = modObject as GameObject;
        if (made != null)
        {
            index.PathNames.Remove(made);
            index.Sources.Remove(made);
        }
        index.Standing.RemoveWhere(go => go == null);
        if (made == null)
            return;
        if (mastControllers.TryGetValue(made, out var controller))
        {
            CrossingMastBells.Unregister(made, controller);
            GroupWorld.UnregisterCrossingMast(controller, made);
            mastControllers.Remove(made);
        }
        made.SetActive(false);
        made.name = "CrankyAnt Scene Patcher removed mod object";
        made.transform.SetParent(Holder(), true);
        UnityEngine.Object.Destroy(made);
        NativeSceneObjects.Invalidate();
    }
}
