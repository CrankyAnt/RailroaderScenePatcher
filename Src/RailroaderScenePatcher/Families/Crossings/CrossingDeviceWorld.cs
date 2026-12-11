// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Audio;
using Helpers.Culling;
using KeyValue.Runtime;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RollingStock.Controls;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class CrossingDeviceWorld : GroupWorldAdapter {
    static readonly string[]? keys = CrossingAccess.EquipmentKeys;
    static readonly string? missingMembers = CrossingAccess.EquipmentUnavailable();
    readonly bool bells;
    readonly Action<GameObject?>? reconfigureBell;
    internal CrossingDeviceWorld(GroupWorld groups, bool bells, Action<GameObject?>? reconfigureBell = null, string? reconfigureUnavailable = null)
        : base(groups) {
        if (missingMembers != null) throw new RefusalException(RefusalCode.Members, "Existing crossing equipment is unavailable: " + missingMembers);
        this.bells = bells; this.reconfigureBell = reconfigureBell;
        if (bells) bellEnableRefusal = reconfigureBell == null ? new Refusal(RefusalCode.GameBuild, "The patcher can't restore the bell sound when you enable the bell in this game build: " + (reconfigureUnavailable ?? "crossing bells are unavailable")) : null;
    }
    static Refusal? bellEnableRefusal = new(RefusalCode.Members, "Existing crossing bells are unavailable");
    static bool Loaded(GameObject? g) => SceneHierarchy.Loaded(g);
    static T[] All<T>(GameObject root) where T : Component => root.GetComponentsInChildren<T>(true).Where(c => c != null).ToArray();
    static bool Inside(GameObject root, GameObject? child) => child != null && child.transform.IsChildOf(root.transform);
    internal static GameObject? ControllerOf(GameObject? go) {
        if (go == null) return null;
        for (var t = go.transform.parent; t != null; t = t.parent) if (t.GetComponent<GradeCrossingController>() != null) return t.gameObject;
        return null;
    }
    internal static bool OnLightObject(Transform at) {
        for (var t = at; t != null && t.GetComponent<GradeCrossingController>() == null; t = t.parent) if (t.GetComponent<KeyValueLampMaterialController>() != null) return true;
        return false;
    }
    static GameObject Device(object target, string noun) {
        var device = target as GameObject;
        if (device == null) throw new InvalidOperationException("The " + noun + " no longer exists");
        return device;
    }
    string DeviceNoun => bells ? "bell" : "mast";

    static MastFacts Facts(GameObject go) {
        var owner = ControllerOf(go);
        KeyValueObject? nearest = null;
        for (var t = go.transform; t != null && nearest == null; t = t.parent) nearest = t.GetComponent<KeyValueObject>();
        var facts = new MastFacts {
            MissingScript = go.GetComponentsInChildren<Component>(true).Any(c => c == null),
            BelowController = owner != null && nearest != null && nearest.gameObject == owner,
            Controllers = All<GradeCrossingController>(go).Length, KeyValueObjects = All<KeyValueObject>(go).Length, Spans = All<TrackSpan>(go).Length, Cullers = All<GameObjectCuller>(go).Length,
            Bells = All<IntegerLoopingPlayer>(go).Length, Rigidbodies = go.GetComponentsInChildren<Rigidbody>(true).Length,
            SharedPath = SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count(held => held != null && (held.GetComponent<KeyValueLampMaterialController>() != null || held.GetComponent<KeyValueBoolAnimator>() != null))
        };
        var lamps = go.GetComponents<KeyValueLampMaterialController>().Where(c => c != null).ToArray();
        foreach (var lamp in lamps) {
            var targets = lamp.targetObjects ?? Array.Empty<GameObject>();
            facts.Lamps.Add(new LampFacts { Name = lamp.name, Key = lamp.key, OutsideTargets = targets.Count(t => t != null && !Inside(go, t)) });
        }
        facts.LampsBelow = lamps.Length == 0 ? 0 : All<KeyValueLampMaterialController>(go).Length - lamps.Length;
        var above = go.transform.parent;
        if (lamps.Length != 0 && above != null && above.gameObject != owner) facts.GatesBeside = All<KeyValueBoolAnimator>(above.gameObject).Count(g => !Inside(go, g.gameObject));
        foreach (var g in All<KeyValueBoolAnimator>(go)) facts.Gates.Add(new GateFacts { Name = g.name, Key = g.key });
        var followers = All<TrackRelativePosition>(go).ToList();
        for (var t = go.transform.parent; t != null && (owner == null || t.gameObject != owner); t = t.parent) followers.AddRange(t.GetComponents<TrackRelativePosition>().Where(c => c != null));
        facts.FollowsTrackGroup = followers.Any(TrackMarkerAccess.FollowsTrackGroup);
        return facts;
    }
    static Refusal? EditingRefusal(GameObject? go) {
        if (missingMembers != null) return new Refusal(RefusalCode.Members, "existing crossing equipment cannot be edited on this game build: " + missingMembers);
        return Loaded(go) ? null : new Refusal(RefusalCode.Scene, "its scene is not loaded");
    }
    internal static Refusal? MastRefusal(GameObject go) => EditingRefusal(go) ?? ExistingEquipmentPattern.MastRefusal(Facts(go), keys ?? Array.Empty<string>());
    internal static string? MastProblem(GameObject? go) => (go == null ? EditingRefusal(go) : MastRefusal(go))?.Detail;
    internal static Refusal? BellRefusal(GameObject go) {
        if (EditingRefusal(go) is { } refusal) return refusal;
        var owner = ControllerOf(go);
        var component = owner == null ? null : owner.GetComponent<GradeCrossingController>();
        var player = go.GetComponent<IntegerLoopingPlayer>();
        return ExistingEquipmentPattern.BellRefusal(new ExistingBellFacts {
            ControllersOwn = component != null && player != null && ReferenceEquals(CrossingAccess.BellPlayer(component), player),
            ControllerActive = component != null && component.isActiveAndEnabled,
            MissingScript = go.GetComponentsInChildren<Component>(true).Any(c => c == null),
            SharedPath = SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count(held => held != null && held.GetComponent<IntegerLoopingPlayer>() != null)
        });
    }
    internal static Refusal? ActivityProblemRefusal(GameObject? go) {
        if (go == null) return null;
        for (var t = go.transform.parent; t != null; t = t.parent) {
            if (GroupWorld.ListedOn(go, t.gameObject)) return new Refusal(RefusalCode.Camera, EditReasons.Camera);
            if (t.GetComponent<GradeCrossingController>() != null) break;
        }
        return go.GetComponent<IntegerLoopingPlayer>() != null ? bellEnableRefusal : null;
    }
    internal static void DescribeMast(GameObject go, FamilyObservationDetails details) {
        if (missingMembers != null) return;
        var lights = All<KeyValueLampMaterialController>(go);
        var gates = All<KeyValueBoolAnimator>(go);
        var lines = lights.Select(l => "Mast light " + l.name + " uses key '" + l.key + "'").Concat(gates.Select(g => "Mast gate " + g.name + " uses key '" + g.key + "'")).ToList();
        var owner = ControllerOf(go);
        if (owner != null) lines.Add("Controlled by crossing controller " + SceneHierarchy.PathOf(owner.transform));
        details.Bindings.AddRange(lines.Select(line => ObservedBinding.Sentence(line)));
        details.MastParts = (lights.Length == 0 ? MastParts.None : MastParts.Lights) | (gates.Length == 0 ? MastParts.None : MastParts.Gate);
    }
    internal static List<string> CullingState(GameObject go) {
        var lines = new List<string>();
        var owner = ControllerOf(go);
        if (owner == null) return lines;
        var handed = GroupWorld.HandedOver();
        for (var t = go.transform; t != null && t.gameObject != owner; t = t.parent) {
            if (handed.Any(item => item.Listed == t.gameObject)) lines.Add("Culling membership: " + SceneHierarchy.PathOf(t) + " was removed from the crossing culler's list and uses separate culling");
            else if (GroupWorld.ListedOn(t.gameObject, owner)) lines.Add("Culling membership: " + SceneHierarchy.PathOf(t) + " is in the crossing culler's list");
        }
        foreach (var region in GroupWorld.OwnSpheres(owner)) {
            var holder = region.Owner as GameObject;
            if (holder == null || !go.transform.IsChildOf(holder.transform)) continue;
            lines.Add("Own culling sphere at " + SceneHierarchy.PathOf(holder.transform) + ": " + (region.Centre == null ? "awaiting registration" : "center " + String.Join(", ", region.Centre.Select(ShownNumber.Text)) + "; radius " + ShownNumber.Text(region.Radius)) + "; shows object: " + region.Shows);
        }
        if (lines.Count == 0) lines.Add("Culling membership: no game culler enables or disables this object or an object above it");
        return lines;
    }
    static Dictionary<Component, GameObject>? controllersBySpan;
    static (int Handle, bool Loaded)[]? controllersBySpanScenes;
    internal static void InvalidateHolders() { controllersBySpan = null; }
    internal static GameObject? HolderOf(Component? heldSpan) {
        if (missingMembers != null || heldSpan == null) return null;
        var scenes = GroupWorld.LoadedScenes();
        if (controllersBySpan == null || controllersBySpanScenes == null || !scenes.SequenceEqual(controllersBySpanScenes)) {
            var found = new Dictionary<Component, GameObject>();
            foreach (var owner in Resources.FindObjectsOfTypeAll<GradeCrossingController>().Where(c => c != null && Loaded(c.gameObject)).OrderBy(c => c.GetInstanceID())) {
                if (owner.circuitSets == null) continue;
                foreach (var set in owner.circuitSets) {
                    if (set == null) continue;
                    if (set.approachA != null && !found.ContainsKey(set.approachA)) found[set.approachA] = owner.gameObject;
                    if (set.island != null && !found.ContainsKey(set.island)) found[set.island] = owner.gameObject;
                    if (set.approachB != null && !found.ContainsKey(set.approachB)) found[set.approachB] = owner.gameObject;
                }
            }
            controllersBySpan = found; controllersBySpanScenes = scenes;
        }
        return controllersBySpan.TryGetValue(heldSpan, out var holder) && holder != null ? holder : null;
    }

    protected override GameObject RequireGroup(object group) => Device(group, "crossing controller");
    public override void SetActive(object group, bool active) => throw new InvalidOperationException("A crossing controller cannot be enabled or disabled");
    public override void SetPlacement(object group, Placement placement) => Groups.SetPlacement(RequireGroup(group), placement);
    public override IReadOnlyList<object> Stays(object group) => GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: true);
    internal static bool AnimatedPart(Transform part, Transform root) {
        for (var t = part; t != null && t != root; t = t.parent) if (t.GetComponent<Animator>() != null) return true;
        return false;
    }
    public override GroupObservation Observe(object group) {
        var root = RequireGroup(group);
        return GroupWorld.Observe(root, root, part => AnimatedPart(part, root.transform));
    }
    public override IReadOnlyList<object> FindParts(string scene, string path) =>
        SceneHierarchy.LoadedAt(scene, path).Where(g => Loaded(g) && ControllerOf(g) != null && (bells ? (Component)g.GetComponent<IntegerLoopingPlayer>() : g.GetComponent<KeyValueLampMaterialController>()) != null).Cast<object>().ToArray();
    public override Refusal? PartRefusal(object part) {
        var go = part as GameObject;
        var problem = go == null ? new Refusal(RefusalCode.State, "it no longer exists") : bells ? BellRefusal(go) : MastRefusal(go);
        return problem?.Detail is string detail ? new Refusal(problem.Code, "This " + DeviceNoun + " cannot be edited: " + detail) : null;
    }
    public override string? ActivityRefusal(object part) => ActivityProblemRefusal(part as GameObject)?.Detail;
    public override string? PlacementRefusal(object target) => null;
    public override PartObservation ObservePart(object target) {
        var part = Device(target, DeviceNoun);
        var root = ControllerOf(part);
        if (root == null) throw new InvalidOperationException("The crossing controller of this " + DeviceNoun + " no longer exists");
        var parent = part.transform.parent;
        var parentPlacement = new Placement(SceneHierarchy.Coordinates(SceneCoordinates.MapPosition(parent)), SceneHierarchy.Coordinates(parent.rotation));
        return new PartObservation(new ObjectState(new Placement(SceneHierarchy.Coordinates(SceneCoordinates.MapPosition(part.transform)), SceneHierarchy.Coordinates(part.transform.rotation)), GroupWorld.Serialized(part, root)), root, Observe(root), parent.gameObject, parentPlacement, NativeSceneObjects.IsSeparatePart(part));
    }
    public override void SetPartActive(object target, bool active) {
        var part = Device(target, DeviceNoun);
        if (bells && active && !part.activeSelf) {
            if (reconfigureBell == null) throw new RefusalException(bellEnableRefusal ?? new Refusal(RefusalCode.GameBuild, "Existing crossing bells are unavailable"));
            reconfigureBell(ControllerOf(part));
        }
        Groups.SetPartActive(part, active);
    }
    public override void SetPartPlacement(object target, Placement placement) => Groups.SetPartPlacement(Device(target, DeviceNoun), placement);
    public override object? FrameAbove(object handle) => null;
}

internal sealed class CrossingEquipmentFamily : ModFamily {
    readonly bool bells;
    CrossingEquipmentFamily(bool bells) { this.bells = bells; }
    internal static CrossingEquipmentFamily Mast() => new(false);
    internal static CrossingEquipmentFamily Bell() => new(true);
    public override FamilyId FamilyId => bells ? FamilyId.CrossingBell : FamilyId.CrossingMast;
    protected override string UnavailableLogKey => "existing crossing equipment";
    public override bool MovesGroundMasks => false;
    public override bool UsesCulledActivity => true;

    public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
        var mastWorld = context.RequireMastWorld();
        if (!bells) return ExistingEquipmentScene.Masts(mastWorld, context.CrossingHolds);
        var groups = context.GroupWorld ?? throw new InvalidOperationException("the patcher couldn't prepare to control when moved parts are shown");
        return ExistingEquipmentScene.Bells(new CrossingDeviceWorld(groups, true, context.BellChoiceWorld?.ReconfigureBell,
            context.BellChoiceWorld == null ? "the patcher couldn't prepare crossing equipment" : context.BellChoiceWorld.BellsUnavailable), context.CrossingHolds);
    }

    public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
        var go = target.gameObject;
        Refusal? refusal = new(RefusalCode.State, "Existing crossing equipment editing is unavailable");
        context.Read(() => refusal = bells ? CrossingDeviceWorld.BellRefusal(go) : CrossingDeviceWorld.MastRefusal(go));
        if (!bells && refusal == null && target.GetType() != typeof(KeyValueLampMaterialController))
            refusal = new Refusal(RefusalCode.Structure, "this gate isn't attached to a crossing light, so it isn't part of a mast");
        if (!bells) context.Read(() => CrossingDeviceWorld.DescribeMast(go, details));
        context.Read(() => details.RuntimeNotes.AddRange(CrossingDeviceWorld.CullingState(go)));
        for (var t = go.transform.parent; t != null; t = t.parent)
            if (context.Incoming.TryGetValue(t.gameObject, out var above))
                details.RuntimeReferences.AddRange(above.Select(line => new HierarchyReference(line.Target, "Above this object, " + line.Before.ToLowerInvariant(), line.After, line.Field)));
        details.Refusal = refusal;
        details.Structure = refusal == null ? Structure : null;
        details.Operations = refusal == null ? (bells ? ObjectOperations.BellOperations : ObjectOperations.MastOperations) : ObjectOperations.NotEditable(refusal.Detail);
        if (context.Controller != null)
            context.Read(() => details.DisplayName = go.name + " at " + ExistingEquipmentPattern.CrossingPlace(context.Controller.gameObject.name, Ancestors(context.Controller.transform)));
    }

    static List<string> Ancestors(Transform t) {
        var names = new List<string>();
        for (var p = t.parent; p != null; p = p.parent) names.Add(p.name);
        return names;
    }
}
