// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime {
    // Checked definition errors become InvalidDefinition; unexpected exceptions stay Unknown.
    public sealed class InvalidPatchDefinitionException : InvalidOperationException {
        public InvalidPatchDefinitionException(string? message, RefusalCode refusalCode = RefusalCode.None) : base(message) { RefusalCode = refusalCode; }
        public RefusalCode RefusalCode { get; }
    }
    public enum Capability { Checked, Unchecked, Incompatible }
    public sealed class TargetIdentity {
        internal TargetIdentity() { }
        public TargetIdentity(string scene, string path, string component, string structure = null, string padMarkerId = null) {
            Scene = scene; Path = path; Component = component; Structure = structure; PadMarkerId = padMarkerId;
        }
        public string Scene { get; internal set; }
        public string Path { get; internal set; }
        public string Component { get; internal set; }
        public string Structure { get; internal set; }
        // Disambiguates crossbucks sharing a hierarchy path (e.g. Old River Rd); Path remains the raw hierarchy path.
        public string PadMarkerId { get; internal set; }
        public const string PadMarkerMember = "padMarkerId";
        // Disambiguates non-crossbuck targets sharing path and component (markerId or x/z mapPosition); null when unique.
        public string MarkerId { get; set; }
        public double[] MapPosition { get; set; }
        public const string MarkerIdMember = "markerId", MapPositionMember = "mapPosition";
        // Meter tolerance for single-precision mapPosition keys; never a nearest-object search radius.
        public const double MapPositionTolerance = 0.05;
        public bool Keyed => MarkerId != null || MapPosition != null;
        public const string PadMarkerNotAccepted = "Use padMarkerId only for a crossbuck at an unprotected crossing when more than one crossbuck shares its path. " + WindowGuidance.RemovePadMarkerId;
        internal static bool SameObject(JObject target, TargetIdentity identity) {
            if (target == null || identity == null) return false;
            try { return SameObject(PatchEngine.ParseTarget(target), identity); }
            catch (InvalidOperationException) { return false; }
        }
        public string Label => Scene + "/" + Path + (PadMarkerId == null ? "" : " (pad marker " + PadMarkerId + ")") + (MarkerId == null ? "" : " (marker " + MarkerId + ")")
            + (MapPosition == null ? "" : " (at " + TargetKeys.Number(MapPosition[0]) + ", " + TargetKeys.Number(MapPosition[1]) + ")") + " [" + Component + "]";
        public static bool SameObject(TargetIdentity a, TargetIdentity b) =>
            a != null && b != null && a.Scene == b.Scene && ModObjects.SamePath(a.Path, b.Path) && a.Component == b.Component && a.PadMarkerId == b.PadMarkerId && SameKey(a, b);
        static bool SameKey(TargetIdentity a, TargetIdentity b) =>
            a.MarkerId == b.MarkerId && (a.MapPosition == null) == (b.MapPosition == null) && (a.MapPosition == null || TargetKeys.Matches(a.MapPosition, b.MapPosition));
        internal string Text => Scene + "|" + ModObjects.Canonical(Path) + "|" + Component + "|" + Structure + "|" + PadMarkerId + "|" + MarkerId + "|"
            + (MapPosition == null ? "" : TargetKeys.Number(MapPosition[0]) + "," + TargetKeys.Number(MapPosition[1]));
        internal static bool SameText(TargetIdentity a, TargetIdentity b) {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if ((a.Scene ?? "") != (b.Scene ?? "") || (a.Component ?? "") != (b.Component ?? "")
                || (a.Structure ?? "") != (b.Structure ?? "") || (a.PadMarkerId ?? "") != (b.PadMarkerId ?? "")
                || (a.MarkerId ?? "") != (b.MarkerId ?? "")) return false;
            if (!ModObjects.SamePath(a.Path, b.Path)) return false;
            if (a.MapPosition == null || b.MapPosition == null) return a.MapPosition == null && b.MapPosition == null;
            return TargetKeys.Number(a.MapPosition[0]) == TargetKeys.Number(b.MapPosition[0])
                && TargetKeys.Number(a.MapPosition[1]) == TargetKeys.Number(b.MapPosition[1]);
        }
        internal TargetIdentity Unkeyed() => new TargetIdentity(Scene, Path, Component, Structure, PadMarkerId);
        internal TargetIdentity At(string path) => new TargetIdentity(Scene, path, Component, Structure, PadMarkerId) { MarkerId = MarkerId, MapPosition = MapPosition };
        internal JObject ToJson() {
            var value = new JObject { ["scene"] = Scene, ["path"] = Path, ["component"] = Component };
            if (Structure != null) value["structure"] = Structure;
            if (PadMarkerId != null) value[PadMarkerMember] = PadMarkerId;
            if (MarkerId != null) value[MarkerIdMember] = MarkerId;
            if (MapPosition != null) value[MapPositionMember] = new JArray(MapPosition[0], MapPosition[1]);
            return value;
        }
    }
    public sealed class TargetKey {
        public TargetKey(string markerId, double[] mapPosition) { MarkerId = markerId; MapPosition = mapPosition; }
        // Matches any key so unavailable-capability placeholders fail with their build reason rather than key mismatch.
        public static readonly TargetKey Any = new TargetKey(null, null);
        public string MarkerId { get; }
        public double[] MapPosition { get; }
    }
    public enum TargetKeyKind { MarkerId, PadMarkerId, MapPosition }
    public static class TargetKeys {
        public const string RequiredVersion = "0.5.0";
        public const string MarkerComponent = "Track.TrackMarker";
        public static TargetKeyKind KindOf(IEnumerable<string> components, bool crossbuck) =>
            crossbuck ? TargetKeyKind.PadMarkerId : components != null && components.Contains(MarkerComponent) ? TargetKeyKind.MarkerId : TargetKeyKind.MapPosition;
        public static TargetIdentity For(string scene, string path, string component, string markerId, double[] mapPosition, int holders, string structure = null) {
            var identity = new TargetIdentity(scene, path, component, structure);
            if (holders < 2) return identity;
            if (!String.IsNullOrEmpty(markerId)) identity.MarkerId = markerId;
            else if (mapPosition != null && mapPosition.Length >= 2) identity.MapPosition = new[] { Math.Round(mapPosition[0], 2), Math.Round(mapPosition[1], 2) };
            return identity;
        }
        public static bool Matches(double[] a, double[] b) =>
            a != null && b != null && a.Length >= 2 && b.Length >= 2 && Math.Abs(a[0] - b[0]) <= TargetIdentity.MapPositionTolerance && Math.Abs(a[1] - b[1]) <= TargetIdentity.MapPositionTolerance;
        // Unreadable keys (null) never match.
        public static bool Matches(TargetIdentity identity, TargetKey key) {
            if (key == null) return false;
            if (ReferenceEquals(key, TargetKey.Any)) return true;
            if (identity.MarkerId != null) return key.MarkerId == identity.MarkerId;
            return identity.MapPosition == null || Matches(identity.MapPosition, key.MapPosition);
        }
        internal static string Number(double value) => ShownNumber.Text(value);
    }
    public sealed class Placement {
        internal const string SeparatePartMember = "separatePart";
        internal Placement() { }
        public Placement(double[] position, double[] rotation) { Position = position; Rotation = rotation; }
        public double[] Position { get; internal set; }
        public double[] Rotation { get; internal set; }
        // For following placements, Position/Rotation hold the follow anchor evaluation (null until evaluated).
        public FollowingPlacement Following { get; internal set; }
        // Captures the moving frame's map placement at read time so reapplying returns the child to its place in that frame.
        public Placement Frame { get; internal set; }
        internal bool? SeparatePart { get; set; }
        internal bool SerializedPart { get; set; }
        internal Placement InFrame(Placement now) {
            if (Frame == null || now?.Position == null || now.Rotation == null) return this;
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(Frame.Rotation));
            var local = QuaternionMath.Rotate(inverse, new[] { Position[0] - Frame.Position[0], Position[1] - Frame.Position[1], Position[2] - Frame.Position[2] });
            var turn = QuaternionMath.Normalize(now.Rotation);
            var moved = QuaternionMath.Rotate(turn, local);
            return new Placement(new[] { now.Position[0] + moved[0], now.Position[1] + moved[1], now.Position[2] + moved[2] },
                QuaternionMath.Normalize(QuaternionMath.Multiply(turn, QuaternionMath.Multiply(inverse, Rotation)))) {
                    Frame = new Placement((double[])now.Position.Clone(), (double[])now.Rotation.Clone()), SeparatePart = SeparatePart, SerializedPart = SerializedPart
                };
        }
    }
    // Desired or observed state; null members are left untouched on apply.
    public sealed class ObjectState {
        public ObjectState(Placement? placement, bool? active) : this(placement, active, null) { }
        public ObjectState(Placement? placement, bool? active, MarkerBinding? marker) : this(placement, active, marker, null) { }
        public ObjectState(Placement? placement, bool? active, MarkerBinding? marker, CrossingCoverage? coverage, StarterSetting? starter = null, string? crossingBell = null) { CrossingBell = crossingBell; Placement = placement; Active = active; Marker = marker; Coverage = coverage; Starter = starter; }
        ObjectState Clone() => (ObjectState)MemberwiseClone();
        public Placement? Placement { get; private set; }
        internal ObjectState At(Placement placement) { var copy = Clone(); copy.Placement = placement; return copy; }
        public bool? Active { get; }
        public MarkerBinding? Marker { get; private set; }
        internal ObjectState WithMarker(MarkerBinding marker) { var copy = Clone(); copy.Marker = marker; return copy; }
        // Mod coverage lists only explicit overrides; observed coverage lists every circuit of the crossing.
        public CrossingCoverage? Coverage { get; }
        public string? CrossingBell { get; }
        public StarterSetting? Starter { get; }
        public ConstructionSegments Segments { get; private set; }
        public ObjectState WithSegments(ConstructionSegments segments) { var copy = Clone(); copy.Segments = segments; return copy; }
        public string? MarkerId { get; private set; }
        public ObjectState WithMarkerId(string? markerId) { var copy = Clone(); copy.MarkerId = markerId; return copy; }
        public double? PadLength { get; private set; }
        public ObjectState WithPadLength(double? length) { var copy = Clone(); copy.PadLength = length; return copy; }
        // Distinguishes a modification overlay (LeavesActivity=true, keeps prior disables) from a complete desired state (null Active restores group activity).
        public bool LeavesActivity { get; private set; }
        public ObjectState LeavingActivity() { var copy = Clone(); copy.LeavesActivity = true; return copy; }
    }
    public static class SceneTargetMapCheck {
        public const string Mismatch = "The scene target map is neither the loaded map nor one of its layers";
        // Game's default editor map before a map is chosen (MapIdentifiers.EditorDefault); never offered in New Game.
        public const string EditorDefaultMap = "rr/editor-default-map";
        public static string[] Valid(SceneTargetHandler scene) {
            var patches = (scene.MapPatchIds ?? Enumerable.Empty<string>()).ToArray();
            return scene.MapIds.Where(id => !patches.Contains(id, StringComparer.Ordinal)).ToArray();
        }
        // Map patches only exist in the map editor context; the game skips scene patch files targeting them in play.
        public static string Problem(SceneTargetHandler scene, string mapId) {
            var maps = scene.MapIds.ToArray();
            if (!maps.Contains(mapId, StringComparer.Ordinal)) return Mismatch;
            if ((scene.MapPatchIds ?? Enumerable.Empty<string>()).Contains(mapId, StringComparer.Ordinal))
                return mapId + " is a map patch. The scene patch file wasn't applied; bottom map layer: "
                    + PatchEditingSession.SceneTargetMapFor(maps) + ". Use the bottom map layer.";
            return null;
        }
    }
    public sealed class Outcome {
        public bool Applied { get; internal set; }
        public string Error { get; internal set; }
        public object ResolvedTarget { get; internal set; }
        public FailureCause Cause { get; internal set; }
        public bool MapEditorOnly { get; internal set; }
        public TargetIdentity Target { get; internal set; }
        public bool UpdatesPadGeometry { get; internal set; }
        public bool Unchanged { get; internal set; }
        // Edit reverted the value back to the object's state without this mod.
        public bool Reverted { get; internal set; }
        public FailureKind Failure { get; internal set; }
        public RefusalCode RefusalCode { get; internal set; }
        internal bool WasGuarded { get; set; }
        internal bool ExternalMarkerIdConflict { get; set; }
        internal bool GroupedMarkerIdConflict { get; set; }
        // One line per setting remaining or uncertain after an incomplete cleanup.
        public IReadOnlyList<string> Remaining { get; internal set; } = Array.Empty<string>();
        // A follow-up line for the window after an applied edit, such as the ID prefix it taught.
        public string Notice { get; internal set; }
    }
    public sealed class ReentryResult {
        internal ReentryResult(int retained, int released, IReadOnlyList<string> failures) { Retained = retained; Released = released; Failures = failures; }
        public int Retained { get; }
        public int Released { get; }
        // Failed releases keep their targets recorded so the next load attempt retries them.
        public IReadOnlyList<string> Failures { get; }
    }
    public sealed class ScenePatchFileResult {
        public string Error { get; internal set; }
        public IReadOnlyDictionary<string, Outcome> Outcomes { get; internal set; }
        public bool MapEditorOnly { get; internal set; }
        public string EarlyRouteUnavailable { get; internal set; }
        // Skipped as a whole for another map context; not a failure of the file or patcher.
        public string NotApplicable { get; internal set; }
        internal bool SceneCheckFailed { get; set; }
    }
    public sealed class PatchEngine {
        readonly SceneTargetHandler scene;
        string NotApplicable(string problem, string mapId) {
            if (problem != SceneTargetMapCheck.Mismatch) return problem;
            var maps = scene.MapIds.ToArray();
            // Ignore the editor's transient default map before a map is chosen.
            if (maps.Length != 0 && maps[0] == SceneTargetMapCheck.EditorDefaultMap) return null;
            return "The scene patch file is for map " + mapId + ", which is neither the loaded map " + (maps.Length == 0 ? "unknown" : maps[0]) +
                " nor one of its layers (" + (maps.Length < 2 ? "none" : String.Join(", ", maps.Skip(1))) + "). Its modifications weren't applied";
        }
        readonly Dictionary<string, Outcome> failed = new Dictionary<string, Outcome>();
        readonly Dictionary<(string File, string Id), (string Revision, object Target)> earlyMarkers =
            new Dictionary<(string, string), (string, object)>();
        readonly HashSet<object> unsafeTargets = new HashSet<object>(ByIdentity.Instance);
        readonly Dictionary<object, IReadOnlyList<string>> remainingState = new Dictionary<object, IReadOnlyList<string>>(ByIdentity.Instance);
        readonly HashSet<object> awaitingOutput = new HashSet<object>(ByIdentity.Instance);
        readonly Dictionary<object, ObjectState> underlying = new Dictionary<object, ObjectState>();
        // Recorded in resolution order so reentry distinguishes retained objects from reconstructed ones.
        readonly Dictionary<object, TargetIdentity> identities = new Dictionary<object, TargetIdentity>(ByIdentity.Instance);
        readonly List<object> resolutionOrder = new List<object>();
        // Mod object removed from scene, but releasing its owned state failed.
        readonly HashSet<object> awaitingRelease = new HashSet<object>(ByIdentity.Instance);
        // Removal failed after building a mod object; comparing settings cannot verify cleanup.
        readonly HashSet<object> awaitingRemoval = new HashSet<object>(ByIdentity.Instance);
        HashSet<string> sharedAdditions = new HashSet<string>(StringComparer.Ordinal);
        internal SceneTargetHandler Scene { get { return scene; } }
        public Func<IEnumerable<LoadedMod>> AdditionalMarkerClaimSources { get; set; }

        internal Dictionary<string, List<PatchSource>> OtherMarkerIdClaims(string owner) =>
            MarkerIdClaims.Loaded(scene, (AdditionalMarkerClaimSources?.Invoke() ?? Enumerable.Empty<LoadedMod>())
                .Where(mod => mod?.Source.Identifier != owner));
        internal sealed class Modification {
            internal string Id; internal TargetIdentity Identity; internal ObjectState State; internal string[] Dependencies;
            internal TargetIdentity Source;
            internal TargetIdentity DestinationController;
            internal string SourceBuild;
            internal string[] PartMarkerIds = new string[0];
            internal TrackLocation[] PartTrackLocations;
            // Duplicated spawn point's game object name (teleport name); null uses mark name.
            internal string TeleportName;
        }
        // Prefix for JSON stage traces parsed by native test observation and attempt summary tools.
        public const string AttemptTrace = "Attempt trace: ";
        void Observe(string stage, string scenePatchFile, string id = null, string path = null, string error = null) {
            PatcherLog.Debug(() => AttemptTrace + new JObject {
                ["stage"] = stage, ["document"] = scenePatchFile, ["id"] = id,
                ["path"] = path, ["error"] = error,
                ["engineRuntimeId"] = RuntimeHelpers.GetHashCode(this)
            }.ToString(Newtonsoft.Json.Formatting.None));
        }
        public PatchEngine(SceneTargetHandler scene) { this.scene = scene ?? throw new ArgumentNullException(nameof(scene)); }
        void Track(TargetIdentity identity, object target) {
            if (target == null || identities.ContainsKey(target)) return;
            identities.Add(target, identity); resolutionOrder.Add(target);
        }
        // Reentry retains objects still matching their identity or unsettled, and releases gone/reconstructed ones.
        public ReentryResult Reenter() {
            failed.Clear();
            earlyMarkers.Clear();
            int retained = 0, released = 0;
            var failures = new List<string>();
            foreach (var target in resolutionOrder.ToArray()) {
                var identity = identities[target];
                var removed = awaitingRelease.Contains(target);
                bool present;
                try { present = !removed && ((Matches(identity) ?? Array.Empty<object>()).Any(m => ReferenceEquals(m, target)) || scene.Unsettled(target)); }
                catch (Exception e) { failures.Add(Describe(identity) + ": the patcher couldn't check the existing object and left it unchanged: " + PatcherLog.Reason(e)); retained++; continue; }
                if (present) { retained++; continue; }
                try { Forget(target); }
                catch (Exception e) {
                    failures.Add(Describe(identity) + (removed ? ": owned state of the removed object remains: " : ": owned state of the reconstructed object remains: ") + PatcherLog.Reason(e));
                    continue;
                }
                foreach (var built in builtObjects.Values) foreach (var id in built.Where(pair => ReferenceEquals(pair.Value, target)).Select(pair => pair.Key).ToArray()) built.Remove(id);
                released++;
            }
            return new ReentryResult(retained, released, failures);
        }
        static string Describe(TargetIdentity identity) => identity.Label;
        public ScenePatchFileResult Apply(string json) { return Apply(json, ""); }
        public ScenePatchFileResult Apply(string json, string scenePatchFileKey) {
            return Apply(json, scenePatchFileKey, null);
        }
        public ScenePatchFileResult Apply(string json, string scenePatchFileKey, IReadOnlyDictionary<string, InspectedTarget> inspectedTargets) {
            return ApplyScenePatchFile(json, scenePatchFileKey, inspectedTargets, null, false);
        }
        internal ScenePatchFileResult ApplyLoaded(LoadedMod mod, IReadOnlyDictionary<string, string> markerConflicts) =>
            ApplyScenePatchFile(mod.Json, mod.Source.Identifier, null, null, false, markerConflicts);
        // Explicit file-version choice retries failed IDs while respecting cleanup guards.
        internal ScenePatchFileResult ApplyFileVersion(string json, string scenePatchFileKey) {
            return ApplyScenePatchFile(json, scenePatchFileKey, null, null, true);
        }
        public ScenePatchFileResult BeforeNativeCheck(string json, string scenePatchFileKey, TargetIdentity target) {
            return BeforeNativeCheck(json, scenePatchFileKey, target, null, null, null);
        }
        internal ScenePatchFileResult BeforeNativeCheck(string json, string scenePatchFileKey, TargetIdentity target, object nativeTarget,
            IReadOnlyDictionary<string, string> markerConflicts, IEnumerable<(string Scene, string Path)> otherTargets) {
            if (target == null) throw new ArgumentNullException(nameof(target));
            return ApplyScenePatchFile(json, scenePatchFileKey, null, null, false, markerConflicts, target, nativeTarget, otherTargets);
        }
        // New game reads spawn points before world-load apply (ApplyNewGameSetup); apply eligible fixed spawns early.
        public ScenePatchFileResult BeforeNewGameStart(string json, string scenePatchFileKey) {
            return ApplyScenePatchFile(json, scenePatchFileKey, null, EarlySpawn, false);
        }
        delegate bool EarlyRoute(string id, JObject entry, out string unavailable);
        ScenePatchFileResult ApplyScenePatchFile(string json, string scenePatchFileKey, IReadOnlyDictionary<string, InspectedTarget> inspectedTargets, EarlyRoute early, bool retryFailures,
            IReadOnlyDictionary<string, string> markerConflicts = null, TargetIdentity marker = null, object nativeTarget = null,
            IEnumerable<(string Scene, string Path)> otherTargets = null) {
            if (scenePatchFileKey == null) throw new ArgumentNullException(nameof(scenePatchFileKey));
            Observe("document-dispatch", scenePatchFileKey);
            var result = new ScenePatchFileResult();
            var outcomes = new Dictionary<string, Outcome>(); result.Outcomes = outcomes;
            var scenePatchFile = ScenePatchFile.Load(json);
            if (!scenePatchFile.CanWrite) { result.Error = scenePatchFile.Error; result.MapEditorOnly = true; return result; }
            try {
                var mapProblem = SceneTargetMapCheck.Problem(scene, (string)scenePatchFile.Root["sourceMap"]["mapId"]);
                if (mapProblem != null) { result.Error = mapProblem; result.MapEditorOnly = true; result.NotApplicable = NotApplicable(mapProblem, (string)scenePatchFile.Root["sourceMap"]["mapId"]); return result; }
                if (scene.Capability == Capability.Incompatible) { result.Error = "Placement capability is incompatible"; return result; }
                var groupedMarkerConflicts = markerConflicts != null;
                if (markerConflicts == null && early == null && AdditionalMarkerClaimSources != null)
                    markerConflicts = OtherMarkerIdClaims(scenePatchFileKey).ToDictionary(
                        claim => claim.Key, claim => MarkerIdClaims.OtherFile(claim.Key, claim.Value), StringComparer.Ordinal);
                var entries = Entries(scenePatchFile.Modifications);
                sharedAdditions = SharedAdditionIds(entries.Values);
                Plan(scenePatchFile.Modifications, scenePatchFileKey, markerConflicts);
                var visiting = new HashSet<string>();
                if (marker != null) {
                    var selected = EarlyMarkerEntry(entries, scenePatchFileKey, marker, nativeTarget, markerConflicts, otherTargets, out var unavailable);
                    result.EarlyRouteUnavailable = unavailable;
                    if (selected != null) {
                        Execute(selected, entries, outcomes, visiting, scenePatchFileKey, inspectedTargets, retryFailures, markerConflicts, groupedMarkerConflicts, json, earlyMarker: true);
                        foreach (var item in outcomes.ToArray()) {
                            if (item.Value.Applied)
                                earlyMarkers[(scenePatchFileKey, item.Key)] = (json, item.Value.ResolvedTarget);
                            else if (!item.Value.WasGuarded && (item.Value.Failure == FailureKind.Refused ||
                                    item.Value.Failure == FailureKind.Restored || item.Value.Failure == FailureKind.DependencyFailed)) {
                                result.EarlyRouteUnavailable = result.EarlyRouteUnavailable ?? "Early marker application deferred: " + item.Value.Error;
                                outcomes.Remove(item.Key);
                            }
                        }
                    }
                    return result;
                }
                // Independent modifications execute in ordinal key order regardless of JSON property order.
                foreach (var id in entries.Keys) {
                    if (early != null && !early(id, entries[id], out var unavailable)) {
                        if (unavailable != null) result.EarlyRouteUnavailable = unavailable;
                        continue;
                    }
                    Execute(id, entries, outcomes, visiting, scenePatchFileKey, inspectedTargets, retryFailures, markerConflicts, groupedMarkerConflicts,
                        early == null && inspectedTargets == null && !retryFailures ? json : null);
                }
                // Remove mod objects dropped from the file; skip on early routes which apply only a subset.
                if (early == null) foreach (var gone in BuiltFor(scenePatchFileKey).Where(pair => !entries.TryGetValue(pair.Key, out var entry) || entry[ModObjects.SourceMember] == null)
                    .OrderByDescending(pair => identities.TryGetValue(pair.Value, out var known) ? Standing(known).Path.Length : 0).ToArray())
                    try { RemoveModObject(scenePatchFileKey, gone.Key, gone.Value); } catch (Exception e) { PatcherLog.Debug("The patcher couldn't remove a mod object that is no longer in its scene patch file: " + PatcherLog.Reason(e)); }
            } catch (Exception e) { result.Error = "Scene check failed: " + PatcherLog.Reason(e); result.SceneCheckFailed = true; }
            finally { Unplan(); }
            return result;
        }
        internal void Plan(JObject modifications, string owner, IReadOnlyDictionary<string, string> markerConflicts = null) {
            if (!scene.UsesPlannedState) return;
            var desired = new Dictionary<object, ObjectState>(ByIdentity.Instance);
            foreach (var entry in Entries(modifications)) {
                if (entry.Value["starterPlacement"] == null) continue;
                if (markerConflicts != null && MarkerIdClaims.Declarations(entry.Value).Any(markerConflicts.ContainsKey)) continue;
                try {
                    var parsed = Parse(entry.Value, owner, entry.Key);
                    var target = ResolveUnique(parsed.Identity);
                    desired[target] = desired.TryGetValue(target, out var before) ? Overlay(before, parsed.State) : parsed.State;
                } catch (InvalidOperationException) { }
            }
            scene.Plan(desired);
        }
        internal void Unplan() { scene.Plan(null); }
        static bool RelatedMarkerPath(string a, string b) {
            if (a == null || b == null) return false;
            a = ModObjects.Canonical(a); b = ModObjects.Canonical(b);
            return a == b || a.StartsWith(b + "/", StringComparison.Ordinal) || b.StartsWith(a + "/", StringComparison.Ordinal);
        }
        string EarlyMarkerEntry(SortedDictionary<string, JObject> entries, string file, TargetIdentity marker, object nativeTarget,
            IReadOnlyDictionary<string, string> conflicts, IEnumerable<(string Scene, string Path)> otherTargets, out string unavailable) {
            unavailable = null;
            var roots = entries.Where(item => item.Value["target"] is JObject target && (string)target["scene"] == marker.Scene &&
                ModObjects.SamePath((string)target["path"], marker.Path) && (string)target["component"] == marker.Component).ToArray();
            if (roots.Length == 0) return null;

            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var checkedIds = new HashSet<string>(StringComparer.Ordinal);
            var renames = new Dictionary<object, string>(ByIdentity.Instance);
            var targets = new HashSet<object>(ByIdentity.Instance);
            var paths = new List<TargetIdentity>();
            try {
                if (roots.Length > 1) roots = roots.Where(HasReadableDefinition).ToArray();
                if (roots.Length == 0) return null;
                if (roots.Length != 1) throw new InvalidOperationException("More than one modification targets this marker.");
                Check(roots[0].Key, true);
                // Out-of-order early application is safe only if skipped work cannot touch any target in this chain.
                var skipped = entries.Where(item => !checkedIds.Contains(item.Key));
                if (paths.Any(path => skipped.Any(item => item.Value["target"] is JObject target && (string)target["scene"] == path.Scene &&
                        RelatedMarkerPath((string)target["path"], path.Path) && HasReadableDefinition(item)) ||
                    otherTargets != null && otherTargets.Any(target => target.Scene == path.Scene && RelatedMarkerPath(target.Path, path.Path))))
                    throw new InvalidOperationException("Another modification targets the same object before the map has finished loading.");
                return roots[0].Key;
            } catch (Exception e) {
                unavailable = "Early marker application deferred: " + PatcherLog.Reason(e);
                return null;
            }

            // Skip unreadable definitions here so the regular pass reports them.
            bool HasReadableDefinition(KeyValuePair<string, JObject> item) {
                try { Parse(item.Value, file, item.Key); return true; }
                catch (InvalidOperationException) { return false; }
            }

            void Check(string id, bool root) {
                if (checkedIds.Contains(id)) return;
                if (!visiting.Add(id) || !entries.TryGetValue(id, out var entry))
                    throw new InvalidOperationException("Early marker application needs an available, acyclic dependency chain.");
                var parsed = Parse(entry, file, id);
                var identity = parsed.Identity;
                var state = parsed.State;
                var markerComponent = identity.Component == TargetKeys.MarkerComponent || identity.Component == MilepostScene.Component;
                var renameOnly = state.MarkerId != null && state.Marker == null && state.Starter == null && state.Placement == null;
                if (!markerComponent || parsed.Source != null || state.Active != null || state.PadLength != null ||
                    state.Coverage != null || state.Segments != null ||
                    state.Placement?.Following != null || state.Placement?.SeparatePart != null ||
                    (root ? state.Marker?.Location == null && state.Starter?.Track?.Location == null && !renameOnly : !renameOnly))
                    throw new InvalidOperationException("Apply this modification after the world loads.");
                if (conflicts != null && MarkerIdClaims.Declarations(entry).Any(conflicts.ContainsKey))
                    throw new InvalidOperationException("A declared marker ID conflicts with another scene patch file.");
                if (state.MarkerId != null && entries.Any(item => item.Key != id && MarkerIdClaims.Declarations(item.Value).Contains(state.MarkerId)))
                    throw new InvalidOperationException("Another modification in this file declares the marker ID.");
                var matches = Matches(identity);
                if (UnresolvedTarget(matches) != null || root && nativeTarget != null && !ReferenceEquals(nativeTarget, matches[0]))
                    throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
                var resolved = matches[0];
                if (!targets.Add(resolved) || IsUnsafe(resolved) || failed.ContainsKey(FailedKey(file, id)))
                    throw new InvalidOperationException("The target isn't ready for early application.");
                if (root && marker.Structure != null && identity.Structure != null && identity.Structure != marker.Structure)
                    throw new InvalidOperationException("The target structure differs from the marker's structure.");

                foreach (var dep in parsed.Dependencies) Check(dep, false);
                Preflight(resolved, state.MarkerId);
                var desired = Evaluate(RecordedState(resolved, state).LeavingActivity());
                if (renames.Count != 0) scene.CheckEarlyRelationships(resolved, desired, renames);
                else CheckRelationships(resolved, desired);
                if (state.MarkerId != null) {
                    if (renames.Values.Contains(state.MarkerId)) throw new InvalidOperationException("The early modifications declare the same marker ID.");
                    renames.Add(resolved, state.MarkerId);
                }
                paths.Add(identity);
                visiting.Remove(id);
                checkedIds.Add(id);
            }
        }
        // Defer non-trivial or unavailable spawns to world-load without recording a failure yet.
        bool EarlySpawn(string id, JObject entry, out string unavailable) {
            unavailable = null;
            try {
                var parsed = Parse(entry, null, id); var identity = parsed.Identity;
                // Duplicated spawns stay below map priorities, so new games never start at them.
                if (parsed.Source != null) return false;
                if (identity.Component != SpawnPoints.Component || identity.Structure != null && identity.Structure != SpawnPoints.Structure) return false;
                var state = parsed.State;
                if (parsed.Dependencies.Length != 0 || state.Placement?.Following != null || state.Marker != null || state.Coverage != null || state.CrossingBell != null ||
                    state.Starter != null || state.Segments != null || state.MarkerId != null || state.PadLength != null) {
                    unavailable = "Modification " + id + " must wait for the world to load because it has dependencies, following placement, or relationships.";
                    return false;
                }
                try {
                    var matches = Matches(identity);
                    if (matches == null || matches.Count != 1 || matches[0] == null) throw new InvalidOperationException("The target isn't yet uniquely identified and available.");
                    if (IsUnsafe(matches[0])) throw new InvalidOperationException("The patcher couldn't verify cleanup for this object.");
                    scene.Preflight(matches[0]);
                    return true;
                } catch (Exception e) { unavailable = "A prerequisite for placing spawn points before the new game starts is unavailable: " + PatcherLog.Reason(e); return false; }
            } catch (InvalidOperationException) { return false; }
        }
        Outcome Execute(string id, SortedDictionary<string,JObject> entries, Dictionary<string,Outcome> outcomes, HashSet<string> visiting, string scenePatchFileKey, IReadOnlyDictionary<string, InspectedTarget> inspectedTargets, bool retryFailures,
            IReadOnlyDictionary<string, string> markerConflicts, bool groupedMarkerConflicts, string revision, bool earlyMarker = false) {
            Outcome prior;
            if (outcomes.TryGetValue(id, out prior)) return prior;
            var outcome = new Outcome();
            if (!visiting.Add(id)) { outcome.Error = "The modification dependencies form a cycle"; outcome.Cause = FailureCause.InvalidDefinition; outcome.Failure = FailureKind.Refused; return outcome; }
            var key = FailedKey(scenePatchFileKey, id);
            object builtNow = null;
            Exception mutationFailure = null;
            try {
                var item = entries[id];
                var conflict = markerConflicts == null ? null : MarkerIdClaims.Declarations(item).FirstOrDefault(markerConflicts.ContainsKey);
                if (conflict != null) {
                    outcome.ExternalMarkerIdConflict = true;
                    outcome.GroupedMarkerIdConflict = groupedMarkerConflicts;
                    outcome.Target = TryParseTarget(item["target"] as JObject);
                    throw new InvalidPatchDefinitionException(markerConflicts[conflict]);
                }
                if (failed.ContainsKey(key)) {
                    var priorFailure = failed[key];
                    if (retryFailures && (priorFailure.ResolvedTarget == null || !IsUnsafe(priorFailure.ResolvedTarget))) failed.Remove(key);
                }
                if (failed.ContainsKey(key)) {
                    Observe("retry-blocked", scenePatchFileKey, id);
                    var previous = failed[key];
                    outcome.Error = "Operation already failed during this load: " + previous.Error;
                    outcome.Cause = previous.Cause; outcome.MapEditorOnly = previous.MapEditorOnly; outcome.Target = previous.Target;
                    outcome.Failure = FailureKind.AlreadyFailed; outcome.Remaining = previous.Remaining;
                    outcomes[id] = outcome;
                    return outcome;
                }
                var unsupported = UnsupportedContent(id, item);
                if (unsupported != null) { outcome.MapEditorOnly = true; throw new InvalidOperationException(unsupported); }
                var shared = AdditionIds(item).FirstOrDefault(sharedAdditions.Contains);
                if (shared != null) throw new InvalidPatchDefinitionException(SharedAddition(shared));
                outcome.Target = TryParseTarget(item["target"] as JObject);
                string[] dependencies;
                try { dependencies = Dependencies(item); }
                catch (InvalidOperationException e) { throw new InvalidPatchDefinitionException(PatcherLog.Reason(e)); }
                foreach (var dep in dependencies) {
                    if (!entries.ContainsKey(dep)) throw new InvalidPatchDefinitionException("Dependency " + dep + " is missing from the scene patch file");
                    var dependency = Execute(dep, entries, outcomes, visiting, scenePatchFileKey, inspectedTargets, retryFailures, markerConflicts, groupedMarkerConflicts, revision, earlyMarker);
                    if (!dependency.Applied) {
                        outcome.Cause = dependency.Cause;
                        outcome.MapEditorOnly = dependency.MapEditorOnly;
                        outcome.ExternalMarkerIdConflict = dependency.ExternalMarkerIdConflict;
                        throw new AttemptFailure(FailureKind.DependencyFailed, "A required modification failed: " + dep);
                    }
                }
                Modification parsed;
                try { parsed = Parse(item, scenePatchFileKey, id); }
                catch (InvalidOperationException e) {
                    outcome.Cause = FailureCause.InvalidDefinition;
                    outcome.MapEditorOnly = e.Message.StartsWith("Unsupported", StringComparison.Ordinal) || e.Message == "Invalid or unsupported target";
                    throw;
                }
                var identity = parsed.Identity;
                outcome.Target = identity;
                Observe("resolve", scenePatchFileKey, id, identity.Path);
                IReadOnlyList<object> matches;
                try { matches = Matches(identity); } catch (InvalidOperationException) { outcome.Cause = FailureCause.InvalidDefinition; throw; }
                if (parsed.Source != null && UnresolvedTarget(matches) == TargetMissing) {
                    try { builtNow = Build(parsed, scenePatchFileKey); }
                    catch (InvalidOperationException e) when (!(e is AttemptFailure)) { outcome.Cause = FailureCause.InvalidDefinition; throw; }
                    matches = Matches(identity);
                }
                var unresolved = UnresolvedTarget(matches);
                if (unresolved != null) { outcome.Cause = FailureCause.InvalidDefinition; throw new InvalidOperationException(inspectedTargets == null ? unresolved + " " + (unresolved == TargetMissing ? TargetMissingAction : TargetAmbiguousAction) : unresolved); }
                var resolved = matches[0];
                Track(identity, resolved);
                var mapContext = scene.MapIds.ToArray();
                InspectedTarget expected = null;
                if (inspectedTargets != null && (!inspectedTargets.TryGetValue(id, out expected) || expected == null))
                    throw new InvalidOperationException("An inspected target is required for every edited modification");
                expected?.Validate(scene, identity, resolved);
                outcome.ResolvedTarget = resolved;
                if (IsUnsafe(resolved)) throw Guarded(resolved, "Cleanup for this object could not be verified");
                Observe("preflight", scenePatchFileKey, id, identity.Path);
                Preflight(resolved, parsed.State.MarkerId);
                CheckModificationPlacement(resolved, parsed);
                var state = Evaluate(RecordedState(resolved, parsed.State).LeavingActivity());
                CheckRelationships(resolved, state);
                if (revision != null && earlyMarkers.TryGetValue((scenePatchFileKey, id), out var early) &&
                    early.Revision == revision && ReferenceEquals(early.Target, resolved) && StillApplied(state, scene.Read(resolved))) {
                    Observe("early-confirmed", scenePatchFileKey, id, identity.Path);
                    outcome.Applied = true;
                    outcomes[id] = outcome;
                    return outcome;
                }
                Observe("capture", scenePatchFileKey, id, identity.Path);
                Underlying(resolved);
                // Best-effort pre-mutation read for incomplete-cleanup reporting; read failures don't block the attempt.
                ObjectState before;
                try { before = scene.Read(resolved); } catch { before = null; }
                var snapshot = scene.Capture(resolved);
                // Capture and preflight may invoke native callbacks; re-verify match before mutating.
                GuardMutation(identity, resolved, mapContext, expected, state.MarkerId);
                try {
                    Observe("mutation", scenePatchFileKey, id, identity.Path);
                    scene.Apply(resolved, state);
#if SCENE_PATCHER_FAULTS
                    FaultInjection.TripAfterMutation();
#endif
                    Observe("applied", scenePatchFileKey, id, identity.Path);
                } catch (Exception e) {
                    mutationFailure = e;
                    bool restored = false; Exception restoreError = null;
                    Observe("restore-request", scenePatchFileKey, id, identity.Path);
                    try {
#if SCENE_PATCHER_FAULTS
                        FaultInjection.TripRestoration();
#endif
                        restored = scene.Restore(resolved, snapshot);
                    } catch (Exception r) { restoreError = r; }
                    Observe("restore-result", scenePatchFileKey, id, identity.Path, restored ? "verified" : "unverified");
                    if (!restored) {
                        var left = RemainingState.Describe(before, () => scene.Read(resolved), PatcherLog.Reason(restoreError));
                        SetUnsafe(resolved, true, left);
                        throw AttemptFailureWithReason(FailureKind.IncompleteCleanup, "The change failed. Cleanup could not be verified. Reason: ", e, left);
                    }
                    if (AwaitOutput(resolved)) throw AttemptFailureWithReason(FailureKind.AwaitingOutput, "The change failed. The object is back as it was. Wait for the game to finish regenerating terrain before editing it again. Reason: ", e);
                    throw AttemptFailureWithReason(FailureKind.Restored, "The change failed. The object is back as it was. Reason: ", e);
                }
                outcome.Applied = true;
            } catch (Exception e) {
#if SCENE_PATCHER_FAULTS
                FaultInjection.EndAttempt();
#endif
                Exception failure = e;
                // Keep mod object on failed restoration for Recheck; otherwise remove it.
                if (builtNow != null && !unsafeTargets.Contains(builtNow)) {
                    var removalFailure = CleanupFailedModObject(scenePatchFileKey, id, builtNow, mutationFailure ?? e);
                    if (removalFailure != null) {
                        failure = removalFailure;
                        outcome.Cause = FailureCause.Unknown;
                    }
                    BuiltFor(scenePatchFileKey).TryGetValue(id, out var remaining);
                    outcome.ResolvedTarget = remaining;
                }
                outcome.Error = PatcherLog.Reason(failure);
                outcome.RefusalCode = Refusal.CodeOf(failure);
                if (failure is InvalidPatchDefinitionException) outcome.Cause = FailureCause.InvalidDefinition;
                if (outcome.Failure == FailureKind.None) {
                    var attempt = failure as AttemptFailure;
                    outcome.Failure = attempt?.Kind ?? FailureKind.Refused;
                    if (attempt != null) { outcome.Remaining = attempt.Remaining; outcome.WasGuarded = attempt.WasGuarded; }
                    if (outcome.Failure == FailureKind.IncompleteCleanup && outcome.ResolvedTarget == null &&
                        BuiltFor(scenePatchFileKey).TryGetValue(id, out var remaining)) outcome.ResolvedTarget = remaining;
                }
                // Normal pass owns runtime failure deduplication; early marker failures don't suppress it.
                if (!earlyMarker && !outcome.ExternalMarkerIdConflict) failed[key] = outcome;
                Observe("failed", scenePatchFileKey, id, error: outcome.Error);
            }
            finally { visiting.Remove(id); }
            outcomes[id] = outcome;
            return outcome;
        }
        readonly Dictionary<string, Dictionary<string, object>> builtObjects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        Dictionary<string, object> BuiltFor(string scenePatchFileKey) {
            if (!builtObjects.TryGetValue(scenePatchFileKey ?? "", out var built)) builtObjects[scenePatchFileKey ?? ""] = built = new Dictionary<string, object>(StringComparer.Ordinal);
            return built;
        }
        // Places mod objects beside their source (or fallback instance parent) without creating parents.
        internal object Build(Modification parsed, string scenePatchFileKey) {
            var builder = ModObjects.Scene(scene);
            if (builder == null) throw new InvalidOperationException(ModObjects.Unavailable);
            var host = builder as ModObjectHost;
            var sources = Matches(parsed.Source);
            var unresolved = UnresolvedTarget(sources);
            var source = unresolved == null ? sources[0] : null;
            SourceInstance instead = null;
            // Missing-original fallback (ADR 0008): use first loaded non-mod instance with matching build (or any map spawn).
            if (unresolved == TargetMissing && host != null && host.SupportsSources) {
                var candidates = parsed.Identity.Structure == SpawnPoints.Structure ? host.Instances(parsed.Source)
                    : parsed.SourceBuild != null ? host.Identical(parsed.Source, parsed.SourceBuild) : null;
                instead = candidates?.FirstOrDefault(i => i?.Handle != null && !ModObjects.Within(i.Path) && !IsBuilt(i.Handle));
            }
            if (source == null && instead == null) throw new InvalidOperationException(unresolved == TargetMissing ? ModObjects.SourceMissing : ModObjects.SourceAmbiguous);
            var template = source ?? instead.Handle;
            var placement = Evaluate(parsed.State).Placement;
            // Scene markers require a fresh markerId so copies don't steal the original's registration.
            var markerId = parsed.State.MarkerId;
            if (ModObjects.IsSceneMarker(parsed.Identity.Structure)) {
                if (markerId == null) throw new InvalidPatchDefinitionException(ModObjects.NeedsMarkerId);
                var refused = ReplacementMarkerIds.CheckNewUse(scene, template, markerId);
                if (refused != null) throw new InvalidPatchDefinitionException(refused);
            }
            var partSources = host?.PartMarkers(template) ?? Array.Empty<object>();
            if (partSources.Count != parsed.PartMarkerIds.Length) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdCount(partSources.Count, parsed.PartMarkerIds.Length));
            for (var i = 0; i < partSources.Count; i++) {
                var refused = ReplacementMarkerIds.CheckNewUse(scene, partSources[i], parsed.PartMarkerIds[i]);
                if (refused != null) throw new InvalidPatchDefinitionException(refused);
            }
            var from = source != null ? parsed.Source.Path : instead.Path;
            var parent = parsed.DestinationController != null ? Standing(parsed.DestinationController).Path
                : ModObjects.StandsIn(parsed.Identity.Path, parsed.Source.Path, from);
            var root = (parent == null ? "" : parent + "/") + ModObjects.NameOf(parsed.Identity.Path);
            var target = parsed.Identity.At(root);
            object built;
            if (parsed.DestinationController != null) {
                var mastWorld = ModObjects.MastScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
                var masts = (scene as SceneCapabilities)?.MastCapability ?? throw new InvalidOperationException(ModObjects.Unavailable);
                var controllers = Matches(parsed.DestinationController);
                if (UnresolvedTarget(controllers) != null) throw new InvalidOperationException(ModObjects.MastDestinationMissing);
                var controller = controllers[0];
                built = mastWorld.BuildMast(target, template, masts.MapForController(controller, placement), controller);
            } else if ((target.Structure == CrossingPadScene.Structure && parsed.State.Marker?.Location is TrackLocation) || parsed.PartTrackLocations != null) {
                var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
                built = target.Structure == CrossingPadScene.Structure && parsed.State.Marker?.Location is TrackLocation padLocation
                    ? pads.BuildPad(target, template, placement, markerId, padLocation)
                    : pads.BuildCrossing(target, template, placement, parsed.PartMarkerIds, parsed.PartTrackLocations);
            } else if (partSources.Count != 0) {
                built = host.Build(target, template, placement, markerId, parsed.PartMarkerIds);
            } else {
                built = builder.Build(target, template, placement, markerId);
            }
            if (built == null) throw new InvalidOperationException(ModObjects.Unavailable);
            standingRoots[ModObjects.MarkOf(root)] = root;
            BuiltFor(scenePatchFileKey)[parsed.Id] = built;
            Track(parsed.Identity, built);
            try { Prepare(parsed, built, template); }
            catch (Exception e) {
                var removalFailure = CleanupFailedModObject(scenePatchFileKey, parsed.Id, built, e);
                if (removalFailure != null) throw removalFailure;
                throw;
            }
            if (source == null) PatcherLog.Warning(ModObjects.FallbackWarning(scenePatchFileKey, parsed.Id, parsed.Source.Path, instead.Path));
            if (parsed.DestinationController != null) mastCopies.Add(built, parsed);
            return built;
        }
        static AttemptFailure AttemptFailureWithReason(FailureKind kind, string prefix, Exception cause, IReadOnlyList<string> remaining = null) =>
            new AttemptFailure(kind, prefix + PatcherLog.Reason(cause), remaining);
        static string FailedKey(string scenePatchFileKey, string id) {
            var scope = scenePatchFileKey ?? "";
            return scope.Length + ":" + scope + id;
        }
        static TargetIdentity TryParseTarget(JObject target) {
            try { return ParseTarget(target); } catch (InvalidOperationException) { return null; }
        }
        internal AttemptFailure CleanupFailedModObject(string file, string id, object built, Exception failure) {
            try { RemoveModObject(file, id, built); }
            catch (Exception cleanup) {
                var left = (cleanup as AttemptFailure)?.Remaining ?? new[] {
                    "The mod object may still be in the scene. " + ScenePatchFile.Sentence(PatcherLog.Reason(cleanup))
                };
                if (BuiltFor(file).TryGetValue(id, out var remaining) && ReferenceEquals(remaining, built)) {
                    awaitingRemoval.Add(built);
                    SetUnsafe(built, true, left);
                }
                return AttemptFailureWithReason(FailureKind.IncompleteCleanup, "The change failed. Cleanup is incomplete. Reason: ", failure, left);
            }
            return null;
        }
        readonly ConditionalWeakTable<object, Modification> mastCopies = new ConditionalWeakTable<object, Modification>();
        internal Modification MastCopyOf(object handle) => mastCopies.TryGetValue(handle, out var parsed) ? parsed : null;
        bool IsBuilt(object handle) => builtObjects.Values.Any(built => built.Values.Any(o => ReferenceEquals(o, handle)));
        // Duplicated spawn points take priority below all map spawns so they never hijack New Game start.
        void Prepare(Modification parsed, object built, object source) {
            if (parsed.Identity.Structure != SpawnPoints.Structure) return;
            var priorities = scene as ISpawnPointPriorities ?? (scene as SceneCapabilities)?.SpawnPriorities;
            if (priorities == null) throw new InvalidOperationException(SpawnPointCopies.Unavailable);
            var priority = SpawnPointCopies.Priority(priorities.MapPriorities(parsed.Identity.Scene), priorities.Priority(source));
            priorities.SetPriority(built, priority);
            if (priorities.Priority(built) != priority) throw new InvalidOperationException("The mod object's spawn point priority didn't match the expected value.");
            if (parsed.TeleportName != null) Name(built, parsed.TeleportName);
        }
        internal void Name(object modObject, string name) {
            var names = ModObjects.Host(scene);
            if (names == null || !names.SupportsNames) throw new InvalidOperationException(ModObjects.NamesUnavailable);
            names.Name(modObject, name);
            if (name != null && names.NameOf(modObject) != name) throw new InvalidOperationException("The mod object's name didn't match the expected name.");
        }
        // Maps mod-object marks to live paths so child targets resolve even when the parent mod object moved.
        readonly Dictionary<string, string> standingRoots = new Dictionary<string, string>(StringComparer.Ordinal);
        TargetIdentity Standing(TargetIdentity identity) {
            var mark = ModObjects.MarkOf(identity.Path);
            if (mark == null || !standingRoots.TryGetValue(mark, out var root)) return identity;
            var path = ModObjects.Moved(identity.Path, root);
            return path == identity.Path ? identity : identity.At(path);
        }
        // Failed releases enter awaitingRelease so the next load attempt retries cleanup.
        internal void RemoveModObject(string scenePatchFileKey, string id, object modObject) {
            var path = identities.TryGetValue(modObject, out var known) ? ModObjects.Canonical(known.Path) : null;
            if (scene is SceneCapabilities capabilities) capabilities.RemoveModObject(modObject);
            else ModObjects.Scene(scene)?.Remove(modObject);
            awaitingRemoval.Remove(modObject);
            BuiltFor(scenePatchFileKey).Remove(id);
            mastCopies.Remove(modObject);
            var mark = known == null ? null : ModObjects.MarkOf(known.Path);
            if (mark != null) standingRoots.Remove(mark);
            var failures = new List<string>();
            foreach (var target in resolutionOrder.Where(t => ReferenceEquals(t, modObject) || (path != null && ModObjects.Canonical(identities[t].Path).StartsWith(path + "/", StringComparison.Ordinal))).ToArray()) {
                try { Forget(target); }
                catch (Exception e) {
                    awaitingRelease.Add(target);
                    failures.Add(Describe(identities[target]) + ": " + PatcherLog.Reason(e));
                }
            }
            if (failures.Count > 0) throw new AttemptFailure(FailureKind.IncompleteCleanup,
                "Some owned state of the removed mod object remains. " + WindowGuidance.ReloadMapEditor, failures);
        }
        void Forget(object target) {
            scene.Release(target);
            awaitingRelease.Remove(target);
            awaitingRemoval.Remove(target);
            identities.Remove(target); resolutionOrder.Remove(target);
            underlying.Remove(target); unsafeTargets.Remove(target); awaitingOutput.Remove(target); remainingState.Remove(target);
        }
        // Underlying state follows frame movement so relative placements stay valid when the frame moves.
        internal ObjectState Underlying(object target) {
            ObjectState state;
            if (!underlying.TryGetValue(target, out state)) underlying.Add(target, state = scene.Read(target));
            if (state?.Placement?.Frame == null) return state;
            var now = scene.FramePlacement(target);
            return now == null ? state : state.At(state.Placement.InFrame(now));
        }
        // Cached resolver override used during high-frequency reconciliation.
        internal Func<TargetIdentity, object> ResolveOverride;
        internal object ResolveUnique(TargetIdentity identity) { return ResolveOverride != null ? ResolveOverride(identity) : ResolveFresh(identity); }
        IReadOnlyList<object> Matches(TargetIdentity identity) {
            identity = Standing(identity);
            if (identity.PadMarkerId != null) {
                var refusal = scene.PadMarkerRefusal(identity);
                if (refusal != null) throw new InvalidOperationException(refusal);
            }
            return scene.Matching(identity);
        }
        public const string TargetMissing = "This target doesn't match any object in the loaded map.";
        public const string TargetMissingAction = "Select the intended object in Scene Patcher. Compare Identity on the Object tab with scene, path, and component in the file. Correct the target or remove the modification.";
        public const string TargetAmbiguous = "This target matches more than one object in the loaded map.";
        public const string TargetAmbiguousAction = WindowGuidance.UseSpecificTarget;
        // Refusal for an inspected object: the modder picked it, so name it and say why the patcher can't hold on to it.
        public static string InspectedShared(TargetIdentity identity, int matches) =>
            (matches > 2 ? (matches - 1) + " other objects in the loaded map have" : "Another object in the loaded map has") + " the same name and path as the inspected object, "
            + identity?.Path + ", so the patcher can't tell which one to change. " + WindowGuidance.ClickRefreshAndInspect
            + " If it's still refused, this object can only be inspected.";
        // Missing or shared result for an inspected object, null when exactly one object matches.
        public static string InspectedUnresolved(TargetIdentity identity, IReadOnlyList<object> matches) =>
            matches == null || matches.Count == 0 || (matches.Count == 1 && matches[0] == null) ? TargetMissing : matches.Count != 1 ? InspectedShared(identity, matches.Count) : null;
        static bool StillApplied(ObjectState desired, ObjectState actual) =>
            actual != null &&
            (desired.MarkerId == null || desired.MarkerId == actual.MarkerId) &&
            (desired.Marker == null || MarkerBinding.Same(desired.Marker, actual.Marker)) &&
            (desired.Placement == null || actual.Placement != null &&
                (!desired.Placement.SeparatePart.HasValue || desired.Placement.SeparatePart == actual.Placement.SeparatePart) &&
                (desired.Placement.Position == null || PlacementMath.Near(desired.Placement.Position, actual.Placement.Position)) &&
                (desired.Placement.Rotation == null || PlacementMath.SameRotation(desired.Placement.Rotation, actual.Placement.Rotation))) &&
            (desired.Starter == null || actual.Starter != null && MarkerBinding.Same(desired.Starter.Track, actual.Starter.Track) &&
                (!desired.Starter.Wreck.HasValue || desired.Starter.Wreck == actual.Starter.Wreck));

        static string UnresolvedTarget(IReadOnlyList<object> matches) =>
            matches == null || matches.Count == 0 || (matches.Count == 1 && matches[0] == null) ? TargetMissing : matches.Count != 1 ? TargetAmbiguous : null;
        // Track resolved target immediately so cleanup and reentry know it even if later steps fail.
        internal object ResolveFresh(TargetIdentity identity) {
            var matches = Matches(identity);
            var unresolved = UnresolvedTarget(matches);
            if (unresolved != null) throw new InvalidOperationException(unresolved);
            Track(identity, matches[0]);
            return matches[0];
        }
        internal void Preflight(object target, string markerId) {
            if (markerId != null) scene.PreflightMarkerId(target, markerId);
            else scene.Preflight(target);
        }
        // Re-verify target, preflight, map context, and inspected observation immediately before mutating.
        internal void GuardMutation(TargetIdentity identity, object resolved, string[] mapContext, InspectedTarget expected, string markerId = null) {
            Preflight(resolved, markerId);
            var current = Matches(identity);
            if (current == null || current.Count != 1 || !ReferenceEquals(current[0], resolved))
                throw new InvalidOperationException("Target changed before mutation. " + WindowGuidance.RefreshAndInspect);
            if (!mapContext.SequenceEqual(scene.MapIds))
                throw new InvalidOperationException("Map context changed before mutation");
            expected?.Validate(scene, identity, resolved);
        }
        // Rejects unsupported relationships and invalid relationship targets before mutating.
        internal void CheckRelationships(object target, ObjectState state) =>
            scene.ValidateRelationships(target, RecordedState(target, state));
        internal Outcome Failure(string scenePatchFileKey, string id) =>
            failed.TryGetValue(FailedKey(scenePatchFileKey, id), out var outcome) ? outcome : null;
        internal bool IsUnsafe(object target) {
            if (unsafeTargets.Contains(target)) return true;
            if (!awaitingOutput.Contains(target)) return false;
            var output = Output(target);
            if (output.Error != null) { awaitingOutput.Remove(target); unsafeTargets.Add(target); return true; }
            if (!output.Settled) return true;
            awaitingOutput.Remove(target);
            return false;
        }
        internal void SetUnsafe(object target, bool value, IReadOnlyList<string> remaining = null) {
            if (value) { unsafeTargets.Add(target); remainingState[target] = remaining ?? Array.Empty<string>(); }
            else { unsafeTargets.Remove(target); awaitingOutput.Remove(target); remainingState.Remove(target); }
        }
        // Reads recorded unsafe targets without searching the scene; skips targets only awaiting terrain output.
        internal IReadOnlyList<string> UnverifiedCleanup(TargetIdentity identity) {
            if (identity == null) return null;
            foreach (var target in unsafeTargets) {
                if (awaitingOutput.Contains(target) || !ResolvedUnder(target, identity)) continue;
                return Remaining(target);
            }
            return null;
        }
        internal bool CleanupNeedsReload(object target) => awaitingRemoval.Contains(target);
        internal bool CleanupNeedsReload(TargetIdentity identity) => identity != null && awaitingRemoval.Any(target => ResolvedUnder(target, identity));
        // Check recorded guards without searching the scene so incomplete-cleanup stays the reported reason.
        internal Exception GuardFor(TargetIdentity identity, string blocked) {
            if (identity == null) return null;
            foreach (var target in unsafeTargets.Concat(awaitingOutput).ToArray())
                if (ResolvedUnder(target, identity) && IsUnsafe(target)) return Guarded(target, blocked);
            return null;
        }
        bool ResolvedUnder(object target, TargetIdentity identity) =>
            identities.TryGetValue(target, out var known) && TargetIdentity.SameObject(known, identity)
            && (known.Structure == null || identity.Structure == null || known.Structure == identity.Structure);
        // Restored targets awaiting dependent output are not incomplete cleanup and need no Recheck.
        internal Exception Guarded(object target, string blocked) => AwaitingOutput(target)
            ? new AttemptFailure(FailureKind.AwaitingOutput, "The game is still regenerating terrain after an earlier edit.", wasGuarded: true)
            : (Exception)new AttemptFailure(FailureKind.Blocked, blocked, Remaining(target));
        internal IReadOnlyList<string> Remaining(object target) => target != null && unsafeTargets.Contains(target) && remainingState.TryGetValue(target, out var lines) ? lines : Array.Empty<string>();
        internal bool AwaitingOutput(object target) { return awaitingOutput.Contains(target); }
        internal DependentOutput Output(object target) => target == null ? DependentOutput.None : scene.Output(target) ?? DependentOutput.None;
        // Keeps target guarded until dependent terrain/mask output settles.
        internal bool AwaitOutput(object target) {
            if (Output(target).Settled) return false;
            awaitingOutput.Add(target);
            return true;
        }
        // Blank addition keys fail on their own validation rather than as shared IDs.
        internal static IEnumerable<string> AdditionIds(JObject item) {
            var relationships = item["relationships"] as JObject;
            var detection = ((relationships?["crossingCoverage"] as JObject)?["additions"] as JObject)?.Properties().Select(p => p.Name).Where(name => !String.IsNullOrWhiteSpace(name)) ?? Enumerable.Empty<string>();
            return detection.Concat(MarkerIdClaims.Declarations(item).Select(id => MarkerIdKey + id));
        }
        internal static HashSet<string> SharedAdditionIds(IEnumerable<JObject> items) {
            var seen = new HashSet<string>(StringComparer.Ordinal); var shared = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items) foreach (var id in AdditionIds(item)) if (!seen.Add(id)) shared.Add(id);
            return shared;
        }
        const string MarkerIdKey = "marker ID ";
        internal static string SharedAddition(string id) => id.StartsWith(MarkerIdKey, StringComparison.Ordinal) ? ReplacementMarkerIds.Shared(id.Substring(MarkerIdKey.Length))
            : "Addition ID " + id + " is used by more than one modification. Use each addition ID only once in the scene patch file";
        // Applies only parseable entries with non-shared addition IDs whose dependencies succeeded.
        internal IReadOnlyList<Modification> EffectiveFor(JObject modifications, object target, string owner = "") {
            var entries = Entries(modifications);
            var effective = new Dictionary<string, Modification>(StringComparer.Ordinal);
            var order = new List<Modification>(); var targets = new Dictionary<Modification, object>();
            var shared = SharedAdditionIds(entries.Values);
            foreach (var id in entries.Keys) Effective(id, entries, effective, order, targets, new HashSet<string>(), owner, shared);
            return order.Where(item => ReferenceEquals(targets[item], target)).ToList();
        }
        // Overlays effective modifications onto underlying state for owner's addition scope.
        internal ObjectState Desired(JObject modifications, object target, string owner = "") {
            var own = EffectiveFor(modifications, target, owner);
            var state = Underlying(target);
            foreach (var item in own) state = Overlay(state, RecordedState(target, item.State));
            return Evaluate(state);
        }
        // Crossing-pad bindings normalize to end a; leave observed/captured state untouched for restore.
        internal ObjectState RecordedState(object target, ObjectState state) {
            var marker = StoredBinding(target, state?.Marker);
            return ReferenceEquals(marker, state?.Marker) ? state : state.WithMarker(marker);
        }
        internal MarkerBinding StoredBinding(object target, MarkerBinding binding) {
            var location = binding?.Location;
            if (location?.End != "b") return binding;
            var stored = scene.StoredBinding(target, location);
            return ReferenceEquals(stored, location) ? binding : MarkerBinding.At(stored);
        }
        internal static ObjectState Overlay(ObjectState under, ObjectState mod) =>
            new ObjectState(mod.Placement ?? under.Placement, mod.Active ?? under.Active, mod.Marker ?? under.Marker, CrossingCoverage.Overlay(under.Coverage, mod.Coverage), StarterSetting.Overlay(under.Starter, mod.Starter), mod.CrossingBell ?? under.CrossingBell)
                .WithSegments(ConstructionSegments.Overlay(under.Segments, mod.Segments)).WithMarkerId(mod.MarkerId ?? under.MarkerId).WithPadLength(mod.PadLength ?? under.PadLength);
        // Resolves following placements at the follow anchor's live pose; throws before mutation if unresolved.
        internal ObjectState Evaluate(ObjectState state) {
            var following = state?.Placement?.Following;
            if (following == null) return state;
            var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
            if (tracks == null) throw new InvalidOperationException("Following placement is unavailable in this scene");
            return state.At(following.Evaluate(tracks.TrackPose(following.Anchor)));
        }
        internal void CheckModificationPlacement(object target, Modification modification) {
            var placement = modification.State.Placement;
            // A pad copy's fixed placement is the origin used to build the copy.
            if (placement != null && (modification.Source == null || placement.Following != null) && scene.IsCrossingPad(target))
                throw new InvalidPatchDefinitionException(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
        }
        Modification Effective(string id, SortedDictionary<string, JObject> entries, Dictionary<string, Modification> effective, List<Modification> order, Dictionary<Modification, object> targets, HashSet<string> visiting, string owner, HashSet<string> shared) {
            Modification known;
            if (effective.TryGetValue(id, out known)) return known;
            Modification result = null;
            if (visiting.Add(id)) {
                try {
                    var parsed = Parse(entries[id], owner, id);
                    if (!AdditionIds(entries[id]).Any(shared.Contains) && parsed.Dependencies.All(d => entries.ContainsKey(d) && Effective(d, entries, effective, order, targets, visiting, owner, shared) != null)) {
                        var target = ResolveUnique(parsed.Identity);
                        CheckModificationPlacement(target, parsed);
                        targets[parsed] = target;
                        result = parsed; order.Add(parsed);
                    }
                } catch (InvalidOperationException) { }
                visiting.Remove(id);
            }
            effective[id] = result;
            return result;
        }
        // Shares EffectiveFor's dependency/cycle/addition rules so diagnostics match execution.
        internal string IneffectiveReason(JObject modifications, string key, string owner) {
            var entries = Entries(modifications);
            if (!entries.ContainsKey(key)) return null;
            return DependencyProblem(key, entries, SharedAdditionIds(entries.Values), owner, new List<string>());
        }
        // Walks dependsOn recursively to catch missing keys, cycles, and failing prerequisites.
        string DependencyProblem(string id, SortedDictionary<string, JObject> entries, HashSet<string> shared, string owner, List<string> chain) {
            chain.Add(id);
            try {
                string[] dependencies;
                try { dependencies = Dependencies(entries[id]); } catch (InvalidOperationException) { return "the dependsOn of modification " + id + " must list modification IDs"; }
                foreach (var dependency in dependencies) {
                    var loop = chain.IndexOf(dependency);
                    if (loop >= 0) return "its dependencies form the cycle " + String.Join(" -> ", chain.Skip(loop).Concat(new[] { dependency }));
                    if (!entries.ContainsKey(dependency)) return "dependency " + dependency + " is missing from the scene patch file";
                    var failure = DependencyFailure(dependency, entries, shared, owner);
                    if (failure != null) return "dependency " + dependency + " didn't apply (" + ScenePatchFile.Sentence(failure) + ")";
                    var deeper = DependencyProblem(dependency, entries, shared, owner, chain);
                    if (deeper != null) return deeper;
                }
                return null;
            } finally { chain.RemoveAt(chain.Count - 1); }
        }
        string DependencyFailure(string id, SortedDictionary<string, JObject> entries, HashSet<string> shared, string owner) {
            try {
                var parsed = Parse(entries[id], owner, id);
                var addition = AdditionIds(entries[id]).FirstOrDefault(shared.Contains);
                if (addition != null) return SharedAddition(addition);
                CheckModificationPlacement(ResolveUnique(parsed.Identity), parsed);
                return null;
            } catch (InvalidOperationException e) {
                return PatcherLog.Reason(e);
            }
        }
        // Allows at most one disambiguator (markerId or mapPosition), never alongside padMarkerId.
        internal static TargetIdentity ParseTarget(JObject target) {
            if (target == null || !ScenePatchSchema.Only(target, ScenePatchSchema.Target)
                || !RequiredString(target, "scene") || !RequiredString(target, "path") || !RequiredString(target, "component")
                || (target["structure"] != null && target["structure"].Type != JTokenType.String)
                || (target[TargetIdentity.PadMarkerMember] != null && !RequiredString(target, TargetIdentity.PadMarkerMember))
                || (target[TargetIdentity.MarkerIdMember] != null && !RequiredString(target, TargetIdentity.MarkerIdMember)))
                throw new InvalidOperationException("Invalid or unsupported target");
            double[] position = null;
            if (target[TargetIdentity.MapPositionMember] != null) {
                var values = target[TargetIdentity.MapPositionMember] as JArray;
                if (values == null || values.Count != 2 || values.Any(v => v.Type != JTokenType.Integer && v.Type != JTokenType.Float)) throw new InvalidOperationException("Invalid or unsupported target");
                position = values.Select(v => (double)v).ToArray();
                if (position.Any(v => Double.IsNaN(v) || Double.IsInfinity(v))) throw new InvalidOperationException("Invalid or unsupported target");
            }
            var keys = (target[TargetIdentity.PadMarkerMember] != null ? 1 : 0) + (target[TargetIdentity.MarkerIdMember] != null ? 1 : 0) + (position != null ? 1 : 0);
            if (keys > 1) throw new InvalidOperationException("Invalid or unsupported target");
            return new TargetIdentity { Scene=(string)target["scene"], Path=(string)target["path"], Component=(string)target["component"], Structure=(string)target["structure"], PadMarkerId=(string)target[TargetIdentity.PadMarkerMember],
                MarkerId=(string)target[TargetIdentity.MarkerIdMember], MapPosition=position };
        }
        // Reject non-finite coordinates and zero quaternions before reaching Unity transforms.
        internal static Placement CheckPlacement(double[] position, double[] rotation) {
            if (position == null || rotation == null || position.Length != 3 || rotation.Length != 4) throw new InvalidOperationException("Invalid placement coordinates");
            if (position.Concat(rotation).Any(x => Double.IsNaN(x) || Double.IsInfinity(x))) throw new InvalidOperationException("Placement coordinates must be finite numbers");
            if (rotation.All(x => x == 0)) throw new InvalidOperationException("Zero rotation quaternion");
            return new Placement { Position = position, Rotation = rotation };
        }
        static string[] Dependencies(JObject item) {
            var dependencies = item["dependsOn"] as JArray;
            if (dependencies == null || dependencies.Any(x => x.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)x))) throw new InvalidOperationException("dependsOn must list modification IDs");
            return dependencies.Select(x => (string)x).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }
        // Sorted ordinally by key so execution order is independent of JSON property order.
        internal static SortedDictionary<string, JObject> Entries(JObject modifications) {
            var entries = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var property in modifications.Properties()) if (property.Value is JObject item) entries[property.Name] = item;
            return entries;
        }
        // Key names the modification; an inner id member belongs to an older format.
        static string UnsupportedContent(string id, JObject item) {
            if (item["id"] != null) return "Unsupported modification content: modification " + id + " carries an id member. Remove the id member: the key of a modification is its ID.";
            return ScenePatchSchema.Only(item, ScenePatchSchema.Modification) ? null : "Unsupported modification content";
        }
        // owner scopes mod-object marks and addition IDs to the supplying file; null skips mark checks for diagnostics.
        internal static Modification Parse(JObject item, string owner = null, string id = null) {
            id = id ?? ScenePatchFile.Key(item);
            var unsupported = UnsupportedContent(id, item);
            if (unsupported != null) throw new InvalidOperationException(unsupported);
            var relationships = item["relationships"] as JObject;
            if (relationships?.Property("crossingEquipment") != null)
                throw new InvalidPatchDefinitionException("This modification uses relationships.crossingEquipment, which is no longer supported.");
            var dependencies = Dependencies(item);
            var identity = ParseTarget(item["target"] as JObject);
            TargetIdentity source = null, destinationController = null; string build = null;
            var destination = item[ModObjects.DestinationControllerMember];
            if (destination != null) {
                destinationController = ParseTarget(destination as JObject);
                if (item[ModObjects.SourceMember] == null || identity.Structure != ExistingEquipmentScene.MastStructure
                    || destinationController.Structure != CrossingCoverageScene.Structure || destinationController.Component != CrossingCoverageScene.ComponentType
                    || identity.Scene != destinationController.Scene || !ModObjects.SamePath(ModObjects.ParentOf(identity.Path), destinationController.Path))
                    throw new InvalidPatchDefinitionException(ModObjects.MastDestinationShape);
            }
            if (item[ModObjects.SourceMember] != null) {
                var written = item[ModObjects.SourceMember] as JObject;
                if (written?[ModObjects.BuildMember] != null) {
                    if (!RequiredString(written, ModObjects.BuildMember)) throw new InvalidPatchDefinitionException(ModObjects.InvalidBuild);
                    build = (string)written[ModObjects.BuildMember];
                    written = (JObject)written.DeepClone(); written.Remove(ModObjects.BuildMember);
                }
                source = ParseTarget(written);
                if (identity.Keyed || identity.PadMarkerId != null || (destinationController == null && identity.Scene != source.Scene) || identity.Component != source.Component || identity.Structure != ModObjects.StructureOf(source.Structure) || !ModObjects.IsPath(identity.Path))
                    throw new InvalidPatchDefinitionException(ModObjects.TargetShape);
                if (identity.Structure == ExistingEquipmentScene.MastStructure && destinationController == null)
                    throw new InvalidPatchDefinitionException(ModObjects.MastDestinationRequired);
                if (owner != null && ModObjects.MarkOf(identity.Path) != ModObjects.Mark(owner, id)) throw new InvalidPatchDefinitionException(ModObjects.TargetShape);
                if (item["placement"] == null) throw new InvalidPatchDefinitionException(ModObjects.NeedsPlacement);
            }
            string teleportName = null;
            if (item[ModObjects.TeleportNameMember] != null) {
                if (source == null || !ModObjects.TakesTeleportName(identity.Structure)) throw new InvalidPatchDefinitionException(ModObjects.TeleportNameOnlySpawnPoints);
                if (!RequiredString(item, ModObjects.TeleportNameMember)) throw new InvalidPatchDefinitionException(ModObjects.TeleportNameNotAString);
                teleportName = (string)item[ModObjects.TeleportNameMember];
                var problem = ModObjects.TeleportNameProblem(teleportName);
                if (problem != null) throw new InvalidPatchDefinitionException(problem);
            }
            Placement checkedPlacement = null;
            if (item["placement"] != null) {
                var placement = item["placement"] as JObject;
                var mode = placement?["mode"]?.Type == JTokenType.String ? (string)placement["mode"] : null;
                if (source != null && identity.Structure == CrossingPadScene.Structure && mode == FollowingPlacementMode)
                    throw new InvalidPatchDefinitionException(CrossingPadScene.PlacementRefusal, RefusalCode.PadFollowsTrack);
                if (mode == "fixed" && ScenePatchSchema.Only(placement, ScenePatchSchema.FixedPlacement)) {
                    checkedPlacement = CheckPlacement(Numbers(placement["position"], 3), Numbers(placement["rotation"], 4));
                    var separate = placement[Placement.SeparatePartMember];
                    if (separate != null && separate.Type != JTokenType.Boolean) throw new InvalidPatchDefinitionException("Separate part must be true or false");
                    checkedPlacement.SeparatePart = (bool?)separate;
                }
                else if (mode == FollowingPlacementMode && ScenePatchSchema.Only(placement, ScenePatchSchema.FollowingPlacementMembers)) checkedPlacement = new Placement { Following = ParseFollowing(placement) };
                else throw new InvalidOperationException("Unsupported placement");
            }
            if (item["active"] != null && item["active"].Type != JTokenType.Boolean) throw new InvalidOperationException("active must be true or false");
            MarkerBinding marker = null; CrossingCoverage coverage = null; ConstructionSegments segments = null; string crossingBell = null;
            if (item["relationships"] != null) {
                if (relationships == null || !ScenePatchSchema.Only(relationships, ScenePatchSchema.Relationships) || !relationships.HasValues) throw new InvalidOperationException("Unsupported relationships");
                if (relationships[CrossingBellChoice.Member] is JToken choice) {
                    if (choice.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)choice))
                        throw new InvalidPatchDefinitionException("Set the crossing bell sound to none, default, or a Bell definition ID.");
                    crossingBell = (string)choice;
                }
                if (relationships["trackMarker"] != null) marker = ParseTrackMarker(relationships["trackMarker"]);
                if (relationships["crossingCoverage"] != null) coverage = ParseCoverage(relationships["crossingCoverage"]).OwnedBy(owner ?? "");
                if (relationships["constructionSegments"] != null) segments = ParseSegments(relationships["constructionSegments"]);
            }
            var lengthToken = item[CrossingPadScene.LengthMember];
            double? padLength = lengthToken == null ? (double?)null : lengthToken.Type == JTokenType.Integer || lengthToken.Type == JTokenType.Float
                ? CrossingPadScene.CheckedLength((double)lengthToken) : throw new InvalidPatchDefinitionException(CrossingPadScene.InvalidLength);
            var starter = item["starterPlacement"] == null ? null : ParseStarter(item["starterPlacement"]);
            var markerId = item[ReplacementMarkerIds.Member] == null ? null : ParseMarkerId(item[ReplacementMarkerIds.Member]);
            var partMarkerIds = new string[0];
            if (item[ModObjects.PartMarkerIdsMember] != null) {
                if (source == null) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsOnlyModObject);
                var list = item[ModObjects.PartMarkerIdsMember] as JArray;
                if (list == null || list.Any(x => x.Type != JTokenType.String)) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsShape);
                partMarkerIds = list.Select(ParseMarkerId).ToArray();
                if (partMarkerIds.Concat(new[] { markerId }).Where(x => x != null).Distinct(StringComparer.Ordinal).Count() != partMarkerIds.Length + (markerId == null ? 0 : 1)) throw new InvalidPatchDefinitionException(ModObjects.PartMarkerIdsShape);
            }
            TrackLocation[] partTrackLocations = null;
            if (item[ModObjects.PartTrackLocationsMember] != null) {
                if (source == null || !ModObjects.HasCrossingPads(identity.Structure) || partMarkerIds.Length == 0
                    || !(item[ModObjects.PartTrackLocationsMember] is JArray locations) || locations.Count != partMarkerIds.Length)
                    throw new InvalidPatchDefinitionException(ModObjects.PartTrackLocationsShape);
                if (locations.Any(token => !(token is JObject))) throw new InvalidPatchDefinitionException(ModObjects.PartTrackLocationsShape);
                partTrackLocations = locations.Cast<JObject>().Select(location => ParseLocation(location, "crossing pad track location")).ToArray();
            }
            if (checkedPlacement == null && item["active"] == null && marker == null && coverage == null && starter == null && segments == null && markerId == null && padLength == null && crossingBell == null) throw new InvalidOperationException("Unsupported placement");
            var state = new ObjectState(checkedPlacement, (bool?)item["active"], marker, coverage, starter, crossingBell)
                .WithSegments(segments)
                .WithMarkerId(markerId)
                .WithPadLength(padLength);
            return new Modification {
                Id = id,
                Identity = identity,
                State = state,
                Dependencies = dependencies,
                Source = source,
                DestinationController = destinationController,
                SourceBuild = build,
                TeleportName = teleportName,
                PartMarkerIds = partMarkerIds,
                PartTrackLocations = partTrackLocations
            };
        }
        static string ParseMarkerId(JToken token) {
            if (token.Type != JTokenType.String) throw new InvalidPatchDefinitionException(ReplacementMarkerIds.NotAString);
            var id = (string)token;
            var problem = ReplacementMarkerIds.Problem(id);
            if (problem != null) throw new InvalidPatchDefinitionException(problem);
            return id;
        }
        public const string FollowingPlacementMode = "following";
        public const string TrackAnchorType = "track";
        const string Following = "following placement";
        // A follow anchor type this version does not know is unsupported (kept for a later version); every other anchor fault is invalid.
        // Messages say "what the object follows" because the window never shows the word anchor.
        static FollowingPlacement ParseFollowing(JObject placement) {
            var anchor = placement["anchor"] as JObject;
            if (anchor == null) throw new InvalidPatchDefinitionException("Following placement needs an object with a type to say what the object follows");
            if (!RequiredString(anchor, "type")) throw new InvalidPatchDefinitionException("Set the type of what the object follows, for example \"" + TrackAnchorType + "\"");
            var type = (string)anchor["type"];
            if (type != TrackAnchorType) throw new InvalidOperationException("Unsupported following placement: this patcher version can't follow type \"" + type + "\"");
            FollowAnchor parsed;
            if (anchor["node"] != null) {
                if (!ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackNodeAnchor) || !RequiredString(anchor, "node")) throw new InvalidPatchDefinitionException("Invalid following placement: node must name a track node and stand alone beside type");
                parsed = FollowAnchor.Endpoint((string)anchor["node"]);
            } else {
                if (!ScenePatchSchema.Only(anchor, ScenePatchSchema.TrackLocationAnchor)) throw new InvalidPatchDefinitionException("Invalid following placement: a track location holds only type, segment, end, and distance");
                parsed = FollowAnchor.At(LocationFields(anchor, Following));
            }
            var offset = Numbers(placement["offset"], 3); var rotation = Numbers(placement["rotation"], 4);
            CheckPlacement(offset, rotation);
            return new FollowingPlacement(parsed, offset, rotation);
        }
        static TrackLocation ParseLocation(JObject marker, string what) {
            if (!ScenePatchSchema.Only(marker, ScenePatchSchema.Location)) throw new InvalidOperationException("Unsupported " + (what == "relationship" ? "relationship content" : what + " track content"));
            return LocationFields(marker, what);
        }
        static TrackLocation LocationFields(JObject marker, string what) {
            if (!RequiredString(marker, "segment")) throw new InvalidOperationException("Invalid " + what + ": segment must name a track segment");
            if (marker["end"]?.Type != JTokenType.String || ((string)marker["end"] != "a" && (string)marker["end"] != "b")) throw new InvalidOperationException("Invalid " + what + ": end must be \"a\" or \"b\"");
            if (marker["distance"] == null || (marker["distance"].Type != JTokenType.Integer && marker["distance"].Type != JTokenType.Float)) throw new InvalidOperationException("Invalid " + what + ": distance must be a number");
            var distance = (double)marker["distance"];
            if (Double.IsNaN(distance) || Double.IsInfinity(distance) || distance < 0) throw new InvalidOperationException("Invalid " + what + ": distance must be a nonnegative finite number");
            return new TrackLocation((string)marker["segment"], (string)marker["end"], distance);
        }
        static bool ParseDetach(JObject obj, string context) {
            if (obj["detach"] == null) return false;
            if (!ScenePatchSchema.Only(obj, ScenePatchSchema.Detach) || obj["detach"].Type != JTokenType.Boolean || !(bool)obj["detach"])
                throw new InvalidOperationException("Invalid " + context + ": detach must be true and stand alone");
            return true;
        }
        static MarkerBinding ParseTrackMarker(JToken token) {
            var marker = token as JObject;
            if (marker == null) throw new InvalidOperationException("Unsupported relationships: trackMarker needs a location or an explicit detach");
            return ParseDetach(marker, "relationship") ? MarkerBinding.Detached : MarkerBinding.At(ParseLocation(marker, "relationship"));
        }
        // Parse detach on constructionSegments so the capability can refuse it with its domain reason.
        static ConstructionSegments ParseSegments(JToken token) {
            var value = token as JObject;
            if (value == null) throw new InvalidOperationException("Invalid relationship: set constructionSegments to an object with a segments list of track segment IDs.");
            if (ParseDetach(value, "relationship")) return ConstructionSegments.Detached;
            if (!ScenePatchSchema.Only(value, ScenePatchSchema.ConstructionSegmentsList)) throw new InvalidOperationException("Unsupported relationship content");
            var ids = value["segments"] as JArray;
            if (ids == null || ids.Count == 0) throw new InvalidOperationException("Invalid relationship: segments must list at least one track segment ID.");
            if (ids.Any(id => id.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)id))) throw new InvalidOperationException("Invalid relationship: give each construction segment as a track segment ID.");
            var duplicate = ids.Select(id => (string)id).GroupBy(id => id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null) throw new InvalidOperationException("Invalid relationship: construction segment " + duplicate.Key + " is listed more than once.");
            return ConstructionSegments.Of(ids.Select(id => (string)id));
        }
        // Parse detach on starterPlacement so the capability can refuse it; omitted wreck keeps the native setting.
        static StarterSetting ParseStarter(JToken token) {
            var starter = token as JObject;
            if (starter == null) throw new InvalidOperationException("Invalid starter placement: include setup and at least one of track or wreck in starterPlacement");
            if (!ScenePatchSchema.Only(starter, ScenePatchSchema.Starter)) throw new InvalidOperationException("Unsupported starter placement content");
            if (!RequiredString(starter, "setup")) throw new InvalidOperationException("Invalid starter placement: set setup to the start setup that places cars at this marker");
            bool? wreck = null;
            if (starter.Property("wreck") != null) {
                if (starter["wreck"].Type != JTokenType.Boolean) throw new InvalidOperationException("Invalid starter placement: wreck must be true or false");
                wreck = (bool)starter["wreck"];
            }
            if (starter.Property("track") == null) {
                if (wreck == null) throw new InvalidOperationException(StarterPlacements.NothingSet);
                return new StarterSetting((string)starter["setup"], null, wreck);
            }
            var track = starter["track"] as JObject;
            if (track == null) throw new InvalidOperationException("Invalid starter placement: track must be a track location with segment, end, and distance");
            return new StarterSetting((string)starter["setup"],
                ParseDetach(track, "starter placement") ? MarkerBinding.Detached : MarkerBinding.At(ParseLocation(track, "starter placement")), wreck);
        }
        // circuits key by native island span ID (omitted circuits stay unchanged); additions key by mod-scoped ID.
        static CrossingCoverage ParseCoverage(JToken token) {
            var coverage = token as JObject;
            if (coverage == null || !coverage.HasValues) throw new InvalidOperationException("Invalid relationship: crossingCoverage must be an object that contains circuits, additions or both");
            if (!ScenePatchSchema.Only(coverage, ScenePatchSchema.Coverage)) throw new InvalidOperationException("Unsupported relationship content");
            var parsed = new List<KeyValuePair<string, CircuitCoverage>>();
            foreach (var name in ScenePatchSchema.Coverage) {
                if (coverage[name] == null) continue;
                var addition = name == "additions";
                var entries = coverage[name] as JObject;
                if (entries == null || !entries.HasValues) throw new InvalidOperationException("Invalid relationship: " + name + " must be an object with at least one entry, keyed by " + (addition ? "addition ID" : "the island span ID of the circuit"));
                foreach (var property in entries.Properties().OrderBy(p => p.Name, StringComparer.Ordinal)) {
                    if (String.IsNullOrWhiteSpace(property.Name)) throw new InvalidOperationException("Invalid relationship: a key of " + name + " is empty. " + (addition ? "Use the addition ID as the key" : "Use the island span ID as the circuit key"));
                    var label = (addition ? "addition " : "circuit ") + property.Name;
                    var circuit = property.Value as JObject;
                    if (circuit == null) throw new InvalidOperationException("Invalid relationship: " + label + " must be an object");
                    var key = addition ? DetectionAddition.Key("", property.Name) : property.Name;
                    if (!addition && DetectionAddition.Id(key) != null) throw new InvalidOperationException("Invalid relationship: " + key + " is not the ID of an island span");
                    if (circuit["detach"] != null) {
                        if (addition) throw new InvalidOperationException("Invalid relationship: to delete an addition, remove its entry.");
                        ParseDetach(circuit, "relationship");
                        parsed.Add(new KeyValuePair<string, CircuitCoverage>(key, CircuitCoverage.Detached));
                        continue;
                    }
                    if (!ScenePatchSchema.Only(circuit, ScenePatchSchema.CoverageCircuit)) throw new InvalidOperationException("Unsupported relationship content");
                    var ranges = new SpanRange[3];
                    for (var i = 0; i < 3; i++) {
                        var role = CircuitCoverage.Roles[i];
                        var range = circuit[role] as JObject;
                        if (range == null) throw new InvalidOperationException("Invalid relationship: " + label + " needs approachA, island, and approachB" + (addition ? "" : ", or an explicit detach"));
                        if (!ScenePatchSchema.Only(range, ScenePatchSchema.Span)) throw new InvalidOperationException("Unsupported relationship content");
                        ranges[i] = new SpanRange(RangeEnd(range["from"]), RangeEnd(range["to"]));
                    }
                    parsed.Add(new KeyValuePair<string, CircuitCoverage>(key, addition ? CircuitCoverage.Added(ranges[0], ranges[1], ranges[2]) : CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2])));
                }
            }
            return new CrossingCoverage(parsed);
        }
        static TrackLocation RangeEnd(JToken token) {
            if (!(token is JObject location)) throw new InvalidOperationException("Invalid relationship: include segment, end, and distance for the track location");
            return ParseLocation(location, "relationship");
        }
        static bool RequiredString(JObject obj, string name) { return obj[name]?.Type == JTokenType.String && !String.IsNullOrWhiteSpace((string)obj[name]); }
        static double[] Numbers(JToken token, int count) {
            var a = token as JArray;
            if (a == null || a.Count != count || a.Any(x => x.Type != JTokenType.Integer && x.Type != JTokenType.Float)) throw new InvalidOperationException("Invalid placement coordinates");
            return a.Select(x => (double)x).ToArray();
        }
    }
}
