// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// A duplicated crossing: the mod object holds a controller of its own and its own pads, and is independent of the
// crossing it was made from. Its detection starts empty, so no train triggers it and its controller is a problem until
// detection is added on its Connections tab. Each copied pad gets its own marker ID and destination track binding.
// A single pad copy binds at Place. A crossing without signals is duplicated from its crossing object, as one mod object that
// holds its crossbucks and pads; where crossings share a path, the pad marker ID names the one. The sources are the
// Grade Crossing - Bryson Everett of the base-game map fixture, with its three pads, the Crossing Unprotected (1) at Alarka
// Jct and the three crossings below Old River Rd.
static class ModObjectCrossingTests {
    const string Scene = "BushnellWhittier", CrossingPath = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
    const string PadComponent = "Track.TrackMarker";
    const string AlarkaPath = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)", OldRiverPath = "World/Roads Bryson/Old River Rd/Crossing Unprotected";
    static readonly string[] PadNames = { "Crossing Pad", "Crossing Pad 2", "Crossing Pad 3" };
    // The ids the test generator draws: SP_M and six times the same letter, a first, then b, and so on.
    static string Draw(int n) => "SP_M" + new string((char)('a' + n), 6);
    static Func<int, int> Draws() { var draw = 0; return n => (draw++ / ReplacementMarkerIds.GeneratedDraws) % n; }
    static readonly double[] Upright = { 0, 0, 0, 1 }, AtNewSiding = { 5200, 14, 5900 };
    static readonly BaseMapFixture Map = new BaseMapFixture();
    static TrackLocation TrackAt(double[] position) {
        if (position.SequenceEqual(AtNewSiding)) return new TrackLocation("S9sc", "a", 20);
        if (position.SequenceEqual(new double[] { 5204, 14, 5900 })) return new TrackLocation("Nnew", "a", 40);
        if (position.SequenceEqual(new double[] { 5208, 14, 5900 })) return new TrackLocation("Sother", "a", 60);
        return null;
    }
    static void InFixture(string path, string family) =>
        Assert(Map.Objects.Count(o => o.Listed && o.Path == path && o.Family == family) == 1, "The base-game map fixture lists " + path + " once as a " + family);

    // A crossing without signals: the crossing object with the names of its crossbucks. Its pads stand in the pad world.
    sealed class FakeCrossingObject { public double[] Position = { 1620, 9, 1211 }, Rotation = { 0, 0, 0, 1 }; public List<string> Crossbucks = new List<string>(); }
    sealed class CrossingObjects : ICrossingObjectWorld {
        readonly World world;
        public CrossingObjects(World world) { this.world = world; }
        public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
        public IEnumerable<string> MapIds => world.Crossings.MapIds;
        public IReadOnlyList<object> Find(string scene, string path) => Objects.TryGetValue(path, out var found) ? found : new List<object>();
        public IReadOnlyList<string> PadMarkerIds(object crossing) => world.PadsOf.TryGetValue(crossing, out var pads) ? pads.Select(p => p.Value.Id).ToArray() : new string[0];
        public double[] Position(object crossing) => (double[])((FakeCrossingObject)crossing).Position.Clone();
        public double[] Rotation(object crossing) => (double[])((FakeCrossingObject)crossing).Rotation.Clone();
        public bool Active(object crossing) => true;
    }
    // Builds mod objects as the native world does. A crossing's copy holds a controller without circuits, so no span
    // of the source is evaluated or registered twice, and a copy of each pad of the source under the copy's own path,
    // with the marker ID given for it and the location written at Place when one applies.
    sealed class Builder : ModObjectHost {
        readonly World world;
        public readonly List<object> BuiltFrom = new List<object>();
        public readonly List<string> PartIds = new List<string>();
        public readonly List<string> StandaloneRegistrationsAtActivation = new List<string>();
        public Builder(World world) { this.world = world; }
        public override bool SupportsPads => true;
        public override IReadOnlyList<object> PartMarkers(object source) =>
            !(source is FakeMarker) && world.PadsOf.TryGetValue(source, out var pads) ? pads.Select(p => (object)p.Value).ToArray() : Array.Empty<object>();
        public override double[] PlacedPadPosition(object crossing, object pad, Placement placement) {
            var index = world.PadsOf[crossing].FindIndex(p => ReferenceEquals(p.Value, pad));
            return new[] { placement.Position[0] + 4 * index, placement.Position[1], placement.Position[2] };
        }
        public override object BuildCrossing(TargetIdentity identity, object source, Placement placement, IReadOnlyList<string> ids, IReadOnlyList<TrackLocation> locations) =>
            Build(identity, source, placement, null, ids, locations);
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId) => Build(identity, source, placement, markerId, null);
        public override object BuildPad(TargetIdentity identity, object source, Placement placement, string id, TrackLocation location) =>
            BuildStandalonePad(identity, source, placement, id, location);
        FakeMarker Pad(string path, string id, double[] position, TrackLocation location = null) {
            var pad = new FakeMarker { Id = id, Segment = location?.Segment, End = location?.End, Distance = location?.Distance ?? 0,
                Position = new[] { position[0] - world.Pads.Origin, position[1], position[2] } };
            world.Pads.Objects[path] = new List<object> { pad };
            world.Pads.Made.Add(pad);
            world.Pads.Load(pad); world.Pads.Relative(pad);
            return pad;
        }
        FakeMarker BuildStandalonePad(TargetIdentity identity, object source, Placement placement, string id, TrackLocation location) {
            BuiltFrom.Add(source);
            if (world.Pads.Objects.TryGetValue(identity.Path, out var there) && there.Count != 0) throw new InvalidOperationException(ModObjects.Taken);
            var pad = Pad(identity.Path, id, placement.Position, location);
            StandaloneRegistrationsAtActivation.Add(pad.Id + "|" + world.Own(pad));
            return pad;
        }
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds) =>
            Build(identity, source, placement, markerId, partMarkerIds, null);
        object Build(TargetIdentity identity, object source, Placement placement, string markerId, IReadOnlyList<string> partMarkerIds, IReadOnlyList<TrackLocation> locations) {
            if (source is FakeMarker) return BuildStandalonePad(identity, source, placement, markerId, null);
            BuiltFrom.Add(source);
            object from = source, made;
            if (source is FakeCrossingObject unprotected) {
                // The copy holds the crossbucks and pads of this crossing object alone, never those of a crossing beside it.
                if (world.Unprotected.Objects.TryGetValue(identity.Path, out var held) && held.Count != 0) throw new InvalidOperationException(ModObjects.Taken);
                made = new FakeCrossingObject { Position = (double[])placement.Position.Clone(), Rotation = (double[])placement.Rotation.Clone(), Crossbucks = unprotected.Crossbucks.ToList() };
                world.Unprotected.Objects[identity.Path] = new List<object> { made };
            } else {
                if (world.Crossings.Objects.TryGetValue(identity.Path, out var standing) && standing.Count != 0) throw new InvalidOperationException(ModObjects.Taken);
                made = new FakeCrossing { Position = (double[])placement.Position.Clone(), Rotation = (double[])placement.Rotation.Clone() };
                world.Crossings.Objects[identity.Path] = new List<object> { made };
                world.Crossings.Made.Add(made);
            }
            var pads = new List<KeyValuePair<string, FakeMarker>>();
            var sources = world.PadsOf[from];
            for (var i = 0; i < sources.Count; i++) {
                PartIds.Add(partMarkerIds[i]);
                var location = locations?[i];
                var pad = Pad(identity.Path + "/" + sources[i].Key, partMarkerIds[i], PlacedPadPosition(from, sources[i].Value, placement), location);
                if (location != null) world.Pads.Generate(pad);
                pads.Add(new KeyValuePair<string, FakeMarker>(sources[i].Key, pad));
            }
            world.PadsOf[made] = pads;
            return made;
        }
        public override void Remove(object modObject) {
            var pads = !(modObject is FakeMarker) && world.PadsOf.TryGetValue(modObject, out var held) ? held.Select(p => p.Value).ToList() : new List<FakeMarker>();
            if (modObject is FakeMarker pad) pads.Add(pad);
            foreach (var gone in pads) {
                world.Pads.SetActive(gone, false);
                foreach (var pair in world.Pads.Objects.Where(p => p.Value.Contains(gone)).ToArray()) world.Pads.Objects.Remove(pair.Key);
            }
            foreach (var pair in world.Crossings.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) world.Crossings.Objects.Remove(pair.Key);
            foreach (var pair in world.Unprotected.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) world.Unprotected.Objects.Remove(pair.Key);
        }
    }
    // One loaded world: the crossing with two native circuits, on segments Sold and Sother, and its three pads on Sjdl.
    sealed class World {
        public readonly FakeCrossingWorld Crossings = new FakeCrossingWorld();
        public readonly FakePadWorld Pads = new FakePadWorld();
        public readonly FakeCrossing Source = new FakeCrossing { Position = new double[] { 4387, 12, 5379 } };
        public readonly Dictionary<object, List<KeyValuePair<string, FakeMarker>>> PadsOf = new Dictionary<object, List<KeyValuePair<string, FakeMarker>>>();
        public readonly CrossingObjects Unprotected;
        public readonly FakeCrossingObject Alarka = new FakeCrossingObject { Crossbucks = { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" } };
        public readonly FakeCrossingObject[] OldRiver = Enumerable.Range(0, 3).Select(i => new FakeCrossingObject { Position = new double[] { 5350 + 700 * i, 10, 5747 }, Crossbucks = { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" } }).ToArray();
        // Gives a crossing object its one pad, bound and registered as the map has it.
        void Hold(string path, FakeCrossingObject crossing, string padId, double distance) {
            if (!Unprotected.Objects.TryGetValue(path, out var at)) Unprotected.Objects[path] = at = new List<object>();
            at.Add(crossing);
            var pad = new FakeMarker { Id = padId, Segment = "Nnew", End = "a", Distance = distance };
            if (!Pads.Objects.TryGetValue(path + "/Crossing Pad", out var pads)) Pads.Objects[path + "/Crossing Pad"] = pads = new List<object>();
            pads.Add(pad);
            Pads.Load(pad); Pads.Relative(pad); Pads.Generated(pad);
            PadsOf[crossing] = new List<KeyValuePair<string, FakeMarker>> { new KeyValuePair<string, FakeMarker>("Crossing Pad", pad) };
        }
        public readonly Builder Builder;
        public readonly PatchEngine Engine;
        public readonly FakeSpan[] NativeSpans;
        public World() {
            Pads.Segments["Sother"] = new List<double> { 400 };
            NativeSpans = new[] { Crossings.Span("T1E", "Sold", 308, 550), Crossings.Span("T1I", "Sold", 292, 308), Crossings.Span("T1W", "Sold", 292, 50),
                Crossings.Span("T2E", "Sother", 208, 390), Crossings.Span("T2I", "Sother", 192, 208), Crossings.Span("T2W", "Sother", 192, 10) };
            Source.Circuits.Add(new FakeCircuit { Spans = NativeSpans.Take(3).ToArray() });
            Source.Circuits.Add(new FakeCircuit { Spans = NativeSpans.Skip(3).ToArray() });
            Crossings.Objects[CrossingPath] = new List<object> { Source };
            var pads = new List<KeyValuePair<string, FakeMarker>>();
            for (var i = 0; i < PadNames.Length; i++) {
                var pad = new FakeMarker { Id = "Mpad" + (i + 1), Segment = "Sjdl", End = "a", Distance = 10 + i };
                Pads.Objects[CrossingPath + "/" + PadNames[i]] = new List<object> { pad };
                Pads.Load(pad); Pads.Relative(pad); Pads.Generated(pad);
                pads.Add(new KeyValuePair<string, FakeMarker>(PadNames[i], pad));
            }
            PadsOf[Source] = pads;
            Unprotected = new CrossingObjects(this);
            Hold(AlarkaPath, Alarka, "Malk", 5);
            for (var i = 0; i < OldRiver.Length; i++) Hold(OldRiverPath, OldRiver[i], "Mold" + (i + 1), 20 + 10 * i);
            var scene = new SceneCapabilities(() => Crossings.MapIds) { ModObjectWorld = Builder = new Builder(this), Tracks = new FakeTrackPoses(TrackAt) };
            scene.Add(new CrossingObjectScene(Unprotected, Capability.Unchecked));
            scene.Add(new CrossingCoverageScene(Crossings, Capability.Unchecked));
            scene.Add(new CrossingPadScene(Pads, Capability.Unchecked));
            Engine = new PatchEngine(scene);
        }
        public FakeCrossing Copy(TargetIdentity made) => Crossings.Objects.TryGetValue(made.Path, out var found) && found.Count == 1 ? (FakeCrossing)found[0] : null;
        public FakeMarker Pad(string path) => Pads.Objects.TryGetValue(path, out var found) && found.Count == 1 ? (FakeMarker)found[0] : null;
        public FakeMarker SourcePad(int i) => PadsOf[Source][i].Value;
        public FakeCrossingObject Group(TargetIdentity made) => Unprotected.Objects.TryGetValue(made.Path, out var found) && found.Count == 1 ? (FakeCrossingObject)found[0] : null;
        // The registration a pad holds under its own id, as bucket|end|distance, or "none".
        public string Own(FakeMarker m) {
            var own = Pads.Registrations(m).Where(r => r.HoldsMarker).Select(r => r.Bucket + "|" + r.Location.End + "|" + r.Location.Distance).ToArray();
            return own.Length == 0 ? "none" : String.Join(",", own);
        }
        public PatchEditingSession Session(out Store store, out NativeMapEditor editor) {
            store = new Store(); editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
            return session;
        }
        // Whether a train on the segment at the distance triggers the crossing.
        public bool Triggers(FakeCrossing crossing, string segment, double distance) => Crossings.Detects(crossing, segment, distance);
    }
    static TargetIdentity CrossingId(string path) => new TargetIdentity(Scene, path, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure);
    static TargetIdentity PadId(string path) => new TargetIdentity(Scene, path, PadComponent, CrossingPadScene.Structure);
    static JObject Item(PatchEditingSession session, TargetIdentity made) =>
        ((JObject)JObject.Parse(session.ScenePatchFileText)["modifications"]).Properties().Select(p => (JObject)p.Value).Single(v => (string)v["target"]["path"] == made.Path);
    static string KeyOf(PatchEditingSession session, TargetIdentity made) =>
        ((JObject)JObject.Parse(session.ScenePatchFileText)["modifications"]).Properties().Single(p => (string)p.Value["target"]["path"] == made.Path).Name;
    static SpanRange Range(string segment, double from, double to) => new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to));
    static CircuitCoverage NewTrack(string segment) => CircuitCoverage.Added(Range(segment, 308, 550), Range(segment, 292, 308), Range(segment, 292, 50));
    static Outcome Place(World world, PatchEditingSession session) => session.ModObjectEdits.Place(CrossingId(CrossingPath), new Placement(AtNewSiding, Upright), null, null, Draws());

    internal static void Run() {
        InFixture(CrossingPath, SceneFamilies.CrossingController);
        foreach (var pad in PadNames) InFixture(CrossingPath + "/" + pad, SceneFamilies.CrossingPad);
        ADuplicatedCrossingStartsWithItsOwnEmptyDetection();
        DetectionOfTheDuplicateTriggersOnlyTheDuplicate();
        EditsOfTheDuplicatePreviewAsTheyApply();
        AnEditOfTheOriginalLeavesTheDuplicate();
        EachPadOfTheDuplicateBindsOnPlace();
        EachPadOfTheDuplicateTakesAGeneratedIdWithTheSpPrefix();
        ACrossingModObjectNeedsAMarkerIdForEachPad();
        ACrossingModObjectKeepsItsPlace();
        ASinglePadBindsOnPlace();
        ACrossingCopyBindsEachPadOnPlace();
        PlaceRefusesWhenAPadHasNoTrack();
        ACrossingWithoutSignalsIsDuplicatedAsOneGroup();
        CrossingsAtOnePathAreToldApartByPadMarkerId();
        TheSuppliedDefinitionOfACopiedCrossingMatchesItsCopy();
        TheCrossingNodeNamesItsCrossingObject();
        ADuplicatedCrossingNodeIsNamedByItsPlace();
        DuplicateIsOfferedForACrossingAndAPad();
        ACopyHoldsAGameStateIdOfItsOwn();
        Console.WriteLine("PASS: mod object crossings");
    }

    static void ADuplicatedCrossingStartsWithItsOwnEmptyDetection() {
        var world = new World();
        var session = world.Session(out _, out var editor);
        var placed = Place(world, session);
        Assert(placed.Applied, "The crossing is duplicated: " + placed.Error);
        var copy = world.Copy(placed.Target);
        Assert(copy != null && !ReferenceEquals(copy, world.Source) && placed.Target.Structure == CrossingCoverageScene.Structure && ModObjects.IsPath(placed.Target.Path), "Duplicate is own crossing");
        Assert(copy.Position.SequenceEqual(AtNewSiding) && copy.Circuits.Count == 0 && session.Coverages.Current(placed.Target).Circuits.Count == 0, "Copy stands at placement with empty detection");
        Assert(world.Source.Circuits.Count == 2 && world.Source.Circuits.SelectMany(c => c.Spans).SequenceEqual(world.NativeSpans)
            && world.NativeSpans.All(s => world.Crossings.Registered(s)) && world.Crossings.Graph.Count == 6, "Original keeps circuits and spans");
        Assert(world.Triggers(world.Source, "Sold", 300) && !world.Triggers(copy, "Sold", 300) && !world.Triggers(copy, "Sother", 200), "Original track triggers original alone");
        Assert(CircuitSpanProblems.Undetected(session.Coverages.Current(placed.Target)) == CircuitSpanProblems.NoDetection
            && CircuitSpanProblems.NoDetectionProblem().Kind == InspectionProblemKind.CrossingDetection
            && CircuitSpanProblems.Undetected(session.Coverages.Current(CrossingId(CrossingPath))) == null, "Duplicate reports detection problem; original does not");
        var item = Item(session, placed.Target);
        Assert((string)item["source"]["path"] == CrossingPath && item["placement"] != null && item["relationships"] == null, "Patch holds source and placement without detection");
        editor.Undo();
        Assert(world.Copy(placed.Target) == null && PadNames.All(n => world.Pad(placed.Target.Path + "/" + n) == null) && world.Source.Circuits.Count == 2, "Undo removes duplicate and pads");
        editor.Redo();
        var removed = session.Settings.Remove(placed.Target, null);
        Assert(removed.Applied && world.Copy(placed.Target) == null && world.Triggers(world.Source, "Sold", 300), "Remove takes duplicate and leaves original");
    }

    static void DetectionOfTheDuplicateTriggersOnlyTheDuplicate() {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = Place(world, session);
        Assert(session.Coverages.AddDetection(placed.Target, "siding", NewTrack("Snew")).Applied, "Detection added to duplicate");
        var copy = world.Copy(placed.Target);
        Assert(world.Triggers(copy, "Snew", 300) && !world.Triggers(world.Source, "Snew", 300)
            && world.Triggers(world.Source, "Sold", 300) && !world.Triggers(copy, "Sold", 300), "Each crossing answers only its own detection");
        Assert(CircuitSpanProblems.Undetected(session.Coverages.Current(placed.Target)) == null, "With detection duplicate has no problem");
        var original = session.Coverages.Current(CrossingId(CrossingPath));
        Assert(original.Circuits.Count == 2 && original.Circuits.All(c => c.Value.Kind == CircuitKind.Native) && world.Source.Circuits.SelectMany(c => c.Spans).SequenceEqual(world.NativeSpans),
            "Original keeps its circuits");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var next = new World();
        var result = next.Engine.Apply(store.Patch, "author/pack");
        var loaded = next.Copy(placed.Target);
        Assert(result.Error == null && result.Outcomes.Values.All(o => o.Applied) && loaded != null, "Fresh load builds duplicate");
        Assert(next.Triggers(loaded, "Snew", 300) && !next.Triggers(next.Source, "Snew", 300) && next.Triggers(next.Source, "Sold", 300) && !next.Triggers(loaded, "Sold", 300), "Reload isolates detections");
        var deleted = session.Coverages.DeleteDetection(placed.Target, "siding");
        Assert(deleted.Applied && world.Copy(placed.Target) == copy && copy.Circuits.Count == 0
            && CircuitSpanProblems.Undetected(session.Coverages.Current(placed.Target)) == CircuitSpanProblems.NoDetection && world.Crossings.Graph.Count == 6,
            "Deleting detection leaves copy without spans");
    }

    // #38/#160: detached modification copies keep the mod mark so previews match apply.
    static void EditsOfTheDuplicatePreviewAsTheyApply() {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        Assert(placed.Applied, "Crossing duplicated: " + placed.Error);
        var copy = world.Copy(placed.Target);
        var addition = session.Coverages.PreviewAddition(placed.Target, "siding", NewTrack("Snew"));
        Assert(addition.Error == null && copy.Circuits.Count == 0 && addition.Ranges?.Count == 3 && addition.Ranges.All(r => r.From.Segment == "Snew"), "Adding detection previews routes without applying");
        Assert(session.Coverages.AddDetection(placed.Target, "siding", NewTrack("Snew")).Applied, "Detection added");
        var changed = session.Coverages.PreviewAddition(placed.Target, "siding", CircuitCoverage.Added(Range("Snew", 310, 560), Range("Snew", 290, 310), Range("Snew", 290, 40)));
        Assert(changed.Error == null && world.Triggers(copy, "Snew", 300) && !world.Triggers(copy, "Snew", 555)
            && changed.Ranges?.Count == 3 && changed.Ranges[0].To.Distance == 560, "Edited detection previews changed routes without applying");
        var coverage = session.Coverages.PreviewCoverage(placed.Target, "T1I", CircuitCoverage.Detached);
        Assert(coverage.Error == null || coverage.Error != ModObjects.TargetShape, "A coverage edit of the duplicate previews without a target-shape refusal");
    }

    static void AnEditOfTheOriginalLeavesTheDuplicate() {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        Assert(session.Coverages.AddDetection(placed.Target, "siding", NewTrack("Snew")).Applied, "Detection added to duplicate");
        var copy = world.Copy(placed.Target);
        var moved = session.Coverages.Cover(CrossingId(CrossingPath), "T1I", CircuitCoverage.Tracks(Range("Sspur", 308, 550), Range("Sspur", 292, 308), Range("Sspur", 292, 50)));
        Assert(moved.Applied && world.Triggers(world.Source, "Sspur", 300) && !world.Triggers(world.Source, "Sold", 300)
            && !world.Triggers(copy, "Sspur", 300) && world.Triggers(copy, "Snew", 300) && copy.Circuits.Count == 1, "Covering original leaves duplicate detection");
        Assert(session.Coverages.Cover(CrossingId(CrossingPath), "T2I", CircuitCoverage.Detached).Applied && world.Triggers(copy, "Snew", 300) && !world.Triggers(world.Source, "Sother", 200), "Detaching original circuit leaves duplicate");
    }

    static void EachPadOfTheDuplicateTakesAGeneratedIdWithTheSpPrefix() {
        foreach (var seed in new[] { 1, 2, 3, 17, 404 }) {
            var world = new World();
            var session = world.Session(out _, out _);
            var placed = session.ModObjectEdits.Place(CrossingId(CrossingPath), new Placement(AtNewSiding, Upright), null, null, new Random(seed).Next);
            var ids = placed.Applied ? (Item(session, placed.Target)[ModObjects.PartMarkerIdsMember] as JArray)?.Select(t => (string)t).ToArray() : null;
            Assert(ids != null && ids.Length == PadNames.Length && ids.Distinct().Count() == ids.Length && ids.All(id => System.Text.RegularExpressions.Regex.IsMatch(id, "^SP_M[a-z0-9]{6}$")),
                "Pads of the copy with seed " + seed + " take SP_ and a base-game style code: " + (ids == null ? placed.Error : String.Join(", ", ids)));
        }
    }

    static void EachPadOfTheDuplicateBindsOnPlace() {
        var world = new World();
        var session = world.Session(out var store, out var history);
        var placed = Place(world, session);
        Assert(placed.Applied, "Place copies crossing onto three tracks: " + placed.Error);
        var ids = (Item(session, placed.Target)[ModObjects.PartMarkerIdsMember] as JArray)?.Select(t => (string)t).ToArray();
        Assert(ids != null && ids.SequenceEqual(new[] { Draw(0), Draw(1), Draw(2) }) && world.Builder.PartIds.SequenceEqual(ids), "Generated marker ID per pad saved");
        var segments = new[] { "S9sc", "Nnew", "Sother" };
        void CheckCopy(World target, bool rebound = false) {
            for (var i = 0; i < PadNames.Length; i++) {
                var pad = target.Pad(placed.Target.Path + "/" + PadNames[i]);
                var distance = rebound && i == 0 ? 25 : 20 * (i + 1);
                Assert(pad?.Id == ids[i] && target.Own(pad) == segments[i] + "|a|" + distance && target.Pads.Geometry(pad).Source?.Segment == segments[i], PadNames[i] + " binds and generates on destination track");
                var source = target.SourcePad(i);
                Assert(source.Id == "Mpad" + (i + 1) && target.Own(source) == "Sjdl|a|" + (10 + i), PadNames[i] + " of original keeps ID and registration");
            }
        }
        CheckCopy(world);
        history.Undo();
        Assert(world.Copy(placed.Target) == null && PadNames.All(name => world.Pad(placed.Target.Path + "/" + name) == null), "Undo removes crossing and pads");
        history.Redo();
        CheckCopy(world);
        var padId = PadId(placed.Target.Path + "/" + PadNames[0]);
        Assert(session.Settings.Bind(padId, MarkerBinding.At(new TrackLocation("S9sc", "a", 25))).Applied, "Rebind changes copied pad destination");
        CheckCopy(world, rebound: true);
        var dependsOn = (Item(session, padId)["dependsOn"] as JArray)?.Select(t => (string)t).ToArray();
        Assert(dependsOn != null && dependsOn.SequenceEqual(new[] { KeyOf(session, placed.Target) }), "Pad modification depends on duplicate");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        Assert(store.Info.Contains(LoadedMod.PatcherId + " >=0.5.0"), "Save raises patcher dependency to mod object version");
        var next = new World();
        var result = next.Engine.Apply(store.Patch, "author/pack");
        Assert(result.Outcomes.Count == 2 && result.Outcomes.Values.All(o => o.Applied), "Reload applies duplicate and pad rebind");
        CheckCopy(next, rebound: true);
    }

    static void ACrossingModObjectNeedsAMarkerIdForEachPad() {
        var made = ModObjects.Path(CrossingPath, "author/pack", "mod-object-crossing");
        string Target(string path) => "{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"" + CrossingCoverageScene.ComponentType + "\",\"structure\":\"" + CrossingCoverageScene.Structure + "\"}";
        string ModDoc(string ids, bool modObject = true) => Doc("\"" + "mod-object-crossing\":{\"target\":" + Target(modObject ? made : CrossingPath)
            + (modObject ? ",\"source\":" + Target(CrossingPath) : "") + (ids == null ? "" : ",\"partMarkerIds\":" + ids)
            + (modObject ? ",\"placement\":" + FixedPlacement(new[] { 5200.0, 14, 5900 }, "[0,0,0,1]") : ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"T2I\":{\"detach\":true}}}}") + ",\"dependsOn\":[]}");
        foreach (var (ids, reason) in new[] {
            ((string)null, ModObjects.PartMarkerIdCount(3, 0)), ("[\"Mnew1\",\"Mnew2\"]", ModObjects.PartMarkerIdCount(3, 2)),
            ("[\"Mnew1\",\"Mnew1\",\"Mnew3\"]", ModObjects.PartMarkerIdsShape), ("\"Mnew1\"", ModObjects.PartMarkerIdsShape), ("[\"Mnew1\",7,\"Mnew3\"]", ModObjects.PartMarkerIdsShape),
            ("[\"Mnew1\",\"Mpad2\",\"Mnew3\"]", ReplacementMarkerIds.UsedBy("Mpad2", CrossingPath + "/Crossing Pad 2")) }) {
            var world = new World();
            var outcome = world.Engine.Apply(ModDoc(ids), "author/pack").Outcomes["mod-object-crossing"];
            Assert(!outcome.Applied && outcome.Error == reason && outcome.Failure == FailureKind.Refused && world.Builder.BuiltFrom.Count == 0, "Part marker IDs " + (ids ?? "none") + " fail before build");
            Assert(Enumerable.Range(0, 3).All(i => world.Own(world.SourcePad(i)) == "Sjdl|a|" + (10 + i)), "The original's pads keep their registrations");
        }
        var free = new World();
        var applied = free.Engine.Apply(ModDoc("[\"Mnew1\",\"Mnew2\",\"Mnew3\"]"), "author/pack").Outcomes["mod-object-crossing"];
        Assert(applied.Applied && free.Builder.PartIds.SequenceEqual(new[] { "Mnew1", "Mnew2", "Mnew3" }), "Free IDs build it");
        Assert(PadNames.All(name => free.Pad(made + "/" + name) is FakeMarker pad && free.Own(pad) == "none"),
            "An older scene patch without initial bindings still loads its pads under their saved IDs");
        var plain = new World();
        var refused = plain.Engine.Apply(ModDoc("[\"Mnew1\"]", false), "author/pack").Outcomes["mod-object-crossing"];
        Assert(!refused.Applied && refused.Error == ModObjects.PartMarkerIdsOnlyModObject && refused.Failure == FailureKind.Refused && plain.Source.Circuits.Count == 2,
            "A modification of a map object holds no part marker IDs");
    }

    // Without a whole move the crossing capability moves no crossing: the duplicate stands where its modification places it, and a
    // modification of a map crossing still takes no placement.
    static void ACrossingModObjectKeepsItsPlace() {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        var moved = session.Placements.Edit(placed.Target, new Placement(new double[] { 6000, 14, 6000 }, Upright), null, null, null);
        Assert(!moved.Applied && world.Copy(placed.Target).Position.SequenceEqual(AtNewSiding), "A move of the duplicate's controller is refused: " + moved.Error);
        var original = session.Placements.Edit(CrossingId(CrossingPath), new Placement(new double[] { 6000, 14, 6000 }, Upright), null, null, null);
        Assert(!original.Applied && world.Source.Position[0] == 4387, "A move of the original's controller is refused as before: " + original.Error);
    }

    static void ASinglePadBindsOnPlace() {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.ModObjectEdits.Place(PadId(CrossingPath + "/" + PadNames[0]), new Placement(AtNewSiding, Upright), null, null, Draws());
        Assert(placed.Applied && placed.Target.Structure == CrossingPadScene.Structure
            && ModObjects.ParentOf(placed.Target.Path) == ModObjects.ParentOf(CrossingPath)
            && ModObjects.NameOf(placed.Target.Path).StartsWith("Crossing Pad [mod object ", StringComparison.Ordinal), "Pad copy stands beside crossing");
        var item = Item(session, placed.Target);
        var copy = world.Pad(placed.Target.Path);
        Assert(copy != null && copy.Id == Draw(0) && (string)item[ReplacementMarkerIds.Member] == Draw(0) && (string)item["relationships"]?["trackMarker"]?["segment"] == "S9sc", "Place writes ID and destination binding");
        Assert(world.Builder.StandaloneRegistrationsAtActivation.SequenceEqual(new[] { Draw(0) + "|S9sc|a|20" })
            && world.Own(copy) == "S9sc|a|20" && world.Pads.Geometry(copy).Source?.Segment == "S9sc"
            && world.Own(world.SourcePad(0)) == "Sjdl|a|10" && world.SourcePad(0).Id == "Mpad1", "Copy activates on destination track while source keeps registration");
        Assert(session.MarkerIds.Set(placed.Target, "Mnew1", null).Applied && copy.Id == "Mnew1" && world.Own(copy) == "S9sc|a|20", "SetMarkerId updates ID");
        Assert(!session.MarkerIds.Set(placed.Target, "Mpad2", null).Applied && copy.Id == "Mnew1", "Map pad ID refused");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var next = new World();
        var loaded = next.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) ? next.Pad(placed.Target.Path) : null;
        Assert(loaded?.Id == "Mnew1" && next.Own(loaded) == "S9sc|a|20" && next.Own(next.SourcePad(0)) == "Sjdl|a|10"
            && next.Builder.StandaloneRegistrationsAtActivation.SequenceEqual(new[] { "Mnew1|S9sc|a|20" }), "Fresh load builds and activates with saved ID and binding");
    }

    static void ACrossingCopyBindsEachPadOnPlace() {
        var world = new World();
        var source = world.PadsOf[world.Alarka][0].Value;
        var second = world.SourcePad(1);
        world.PadsOf[world.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", second));
        var session = world.Session(out var store, out var history);
        var placed = session.ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, AlarkaPath), new Placement(AtNewSiding, Upright), null, null, Draws());
        Assert(placed.Applied, "Place copies crossing onto two tracks: " + placed.Error);
        void CheckCopy(World target) {
            var first = target.Pad(placed.Target.Path + "/Crossing Pad");
            var other = target.Pad(placed.Target.Path + "/Crossing Pad 2");
            Assert(first?.Id == Draw(0) && other?.Id == Draw(1) && target.Own(first) == "S9sc|a|20" && target.Own(other) == "Nnew|a|40"
                && target.Pads.Geometry(first).Source?.Segment == "S9sc" && target.Pads.Geometry(other).Source?.Segment == "Nnew", "Both pads bind and generate on destination tracks");
        }
        CheckCopy(world);
        Assert(world.Own(source) == "Nnew|a|5" && world.Own(second) == "Sjdl|a|11", "Originals keep registrations");
        history.Undo(); Assert(world.Group(placed.Target) == null && world.Pad(placed.Target.Path + "/Crossing Pad 2") == null, "Undo removes crossing and pads");
        history.Redo(); CheckCopy(world);
        Assert(session.Settings.SetPadLength(PadId(CrossingPath + "/" + PadNames[0]), 12.5).Applied, "SetPadLength applies");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var saved = (JObject)JObject.Parse(store.Patch)["modifications"];
        var lengthItem = saved.PropertyValues().OfType<JObject>().Single(item => item["padLength"] != null);
        Assert(lengthItem.Properties().Select(p => p.Name).SequenceEqual(new[] { "target", "padLength", "dependsOn" }), "Pad length saved in canonical member order");
        var fresh = new World();
        fresh.PadsOf[fresh.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", fresh.SourcePad(1)));
        var result = fresh.Engine.Apply(store.Patch, "author/pack");
        Assert(result.Outcomes.Count == 2 && result.Outcomes.Values.All(o => o.Applied) && fresh.Pads.Geometry(fresh.SourcePad(0)).Length == 12.5, "Fresh load applies copy and pad length");
        CheckCopy(fresh);
    }

    static void PlaceRefusesWhenAPadHasNoTrack() {
        var world = new World();
        world.PadsOf[world.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", world.SourcePad(1)));
        var session = world.Session(out _, out _);
        var before = session.ScenePatchFileText;
        var pad = world.SourcePad(0);
        var state = new DuplicateState();
        state.Begin(new SceneObservation(pad, PadId(CrossingPath + "/" + PadNames[0]), SceneFamilies.CrossingPad, true,
            pad.Position, Upright, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Placement"));
        state.Place();
        var placed = state.Tick(new FakePlacingPointer(new double[] { 9000, 14, 9000 }, new double[] { 100, 200 }),
            (source, placement) => session.ModObjectEdits.Place(source.Identity, placement, null, source.GroupPath, Draws()));
        var crossing = session.ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, AlarkaPath), new Placement(new double[] { 5208, 14, 5900 }, Upright), null, null, Draws());
        var setup = session.ModObjectEdits.Place(CrossingId(CrossingPath), new Placement(new double[] { 5204, 14, 5900 }, Upright), null, null, Draws());
        Assert(placed == null && state.Step == DuplicateStep.Blank && !String.IsNullOrEmpty(state.Message), "Duplicate returns to Blank with reason");
        Assert(!crossing.Applied && crossing.Failure == FailureKind.Refused && !setup.Applied && setup.Failure == FailureKind.Refused, "Crossing and setup refuse without track");
        Assert(session.ScenePatchFileText == before && world.Builder.BuiltFrom.Count == 0 && world.Own(world.SourcePad(0)) == "Sjdl|a|10", "Refusal leaves patch and scene unchanged");
    }

    static void ACrossingWithoutSignalsIsDuplicatedAsOneGroup() {
        foreach (var name in new[] { "Crossing Pad", "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" }) Assert(Map.Objects.Count(o => o.Listed && o.Path == AlarkaPath + "/" + name) == 1, "Fixture lists " + name);
        var world = new World();
        var session = world.Session(out var store, out var editor);
        var placed = session.ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, AlarkaPath), new Placement(AtNewSiding, Upright), null, null, Draws());
        Assert(placed.Applied && placed.Target.Structure == CrossingObjectScene.Structure && ModObjects.IsPath(placed.Target.Path) && ModObjects.ParentOf(placed.Target.Path) == ModObjects.ParentOf(AlarkaPath), "Crossing duplicated beside original");
        var copy = world.Group(placed.Target);
        var item = Item(session, placed.Target);
        var ids = (item[ModObjects.PartMarkerIdsMember] as JArray)?.Select(t => (string)t).ToArray();
        var pad = world.Pad(placed.Target.Path + "/Crossing Pad");
        var original = world.PadsOf[world.Alarka][0].Value;
        Assert(copy != null && !ReferenceEquals(copy, world.Alarka) && copy.Position.SequenceEqual(AtNewSiding) && copy.Crossbucks.SequenceEqual(world.Alarka.Crossbucks), "Copy holds crossbucks at placement");
        Assert(ids != null && ids.SequenceEqual(new[] { Draw(0) }) && pad != null && pad.Id == Draw(0) && world.Own(pad) == "S9sc|a|20", "Copy pad holds own ID and binds");
        Assert(original.Id == "Malk" && world.Own(original) == "Nnew|a|5" && world.Alarka.Crossbucks.Count == 2 && world.Unprotected.Objects[AlarkaPath].Single() == world.Alarka, "Original keeps crossbucks and pad");
        Assert((string)item["source"]["path"] == AlarkaPath && (string)item["source"]["structure"] == CrossingObjectScene.Structure && item["source"]["padMarkerId"] == null, "Unique crossing omits padMarkerId in source");
        Assert(session.Settings.Bind(PadId(placed.Target.Path + "/Crossing Pad"), MarkerBinding.At(new TrackLocation("S9sc", "a", 25))).Applied && world.Own(pad) == "S9sc|a|25" && world.Own(original) == "Nnew|a|5", "Rebind affects copy pad alone");
        Assert(!session.Placements.Edit(placed.Target, new Placement(new double[] { 6000, 14, 6000 }, Upright), null, null, null).Applied
            && !session.Placements.Edit(placed.Target, null, false, null, null).Applied && copy.Position.SequenceEqual(AtNewSiding), "Crossing object cannot be moved or disabled directly");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var next = new World();
        var loaded = next.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) ? next.Pad(placed.Target.Path + "/Crossing Pad") : null;
        Assert(next.Group(placed.Target) != null && loaded?.Id == Draw(0) && next.Own(loaded) == "S9sc|a|25", "Reload builds duplicate with edited binding");
        var removed = session.Settings.Remove(placed.Target, null);
        Assert(removed.Applied && world.Group(placed.Target) == null && world.Pad(placed.Target.Path + "/Crossing Pad") == null
            && JObject.Parse(session.ScenePatchFileText)["modifications"].Count() == 0 && world.Own(original) == "Nnew|a|5", "Remove deletes copy and binding while leaving original");
        editor.Undo();
        Assert(world.Group(placed.Target) != null && world.Own(world.Pad(placed.Target.Path + "/Crossing Pad")) == "S9sc|a|25", "Undo restores duplicate and binding");
    }

    static void CrossingsAtOnePathAreToldApartByPadMarkerId() {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold2"), new Placement(AtNewSiding, Upright), null, null, Draws());
        Assert(placed.Applied && world.Builder.BuiltFrom.SequenceEqual(new object[] { world.OldRiver[1] }) && placed.Target.PadMarkerId == null
            && (string)Item(session, placed.Target)["source"]["padMarkerId"] == "Mold2", "PadMarkerId selects crossing and stays in source");
        Assert(world.Unprotected.Objects[OldRiverPath].SequenceEqual(world.OldRiver)
            && Enumerable.Range(0, 3).All(i => world.Own(world.PadsOf[world.OldRiver[i]][0].Value) == "Nnew|a|" + (20 + 10 * i)), "Shared crossings keep place and pad registrations");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var next = new World();
        Assert(next.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) && next.Builder.BuiltFrom.SequenceEqual(new object[] { next.OldRiver[1] }), "Reload matches same crossing");
        foreach (var padId in new[] { (string)null, "Mgone" }) {
            var test = new World();
            var refused = test.Session(out _, out _).ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, OldRiverPath, padId), new Placement(AtNewSiding, Upright), null, null, Draws());
            Assert(!refused.Applied && refused.Failure == FailureKind.Refused && test.Builder.BuiltFrom.Count == 0, "Shared path with padId=" + (padId ?? "null") + " is refused");
        }
    }

    // The inventory as the native discovery lists it: a crossing object is no observation of its own, its crossbucks
    // and its pads are, and each pad names the object it stands in.
    static FakeInspectionScene ListedScene() => new FakeInspectionScene { Holders = new Dictionary<object, object>() };
    // The loaded crossing objects as Resolve finds them: each with the marker IDs of the pads directly in it.
    sealed class Standing : ICrossingObjectWorld {
        public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
        public readonly Dictionary<object, string[]> Pads = new Dictionary<object, string[]>();
        public IEnumerable<string> MapIds => new[] { "map" };
        public IReadOnlyList<object> Find(string scene, string path) => Objects.TryGetValue(path, out var found) ? found : new List<object>();
        public IReadOnlyList<string> PadMarkerIds(object crossing) => Pads[crossing];
        public double[] Position(object crossing) => new double[] { 0, 0, 0 };
        public double[] Rotation(object crossing) => Upright;
        public bool Active(object crossing) => true;
    }
    static SceneObservation Crossbuck(string path, string padMarkerId = null) => new SceneObservation(new object(), new TargetIdentity(Scene, path, SceneObjects.ComponentType, SceneObjects.Structure, padMarkerId),
        SceneObjectRules.Family, true, new double[] { 0, 0, 0 }, Upright, new string[0], new string[0], new string[0], "Fixed placement",
        new SceneObservationDetails { Category = SceneObjectCategories.GradeCrossing, Crossbuck = true });
    static SceneObservation PadRow(string path, string markerId) => new SceneObservation(new object(), PadId(path), SceneFamilies.CrossingPad, true,
        new double[] { 0, 0, 0 }, Upright, new[] { SceneObservation.MarkerIdLine + markerId + "; type=Generic" }, new string[0], new string[0], "Fixed placement");
    // Puts one crossing object at the path into the inventory and, unless inWorld is false, into the world Resolve
    // reads: its crossbucks, each with the pad marker ID the native rule gives it, and a pad in it for each marker ID.
    static void Stand(FakeInspectionScene listed, Standing world, string path, string[] padIds, int crossbucks = 2, string crossbuckPadId = null, bool inWorld = true) {
        var crossing = new object();
        if (inWorld) {
            if (!world.Objects.TryGetValue(path, out var at)) world.Objects[path] = at = new List<object>();
            at.Add(crossing); world.Pads[crossing] = padIds;
        }
        for (var i = 0; i < crossbucks; i++) listed.Objects.Add(Crossbuck(path + "/Sign-Crossing0 (" + (i + 1) + ")", crossbuckPadId));
        foreach (var id in padIds) { var pad = PadRow(path + "/Crossing Pad", id); listed.Objects.Add(pad); listed.Holders[pad.Handle] = crossing; }
    }
    static string ScenePatchFile(TargetIdentity target) =>
        Doc("\"crossing\":{\"target\":{\"scene\":\"" + target.Scene + "\",\"path\":\"" + target.Path + "\",\"component\":\"" + target.Component + "\",\"structure\":\"" + target.Structure + "\""
            + (target.PadMarkerId == null ? "" : ",\"" + TargetIdentity.PadMarkerMember + "\":\"" + target.PadMarkerId + "\"") + "},\"dependsOn\":[]}");
    static void Agrees(FakeInspectionScene listed, Standing world, TargetIdentity target, int expected, string situation) {
        var inventory = new SceneInventory(listed); inventory.Refresh();
        var status = inventory.InspectScenePatchFile(ScenePatchFile(target)).Single();
        var resolved = new CrossingObjectScene(world, Capability.Unchecked).Resolve(target).Count;
        Assert(status.MatchCount == expected && resolved == expected && (expected == 1 ? status.Problems.Count == 0 : status.Problems.Count > 0),
            situation + ": inventory=" + status.MatchCount + ", engine=" + resolved + ", expected=" + expected);
    }

    static void TheSuppliedDefinitionOfACopiedCrossingMatchesItsCopy() {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.ModObjectEdits.Place(CrossingObjectScene.Identity(Scene, AlarkaPath), new Placement(AtNewSiding, Upright), null, null, Draws());
        Assert(placed.Applied, "The crossing is duplicated: " + placed.Error);
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var copy = placed.Target.Path;
        var listed = ListedScene(); var standing = new Standing();
        Stand(listed, standing, AlarkaPath, new[] { "Malk" });
        Stand(listed, standing, copy, new[] { Draw(0) });
        var inventory = new SceneInventory(listed); inventory.Refresh();
        var definition = inventory.InspectScenePatchFile(store.Patch).Single();
        Assert(definition.MatchCount == 1 && definition.Problems.Count == 0, "The saved duplicate matches its copy");
        var elsewhere = ListedScene();
        Stand(elsewhere, new Standing(), "World/Roads Elsewhere/" + copy.Substring(copy.LastIndexOf('/') + 1), new[] { Draw(0) });
        var built = new SceneInventory(elsewhere); built.Refresh();
        Assert(built.InspectScenePatchFile(store.Patch).Single().MatchCount == 1, "A copy at another parent matches by its mark");
        var gone = new SceneInventory(ListedScene()); gone.Refresh();
        definition = gone.InspectScenePatchFile(store.Patch).Single();
        Assert(definition.MatchCount == 0 && definition.Problems.Count > 0, "Without the copy's rows it matches none");

        var padless = ListedScene(); var padlessWorld = new Standing();
        Stand(padless, padlessWorld, copy, new string[0]);
        var noPad = ListedScene(); var noPadWorld = new Standing();
        Stand(noPad, noPadWorld, AlarkaPath, new string[0], inWorld: false);
        var shared = ListedScene(); var sharedWorld = new Standing();
        Stand(shared, sharedWorld, OldRiverPath, new[] { "Mold1" }, crossbuckPadId: "Mold1");
        Stand(shared, sharedWorld, OldRiverPath, new[] { "Mold2", "Mold3" });
        var unnamed = ListedScene(); var unnamedWorld = new Standing();
        Stand(unnamed, unnamedWorld, OldRiverPath, new[] { "Mold1" }, crossbucks: 1);
        Stand(unnamed, unnamedWorld, OldRiverPath, new[] { "Mold2" }, crossbucks: 0);
        foreach (var (inv, w, target, expected, label) in new[] {
            (listed, standing, placed.Target, 1, "The copy"),
            (listed, standing, CrossingObjectScene.Identity(Scene, AlarkaPath, "Malk"), 1, "A pad marker ID at its own path"),
            (listed, standing, CrossingObjectScene.Identity(Scene, AlarkaPath, "Mgone"), 0, "A missing pad marker ID"),
            (padless, padlessWorld, placed.Target, 1, "A mod object without a pad"),
            (padless, padlessWorld, CrossingObjectScene.Identity(Scene, copy, Draw(0)), 0, "A pad marker ID in a padless mod object"),
            (noPad, noPadWorld, CrossingObjectScene.Identity(Scene, AlarkaPath), 0, "Crossbucks without a pad outside a mod object"),
            (shared, sharedWorld, CrossingObjectScene.Identity(Scene, OldRiverPath), 2, "Shared path with two crossings"),
            (shared, sharedWorld, CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold3"), 1, "Second pad ID of a crossing"),
            (shared, sharedWorld, CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold1"), 1, "Pad ID of a crossing at a shared path"),
            (unnamed, unnamedWorld, CrossingObjectScene.Identity(Scene, OldRiverPath), 2, "Shared path without crossbuck pad IDs"),
            (unnamed, unnamedWorld, CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold2"), 1, "Pad ID at shared path without crossbuck IDs"),
        })
            Agrees(inv, w, target, expected, label);
        Assert(InventoryPresentationState.MarkerIdLine == SceneObservation.MarkerIdLine && PadRow("p", "Mx").MarkerId == "Mx", "A pad's marker ID is read from the binding line the inventory writes");
    }

    static void TheCrossingNodeNamesItsCrossingObject() {
        var rows = Map.Observations(out _);
        var nodes = OutlinerGrouping.Build(rows, rows, "", false, null).GroupNodes.Values.Where(n => n.Identity != null).ToArray();
        Assert(nodes.Length != 0 && nodes.All(n => n.Identity.Structure == CrossingObjectScene.Structure && n.Identity.Component == CrossingObjectScene.ComponentType
            && n.Member != null && ModObjects.ParentOf(n.Member.Identity.Path) == n.Identity.Path), "Crossing nodes name their parent crossing object");
        var alarka = nodes.Where(n => n.Identity.Path == AlarkaPath).ToArray();
        Assert(alarka.Length == 1 && alarka[0].Identity.PadMarkerId == null, "Unique crossing path needs no pad key");
        var listed = new List<SceneObservation>();
        foreach (var id in new[] { "Mold1", "Mold2", "Mold3" }) {
            foreach (var sign in new[] { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" })
                listed.Add(new SceneObservation(new object(), new TargetIdentity(Scene, OldRiverPath + "/" + sign, SceneObjects.ComponentType, SceneObjects.Structure, id), SceneFamilies.SceneObject, true,
                    new double[] { 5350, 10, 5747 }, Upright, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "placement",
                    new SceneObservationDetails { Category = SceneObjectCategories.GradeCrossing, Crossbuck = true }));
            listed.Add(new SceneObservation(new object(), PadId(OldRiverPath + "/Crossing Pad"), SceneFamilies.CrossingPad, true, new double[] { 5350, 10, 5747 }, Upright,
                new[] { SceneObservation.MarkerIdBinding(id == "Mold2" ? "Mreplacement" : id, "Generic"), "Marker segment=Nnew; end=a; distance=20" }, Array.Empty<string>(), Array.Empty<string>(), "binding",
                new SceneObservationDetails { OriginalPadMarkerId = id }));
        }
        var logPending = OutlinerGrouping.LogPending;
        OutlinerGrouping.Result built;
        try { OutlinerGrouping.LogPending = true; built = OutlinerGrouping.Build(listed, listed, "", false, null); } finally { OutlinerGrouping.LogPending = logPending; }
        var shared = built.GroupNodes.Values.Where(n => n.Identity?.Path == OldRiverPath).ToArray();
        Assert(shared.Select(n => n.Identity.PadMarkerId).OrderBy(id => id).SequenceEqual(new[] { "Mold1", "Mold2", "Mold3" }), "Shared path crossings keyed by pad marker ID");
        foreach (var node in shared)
            Assert(node.Members.Count >= 2 && node.Members.All(m => m.Identity.PadMarkerId == node.Identity.PadMarkerId || m.OriginalPadMarkerId == node.Identity.PadMarkerId)
                && node.Members.Any(m => m.Family == SceneFamilies.CrossingPad), "Shared crossing node holds only its own members");
        var unprotected = built.Crossings.Where(line => line.StartsWith("unprotected ", StringComparison.Ordinal) && line.Contains(OldRiverPath)).ToArray();
        Assert(!built.Crossings.Any(line => line.StartsWith("unmatched", StringComparison.Ordinal)) && unprotected.Length == 3
            && new[] { "Mold1", "Mold2", "Mold3" }.All(id => unprotected.Count(line => line.Contains("pad marker " + id) && line.Contains(SceneFamilies.CrossingPad + " ")) == 1),
            "Each pad joins its own crossing node");
        var crossing = new SceneObservation(new object(), alarka[0].Identity, CrossingObjectScene.Family, true, new double[] { 0, 0, 0 }, Upright, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null);
        Assert(DuplicateState.Reason(crossing, new[] { SceneFamilies.SceneObject, SceneFamilies.ChildObject, SceneFamilies.CrossingPad, SceneFamilies.TrackMarker }) == null
            && DuplicateState.Reason(crossing, new[] { SceneFamilies.SceneObject, SceneFamilies.Milepost }) == DuplicateState.HoldsRisk(SceneFamilies.Milepost), "Duplicate eligibility follows held families");
    }

    static void ADuplicatedCrossingNodeIsNamedByItsPlace() {
        var entries = Map.Observations(out var facts);
        Assert(Map.Objects.Count(o => o.Listed && o.Name.StartsWith("Sign-Crossing0", StringComparison.Ordinal) && o.Expected != null && o.Expected.EndsWith("@ Nantahala", StringComparison.Ordinal)) == 2
            && !Map.Objects.Any(o => o.Listed && o.Name.StartsWith("Sign-Crossing0", StringComparison.Ordinal) && o.Expected != null && o.Expected.EndsWith("@ Almond", StringComparison.Ordinal)),
            "Base fixture has one unprotected crossing at Nantahala and none at Almond");
        double[] At(string path) { var found = Map.Objects.Single(o => o.Listed && o.Path == path); return new[] { found.At[0], 10, found.At[1] }; }
        SceneObservation[] Duplicate(string key, double[] at) {
            var made = ModObjects.Path(AlarkaPath, "author/pack", key);
            return new[] { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)", "Crossing Pad" }.Select(name => {
                var from = entries.Single(e => e.Identity.Path == AlarkaPath + "/" + name);
                var row = new SceneObservation(new object(), new TargetIdentity(from.Identity.Scene, made + "/" + name, from.Identity.Component, from.Identity.Structure), from.Family, true, at, Upright,
                    from.Bindings, Array.Empty<string>(), Array.Empty<string>(), from.Operations,
                    new SceneObservationDetails { Category = from.Category, Kind = from.Kind, Crossbuck = from.Crossbuck });
                facts[row] = facts[from];
                return row;
            }).ToArray();
        }
        string Label(IReadOnlyList<SceneObservation> all, string path) {
            var scene = entries.First(e => e.Identity.Path == AlarkaPath + "/Crossing Pad").Identity.Scene;
            return OutlinerGrouping.Build(all, all, "", false, null).GroupNodes.TryGetValue(CrossingGrouping.NodeKey(scene, path, null), out var node) ? node.Label : null;
        }
        OutlinerGrouping.InvalidatePlaces();
        OutlinerGrouping.Scene = Map.Scene(facts);
        try {
            var almond = At("World/Large Scenery/Almond/Almond Road Bridge"); var nantahala = At("World/Large Scenery/Nantahala/Crossing Unprotected/Crossing Pad");
            var all = entries.Concat(Duplicate("mod-object-a", almond)).Concat(Duplicate("mod-object-b", almond)).Concat(Duplicate("mod-object-c", nantahala)).ToArray();
            string Made(string key) => ModObjects.Path(AlarkaPath, "author/pack", key);
            Assert(Label(all, Made("mod-object-a")) == "Almond Crossing Unprotected (1) (1)" && Label(all, Made("mod-object-b")) == "Almond Crossing Unprotected (1) (2)"
                && Label(all, Made("mod-object-c")) == "Nantahala Crossing Unprotected (1) (2)"
                && Label(all, AlarkaPath) == "Crossing Unprotected (1)" && Label(all, "World/Large Scenery/Nantahala/Crossing Unprotected") == "Crossing Unprotected", "Duplicates numbered by place while map crossings keep names");
            Assert(Label(entries.Concat(Duplicate("mod-object-a", nantahala)).ToArray(), Made("mod-object-a")) == "Nantahala Crossing Unprotected (1) (2)", "Name follows duplicate to new place");
        } finally { OutlinerGrouping.Scene = null; OutlinerGrouping.InvalidatePlaces(); }
    }

    static void DuplicateIsOfferedForACrossingAndAPad() {
        var rows = Map.Observations(out _);
        var controller = rows.Single(r => r.Identity.Path == CrossingPath && r.Family == SceneFamilies.CrossingController);
        var below = new[] { SceneFamilies.CrossingController, SceneFamilies.CrossingMast, SceneFamilies.CrossingBell, SceneFamilies.CrossingPad, SceneFamilies.TrackSpan, SceneFamilies.TrackMarker, SceneFamilies.ChildObject };
        var pad = rows.Single(r => r.Identity.Path == CrossingPath + "/" + PadNames[0]);
        var shared = rows.First(r => r.Family == SceneFamilies.CrossingPad && r.Identity.Structure == null);
        Assert(DuplicateState.Reason(controller, below) == null && DuplicateState.Reason(controller, below.Concat(new[] { SceneFamilies.Milepost })) == DuplicateState.HoldsRisk(SceneFamilies.Milepost), "Crossing controller duplicate eligibility holds");
        Assert(pad.Identity.Structure == CrossingPadScene.Structure && DuplicateState.Reason(pad, new[] { SceneFamilies.CrossingPad }) == null, "Editable pad offers Duplicate");
        Assert(DuplicateState.Reason(shared, null) == CommandBand.EditReason(shared) && DuplicateState.Reason(rows.First(r => r.Family == SceneFamilies.CrossingMast), null) == null, "Uneditable pad refused; mast allowed");
    }

    static void ACopyHoldsAGameStateIdOfItsOwn() {
        var made = ModObjects.Path(CrossingPath, "author/pack", "mod-object-crossing");
        var own = ModObjects.OwnGlobalId("bryson-everett", made);
        Assert(own == "bryson-everett [mod object author:pack mod-object-crossing]"
            && ModObjects.OwnGlobalId("bryson-everett", made + "/Signal 1") == own
            && ModObjects.OwnGlobalId("bryson-everett", ModObjects.Path(CrossingPath, "author/pack", "mod-object-other")) != own
            && ModObjects.OwnGlobalId("", made) == "" && ModObjects.OwnGlobalId(null, made) == null && ModObjects.OwnGlobalId("bryson-everett", CrossingPath) == "bryson-everett", "Copy global ID is scoped to its mod object");
    }
}
