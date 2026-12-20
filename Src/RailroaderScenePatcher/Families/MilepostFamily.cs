// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families;

internal sealed class MilepostFamily : TrackMarkerFamily
{
    public override FamilyId FamilyId => FamilyId.Milepost;
    public override bool RegisterEarly => true;
    public override bool MovesGroundMasks => true;

    MilepostFamily(bool checkPrerequisites)
        : base(checkPrerequisites)
    {
        if (checkPrerequisites)
            MilepostAccess.RequireCompatibleMilePost();
    }

    internal static new MilepostFamily Descriptor() => new MilepostFamily(checkPrerequisites: false);

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context)
    {
        var world = new MilepostFamily(checkPrerequisites: true) { KnownReferrers = context.KnownReferrers };
        return new MilepostScene(world, world.ReadMilepost, Capability.Unchecked, context.GroundMasks);
    }

    public override void Observe(
        Component target,
        FamilyObservationContext context,
        FamilyObservationDetails details
    ) =>
        ObserveMarkerRefusal(
            target.gameObject,
            context,
            details,
            "You can't edit mileposts",
            ObjectOperations.MilepostOperations,
            (g, refs, setups) => MilepostRefusal(g, refs, setups)
        );

    protected override bool Belongs(GameObject g) => g.GetComponent<MilePost>() != null;

    public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
        Markers(identity, Belongs, MilepostScene.Component);

    public override bool StillIdentifies(object target, TargetIdentity identity)
    {
        var g = target as GameObject;
        return g != null
            && identity.Component == MilepostScene.Component
            && Loaded(g)
            && g.scene.name == identity.Scene
            && g.GetComponent<MilePost>() != null
            && SceneHierarchy.PathOf(g.transform) == identity.Path;
    }

    public override string? PatternProblem(object target) =>
        MarkerCheckReadiness(target as GameObject)
        ?? MilepostRefusal(
            target as GameObject,
            CurrentReferrers(),
            SetupHolders(),
            availableForCheck: VisibleForCheck(target as GameObject)
        )?.Detail;

    public override string? PlacementProblem(object target) =>
        MilepostRefusal(target as GameObject, null, null, true)?.Detail;

    internal static Refusal? MilepostRefusal(
        GameObject? go,
        ReferenceScan? references,
        HolderIndex? setups,
        bool placementOnly = false,
        bool availableForCheck = false
    )
    {
        if (go == null || !availableForCheck && !Loaded(go))
            return new Refusal(RefusalCode.Scene, "This object is not loaded, so you can't edit its milepost");
        var components = go.GetComponents<Component>();
        if (SceneHierarchy.MissingScript(components))
            return new Refusal(RefusalCode.Structure, "The milepost object is missing a script");
        var posts = go.GetComponents<MilePost>();
        if (posts.Length != 1)
            return new Refusal(
                RefusalCode.Structure,
                posts.Length == 0
                    ? "The object has no milepost component"
                    : "The object has more than one milepost component"
            );
        var markers = go.GetComponents<TrackMarker>();
        if (markers.Length != 1)
            return new Refusal(
                RefusalCode.Structure,
                markers.Length == 0 ? "The milepost has no track marker" : "The milepost has more than one track marker"
            );
        if (go.GetComponent<TrackCurveMeshBuilder>() != null)
            return new Refusal(
                RefusalCode.Structure,
                "The milepost also builds a crossing pad. The patcher can't edit an object that does both"
            );
        if (go.GetComponent<TextSynchronizer>() == null)
            return new Refusal(RefusalCode.Structure, "The milepost has no text synchronizer");
        var m = markers[0];
        if (m.type != TrackMarkerType.Generic)
            return new Refusal(
                RefusalCode.Structure,
                "You can edit a milepost only if it has a Generic track marker. This marker is " + m.type
            );
        var milepost = posts[0];
        return ConsumersRefusal(
            go,
            m,
            references,
            setups,
            (owner, field) =>
                owner is Component c
                && c.gameObject == go
                && ((c is TrackRelativePosition && field == "_marker") || ReferenceEquals(c, milepost)),
            placementOnly,
            listener =>
                ReferenceEquals(listener.Target, milepost) && listener.Method.Name == "TrackMarkerOnOnLocationChanged"
        );
    }

    MilepostState ReadMilepost(object target)
    {
        var go = (GameObject)target;
        var component = go.GetComponent<MilePost>();
        if (component == null)
            throw new InvalidOperationException("The object no longer has a milepost component");
        var name = component.prefix;
        var cache = MilepostAccess.OriginMilePosts();
        var cached = false;
        MilepostOrigin? cachedOrigin = null;
        if (cache != null && name != null && cache.Contains(name))
        {
            cached = true;
            if (cache[name] is Component held && held != null)
                cachedOrigin = new MilepostOrigin(held, SceneHierarchy.Label(held.gameObject));
        }
        var synchronizer = go.GetComponent<TextSynchronizer>();
        return new MilepostState(
            name,
            component.origin,
            component.mileage,
            synchronizer == null ? null : synchronizer.text,
            Rendered(go),
            Model(go),
            cached,
            cachedOrigin,
            go.activeInHierarchy
        );
    }

    static string Rendered(GameObject go) =>
        String.Join("|", go.GetComponentsInChildren<TMPro.TMP_Text>(true).Select(t => t.text));

    static string Model(GameObject go)
    {
        var text = new StringBuilder();
        foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true).Where(f => !IsText(f.gameObject)))
            text.Append(SceneHierarchy.PathOf(filter.transform))
                .Append('=')
                .Append(
                    filter.sharedMesh == null
                        ? "none"
                        : filter.sharedMesh.GetInstanceID().ToString(CultureInfo.InvariantCulture)
                )
                .Append(';');
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true).Where(r => !IsText(r.gameObject)))
            text.Append(SceneHierarchy.PathOf(renderer.transform))
                .Append(':')
                .Append(
                    String.Join(
                        ",",
                        renderer.sharedMaterials.Select(m =>
                            m == null ? "none" : m.GetInstanceID().ToString(CultureInfo.InvariantCulture)
                        )
                    )
                )
                .Append(';');
        return text.ToString();
    }

    static bool IsText(GameObject g) =>
        g.GetComponent<TMPro.TMP_Text>() != null || g.GetComponent<TMPro.TMP_SubMesh>() != null;
}
