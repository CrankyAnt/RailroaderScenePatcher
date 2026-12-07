// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Native operations and inventory registration for the Milepost family
    // (Helpers.MilePost with a Generic TrackMarker and a TextSynchronizer).
    internal sealed class MilepostFamily : TrackMarkerWorld {
        public override FamilyId FamilyId => FamilyId.Milepost;
        public override bool RegisterEarly => true;
        public override bool MovesGroundMasks => true;

        MilepostFamily(bool checkPrerequisites) : base(checkPrerequisites) {
            if (checkPrerequisites) MilepostAccess.RequireCompatibleMilePost();
        }

        internal new static MilepostFamily Descriptor() => new MilepostFamily(checkPrerequisites: false);

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new MilepostFamily(checkPrerequisites: true) { KnownReferrers = context.KnownReferrers };
            return new MilepostScene(world, world.ReadMilepost, Capability.Unchecked, context.GroundMasks);
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) =>
            ObserveMarkerRefusal(target.gameObject, context, details,
                "Milepost editing is unavailable",
                CommandBand.MilepostOperations,
                (g, refs, setups) => MilepostRefusal(g, refs, setups));

        protected override bool Belongs(GameObject g) => g.GetComponent<MilePost>() != null;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs, MilepostScene.Component);

        public override bool StillIdentifies(object target, TargetIdentity identity) {
            var g = target as GameObject;
            if (g == null || identity.Component != MilepostScene.Component) return false;
            var inScene = Loaded(g) && g.scene.name == identity.Scene;
            if (!inScene || g.GetComponent<MilePost>() == null) return false;
            return SceneHierarchy.PathOf(g.transform) == identity.Path;
        }

        public override string PatternProblem(object target) {
            var go = target as GameObject;
            var readiness = MarkerCheckScope.Readiness(go);
            if (readiness != null) return readiness;
            var references = CurrentReferrers();
            var setups = StarterSetupReader.LoadedHolders();
            var refusal = MilepostRefusal(go, references, setups, availableForCheck: MarkerCheckScope.Visible(go));
            return refusal?.Detail;
        }

        public override string PlacementProblem(object target) => MilepostRefusal(target as GameObject, null, null, true)?.Detail;

        internal static Refusal MilepostRefusal(GameObject go, ReferenceScan references, HolderIndex setups,
            bool placementOnly = false, bool availableForCheck = false) {
            if (!availableForCheck && !Loaded(go))
                return new Refusal(RefusalCode.Scene, "This object is not loaded, so you can't edit its milepost");
            if (go.GetComponents<Component>().Any(c => c == null)) return StructureRefusal("Missing script on the milepost object");
            var posts = go.GetComponents<MilePost>();
            if (posts.Length != 1) {
                return StructureRefusal(posts.Length == 0
                    ? "The object has no milepost component"
                    : "The object has more than one milepost component");
            }
            var markers = go.GetComponents<TrackMarker>();
            if (markers.Length != 1) {
                return StructureRefusal(markers.Length == 0
                    ? "The milepost has no track marker"
                    : "The milepost has more than one track marker");
            }
            if (go.GetComponent<TrackCurveMeshBuilder>() != null)
                return StructureRefusal("The milepost also builds a crossing pad. The patcher can't edit an object that does both");
            if (go.GetComponent<TextSynchronizer>() == null) return StructureRefusal("The milepost has no text synchronizer");
            var marker = markers[0];
            var type = marker.type.ToString();
            if (type != "Generic") return StructureRefusal($"A milepost needs a Generic track marker for editing. This marker is {type}");
            var milepost = posts[0];
            bool OwnReference(object owner, string field) {
                if (!(owner is Component c && c.gameObject == go)) return false;
                return (c is TrackRelativePosition && field == "_marker") || ReferenceEquals(c, milepost);
            }
            bool OwnListener(Delegate listener) =>
                ReferenceEquals(listener.Target, milepost) && listener.Method.Name == "TrackMarkerOnOnLocationChanged";
            return MarkerRefusals.Consumers(go, marker, references, setups, OwnReference, placementOnly, OwnListener);
        }

        static Refusal StructureRefusal(string detail) => new Refusal(RefusalCode.Structure, detail);

        MilepostState ReadMilepost(object target) {
            var go = (GameObject)target;
            var component = go.GetComponent<MilePost>()
                ?? throw new InvalidOperationException("The object no longer has a milepost component");
            var name = component.prefix;
            var cached = OriginCache(name);
            var synchronizer = go.GetComponent<TextSynchronizer>();
            var text = synchronizer == null ? null : synchronizer.text;
            return new MilepostState(name, component.origin, component.mileage, text,
                Rendered(go), Model(go), cached, go.activeInHierarchy);
        }

        // What the game's origin milepost cache holds under the prefix.
        static string OriginCache(string prefix) {
            var cache = MilepostAccess.OriginMilePosts();
            if (cache == null || prefix == null || !cache.Contains(prefix)) return MilepostState.NotCached;
            var origin = cache[prefix] is Component held && held != null ? SceneHierarchy.Label(held.gameObject) : null;
            return MilepostState.CachedAs(origin);
        }

        static string Rendered(GameObject go) => String.Join("|", go.GetComponentsInChildren<TMPro.TMP_Text>(true).Select(t => t.text));

        // The meshes and materials of the milepost's model, without its text.
        static string Model(GameObject go) {
            var text = new StringBuilder();
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true).Where(f => !IsText(f.gameObject))) {
                var path = SceneHierarchy.PathOf(filter.transform);
                var mesh = filter.sharedMesh == null ? "none" : InstanceId(filter.sharedMesh);
                text.Append(path).Append('=').Append(mesh).Append(';');
            }
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true).Where(r => !IsText(r.gameObject))) {
                var path = SceneHierarchy.PathOf(renderer.transform);
                var materials = String.Join(",", renderer.sharedMaterials.Select(m => m == null ? "none" : InstanceId(m)));
                text.Append(path).Append(':').Append(materials).Append(';');
            }
            return text.ToString();
        }

        static string InstanceId(UnityEngine.Object item) => item.GetInstanceID().ToString(CultureInfo.InvariantCulture);

        static bool IsText(GameObject g) => g.GetComponent<TMPro.TMP_Text>() != null || g.GetComponent<TMPro.TMP_SubMesh>() != null;
    }
}
