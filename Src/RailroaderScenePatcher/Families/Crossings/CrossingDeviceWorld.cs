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
    // The native operations of the existing crossing equipment capability: the light object of a mast, with its gate on
    // a child, and the bell player a crossing controller creates. The crossing controller's object is the equipment's
    // group: its transforms, cullers and own culling are read and written through the group world, so a moved mast
    // culls as a moved child object does. The rules live in Core's ExistingEquipmentPattern and
    // ExistingEquipmentScene.
    //
    // Railroader 0.6.3: Track.KeyValueLampMaterialController and RollingStock.Controls.KeyValueBoolAnimator take the
    // nearest KeyValue.Runtime.KeyValueObject among their parents when they are enabled and observe one key of it, so
    // a lamp or gate keeps its controller wherever its object stands below that controller, and takes the key's
    // current value again when it is enabled. Track.Crossings.GradeCrossingController creates its bell player as a
    // child named Crossing Bell and sets its play field itself. Audio.IntegerLoopingPlayer destroys the clips it
    // split when it is disabled and splits none when enabled, so a bell that is enabled again is configured again
    // with the controller's loaded clip.
    //
    // The controller's object is also the root of the whole move of its grade-crossing setup (WholeMove): everything
    // below it moves with its transform, and the crossing pads, the whistle signs and the detection spans are put
    // back where they stood (Stays). A detection span reads its two track locations and never its transform
    // (Track.TrackSpan), and a crossing pad is generated along its marker's track location, so neither follows a move.
    internal sealed class CrossingDeviceWorld : GroupWorldAdapter {
        static readonly string[] keys = CrossingAccess.EquipmentKeys;
        // Why the capability cannot run on this game build, or null. Checked once: a missing member fails the adapter
        // with its name, not a scene edit.
        internal static readonly string Unavailable = CrossingAccess.EquipmentUnavailable();
        readonly bool bells;
        // Configures a controller's own bell again after it was enabled, or null when bells cannot be configured on this build.
        readonly Action<GameObject> reconfigure;
        readonly string reconfigureUnavailable;
        internal CrossingDeviceWorld(GroupWorld groups, bool bells, Action<GameObject> reconfigure = null, string reconfigureUnavailable = null)
            : base(groups) {
            if (Unavailable != null) throw new RefusalException(RefusalCode.Members, "Existing crossing equipment is unavailable: " + Unavailable);
            this.bells = bells; this.reconfigure = reconfigure; this.reconfigureUnavailable = reconfigureUnavailable;
            if (bells) bellEnable = reconfigure == null ? new Refusal(RefusalCode.GameBuild, "This game build cannot reconfigure the bell when it is enabled again: " + (reconfigureUnavailable ?? "crossing bells are unavailable")) : null;
        }
        // Why a disabled bell could not be enabled again on this build, or null; shared with the inspector.
        static Refusal bellEnable = new Refusal(RefusalCode.Members, "Existing crossing bells are unavailable");
        static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        static T[] All<T>(GameObject root) where T : Component => root.GetComponentsInChildren<T>(true).Where(c => c != null).ToArray();
        static bool Inside(GameObject root, GameObject child) => child != null && child.transform.IsChildOf(root.transform);
        // The object of the crossing controller above the object, or null. A controller's own object stands below none.
        internal static GameObject ControllerOf(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) if (t.GetComponent<GradeCrossingController>() != null) return t.gameObject;
            return null;
        }
        // Whether a lamp stands on the object or on an object above it, below the crossing controller: the object is
        // then the light object of a mast or a part of one, such as its gate.
        internal static bool OnLightObject(Transform at) {
            for (var t = at; t != null && t.GetComponent<GradeCrossingController>() == null; t = t.parent) if (t.GetComponent<KeyValueLampMaterialController>() != null) return true;
            return false;
        }
        static GameObject Device(object target, string noun) => target as GameObject ?? throw new InvalidOperationException("The " + noun + " no longer exists");

        // What the mast pattern reads from the object: a light object, or a gate that stands on none.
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
                facts.Lamps.Add(new LampFacts { Name = l.name, Key = l.key, Targets = targets.Length, MissingTargets = targets.Count(t => t == null), OutsideTargets = targets.Count(t => t != null && !Inside(go, t)) });
            }
            facts.LampsBelow = own.Length == 0 ? 0 : All<KeyValueLampMaterialController>(go).Length - own.Length;
            // The gates below the object directly above the light object that do not stand at or below the light object.
            var above = go.transform.parent;
            if (own.Length != 0 && above != null && above.gameObject != owner) facts.GatesBeside = All<KeyValueBoolAnimator>(above.gameObject).Count(g => !Inside(go, g.gameObject));
            foreach (var g in All<KeyValueBoolAnimator>(go)) facts.Gates.Add(new GateFacts { Name = g.name, Key = g.key });
            var followers = All<TrackRelativePosition>(go).ToList();
            for (var t = go.transform.parent; t != null && (owner == null || t.gameObject != owner); t = t.parent) followers.AddRange(t.GetComponents<TrackRelativePosition>().Where(c => c != null));
            facts.FollowsTrackGroup = followers.Any(TrackMarkerAccess.FollowsTrackGroup);
            return facts;
        }
        // Why the light object, or the gate that stands on none, cannot be edited, or null. Shared with the inventory.
        internal static Refusal MastRefusal(GameObject go) {
            if (Unavailable != null) return new Refusal(RefusalCode.Members, "existing crossing equipment cannot be edited on this game build: " + Unavailable);
            if (!Loaded(go)) return new Refusal(RefusalCode.Scene, "its scene is not loaded");
            return ExistingEquipmentPattern.MastRefusal(Facts(go), keys);
        }
        internal static string MastProblem(GameObject go) => MastRefusal(go)?.Detail;
        // Why the bell player cannot be edited, or null. Shared with the inventory.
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
        // Why Enabled cannot be set for the equipment, or null: a game-object culler on an object above it lists the
        // equipment itself and would override a stored setting; or a bell could not be configured again once enabled.
        internal static Refusal ActivityProblemRefusal(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform.parent; t != null; t = t.parent) {
                if (GroupWorld.ListedOn(go, t.gameObject)) return new Refusal(RefusalCode.Camera, CommandBand.EquipmentSwitched);
                if (t.GetComponent<GradeCrossingController>() != null) break;
            }
            return go.GetComponent<IntegerLoopingPlayer>() != null ? bellEnable : null;
        }
        internal static string ActivityProblem(GameObject go) => ActivityProblemRefusal(go)?.Detail;
        // What an inspection shows of a mast: each lamp and gate with the key it observes, and the controller that drives them.
        internal static IEnumerable<string> Describe(GameObject go) {
            var lines = new List<string>();
            if (Unavailable != null || go == null) return lines;
            foreach (var l in All<KeyValueLampMaterialController>(go)) lines.Add("Mast light " + l.name + " observes key '" + l.key + "'");
            foreach (var g in All<KeyValueBoolAnimator>(go)) lines.Add("Mast gate " + g.name + " observes key '" + g.key + "'");
            var owner = ControllerOf(go);
            if (owner != null) lines.Add("Driven by crossing controller " + SceneHierarchy.PathOf(owner.transform));
            return lines;
        }
        // The culling membership of a mast or bell, for the inspection's runtime state: which object at or above it
        // the crossing's culler lists, which one own culling took out of that list, and each own culling sphere that
        // shows the equipment or an object above it. It changes with the camera and with edits, and pins nothing.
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
                lines.Add("Own culling sphere at " + SceneHierarchy.PathOf(holder.transform) + ": " + (region.Centre == null ? "awaiting registration" : "center " + String.Join(", ", region.Centre.Select(CommandBand.Number)) + "; radius " + CommandBand.Number(region.Radius)) + "; shows object: " + region.Shows);
            }
            if (lines.Count == 0) lines.Add("Culling membership: no game culler enables or disables this object or an object above it");
            return lines;
        }
        // The crossing controller that holds each loaded detection span in a circuit, read once per frame for every
        // span an inspection asks about in it. A coverage edit changes who holds what within a frame: the
        // re-observation after an edit, and every discovery, read the controllers again (InvalidateHolders).
        static Dictionary<Component, GameObject> holders;
        static int holdersFrame = -1;
        internal static void InvalidateHolders() { holders = null; }
        internal static GameObject HolderOf(Component heldSpan) {
            if (Unavailable != null || heldSpan == null) return null;
            if (holders == null || holdersFrame != Time.frameCount) {
                var found = new Dictionary<Component, GameObject>();
                foreach (var owner in Resources.FindObjectsOfTypeAll<GradeCrossingController>().Where(c => c != null && Loaded(c.gameObject)).OrderBy(c => c.GetInstanceID())) {
                    if (owner.circuitSets == null) continue;
                    foreach (var set in owner.circuitSets) {
                        if (set == null) continue;
                        foreach (var member in new[] { set.approachA, set.island, set.approachB })
                            if (member != null && !found.ContainsKey(member)) found[member] = owner.gameObject;
                    }
                }
                holders = found; holdersFrame = Time.frameCount;
            }
            return holders.TryGetValue(heldSpan, out var holder) ? holder : null;
        }

        protected override GameObject RequireGroup(object group) => Device(group, "crossing controller");
        public override void SetActive(object group, bool active) => throw new InvalidOperationException("A crossing controller cannot be enabled or disabled");
        public override void SetPlacement(object group, Placement placement) => Groups.SetPlacement(RequireGroup(group), placement);
        // The objects below the controller that keep their map placement when the setup moves as a whole: each track
        // marker, a crossing pad or a whistle sign, whose place its track binding sets, and each detection span.
        public override IReadOnlyList<object> Stays(object group) => GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: true);
        // The transforms at and below an animator move while the game runs, as a gate's arm does: they keep only
        // their identity and activity in the check that nothing but the equipment changed.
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
        // Crossing masts and bells hold no lake surface.
        public override string PlacementRefusal(object target) => null;
        public override PartObservation ObservePart(object target) {
            var part = Device(target, bells ? "bell" : "mast");
            var root = ControllerOf(part) ?? throw new InvalidOperationException("The crossing controller of this " + (bells ? "bell" : "mast") + " no longer exists");
            var parent = part.transform.parent;
            var parentPlacement = new Placement(SceneHierarchy.Coordinates(NativeInventory.MapPosition(parent)), SceneHierarchy.Coordinates(parent.rotation));
            return new PartObservation(new ObjectState(new Placement(SceneHierarchy.Coordinates(NativeInventory.MapPosition(part.transform)), SceneHierarchy.Coordinates(part.transform.rotation)), GroupWorld.Authored(part, root)), root, Observe(root), parent.gameObject, parentPlacement, NativeSceneObjects.IsSeparatePart(part));
        }
        public override void SetPartActive(object target, bool active) {
            var part = Device(target, bells ? "bell" : "mast");
            // The player destroyed the clips it split when it was disabled and still names them. Its OnEnable starts
            // the loop at once, which would play a destroyed clip while the crossing rings. So the controller's
            // loaded clip configures the player while the bell is still off, and only then is the bell switched on:
            // Configure starts no loop on an inactive player, and OnEnable starts it with the new clips.
            if (bells && active && !part.activeSelf) {
                if (reconfigure == null) throw new RefusalException(bellEnable ?? new Refusal(RefusalCode.GameBuild, "Existing crossing bells are unavailable"));
                reconfigure(ControllerOf(part));
            }
            Groups.SetPartActive(part, active);
        }
        public override void SetPartPlacement(object target, Placement placement) => Groups.SetPartPlacement(Device(target, bells ? "bell" : "mast"), placement);
        // A controller stands in no frame of its own; in a duplicated crossing its mod object is the frame it counts from.
        public override object FrameAbove(object handle) => null;
    }

    // Registration and inventory observation for existing crossing equipment (masts and bells).
    internal sealed class CrossingEquipmentFamily : ModFamily {
        readonly bool bells;
        CrossingEquipmentFamily(bool bells) { this.bells = bells; }
        internal static CrossingEquipmentFamily Mast() => new CrossingEquipmentFamily(false);
        internal static CrossingEquipmentFamily Bell() => new CrossingEquipmentFamily(true);
        public override FamilyId FamilyId => bells ? FamilyId.CrossingBell : FamilyId.CrossingMast;
        public override string Structure => bells ? ExistingEquipmentScene.BellStructure : ExistingEquipmentScene.MastStructure;
        public override bool MovesGroundMasks => false;
        public override bool UsesCulledActivity => true;

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            context.EnsureCrossingEquipment();
            if (context.MastWorld == null) throw new InvalidOperationException(context.DevicesUnavailable);
            return !bells ? ExistingEquipmentScene.Masts(context.MastWorld, context.CrossingHolds)
                : ExistingEquipmentScene.Bells(new CrossingDeviceWorld(context.GroupWorld, true, context.BellChoiceWorld?.ReconfigureBell,
                    context.BellChoiceWorld == null ? "the patcher couldn't prepare crossing equipment" : context.BellChoiceWorld.BellsUnavailable), context.CrossingHolds);
        }

        public override void OnUnavailable(FamilyRegistrationContext context, string reason) {
            context.Capabilities.AddUnavailable(Structure, reason);
            if (!bells || !context.EquipmentFailureLogged) {
                context.EquipmentFailureLogged = true;
                PatcherLog.Debug("The patcher couldn't prepare to change existing crossing equipment: " + reason);
            }
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            var refusal = new Refusal(RefusalCode.State, "Existing crossing equipment editing is unavailable");
            context.Read(() => refusal = bells ? CrossingDeviceWorld.BellRefusal(go) : CrossingDeviceWorld.MastRefusal(go));
            if (!bells && refusal == null && target.GetType().FullName != ExistingEquipmentScene.MastComponent)
                refusal = new Refusal(RefusalCode.Structure, "this gate does not stand on a light object, so it is not part of a mast");
            if (!bells) context.Read(() => details.Bindings.AddRange(CrossingDeviceWorld.Describe(go)));
            context.Read(() => details.RuntimeNotes.AddRange(CrossingDeviceWorld.CullingState(go)));
            for (var t = go.transform.parent; t != null; t = t.parent)
                if (context.Incoming.TryGetValue(t.gameObject, out var above))
                    details.RuntimeReferences.AddRange(above.Select(line => new HierarchyReference(line.Target, "Above this object, " + line.Before.ToLowerInvariant(), line.After, line.Field)));
            details.Refusal = refusal;
            details.Structure = refusal == null ? Structure : null;
            details.Operations = refusal == null ? (bells ? CommandBand.BellOperations : CommandBand.MastOperations) : CommandBand.NotEditable(refusal.Detail);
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
