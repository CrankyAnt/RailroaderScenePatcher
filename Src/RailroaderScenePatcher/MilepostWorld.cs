// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Helpers;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The milepost pattern: an object holding Helpers.MilePost, its required Generic Track.TrackMarker and its text
    // synchronizer. The marker's location, registration, placement and activity are the Generic-marker relationship. The
    // milepost itself listens to its marker's location changes and keeps its marker in a private property; those two
    // consumers belong to the pattern. The constructor checks that the listener's body is exactly one call to
    // UpdateMileage and that UpdateMileage's body is empty, so a location change recalculates nothing on the running
    // build. The game's origin cache (MilePost._originMilePosts) maps a prefix to the origin milepost object found on
    // the first lookup; it holds the object, not its location, so an edit leaves it alone and the scene checks that it
    // did. The displayed text is set on the text synchronizer and its rendered texts; nothing recalculates it from the
    // binding.
    internal sealed class MilepostWorld : TrackMarkerWorld, IMilepostWorld {
        internal const string SynchronizerType = "Helpers.TextSynchronizer";
        internal MilepostWorld() {
            MilepostAccess.RequireCompatibleMilePost();
        }
        protected override bool Belongs(GameObject g) => g.GetComponent<MilePost>() != null;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs, MilepostScene.Component);
        public override bool StillIdentifies(object target, TargetIdentity identity) {
            var g = target as GameObject;
            return g != null && identity.Component == MilepostScene.Component && Loaded(g) && g.scene.name == identity.Scene && g.GetComponent<MilePost>() != null
                && SceneHierarchy.PathOf(g.transform) == identity.Path;
        }
        public override string PatternProblem(object target) => MarkerCheckReadiness(target as GameObject) ??
            MilepostProblem(target as GameObject, CurrentReferrers(), SetupHolders(), availableForCheck: VisibleForCheck(target as GameObject));
        public override string PlacementProblem(object target) => MilepostProblem(target as GameObject, null, null, true);
        // Why the object does not conform to the supported milepost pattern, or null. Shared with the inventory.
        internal static Refusal MilepostRefusal(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false, bool availableForCheck = false) {
            if (!availableForCheck && !Loaded(go)) return new Refusal(RefusalCode.Scene, "This object is not loaded, so you can't edit its milepost");
            var components = go.GetComponents<Component>();
            if (components.Any(c => c == null)) return new Refusal(RefusalCode.Structure, "Missing script on the milepost object");
            var posts = go.GetComponents<MilePost>();
            if (posts.Length != 1) return new Refusal(RefusalCode.Structure, posts.Length == 0 ? "The object has no milepost component" : "The object has more than one milepost component");
            var markers = go.GetComponents<TrackMarker>();
            if (markers.Length != 1) return new Refusal(RefusalCode.Structure, markers.Length == 0 ? "The milepost has no track marker" : "The milepost has more than one track marker");
            if (go.GetComponent<TrackCurveMeshBuilder>() != null) return new Refusal(RefusalCode.Structure, "The milepost also has a crossing-pad builder. This combination is not supported");
            if (go.GetComponent<TextSynchronizer>() == null) return new Refusal(RefusalCode.Structure, "The milepost has no text synchronizer");
            var m = markers[0];
            var type = m.type.ToString();
            if (type != "Generic") return new Refusal(RefusalCode.Structure, "A milepost needs a Generic track marker for editing. This marker is " + type);
            var milepost = posts[0];
            // The milepost's own listener and property belong to the pattern, as the colocated relative position's reference does.
            return ConsumersRefusal(go, m, references, setups,
                (owner, field) => owner is Component c && c.gameObject == go && ((c is TrackRelativePosition && field == "_marker") || ReferenceEquals(c, milepost)),
                placementOnly, listener => ReferenceEquals(listener.Target, milepost) && listener.Method.Name == "TrackMarkerOnOnLocationChanged");
        }
        internal static string MilepostProblem(GameObject go, ReferenceScan references, HolderIndex setups, bool placementOnly = false, bool availableForCheck = false) =>
            MilepostRefusal(go, references, setups, placementOnly, availableForCheck)?.Detail;
        MilepostState IMilepostWorld.Milepost(object target) {
            var go = (GameObject)target;
            var component = go.GetComponent<MilePost>() ?? throw new InvalidOperationException("The object no longer has a milepost component");
            var name = component.prefix;
            var cache = MilepostAccess.OriginMilePosts();
            string cached;
            if (cache == null || name == null || !cache.Contains(name)) cached = MilepostState.NotCached;
            else cached = MilepostState.CachedAs(cache[name] is Component held && held != null ? held.gameObject.scene.name + "/" + SceneHierarchy.PathOf(held.transform) : null);
            var synchronizer = go.GetComponent<TextSynchronizer>();
            return new MilepostState(name, component.origin, component.mileage, synchronizer == null ? null : synchronizer.text,
                Rendered(go), Model(go), cached, go.activeInHierarchy);
        }
        // Every rendered text below the post, in hierarchy order. A text object that has never been awake shows nothing yet.
        static string Rendered(GameObject go) => String.Join("|", go.GetComponentsInChildren<TMPro.TMP_Text>(true).Select(t => t.text));
        // The meshes and materials below the post, by path and asset identity. Shared meshes and materials are read without
        // instantiating them. A rendered text creates its mesh and material when it wakes and adds sub-mesh children when it
        // generates text, so objects holding a TMP_Text or TMP_SubMesh are left out: the text comparison covers them.
        static string Model(GameObject go) {
            var text = new StringBuilder();
            foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true).Where(f => !IsText(f.gameObject)))
                text.Append(SceneHierarchy.PathOf(filter.transform)).Append('=').Append(filter.sharedMesh == null ? "none" : filter.sharedMesh.GetInstanceID().ToString(CultureInfo.InvariantCulture)).Append(';');
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true).Where(r => !IsText(r.gameObject)))
                text.Append(SceneHierarchy.PathOf(renderer.transform)).Append(':').Append(String.Join(",", renderer.sharedMaterials.Select(m => m == null ? "none" : m.GetInstanceID().ToString(CultureInfo.InvariantCulture)))).Append(';');
            return text.ToString();
        }
        static bool IsText(GameObject g) => g.GetComponent<TMPro.TMP_Text>() != null || g.GetComponent<TMPro.TMP_SubMesh>() != null;
    }
}
