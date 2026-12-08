// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System;
using Game.Mow;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Reads one component into a SceneObservation: its hierarchy, track bindings, crossing circuits, family details and
    // whether it can be edited. Each part adds its rows in reading order; a failing part becomes a note and keeps what it
    // read before it failed.
    internal sealed class SceneObservationRead {
        // What is observed, set once.
        readonly Component c;
        readonly GameObject go;
        readonly string family;
        readonly string goPath;
        readonly DiscoveryEvidence evidence;
        // Discovery-pass lookups apply only to observations of the pass itself, not to later live observations.
        readonly bool inPass;
        readonly ModFamily modFamily;
        // The observation's rows. Nearly every part appends to them, in reading order.
        readonly List<InspectionProblem> problems = new();
        readonly List<string> notes = new(), bindings = new(), dependencies = new(), runtime = new(), information = new();
        readonly List<HierarchyReference> hierarchyDependencies = new(), runtimeReferences = new();
        readonly List<ObservedReference> connectionReferences = new(), dependencyReferences = new();

        SceneObservationRead(Component c, string family, DiscoveryEvidence evidence, bool inPass) {
            this.c = c;
            go = c.gameObject;
            this.family = family;
            goPath = SceneHierarchy.PathOf(go.transform);
            this.evidence = evidence;
            this.inPass = inPass;
            ModFamilyRegistry.TryGet(SceneFamilies.Parse(family), out modFamily);
        }

        internal static SceneObservation Observe(Component c, string family, DiscoveryEvidence evidence, bool inPass) =>
            new SceneObservationRead(c, family, evidence, inPass).Read();
        internal static string TypeName(Component c) => c == null ? "missing component" : c.GetType().FullName;
        internal static TargetIdentity Identity(Component c) =>
            c == null ? null : new TargetIdentity(c.gameObject.scene.name, SceneHierarchy.PathOf(c.transform), TypeName(c));
        internal static string Label(Component c) => c == null ? "missing" : ReferenceReadout.Target(Identity(c), ReferenceStatus.Observed);
        internal static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);

        static string Describe(object value) => value switch {
            Component c => Label(c),
            GameObject go => Label(go.transform),
            _ => Text(value),
        };

        SceneObservation Read() {
            // Culler-hidden objects still count as enabled unless serialized or patched off.
            var enabled = SerializedActivity.Enabled(
                WorldActivity.OwnActivity(go), evidence.Culled.ContainsKey(go), !evidence.Hidden.Contains(go));
            var parts = new HierarchyParts(c);
            AddHierarchyReferences(parts);
            if (evidence.ScanErrors != 0) notes.Add($"Direct-reference scan incomplete: {evidence.ScanErrors} unreadable fields");
            var marker = parts.Marker == null ? null : ReadMarker(parts.Marker, parts.Relative, enabled);
            if (c is TrackSpan span) Read(() => ReadSpan(span));
            if (parts.Relative != null) Read(() => ReadRelative(parts.Relative));
            if (c is MilePost milepost) Read(() => ReadMilepost(milepost));
            string[] constructionIds = null;
            if (c is TrackConstructionScenery construction) {
                Read(() => {
                    constructionIds = construction.segmentIds
                        ?? throw new InvalidOperationException("Construction segment IDs unavailable");
                    ReadConstructionTargets(construction);
                });
            }
            var controller = inPass ? evidence.ControllerOf(c) : ParentController(c);
            var detection = new List<(int Index, string Key, DetectionSpan[] Spans)>();
            if (controller != null) Read(() => ReadCircuits(controller, detection));
            if (parts.OwnRendererCuller) {
                dependencies.Add("The game uses the object's scene position for culling. That position depends on the world origin.");
            }
            if (parts.OwnCircleMask) dependencies.Add("The game registers this ground mask and uses it to update terrain and vegetation.");
            // Families that move ground masks report their mask holders.
            if (parts.GroundMask && modFamily != null && modFamily.MovesGroundMasks) Read(AddGroundMaskHolders);
            // Capture initial target key before window edits move the object.
            Read(() => TargetKeyCache.Of(go));
            var details = modFamily == null ? null : ReadFamilyDetails(parts.Components, controller);
            if (details?.ConstructionIds != null) constructionIds = details.ConstructionIds;
            // Culling hides objects at range; report serialized/group activity rather than current activeInHierarchy.
            var active = go.activeInHierarchy;
            if (modFamily?.UsesGroupEnabled == true) enabled = WorldActivity.Enabled(go);
            if (modFamily?.UsesCulledActivity == true) active = CulledActivity();
            var coordinates = MapCoordinates();
            var rotation = go.transform.rotation;
            var part = ReadPart();
            var editing = Editability.Of(details, family);
            if (details?.SkipStandardSharedPathCheck != true) Read(() => CheckSharedPath(editing, details?.PadMarkerId));
            if (marker?.Holders != null) AddMarkerHolderFindings(marker, editing.Structure, enabled && ((Behaviour)parts.Marker).enabled);
            AddConstructionFindings(constructionIds, editing.Structure);
            if (detection.Count != 0) AddDetectionFindings(detection, details, editing);
            modFamily?.ObserveAfterSharedPath(go, editing.Structure, Read, details);
            var identity = editing.Keyed ?? new TargetIdentity(go.scene.name, goPath, TypeName(c), editing.Structure, details?.PadMarkerId);
            return new SceneObservation(
                go,
                identity,
                family,
                active,
                coordinates,
                new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                bindings,
                dependencies.Distinct().OrderBy(x => x, StringComparer.Ordinal),
                Array.Empty<string>(),
                editing.Operations,
                Details(part, enabled, marker, details, editing, detection));
        }

        void Read(Action action) {
            try { action(); } catch (Exception e) { Unavailable(e); }
        }

        void Unavailable(Exception e) => notes.Add($"Inspection unavailable: {PatcherLog.Reason(e, useBaseException: true)}");

        ReferenceStatus SegmentStatus(string segment) => ReferenceReadout.Membership(segment, evidence.SegmentIds);

        // Serialized component references are dependencies; behaviour enabled flags and runtime-created objects (pooled
        // audio sources, generated pad meshes) are runtime state.
        void AddHierarchyReferences(HierarchyParts parts) {
            var lastTransform = go.transform;
            var lastPath = goPath;
            foreach (var child in parts.Components) {
                if (child == null) {
                    notes.Add("Missing script in inspected hierarchy");
                    continue;
                }
                if (child is Transform) continue;
                var childTransform = child.transform;
                if (childTransform != lastTransform) {
                    lastTransform = childTransform;
                    lastPath = RelativeChildPath(childTransform);
                }
                var typeName = TypeName(child);
                var target = new TargetIdentity(go.scene.name, lastPath, typeName);
                var below = parts.BelowPadContainer(childTransform);
                if (HierarchyDependencies.IsOutput(SceneHierarchy.Transient(childTransform, go.transform), below)) {
                    var kind = below ? "Generated pad object" : "Runtime object";
                    runtimeReferences.Add(new HierarchyReference(target, $"{kind} ", componentState: $" ({kind.ToLowerInvariant()})"));
                    continue;
                }
                if (HierarchyDependencies.IsRuntimeComponent(typeName)) {
                    runtimeReferences.Add(new HierarchyReference(target, "Runtime component ", componentState: " (runtime component)"));
                    continue;
                }
                hierarchyDependencies.Add(new HierarchyReference(target, "Component ", componentState: ""));
                if (evidence.Incoming.TryGetValue(child, out var references)) hierarchyDependencies.AddRange(references);
                if (child is Behaviour behaviour) {
                    var state = behaviour.enabled ? " enabled" : " disabled";
                    runtimeReferences.Add(new HierarchyReference(target, after: state, componentState: state));
                }
                if (evidence.Working.TryGetValue(child, out var held)) runtimeReferences.AddRange(held);
            }
            if (evidence.Incoming.TryGetValue(go, out var rootReferences)) hierarchyDependencies.AddRange(rootReferences);
            if (evidence.Working.TryGetValue(go, out var rootHeld)) runtimeReferences.AddRange(rootHeld);
        }

        string RelativeChildPath(Transform child) {
            var root = go.transform;
            if (child == root) return goPath;
            var names = new Stack<string>();
            for (var t = child; t != null && t != root; t = t.parent) names.Push(ModObjectWorld.PathName(t));
            if (names.Count == 0) return SceneHierarchy.PathOf(child);
            var text = new StringBuilder(goPath.Length + names.Count * 16);
            text.Append(goPath);
            while (names.Count != 0) text.Append('/').Append(names.Pop());
            return text.ToString();
        }

        MarkerRead ReadMarker(TrackMarker marker, TrackRelativePosition relative, bool enabled) {
            var read = new MarkerRead();
            Read(() => ReadMarkerBindings(marker, relative, enabled, read));
            dependencyReferences.Add(ObservedReference.StoredMarkerBinding(read.Location, evidence.SegmentIds));
            connectionReferences.AddRange(ObservedReference.MarkerRegistrations(read.Registrations, evidence.SegmentIds));
            // The connection rows hold only the registrations so far.
            dependencyReferences.AddRange(connectionReferences);
            return read;
        }

        void ReadMarkerBindings(TrackMarker marker, TrackRelativePosition relative, bool enabled, MarkerRead read) {
            var kind = read.Type = Text(marker.type);
            read.Id = marker.id;
            bindings.Add(SceneObservation.MarkerIdBinding(read.Id, kind));
            var isPad = modFamily?.IsCrossingPad == true;
            // Starter setups determine whether inactive markers are still read by new-game car placements.
            var reading = NativeSceneObjects.StarterReading(marker, kind, isPad);
            // Mod-placed mileposts and generic markers require their placement binding.
            var need = BindingRules.NeedAt(reading.Need, goPath);
            if (reading.Note != null) notes.Add(reading.Note);
            var follows = relative != null && TrackMarkerAccess.FollowsTrackGroup(relative);
            var stored = TrackMarkerAccess.SerializedLocation(marker);
            read.Location = StoredLocation(stored);
            read.SegmentLength = AddMarkerLocation(stored, need, enabled, follows, isPad);
            bindings.AddRange(reading.Readers);
            read.Registrations = MarkerIdRegistry.RegistrationsOf(marker);
            // Lead dependencies with duplicate marker ID holders and registration owners.
            evidence.MarkerIds().TryGetValue(read.Id, out var holders);
            var loaded = (holders ?? new List<Component>()).Where(SceneHierarchy.Loaded);
            read.Holders = MarkerIdRegistry.HoldersOf(read.Id, loaded).With(read.Registrations);
        }

        // Crossing pads include bound segment length alongside distance.
        double? AddMarkerLocation(SerializableLocation location, BindingNeed need, bool enabled, bool followsGroup, bool pad) {
            var segment = location.segmentId ?? "";
            var resolves = String.IsNullOrWhiteSpace(segment) ? false : Resolves(segment);
            var length = pad && resolves == true ? SegmentLength(segment) : null;
            var lengthText = length == null ? "" : $"; {CommandBand.SegmentLengthKey}={Text(length.Value)}";
            bindings.Add($"Marker segment={segment}; end={Text(location.end)}; distance={Text(location.distance)}{lengthText}");
            var problem = BindingRules.MarkerProblem(need, enabled, segment, resolves);
            if (problem != null) problems.Add(problem);
            var unavailable = BindingRules.Unknown(need, enabled, "Marker", segment, resolves, evidence.GraphError);
            if (unavailable != null) notes.Add(unavailable);
            var note = BindingRules.Note(need, enabled, segment, resolves, followsGroup);
            if (note != null) bindings.Add($"Marker binding note: {note}");
            return length;
        }

        static double? SegmentLength(string id) {
            try {
                var lookup = TrackGraphAccess.SegmentsLookup();
                var segment = lookup != null && lookup.Contains(id) ? lookup[id] as TrackSegment : null;
                return segment == null ? (double?)null : segment.GetLength();
            } catch (Exception e) {
                PatcherLog.Debug($"The length of track segment {id} is unavailable: {PatcherLog.Reason(e)}");
                return null;
            }
        }

        bool? Resolves(string segment) => evidence.SegmentIds == null ? (bool?)null : evidence.SegmentIds.Contains(segment);
        static TrackLocation StoredLocation(SerializableLocation location) =>
            new TrackLocation(location.segmentId ?? "", Text(location.end).ToLowerInvariant(), location.distance);

        void ReadSpan(TrackSpan span) {
            connectionReferences.Add(ObservedReference.ForId("Span ID", ReferenceKind.Span, span.id, ReferenceStatus.Observed));
            var endpoints = new[] { ("Lower", TrackMarkerAccess.SpanLower(span)), ("Upper", TrackMarkerAccess.SpanUpper(span)) };
            foreach (var (role, location) in endpoints) {
                var segment = location.segmentId ?? "";
                var problem = BindingRules.Problem(BindingNeed.Required, true, role, segment, Resolves(segment));
                if (problem != null) problems.Add(new InspectionProblem(problem, InspectionProblemKind.SpanBinding));
                var unavailable = BindingRules.Unknown(BindingNeed.Required, true, role, segment, Resolves(segment), evidence.GraphError);
                if (unavailable != null) notes.Add(unavailable);
                var at = StoredLocation(location);
                connectionReferences.Add(ObservedReference.ForLocation($"{role} endpoint", at, SegmentStatus(at.Segment), isBinding: true));
            }
            dependencies.Add("Track graph span registration and occupancy consumers.");
        }

        void ReadRelative(TrackRelativePosition relative) {
            void Add(string field, object value) => bindings.Add($"Track-relative {field}={Describe(value)}");
            Add("targetTransform", TrackMarkerAccess.TargetTransform(relative));
            Add("targetOffset", TrackMarkerAccess.TargetOffset(relative));
            Add("targetAngle", TrackMarkerAccess.TargetAngle(relative));
            Add("snapToTerrain", TrackMarkerAccess.SnapToTerrain(relative));
            Add("targetActiveFollowsTrackGroup", TrackMarkerAccess.FollowsTrackGroup(relative));
            Add("_observedGroupId", TrackMarkerAccess.ObservedGroupId(relative));
            dependencies.Add("Track-relative placement and track-group subscription.");
        }

        void ReadMilepost(MilePost milepost) {
            bindings.Add($"Milepost prefix={Describe(milepost.prefix)}");
            bindings.Add($"Milepost origin={Describe(milepost.origin)}");
            bindings.Add($"Milepost mileage={Describe(milepost.mileage)}");
            dependencies.Add("Milepost origin cache and rendered display.");
        }

        void ReadConstructionTargets(TrackConstructionScenery construction) {
            var entries = construction.entries ?? throw new InvalidOperationException("Construction scenery entries unavailable");
            foreach (var entry in entries) {
                var targets = entry.targets ?? throw new InvalidOperationException("Construction scenery targets unavailable");
                var condition = $" (state={Text(entry.trackConstructionState)}; condition={Text(entry.condition)}).";
                foreach (var target in targets) {
                    if (target == null) {
                        problems.Add(new InspectionProblem("Missing object controlled by track construction"));
                        continue;
                    }
                    hierarchyDependencies.Add(new HierarchyReference(Identity(target.transform), "Construction target ", condition));
                }
            }
            dependencies.Add("Construction state and track groups control which of these objects appear. "
                + "Moving the controller doesn't move its objects.");
        }

        static GradeCrossingController ParentController(Component c) {
            for (var t = c.transform; t != null; t = t.parent) {
                var found = t.GetComponent<GradeCrossingController>();
                if (found != null) return found;
            }
            return null;
        }

        // Controller entries collect their circuit spans for CircuitSpanChecks; child entries only list circuits.
        void ReadCircuits(GradeCrossingController controller, List<(int Index, string Key, DetectionSpan[] Spans)> detection) {
            dependencyReferences.Add(ObservedReference.ForTarget("Controller", Identity(controller), ReferenceStatus.Observed));
            var sets = controller.circuitSets ?? throw new InvalidOperationException("Crossing circuit sets unavailable");
            var own = ReferenceEquals(controller, c);
            if (own && evidence.SegmentIds == null) notes.Add(CircuitSpanProblems.Unknown(evidence.GraphError));
            // Duplicated crossings start without circuits and will not trigger until detection is added.
            if (own && ModObjectWorld.IsModObject(go) && sets.Count == 0) problems.Add(CircuitSpanProblems.NoDetectionProblem());
            var index = 0;
            foreach (var set in sets) {
                var key = own ? CircuitKey(set) : null;
                var spans = new DetectionSpan[CircuitCoverage.Roles.Length];
                for (var role = 0; role < spans.Length; role++) spans[role] = ReadCircuitSpan(set, index, CircuitCoverage.Roles[role], own);
                if (own) detection.Add((index, key, spans));
                index++;
            }
        }

        string CircuitKey(GradeCrossingController.CircuitSet set) {
            try {
                var island = set?.island;
                return island == null ? null : CircuitSpanProblems.CircuitKey(island.id, CrossingCoverageWorld.AdditionOf(set));
            } catch (Exception e) {
                Unavailable(e);
                return null;
            }
        }

        DetectionSpan ReadCircuitSpan(GradeCrossingController.CircuitSet set, int index, string role, bool own) {
            var span = set == null ? null : role switch {
                "approachA" => set.approachA,
                "island" => set.island,
                "approachB" => set.approachB,
                _ => null,
            };
            var roleCaption = CircuitCoverage.RoleCaption(role);
            var status = span == null ? ReferenceStatus.Missing : ReferenceStatus.Observed;
            connectionReferences.Add(ObservedReference.ForTarget($"Circuit {index} {roleCaption}", Identity(span), status, "None"));
            if (!own) {
                if (span == null) {
                    problems.Add(new InspectionProblem(
                        $"Missing span for circuit {index}: {roleCaption}", InspectionProblemKind.CrossingDetection));
                }
                return null;
            }
            if (span == null) return null;
            // Keep listing remaining spans/circuits if one span fails to read.
            try {
                return new DetectionSpan(
                    span.id, StoredLocation(TrackMarkerAccess.SpanLower(span)), StoredLocation(TrackMarkerAccess.SpanUpper(span)));
            } catch (Exception e) {
                return DetectionSpan.Unreadable(null, PatcherLog.Reason(e, useBaseException: true));
            }
        }

        void AddGroundMaskHolders() {
            var holders = GroundMaskWorld.Holders(go, out var flattens);
            if (holders.Count == 0) return;
            var ownOnly = holders.Count == 1 && holders[0] == go;
            dependencies.Add(CommandBand.GroundMaskDependency(
                ownOnly, holders.Select(holder => holder.name), flattens, modFamily.UsesGroupEnabled, modFamily.IsTopSceneObject));
        }

        FamilyObservationDetails ReadFamilyDetails(Component[] components, GradeCrossingController controller) {
            var details = new FamilyObservationDetails();
            modFamily.Observe(c, new FamilyObservationContext {
                Read = Read,
                MarkerReferrers = evidence.MarkerReferrers,
                ReferrerError = evidence.ReferrerError,
                Setups = evidence.Setups,
                LocationSignAvailable = evidence.LocationSignAvailable,
                Components = components,
                Incoming = evidence.Incoming,
                Controller = controller,
                Family = family,
                GroupRefusal = inPass ? evidence.GroupRefusal : (Func<GameObject, Refusal>)null,
            }, details);
            bindings.AddRange(details.Bindings);
            dependencies.AddRange(details.Dependencies);
            runtime.AddRange(details.RuntimeNotes);
            runtimeReferences.AddRange(details.RuntimeReferences);
            return details;
        }

        bool CulledActivity() {
            var chain = new List<KeyValuePair<bool, bool>>();
            for (var t = go.transform; t != null; t = t.parent) {
                var switched = evidence.Culled.TryGetValue(t.gameObject, out var by);
                if (!switched && GroupCullers.SwitchesItself(t.gameObject)) {
                    switched = true;
                    by = CullerTypes.SimpleCuller;
                }
                // Objects switched by own culling count as serialized-active.
                chain.Add(new KeyValuePair<bool, bool>(WorldActivity.OwnActivity(t.gameObject), switched));
                if (switched) runtime.Add($"Culled by {by}: {SceneHierarchy.PathOf(t)} active={t.gameObject.activeSelf}");
            }
            return SerializedActivity.Of(chain);
        }

        // Non-origin-shifted objects report scene position directly so origin moves do not look like displacement.
        double[] MapCoordinates() {
            var coordinates = Array.Empty<double>();
            Read(() => {
                var movesWithOrigin = NativeInventory.MovesWithOrigin(go.transform);
                var p = NativeInventory.MapPosition(go.transform.position, movesWithOrigin);
                if (!movesWithOrigin) runtime.Add("Position does not move with the world origin; it is the position in the scene.");
                var finite = new[] { p.x, p.y, p.z }.All(value => !Single.IsNaN(value) && !Single.IsInfinity(value));
                if (!finite) throw new InvalidOperationException("Map coordinates unavailable");
                coordinates = new double[] { p.x, p.y, p.z };
            });
            return coordinates;
        }

        (bool Separate, string SeparateFrom, string GroupPath) ReadPart() {
            PartVerdict verdict = null;
            Read(() => verdict = SceneVerdicts.PartVerdictOf(go));
            if (GroupMembership.IsSeparate(go)) return (true, GroupRootPath(), null);
            if (modFamily?.IsChildPart != true && verdict?.Disposition != PartDisposition.ExistingFamily) return (false, null, null);
            return (false, null, verdict?.GroupPath ?? GroupRootPath());
        }

        string GroupRootPath() => GroupMembership.RootOf(go) is GameObject root ? SceneHierarchy.PathOf(root.transform) : null;

        // Disambiguate shared-path objects via TargetKeys (marker ID or initial map position from TargetKeyCache).
        void CheckSharedPath(Editability editing, string padMarkerId) {
            if (padMarkerId != null) {
                if (editing.Editable) {
                    var crossbucks = SceneVerdicts.Crossbucks(go.scene.name, goPath).Count(pair => pair.Value == padMarkerId);
                    editing.RefuseSharedPath(CommandBand.SharedPathRefusal(crossbucks));
                }
                editing.GamePosition = TargetKeyCache.Of(go)?.MapPosition;
                return;
            }
            if (SceneHierarchy.HasUniquePath(go.transform)) return;
            var typeName = TypeName(c);
            var holders = SceneHierarchy
                .LoadedAt(go.scene.name, goPath)
                .Where(held => held != null && SceneHierarchy.Get(held, typeName) != null)
                .ToArray();
            if (holders.Length < 2) return;
            var key = TargetKeyCache.Of(go);
            editing.GamePosition = key?.MapPosition;
            if (!editing.Editable) return;
            editing.Keyed = TargetKeys.For(
                go.scene.name, goPath, typeName, key?.MarkerId, key?.MapPosition, holders.Length, editing.Structure);
            var named = key == null ? holders.Length : holders.Count(held => TargetKeys.Matches(editing.Keyed, TargetKeyCache.Of(held)));
            if (editing.RefuseSharedPath(CommandBand.SharedPathRefusal(named))) editing.Keyed = null;
        }

        // Notes always appear; disabled objects keep only problems the game reads regardless of activity.
        void AddMarkerHolderFindings(MarkerRead marker, string structure, bool registers) {
            var holders = marker.Holders;
            var repairable = CommandBand.SupportsMarkerId(structure);
            if (holders.Duplicate) {
                marker.IdNote = holders.DependencySummary(repairable);
                foreach (var holder in holders.Ordered(go)) {
                    var caption = holder.Registers ? "Active marker ID holder" : "Inactive marker ID holder";
                    dependencyReferences.Add(ObservedReference.ForTarget(caption, holder.Identity, ReferenceStatus.Observed, "Unknown"));
                }
            }
            if (holders.Problem(go, repairable, enabled: registers) is string shared) problems.Add(new InspectionProblem(shared));
        }

        // Missing construction segments are problems only where repairable (editable rail bridges/Ela); disabled GameBehaviours
        // do not fail.
        void AddConstructionFindings(string[] constructionIds, string structure) {
            foreach (var id in constructionIds ?? Array.Empty<string>()) {
                connectionReferences.Add(
                    ObservedReference.ForId("Construction segment", ReferenceKind.Segment, id, SegmentStatus(id), isBinding: true));
            }
            var construction = CommandBand.RepairableConstructionFindings(
                structure, constructionIds, evidence.SegmentIds, evidence.GraphError);
            problems.AddRange(construction.Problems);
            if (construction.Note != null) notes.Add(construction.Note);
        }

        // Crossing detection findings are problems only on coverage-editable controllers; others show them as info.
        // Only the controller itself collects detection spans.
        void AddDetectionFindings(
            List<(int Index, string Key, DetectionSpan[] Spans)> detection, FamilyObservationDetails details, Editability editing) {
            var only = editing.InspectionOnly;
            var reason = details?.Refusal?.Detail ?? (only == null ? null : EditReasons.Short(only));
            if (!CircuitSpanChecks.Judges(true, editing.Structure, reason, editing.SharedPath, out var detectionRefusal)) return;
            Read(() => {
                IDetectionTrack track = null;
                if (evidence.SegmentIds != null) {
                    try { track = CrossingDetectionTrack.Current(); } catch (Exception e) { Unavailable(e); }
                }
                foreach (var (index, key, spans) in detection) {
                    var findings = CircuitSpanChecks.Findings(index, key, spans, evidence.SegmentIds, track, detectionRefusal);
                    problems.AddRange(findings.ProblemDetails);
                    notes.AddRange(findings.Notes);
                    information.AddRange(findings.Information);
                }
            });
        }

        IEnumerable<ObservedReference> CoverageReferences(IEnumerable<(int Index, string Key, DetectionSpan[] Spans)> detection) {
            var read = detection
                .SelectMany(circuit => circuit.Spans)
                .Where(span => span != null)
                .ToArray();
            var spanIds = read
                .Select(span => span.Id)
                .Where(id => id != null)
                .Distinct(StringComparer.Ordinal);
            foreach (var id in spanIds) yield return ObservedReference.ForId("Span ID", ReferenceKind.Span, id, ReferenceStatus.Observed);
            var segments = read
                .SelectMany(span => new[] { span.Lower?.Segment, span.Upper?.Segment })
                .Where(id => id != null)
                .Distinct(StringComparer.Ordinal);
            foreach (var id in segments) {
                yield return ObservedReference.ForId("Track segment", ReferenceKind.Segment, id, SegmentStatus(id));
            }
        }

        static IEnumerable<HierarchyReference> OrderedReferences(IEnumerable<HierarchyReference> references) {
            if (references is ICollection<HierarchyReference> collection && collection.Count <= 1) return references;
            return references
                .GroupBy(line => new {
                    line.Target.Scene, line.Target.Path, line.Target.Component, line.Before, line.After, line.Field, line.ComponentState,
                })
                .OrderBy(group => group.Key.Path, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Scene, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Component, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Before, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Field, StringComparer.Ordinal)
                .ThenBy(group => group.Key.After, StringComparer.Ordinal)
                .Select(group => group.First());
        }

        SceneObservationDetails Details(
            (bool Separate, string SeparateFrom, string GroupPath) part, bool enabled, MarkerRead marker, FamilyObservationDetails details,
            Editability editing, List<(int Index, string Key, DetectionSpan[] Spans)> detection) => new SceneObservationDetails {
            RuntimeState = runtime.Distinct().OrderBy(x => x, StringComparer.Ordinal),
            Enabled = enabled,
            Notes = notes,
            InspectionOnly = editing.InspectionOnly?.Detail,
            DisplayName = details?.DisplayName,
            GroupPath = part.GroupPath,
            Category = details?.Category,
            Kind = details?.Kind,
            Bridge = details?.Bridge ?? BridgeKind.None,
            HolderPath = details?.HolderPath,
            Storage = details?.StorageName,
            Information = information,
            GamePosition = editing.GamePosition,
            MarkerLocation = marker?.Location,
            MarkerId = marker?.Id,
            MarkerType = marker?.Type,
            MarkerLocationStatus = SegmentStatus(marker?.Location?.Segment),
            ConnectionReferences = connectionReferences,
            DependencyReferences = dependencyReferences,
            DuplicateMarkerId = marker?.Holders?.Duplicate == true,
            HierarchyDependencies = OrderedReferences(hierarchyDependencies),
            RuntimeReferences = OrderedReferences(runtimeReferences),
            CoverageReferences = CoverageReferences(detection),
            MarkerIdNote = marker?.IdNote,
            MarkerIdStatus = marker?.Holders == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
            ProblemDetails = problems,
            MarkerSegmentLength = marker?.SegmentLength,
            PadLength = details?.PadLength,
            OriginalPadMarkerId = details?.OriginalPadMarkerId,
            HoldsTrackMarkers = details?.HoldsTrackMarkers == true,
            PatcherOwnedSpan = details?.PatcherOwnedSpan == true,
            Crossbuck = details?.Crossbuck == true,
            SeparatePart = part.Separate,
            SeparateFrom = part.SeparateFrom,
            Refusal = editing.Refusal,
        };

        // One pass over the inspected hierarchy for what the later reads need.
        sealed class HierarchyParts {
            internal readonly Component[] Components;
            // Pad builders replace children inside their mesh containers.
            readonly List<Transform> containers;
            // The track marker and track-relative position on the inspected object itself.
            internal readonly TrackMarker Marker;
            internal readonly TrackRelativePosition Relative;
            internal readonly bool OwnRendererCuller, OwnCircleMask, GroundMask;

            internal HierarchyParts(Component c) {
                var go = c.gameObject;
                Components = go.GetComponentsInChildren<Component>(true);
                Marker = c as TrackMarker;
                Relative = c as TrackRelativePosition;
                foreach (var component in Components) {
                    if (component == null) continue;
                    if (component is TrackCurveMeshBuilder builder) {
                        var filled = MeshContainer(builder);
                        if (filled != null) (containers ??= new List<Transform>()).Add(filled);
                    }
                    if (component is Map.Runtime.MaskComponents.MaskComponentBase) GroundMask = true;
                    if (component.gameObject != go) continue;
                    if (Marker == null && component is TrackMarker marker) Marker = marker;
                    if (Relative == null && component is TrackRelativePosition relative) Relative = relative;
                    if (component is RendererCuller) OwnRendererCuller = true;
                    if (component.GetType().FullName == SceneObjectRules.CircleMask) OwnCircleMask = true;
                }
            }

            internal bool BelowPadContainer(Transform transform) =>
                containers != null && HierarchyDependencies.BelowContainer(transform, containers, t => t.parent);

            static Transform MeshContainer(TrackCurveMeshBuilder builder) {
                try { return CrossingAccess.MeshContainer(builder); } catch { return null; }
            }
        }

        // What the read learned about the inspected track marker. A failing marker read keeps the values it read first.
        sealed class MarkerRead {
            internal string Id, Type;
            internal TrackLocation Location;
            internal double? SegmentLength;
            internal IReadOnlyList<MarkerRegistration> Registrations;
            internal MarkerIdHolders Holders;
            // Summary of duplicate marker ID holders, set by the holder findings.
            internal string IdNote;
        }

        // Whether the observed object can be edited, and why not. The shared-path check can still refuse it, and keys its
        // identity and game position from the target key that tells objects on one path apart.
        sealed class Editability {
            internal Refusal InspectionOnly { get; private set; }
            internal string Structure { get; private set; }
            internal string Operations { get; private set; }
            internal Refusal Refusal { get; private set; }
            internal string SharedPath { get; private set; }
            internal TargetIdentity Keyed;
            internal double[] GamePosition;

            internal bool Editable => InspectionOnly?.Detail == null && Structure != null;

            internal static Editability Of(FamilyObservationDetails details, string family) {
                if (details == null) {
                    var refusal = CommandBand.InspectionOnlyRefusal(family, false);
                    return new Editability { InspectionOnly = refusal, Refusal = refusal, Operations = refusal?.Detail };
                }
                var only = details.InspectionOnly;
                return new Editability {
                    InspectionOnly = only,
                    Structure = only != null ? null : details.Structure,
                    Refusal = only ?? details.Refusal,
                    Operations = only != null ? only.Detail : details.Operations,
                };
            }

            internal bool RefuseSharedPath(Refusal shared) {
                if (shared == null) return false;
                Structure = null;
                Operations = CommandBand.NotEditable(shared.Detail);
                Refusal = shared;
                SharedPath = shared.Detail;
                return true;
            }
        }
    }
}
