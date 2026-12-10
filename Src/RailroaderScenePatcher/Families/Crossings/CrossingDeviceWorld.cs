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

namespace RailroaderScenePatcher.Families.Crossings {
    // GradeCrossingController children keep their nearest KeyValueObject binding across moves.
    // IntegerLoopingPlayer destroys split clips on disable, so re-enabling requires reconfiguring from the controller's loaded clip.
    // WholeMove on the controller moves children but restores staying TrackMarkers and TrackSpans.
    internal sealed class CrossingDeviceWorld : GroupWorldAdapter {
        static readonly string[] keys = CrossingAccess.EquipmentKeys;
        // Checked once; missing members fail the adapter rather than failing mid-edit.
        internal static readonly string Unavailable = CrossingAccess.EquipmentUnavailable();
        readonly bool bells;
        // Null when bell audio reconfiguration is unavailable on this game build.
        readonly Action<GameObject> reconfigure;
        readonly string reconfigureUnavailable;
        internal CrossingDeviceWorld(GroupWorld groups, bool bells, Action<GameObject> reconfigure = null, string reconfigureUnavailable = null)
            : base(groups) {
            if (Unavailable != null) throw new RefusalException(RefusalCode.Members, "Existing crossing equipment is unavailable: " + Unavailable);
            this.bells = bells; this.reconfigure = reconfigure; this.reconfigureUnavailable = reconfigureUnavailable;
            if (bells) bellEnable = reconfigure == null ? new Refusal(RefusalCode.GameBuild, "The patcher can't restore the bell sound when you enable the bell in this game build: " + (reconfigureUnavailable ?? "crossing bells are unavailable")) : null;
        }
        // Shared with inspector to explain disabled-bell refusals.
        static Refusal bellEnable = new Refusal(RefusalCode.Members, "Existing crossing bells are unavailable");
        static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        static T[] All<T>(GameObject root) where T : Component => root.GetComponentsInChildren<T>(true).Where(c => c != null).ToArray();
        static bool Inside(GameObject root, GameObject child) => child != null && child.transform.IsChildOf(root.transform);
        // Nearest ancestor GradeCrossingController GameObject, or null for the controller itself.
        internal static GameObject ControllerOf(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) if (t.GetComponent<GradeCrossingController>() != null) return t.gameObject;
            return null;
        }
        // True if a KeyValueLampMaterialController sits on this object or an ancestor below the controller.
        internal static bool OnLightObject(Transform at) {
            for (var t = at; t != null && t.GetComponent<GradeCrossingController>() == null; t = t.parent) if (t.GetComponent<KeyValueLampMaterialController>() != null) return true;
            return false;
        }
        static GameObject Device(object target, string noun) => target as GameObject ?? throw new InvalidOperationException("The " + noun + " no longer exists");

        static MastFacts Facts(GameObject go) {
            var owner = ControllerOf(go);
            KeyValueObject nearest = null;
            for (var t = go.transform; t != null && nearest == null; t = t.parent) nearest = t.GetComponent<KeyValueObject>();
            var facts = new MastFacts {
                MissingScript = go.GetComponentsInChildren<Component>(true).Any(c => c == null),
                BelowController = owner != null && nearest != null && nearest.gameObject == owner,
                Controllers = All<GradeCrossingController>(go).Length, KeyValueObjects = All<KeyValueObject>(go).Length, Spans = All<TrackSpan>(go).Length, Cullers = All<GameObjectCuller>(go).Length,
                Bells = All<IntegerLoopingPlayer>(go).Length, Rigidbodies = go.GetComponentsInChildren<Rigidbody>(true).Length,
                SharedPath = SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count(held => held != null && (held.GetComponent<KeyValueLampMaterialController>() != null || held.GetComponent<KeyValueBoolAnimator>() != null))
            };
            var own = go.GetComponents<KeyValueLampMaterialController>().Where(c => c != null).ToArray();
            foreach (var l in own) {
                var targets = l.targetObjects ?? Array.Empty<GameObject>();
                facts.Lamps.Add(new LampFacts { Name = l.name, Key = l.key, OutsideTargets = targets.Count(t => t != null && !Inside(go, t)) });
            }
            facts.LampsBelow = own.Length == 0 ? 0 : All<KeyValueLampMaterialController>(go).Length - own.Length;
            // Sibling gates under mast parent that lie outside this light object.
            var above = go.transform.parent;
            if (own.Length != 0 && above != null && above.gameObject != owner) facts.GatesBeside = All<KeyValueBoolAnimator>(above.gameObject).Count(g => !Inside(go, g.gameObject));
            foreach (var g in All<KeyValueBoolAnimator>(go)) facts.Gates.Add(new GateFacts { Name = g.name, Key = g.key });
            var followers = All<TrackRelativePosition>(go).ToList();
            for (var t = go.transform.parent; t != null && (owner == null || t.gameObject != owner); t = t.parent) followers.AddRange(t.GetComponents<TrackRelativePosition>().Where(c => c != null));
            facts.FollowsTrackGroup = followers.Any(TrackMarkerAccess.FollowsTrackGroup);
            return facts;
        }
        internal static Refusal MastRefusal(GameObject go) {
            if (Unavailable != null) return new Refusal(RefusalCode.Members, "existing crossing equipment cannot be edited on this game build: " + Unavailable);
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "its scene is not loaded");
            return ExistingEquipmentPattern.MastRefusal(Facts(go), keys);
        }
        internal static string MastProblem(GameObject go) => MastRefusal(go)?.Detail;
        internal static Refusal BellRefusal(GameObject go) {
            if (Unavailable != null) return new Refusal(RefusalCode.Members, "existing crossing equipment cannot be edited on this game build: " + Unavailable);
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "its scene is not loaded");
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
        internal static string BellProblem(GameObject go) => BellRefusal(go)?.Detail;
        // Refuse Enabled edits when an ancestor GameObjectCuller would override it or bell reconfiguration is unavailable.
        internal static Refusal ActivityProblemRefusal(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) {
                if (GroupWorld.ListedOn(go, t.gameObject)) return new Refusal(RefusalCode.Camera, EditReasons.Camera);
                if (t.GetComponent<GradeCrossingController>() != null) break;
            }
            return go.GetComponent<IntegerLoopingPlayer>() != null ? bellEnable : null;
        }
        internal static string ActivityProblem(GameObject go) => ActivityProblemRefusal(go)?.Detail;
        internal static IEnumerable<string> Describe(GameObject go) {
            var lines = new List<string>();
            if (Unavailable != null || go == null) return lines;
            foreach (var l in All<KeyValueLampMaterialController>(go)) lines.Add("Mast light " + l.name + " uses key '" + l.key + "'");
            foreach (var g in All<KeyValueBoolAnimator>(go)) lines.Add("Mast gate " + g.name + " uses key '" + g.key + "'");
            var owner = ControllerOf(go);
            if (owner != null) lines.Add("Controlled by crossing controller " + SceneHierarchy.PathOf(owner.transform));
            return lines;
        }
        // Live culling readout for inspector (culler lists, own-culling removals, active spheres); pins nothing.
        internal static IEnumerable<string> CullingState(GameObject go) {
            var lines = new List<string>();
            var owner = ControllerOf(go);
            if (owner == null) return lines;
            var handed = GroupWorld.HandedOver().ToList();
            for (var t = go.transform; t != null && t.gameObject != owner; t = t.parent) {
                if (handed.Any(item => item.Item1 == t.gameObject)) lines.Add("Culling membership: " + SceneHierarchy.PathOf(t) + " was removed from the crossing culler's list and uses separate culling");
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
        // Span-to-controller map, invalidated on discovery, scene changes, and coverage edits (InvalidateHolders).
        static Dictionary<Component, GameObject> holders;
        static ulong holdersScenes;
        internal static void InvalidateHolders() { holders = null; }
        static ulong SceneSignature() {
            ulong hash = 14695981039346656037UL;
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                hash = (hash ^ (uint)scene.handle) * 1099511628211UL;
                hash = (hash ^ (scene.isLoaded ? 1U : 0U)) * 1099511628211UL;
            }
            return hash;
        }
        internal static GameObject HolderOf(Component heldSpan) {
            if (Unavailable != null || heldSpan == null) return null;
            var scenes = SceneSignature();
            if (holders == null || holdersScenes != scenes) {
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
                holders = found; holdersScenes = scenes;
            }
            return holders.TryGetValue(heldSpan, out var holder) && holder != null ? holder : null;
        }

        protected override GameObject RequireGroup(object group) => Device(group, "crossing controller");
        public override void SetActive(object group, bool active) => throw new InvalidOperationException("A crossing controller cannot be enabled or disabled");
        public override void SetPlacement(object group, Placement placement) => Groups.SetPlacement(RequireGroup(group), placement);
        // TrackMarkers and TrackSpans stay at their track locations on WholeMove.
        public override IReadOnlyList<object> Stays(object group) => GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: true);
        // Exclude Animator-driven transforms (e.g. gate arms) from unchanged-sibling checks.
        internal static bool AnimatedPart(Transform part, Transform root) {
            for (var t = part; t != null && t != root; t = t.parent) if (t.GetComponent<Animator>() != null) return true;
            return false;
        }
        public override GroupObservation Observe(object group) {
            var root = RequireGroup(group);
            return Groups.Observe(root, root, part => AnimatedPart(part, root.transform));
        }
        public override IReadOnlyList<object> FindParts(string scene, string path) =>
            SceneHierarchy.LoadedAt(scene, path).Where(g => Loaded(g) && ControllerOf(g) != null && (bells ? (Component)g.GetComponent<IntegerLoopingPlayer>() : g.GetComponent<KeyValueLampMaterialController>()) != null).Cast<object>().ToArray();
        public override string PartRefusal(object part) {
            var go = part as GameObject;
            var problem = go == null ? "it no longer exists" : bells ? BellProblem(go) : MastProblem(go);
            return problem == null ? null : "This " + (bells ? "bell" : "mast") + " cannot be edited: " + problem;
        }
        public override string ActivityRefusal(object part) => ActivityProblem(part as GameObject);
        // Crossing masts and bells never hold lake surfaces.
        public override string PlacementRefusal(object target) => null;
        public override PartObservation ObservePart(object target) {
            var part = Device(target, bells ? "bell" : "mast");
            var root = ControllerOf(part) ?? throw new InvalidOperationException("The crossing controller of this " + (bells ? "bell" : "mast") + " no longer exists");
            var parent = part.transform.parent;
            var parentPlacement = new Placement(SceneHierarchy.Coordinates(NativeInventory.MapPosition(parent)), SceneHierarchy.Coordinates(parent.rotation));
            return new PartObservation(new ObjectState(new Placement(SceneHierarchy.Coordinates(NativeInventory.MapPosition(part.transform)), SceneHierarchy.Coordinates(part.transform.rotation)), GroupWorld.Serialized(part, root)), root, Observe(root), parent.gameObject, parentPlacement, NativeSceneObjects.IsSeparatePart(part));
        }
        public override void SetPartActive(object target, bool active) {
            var part = Device(target, bells ? "bell" : "mast");
            // Configure the bell while still inactive (splits clips without starting the loop) before enabling.
            if (bells && active && !part.activeSelf) {
                if (reconfigure == null) throw new RefusalException(bellEnable ?? new Refusal(RefusalCode.GameBuild, "Existing crossing bells are unavailable"));
                reconfigure(ControllerOf(part));
            }
            Groups.SetPartActive(part, active);
        }
        public override void SetPartPlacement(object target, Placement placement) => Groups.SetPartPlacement(Device(target, bells ? "bell" : "mast"), placement);
        // Controllers have no FrameAbove; a duplicated crossing uses its mod object as its frame.
        public override object FrameAbove(object handle) => null;
    }

    internal sealed class CrossingEquipmentFamily : ModFamily {
        readonly bool bells;
        CrossingEquipmentFamily(bool bells) { this.bells = bells; }
        internal static CrossingEquipmentFamily Mast() => new CrossingEquipmentFamily(false);
        internal static CrossingEquipmentFamily Bell() => new CrossingEquipmentFamily(true);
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
            var refusal = new Refusal(RefusalCode.State, "Existing crossing equipment editing is unavailable");
            context.Read(() => refusal = bells ? CrossingDeviceWorld.BellRefusal(go) : CrossingDeviceWorld.MastRefusal(go));
            if (!bells && refusal == null && target.GetType().FullName != ExistingEquipmentScene.MastComponent)
                refusal = new Refusal(RefusalCode.Structure, "this gate isn't attached to a crossing light, so it isn't part of a mast");
            if (!bells) context.Read(() => details.Bindings.AddRange(CrossingDeviceWorld.Describe(go).Select(line => ObservedBinding.Sentence(line))));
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

        static IReadOnlyList<string> Ancestors(Transform t) {
            var names = new List<string>();
            for (var p = t.parent; p != null; p = p.parent) names.Add(p.name);
            return names;
        }
    }
}
