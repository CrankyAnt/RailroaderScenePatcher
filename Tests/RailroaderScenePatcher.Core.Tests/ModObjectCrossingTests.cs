// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ModObjectCrossingTests
{
    const string Scene = "BushnellWhittier",
        CrossingPath = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
    const string PadComponent = "Track.TrackMarker";
    const string AlarkaPath = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)",
        OldRiverPath = "World/Roads Bryson/Old River Rd/Crossing Unprotected";
    static readonly string[] PadNames = { "Crossing Pad", "Crossing Pad 2", "Crossing Pad 3" };
    static readonly string[] FreePartIds = { "Mnew1", "Mnew2", "Mnew3" };
    static readonly string[] ReloadedRegistrations = { "Mnew1|S9sc|a|20" };
    static readonly string[] PadLengthMembers = { "target", "padLength", "dependsOn" };
    static readonly string[] AlarkaPadIds = { "Malk" };
    static readonly string[] FirstOldRiverPadIds = { "Mold1" };
    static readonly string[] SecondOldRiverPadIds = { "Mold2" };
    static readonly string[] SecondAndThirdOldRiverPadIds = { "Mold2", "Mold3" };
    static readonly string[] OldRiverPadIds = { "Mold1", "Mold2", "Mold3" };

    static readonly string[] SidingPads =  { "S9sc|a|20", "Nnew|a|40", "Sother|a|60" },
        OldTrack =  { "Sold" },
        NewTrackOnly =  { "Snew" },
        CrossingTracks =  { "Sold", "Snew", "Sspur" };
    static readonly bool[] ThirdPadDisabled = { true, true, false };

    static string Draw(int n) => "SP_M" + new string((char)('a' + n), 6);

    static Func<int, int> Draws()
    {
        var draw = 0;
        return n => (draw++ / ReplacementMarkerIds.GeneratedDraws) % n;
    }

    static readonly double[] Upright =  { 0, 0, 0, 1 },
        AtNewSiding =  { 5200, 14, 5900 };
    static readonly BaseMapFixture Map = new BaseMapFixture();

    static TrackLocation? TrackAt(double[] position)
    {
        if (position.SequenceEqual(AtNewSiding))
            return new TrackLocation("S9sc", "a", 20);
        if (position.SequenceEqual(new double[] { 5204, 14, 5900 }))
            return new TrackLocation("Nnew", "a", 40);
        if (position.SequenceEqual(new double[] { 5208, 14, 5900 }))
            return new TrackLocation("Sother", "a", 60);
        return null;
    }

    static void InFixture(string path, FamilyId family) =>
        Assert(
            Map.Objects.Count(o => o.Listed && o.Path == path && o.FamilyId == family) == 1,
            "The base-game map fixture lists " + path + " once as a " + family
        );

    sealed class FakeCrossingObject
    {
        public double[] Position =  { 1620, 9, 1211 },
            Rotation =  { 0, 0, 0, 1 };
        public List<string> Crossbucks = new List<string>();
    }

    sealed class CrossingObjects : ICrossingObjectWorld
    {
        readonly World world;

        public CrossingObjects(World world)
        {
            this.world = world;
        }

        public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
        public IEnumerable<string> MapIds => world.Crossings.MapIds;

        public IReadOnlyList<object> Find(string scene, string path) =>
            Objects.TryGetValue(path, out var found) ? found : new List<object>();

        public IReadOnlyList<string> PadMarkerIds(object crossing) =>
            world.PadsOf.TryGetValue(crossing, out var pads)
                ? pads.Select(p => p.Value.Id).ToArray()
                : Array.Empty<string>();

        public double[] Position(object crossing) => (double[])((FakeCrossingObject)crossing).Position.Clone();

        public double[] Rotation(object crossing) => (double[])((FakeCrossingObject)crossing).Rotation.Clone();

        public bool Active(object crossing) => true;
    }

    sealed class Builder : ModObjectHost
    {
        readonly World world;
        public readonly List<object> BuiltFrom = new List<object>();
        public readonly List<string> PartIds = new List<string>();
        public readonly List<string> StandaloneRegistrationsAtActivation = new List<string>();

        public Builder(World world)
        {
            this.world = world;
        }

        public override bool SupportsPads => true;

        public override IReadOnlyList<object> PartMarkers(object source) =>
            !(source is FakeMarker) && world.PadsOf.TryGetValue(source, out var pads)
                ? pads.Select(p => (object)p.Value).ToArray()
                : Array.Empty<object>();

        public override string? PartPath(object holder, object part) =>
            world.PadsOf.TryGetValue(holder, out var pads)
                ? pads.Where(p => ReferenceEquals(p.Value, part)).Select(p => p.Key).FirstOrDefault()
                : null;

        public override double[] PlacedPadPosition(object crossing, object pad, Placement placement)
        {
            var index = world.PadsOf[crossing].FindIndex(p => ReferenceEquals(p.Value, pad));
            var first = world.FirstPad.TryGetValue(crossing, out var offset) ? offset : new double[3];
            var turned = Turn(placement.Rotation, new[] { first[0] + 4 * index, first[1], first[2] });
            return new[]
            {
                placement.Position[0] + turned[0],
                placement.Position[1] + turned[1],
                placement.Position[2] + turned[2],
            };
        }

        public override object BuildCrossing(
            TargetIdentity identity,
            object source,
            Placement placement,
            IReadOnlyList<string> ids,
            IReadOnlyList<TrackLocation> locations
        ) => Build(identity, source, placement, null, ids, locations);

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId) =>
            Build(identity, source, placement, markerId, null);

        public override object BuildPad(
            TargetIdentity identity,
            object source,
            Placement placement,
            string id,
            TrackLocation location
        ) => BuildStandalonePad(identity, source, placement, id, location);

        FakeMarker Pad(string path, string id, double[] position, TrackLocation? location = null)
        {
            var pad = new FakeMarker
            {
                Id = id,
                Segment = location?.Segment,
                End = location?.End,
                Distance = location?.Distance ?? 0,
                Position = new[] { position[0] - world.Pads.Origin, position[1], position[2] },
            };
            world.Pads.Objects[path] = new List<object> { pad };
            world.Pads.Made.Add(pad);
            world.Pads.Load(pad);
            world.Pads.Relative(pad);
            world.Pads.ClearGeometry(pad);
            return pad;
        }

        FakeMarker BuildStandalonePad(
            TargetIdentity identity,
            object source,
            Placement placement,
            string id,
            TrackLocation? location
        )
        {
            BuiltFrom.Add(source);
            if (world.Pads.Objects.TryGetValue(identity.Path, out var there) && there.Count != 0)
                throw new InvalidOperationException(ModObjects.Taken);
            var pad = Pad(identity.Path, id, placement.Position, location);
            StandaloneRegistrationsAtActivation.Add(pad.Id + "|" + world.Own(pad));
            return pad;
        }

        public override object Build(
            TargetIdentity identity,
            object source,
            Placement placement,
            string? markerId,
            IReadOnlyList<string>? partMarkerIds
        ) => Build(identity, source, placement, markerId, partMarkerIds, null);

        object Build(
            TargetIdentity identity,
            object source,
            Placement placement,
            string? markerId,
            IReadOnlyList<string>? partMarkerIds,
            IReadOnlyList<TrackLocation>? locations
        )
        {
            if (source is FakeMarker)
                return BuildStandalonePad(identity, source, placement, NotNull(markerId), null);
            BuiltFrom.Add(source);
            object from = source,
                made;
            if (source is FakeCrossingObject unprotected)
            {
                if (world.Unprotected.Objects.TryGetValue(identity.Path, out var held) && held.Count != 0)
                    throw new InvalidOperationException(ModObjects.Taken);
                made = new FakeCrossingObject
                {
                    Position = (double[])placement.Position.Clone(),
                    Rotation = (double[])placement.Rotation.Clone(),
                    Crossbucks = unprotected.Crossbucks.ToList(),
                };
                world.Unprotected.Objects[identity.Path] = new List<object> { made };
            }
            else
            {
                if (world.Crossings.Objects.TryGetValue(identity.Path, out var standing) && standing.Count != 0)
                    throw new InvalidOperationException(ModObjects.Taken);
                made = new FakeCrossing
                {
                    Position = (double[])placement.Position.Clone(),
                    Rotation = (double[])placement.Rotation.Clone(),
                };
                world.Crossings.Objects[identity.Path] = new List<object> { made };
                world.Crossings.Made.Add(made);
            }
            var pads = new List<KeyValuePair<string, FakeMarker>>();
            var sources = world.PadsOf[from];
            for (var i = 0; i < sources.Count; i++)
            {
                PartIds.Add(NotNull(partMarkerIds)[i]);
                var location = locations?[i];
                var pad = Pad(
                    identity.Path + "/" + sources[i].Key,
                    NotNull(partMarkerIds)[i],
                    PlacedPadPosition(from, sources[i].Value, placement),
                    location
                );
                if (location != null && world.Pads.OnTrack(pad))
                    world.Pads.Generate(pad);
                pads.Add(new KeyValuePair<string, FakeMarker>(sources[i].Key, pad));
            }
            world.PadsOf[made] = pads;
            return made;
        }

        public override void Remove(object modObject)
        {
            var pads =
                !(modObject is FakeMarker) && world.PadsOf.TryGetValue(modObject, out var held)
                    ? held.Select(p => p.Value).ToList()
                    : new List<FakeMarker>();
            if (modObject is FakeMarker pad)
                pads.Add(pad);
            foreach (var gone in pads)
            {
                world.Pads.SetActive(gone, false);
                foreach (var pair in world.Pads.Objects.Where(p => p.Value.Contains(gone)).ToArray())
                    world.Pads.Objects.Remove(pair.Key);
            }
            foreach (var pair in world.Crossings.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                world.Crossings.Objects.Remove(pair.Key);
            foreach (var pair in world.Unprotected.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                world.Unprotected.Objects.Remove(pair.Key);
        }
    }

    sealed class World
    {
        public readonly FakeCrossingWorld Crossings = new FakeCrossingWorld();
        public readonly FakePadWorld Pads = new FakePadWorld();
        public readonly FakeCrossing Source = new FakeCrossing { Position = new double[] { 4387, 12, 5379 } };
        public readonly Dictionary<object, List<KeyValuePair<string, FakeMarker>>> PadsOf =
            new Dictionary<object, List<KeyValuePair<string, FakeMarker>>>();
        public readonly Dictionary<object, double[]> FirstPad = new Dictionary<object, double[]>();
        public readonly CrossingObjects Unprotected;
        public readonly FakeCrossingObject Alarka = new FakeCrossingObject
        {
            Crossbucks = { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" },
        };
        public readonly FakeCrossingObject[] OldRiver = Enumerable
            .Range(0, 3)
            .Select(i => new FakeCrossingObject
            {
                Position = new double[] { 5350 + 700 * i, 10, 5747 },
                Crossbucks = { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" },
            })
            .ToArray();

        void Hold(string path, FakeCrossingObject crossing, string padId, double distance)
        {
            if (!Unprotected.Objects.TryGetValue(path, out var at))
                Unprotected.Objects[path] = at = new List<object>();
            at.Add(crossing);
            var pad = new FakeMarker
            {
                Id = padId,
                Segment = "Nnew",
                End = "a",
                Distance = distance,
            };
            if (!Pads.Objects.TryGetValue(path + "/Crossing Pad", out var pads))
                Pads.Objects[path + "/Crossing Pad"] = pads = new List<object>();
            pads.Add(pad);
            Pads.Load(pad);
            Pads.Relative(pad);
            Pads.Generated(pad);
            PadsOf[crossing] = new List<KeyValuePair<string, FakeMarker>>
            {
                new KeyValuePair<string, FakeMarker>("Crossing Pad", pad),
            };
        }

        public readonly Builder Builder;
        public readonly FakeTrackPoses Tracks = new FakeTrackPoses(TrackAt);
        public readonly PatchEngine Engine;
        public readonly SceneCapabilities Scene;
        public readonly FakeSpan[] NativeSpans;

        public World()
        {
            Pads.Segments["Sother"] = new List<double> { 400 };
            NativeSpans = new[]
            {
                Crossings.Span("T1E", "Sold", 308, 550),
                Crossings.Span("T1I", "Sold", 292, 308),
                Crossings.Span("T1W", "Sold", 292, 50),
                Crossings.Span("T2E", "Sother", 208, 390),
                Crossings.Span("T2I", "Sother", 192, 208),
                Crossings.Span("T2W", "Sother", 192, 10),
            };
            Source.Circuits.Add(new FakeCircuit { Spans = NativeSpans.Take(3).ToArray() });
            Source.Circuits.Add(new FakeCircuit { Spans = NativeSpans.Skip(3).ToArray() });
            Crossings.Objects[CrossingPath] = new List<object> { Source };
            var pads = new List<KeyValuePair<string, FakeMarker>>();
            for (var i = 0; i < PadNames.Length; i++)
            {
                var pad = new FakeMarker
                {
                    Id = "Mpad" + (i + 1),
                    Segment = "Sjdl",
                    End = "a",
                    Distance = 10 + i,
                };
                Pads.Objects[CrossingPath + "/" + PadNames[i]] = new List<object> { pad };
                Pads.Load(pad);
                Pads.Relative(pad);
                Pads.Generated(pad);
                pads.Add(new KeyValuePair<string, FakeMarker>(PadNames[i], pad));
            }
            PadsOf[Source] = pads;
            Unprotected = new CrossingObjects(this);
            Hold(AlarkaPath, Alarka, "Malk", 5);
            for (var i = 0; i < OldRiver.Length; i++)
                Hold(OldRiverPath, OldRiver[i], "Mold" + (i + 1), 20 + 10 * i);
            var scene = new SceneCapabilities(() => Crossings.MapIds)
            {
                ModObjectWorld = Builder = new Builder(this),
                Tracks = Tracks,
            };
            scene.Add(new CrossingObjectScene(Unprotected, Capability.Unchecked));
            scene.Add(new CrossingCoverageScene(Crossings, Capability.Unchecked));
            scene.Add(new CrossingPadScene(Pads, Capability.Unchecked));
            Scene = scene;
            Engine = new PatchEngine(scene);
        }

        public FakeCrossing? Copy(TargetIdentity made) =>
            Crossings.Objects.TryGetValue(made.Path, out var found) && found.Count == 1 ? (FakeCrossing)found[0] : null;

        public FakeMarker? Pad(string path) =>
            Pads.Objects.TryGetValue(path, out var found) && found.Count == 1 ? (FakeMarker)found[0] : null;

        public FakeMarker SourcePad(int i) => PadsOf[Source][i].Value;

        public FakeCrossingObject? Group(TargetIdentity made) =>
            Unprotected.Objects.TryGetValue(made.Path, out var found) && found.Count == 1
                ? (FakeCrossingObject)found[0]
                : null;

        public string Own(FakeMarker m)
        {
            var own = Pads.Registrations(m)
                .Where(r => r.HoldsMarker)
                .Select(r => r.Bucket + "|" + r.ObservedLocation.End + "|" + r.ObservedLocation.Distance)
                .ToArray();
            return own.Length == 0 ? "none" : String.Join(",", own);
        }

        public PatchEditingSession Session(out Store store, out NativeMapEditor editor, string mod = "author/pack")
        {
            store = new Store();
            editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, mod);
            editor.Session = session;
            return session;
        }

        public bool Triggers(FakeCrossing crossing, string segment, double distance) =>
            Crossings.Detects(crossing, segment, distance);
    }

    static TargetIdentity CrossingId(string path) =>
        new TargetIdentity(Scene, path, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure);

    static TargetIdentity PadId(string path) =>
        new TargetIdentity(Scene, path, PadComponent, CrossingPadScene.Structure);

    static JObject Item(PatchEditingSession session, TargetIdentity made) =>
        NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Properties()
            .Select(p => (JObject)p.Value)
            .Single(v => (string?)NotNull(v["target"])["path"] == made.Path);

    static string KeyOf(PatchEditingSession session, TargetIdentity made) =>
        NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Properties()
            .Single(p => (string?)NotNull(p.Value["target"])["path"] == made.Path)
            .Name;

    static SpanRange Range(string segment, double from, double to) =>
        new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to));

    static CircuitCoverage NewTrack(string segment) =>
        CircuitCoverage.Added(Range(segment, 308, 550), Range(segment, 292, 308), Range(segment, 292, 50));

    static Outcome Place(World world, PatchEditingSession session) =>
        session.PlaceModObject(CrossingId(CrossingPath), new Placement(AtNewSiding, Upright), null, null, Draws());

    internal static void Run()
    {
        InFixture(CrossingPath, FamilyId.CrossingController);
        foreach (var pad in PadNames)
            InFixture(CrossingPath + "/" + pad, FamilyId.CrossingPad);
        ADuplicatedCrossingStartsWithItsOwnEmptyDetection();
        DetectionOfTheDuplicateTriggersOnlyTheDuplicate();
        EachModFeatureHasItsOwnDetectionOfTheDuplicate();
        EditsOfTheDuplicatePreviewAsTheyApply();
        AnEditOfTheOriginalLeavesTheDuplicate();
        EachPadOfTheDuplicateBindsOnPlace();
        EachPadOfTheDuplicateTakesAGeneratedIdWithTheSpPrefix();
        ACrossingModObjectNeedsAMarkerIdForEachPad();
        ACrossingModObjectKeepsItsPlace();
        ASinglePadBindsOnPlace();
        APadIsOnTheTrackOfEachModFeature();
        foreach (var modObject in new[] { false, true })
            ACrossingHasPadsOfItsOwnForEachModFeature(modObject);
        TheChosenVersionOfACrossingBindsItsPads();
        APadOfAnInstanceOnATrackThatAnotherPadTakesIsDisabled();
        APadGoesWithItsOwnCrossingWhereSeveralShareAPath();
        ACombinationDecidesForACrossingAndItsPads();
        ACrossingCopyBindsEachPadOnPlace();
        PlaceRefusesWhenAPadHasNoTrack();
        ACrossingCopyStandsToTheClickedTrackAsItsSourceToItsOwn();
        APadOnATrackThatAnotherPadTakesIsDisabledInThePlacementStep();
        APlacementWhosePadCannotBeDisabledLeavesNothingBehind();
        ACrossingWithoutSignalsIsDuplicatedAsOneGroup();
        CrossingsAtOnePathAreToldApartByPadMarkerId();
        TheSuppliedDefinitionOfACopiedCrossingMatchesItsCopy();
        ACopyHoldsAGameStateIdOfItsOwn();
        ACopiedPadIsKeptUpWithItsTrack();
        ACrossingCopyKeepsItsPlaceWithoutItsTrack();
        ACopyWithOnlyPadsKeepsItsPlaceWithoutItsTrack();
        Console.WriteLine("PASS: mod object crossings");
    }

    static void ADuplicatedCrossingStartsWithItsOwnEmptyDetection()
    {
        var world = new World();
        var session = world.Session(out _, out var editor);
        var placed = Place(world, session);
        Assert(placed.Applied, "The crossing is duplicated: " + placed.Error);
        var copy = world.Copy(NotNull(placed.Target));
        Assert(
            copy != null
                && !ReferenceEquals(copy, world.Source)
                && NotNull(placed.Target).Structure == CrossingCoverageScene.Structure
                && ModObjects.IsRootPath(NotNull(placed.Target).Path),
            "Duplicate is own crossing"
        );
        Assert(
            NotNull(copy).Position.SequenceEqual(AtNewSiding)
                && NotNull(copy).Circuits.Count == 0
                && session.Coverage(NotNull(placed.Target)).Circuits.Count == 0,
            "Copy stands at placement with empty detection"
        );
        Assert(
            world.Source.Circuits.Count == 2
                && world.Source.Circuits.SelectMany(c => c.Spans).SequenceEqual(world.NativeSpans)
                && world.NativeSpans.All(s => world.Crossings.Registered(s))
                && world.Crossings.Graph.Count == 6,
            "Original keeps circuits and spans"
        );
        Assert(
            world.Triggers(world.Source, "Sold", 300)
                && !world.Triggers(NotNull(copy), "Sold", 300)
                && !world.Triggers(NotNull(copy), "Sother", 200),
            "Original track triggers original alone"
        );
        Assert(
            NotNull(copy).Circuits.Count == 0
                && CircuitSpanProblems.NoDetectionProblem().Kind == InspectionProblemKind.CrossingDetection
                && world.Source.Circuits.Count != 0,
            "Duplicate has no circuits for the detection problem; original keeps its circuits"
        );
        var item = Item(session, NotNull(placed.Target));
        Assert(
            (string?)NotNull(item["source"])["path"] == CrossingPath
                && item["placement"] != null
                && item["relationships"] == null,
            "Patch holds source and placement without detection"
        );
        editor.Undo();
        Assert(
            world.Copy(NotNull(placed.Target)) == null
                && PadNames.All(n => world.Pad(NotNull(placed.Target).Path + "/" + n) == null)
                && world.Source.Circuits.Count == 2,
            "Undo removes duplicate and pads"
        );
        editor.Redo();
        var removed = session.Remove(NotNull(placed.Target), null);
        Assert(
            removed.Applied && world.Copy(NotNull(placed.Target)) == null && world.Triggers(world.Source, "Sold", 300),
            "Remove takes duplicate and leaves original"
        );
    }

    static void DetectionOfTheDuplicateTriggersOnlyTheDuplicate()
    {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = Place(world, session);
        Assert(
            session.AddDetection(NotNull(placed.Target), "siding", NewTrack("Snew")).Applied,
            "Detection added to duplicate"
        );
        var copy = world.Copy(NotNull(placed.Target));
        Assert(
            world.Triggers(NotNull(copy), "Snew", 300)
                && !world.Triggers(world.Source, "Snew", 300)
                && world.Triggers(world.Source, "Sold", 300)
                && !world.Triggers(NotNull(copy), "Sold", 300),
            "Each crossing answers only its own detection"
        );
        Assert(NotNull(copy).Circuits.Count == 1, "With detection duplicate has a circuit");
        var original = session.Coverage(CrossingId(CrossingPath));
        Assert(
            original.Circuits.Count == 2
                && original.Circuits.All(c => c.Value.Kind == CircuitKind.Native)
                && world.Source.Circuits.SelectMany(c => c.Spans).SequenceEqual(world.NativeSpans),
            "Original keeps its circuits"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World();
        var result = next.Engine.Apply(NotNull(store.Patch), "author/pack");
        var loaded = next.Copy(NotNull(placed.Target));
        Assert(
            result.Error == null && result.Outcomes.Values.All(o => o.Applied) && loaded != null,
            "Fresh load builds duplicate"
        );
        Assert(
            next.Triggers(NotNull(loaded), "Snew", 300)
                && !next.Triggers(next.Source, "Snew", 300)
                && next.Triggers(next.Source, "Sold", 300)
                && !next.Triggers(NotNull(loaded), "Sold", 300),
            "Reload isolates detections"
        );
        var deleted = session.DeleteDetection(NotNull(placed.Target), "siding");
        Assert(
            deleted.Applied
                && world.Copy(NotNull(placed.Target)) == copy
                && NotNull(copy).Circuits.Count == 0
                && world.Crossings.Graph.Count == 6,
            "Deleting detection leaves copy without spans"
        );
    }

    static void EachModFeatureHasItsOwnDetectionOfTheDuplicate()
    {
        ModFeature yard = new ModFeature("yard"),
            depot = new ModFeature("depot");
        var world = new World();
        var session = world.Session(out _, out _);
        var target = NotNull(Place(world, session).Target);
        var signals = new[] { session.AddModFeature(target, yard), session.AddModFeature(target, depot) };
        Assert(signals.All(added => added.Applied), "The duplicate goes with two mod features");
        var id = session.NewDetectionId() ?? "";
        Assert(session.AddDetection(target, id, NewTrack("Snew")).Applied, "Detection for the depot");
        Assert(world.Triggers(NotNull(world.Copy(target)), "Snew", 300), "It detects for the depot");
        var chosen = session.ChooseModFeatures(target, new[] { yard });
        Assert(
            chosen.Applied && !world.Triggers(NotNull(world.Copy(target)), "Snew", 300),
            "It doesn't for the yard: " + chosen.Error
        );
        Assert(
            session.AddDetection(target, id, NewTrack("Snew")).Applied
                && !session.AddDetection(CrossingId(CrossingPath), id, NewTrack("Snew")).Applied,
            "Variants of one crossing can have the same addition ID, and another crossing can't"
        );
        foreach (var on in new[] { yard, depot, new ModFeature("mine") })
        {
            var next = new World();
            var played = RuntimeRuns.InPlay(next.Engine, session.ScenePatchFileText, on);
            Assert(played.Outcomes.Values.All(outcome => outcome.Applied), "What applies is applied");
            Assert(
                on.Setting == "mine"
                    ? next.Copy(target) == null
                    : next.Triggers(NotNull(next.Copy(target)), "Snew", 300),
                "In play the crossing stands and detects with " + on.Setting
            );
        }
    }

    static void EditsOfTheDuplicatePreviewAsTheyApply()
    {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        Assert(placed.Applied, "Crossing duplicated: " + placed.Error);
        var copy = world.Copy(NotNull(placed.Target));
        var addition = session.PreviewAddition(NotNull(placed.Target), "siding", NewTrack("Snew"));
        Assert(
            addition.Error == null
                && NotNull(copy).Circuits.Count == 0
                && addition.Ranges?.Count == 3
                && addition.Ranges.All(r => r.From.Segment == "Snew"),
            "Adding detection previews routes without applying"
        );
        Assert(session.AddDetection(NotNull(placed.Target), "siding", NewTrack("Snew")).Applied, "Detection added");
        var changed = session.PreviewAddition(
            NotNull(placed.Target),
            "siding",
            CircuitCoverage.Added(Range("Snew", 310, 560), Range("Snew", 290, 310), Range("Snew", 290, 40))
        );
        Assert(
            changed.Error == null
                && world.Triggers(NotNull(copy), "Snew", 300)
                && !world.Triggers(NotNull(copy), "Snew", 555)
                && changed.Ranges?.Count == 3
                && changed.Ranges[0].To.Distance == 560,
            "Edited detection previews changed routes without applying"
        );
        var coverage = session.PreviewCoverage(NotNull(placed.Target), "T1I", CircuitCoverage.Detached);
        Assert(
            coverage.Error == null || coverage.Error != ModObjects.TargetShape,
            "A coverage edit of the duplicate previews without a target-shape refusal"
        );
    }

    static void AnEditOfTheOriginalLeavesTheDuplicate()
    {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        Assert(
            session.AddDetection(NotNull(placed.Target), "siding", NewTrack("Snew")).Applied,
            "Detection added to duplicate"
        );
        var copy = world.Copy(NotNull(placed.Target));
        var moved = session.Cover(
            CrossingId(CrossingPath),
            "T1I",
            CircuitCoverage.Tracks(Range("Sspur", 308, 550), Range("Sspur", 292, 308), Range("Sspur", 292, 50))
        );
        Assert(
            moved.Applied
                && world.Triggers(world.Source, "Sspur", 300)
                && !world.Triggers(world.Source, "Sold", 300)
                && !world.Triggers(NotNull(copy), "Sspur", 300)
                && world.Triggers(NotNull(copy), "Snew", 300)
                && NotNull(copy).Circuits.Count == 1,
            "Covering original leaves duplicate detection"
        );
        Assert(
            session.Cover(CrossingId(CrossingPath), "T2I", CircuitCoverage.Detached).Applied
                && world.Triggers(NotNull(copy), "Snew", 300)
                && !world.Triggers(world.Source, "Sother", 200),
            "Detaching original circuit leaves duplicate"
        );
    }

    static void EachPadOfTheDuplicateTakesAGeneratedIdWithTheSpPrefix()
    {
        foreach (var seed in new[] { 1, 2, 3, 17, 404 })
        {
            var world = new World();
            var session = world.Session(out _, out _);
            var placed = session.PlaceModObject(
                CrossingId(CrossingPath),
                new Placement(AtNewSiding, Upright),
                null,
                null,
                new Random(seed).Next
            );
            var ids = placed.Applied
                ? (Item(session, NotNull(placed.Target))[ModObjects.PartMarkerIdsMember] as JArray)
                    ?.Select(t => (string?)t)
                    .ToArray()
                : null;
            Assert(
                ids != null
                    && ids.Length == PadNames.Length
                    && ids.Distinct().Count() == ids.Length
                    && ids.All(id => System.Text.RegularExpressions.Regex.IsMatch(NotNull(id), "^SP_M[a-z0-9]{6}$")),
                "Pads of the copy with seed "
                    + seed
                    + " take SP_ and a base-game style code: "
                    + (ids == null ? placed.Error : String.Join(", ", ids))
            );
        }
    }

    static void EachPadOfTheDuplicateBindsOnPlace()
    {
        var world = new World();
        var session = world.Session(out var store, out var history);
        var placed = Place(world, session);
        Assert(placed.Applied, "Place copies crossing onto three tracks: " + placed.Error);
        var ids = (Item(session, NotNull(placed.Target))[ModObjects.PartMarkerIdsMember] as JArray)
            ?.Select(t => (string?)t)
            .ToArray();
        Assert(
            ids != null
                && ids.SequenceEqual(new[] { Draw(0), Draw(1), Draw(2) })
                && world.Builder.PartIds.SequenceEqual(ids),
            "Generated marker ID per pad saved"
        );
        var segments = new[] { "S9sc", "Nnew", "Sother" };
        void CheckCopy(World target, bool rebound = false)
        {
            for (var i = 0; i < PadNames.Length; i++)
            {
                var pad = target.Pad(NotNull(placed.Target).Path + "/" + PadNames[i]);
                var distance = rebound && i == 0 ? 25 : 20 * (i + 1);
                Assert(
                    pad?.Id == NotNull(ids)[i]
                        && target.Own(NotNull(pad)) == segments[i] + "|a|" + distance
                        && target.Pads.Geometry(NotNull(pad)).Source?.Segment == segments[i],
                    PadNames[i] + " binds and generates on destination track"
                );
                var source = target.SourcePad(i);
                Assert(
                    source.Id == "Mpad" + (i + 1) && target.Own(source) == "Sjdl|a|" + (10 + i),
                    PadNames[i] + " of original keeps ID and registration"
                );
            }
        }
        CheckCopy(world);
        history.Undo();
        Assert(
            world.Copy(NotNull(placed.Target)) == null
                && PadNames.All(name => world.Pad(NotNull(placed.Target).Path + "/" + name) == null),
            "Undo removes crossing and pads"
        );
        history.Redo();
        CheckCopy(world);
        var padId = PadId(NotNull(placed.Target).Path + "/" + PadNames[0]);
        Assert(
            session.Bind(padId, MarkerBinding.At(new TrackLocation("S9sc", "a", 25))).Applied,
            "Rebind changes copied pad destination"
        );
        CheckCopy(world, rebound: true);
        var dependsOn = (Item(session, padId)["dependsOn"] as JArray)?.Select(t => (string?)t).ToArray();
        Assert(
            dependsOn != null && dependsOn.SequenceEqual(new[] { KeyOf(session, NotNull(placed.Target)) }),
            "Pad modification depends on duplicate"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        Assert(
            store.Info.Contains(LoadedMod.PatcherId + " >=0.5.0"),
            "Save raises patcher dependency to mod object version"
        );
        var next = new World();
        var result = next.Engine.Apply(NotNull(store.Patch), "author/pack");
        Assert(
            result.Outcomes.Count == 2 && result.Outcomes.Values.All(o => o.Applied),
            "Reload applies duplicate and pad rebind"
        );
        CheckCopy(next, rebound: true);
    }

    static void ACrossingModObjectNeedsAMarkerIdForEachPad()
    {
        var made = ModObjects.Path(CrossingPath, "author/pack", "mod-object-crossing");
        string Target(string path) =>
            "{\"scene\":\""
            + Scene
            + "\",\"path\":\""
            + path
            + "\",\"component\":\""
            + CrossingCoverageScene.ComponentType
            + "\",\"structure\":\""
            + CrossingCoverageScene.Structure
            + "\"}";
        string ModDoc(string? ids, bool modObject = true) =>
            Doc(
                "\""
                    + "mod-object-crossing\":{\"target\":"
                    + Target(modObject ? made : CrossingPath)
                    + (modObject ? ",\"source\":" + Target(CrossingPath) : "")
                    + (ids == null ? "" : ",\"partMarkerIds\":" + ids)
                    + (
                        modObject
                            ? ",\"placement\":" + FixedPlacement(new[] { 5200.0, 14, 5900 }, "[0,0,0,1]")
                            : ",\"relationships\":{\"crossingCoverage\":{\"circuits\":{\"T2I\":{\"detach\":true}}}}"
                    )
                    + ",\"dependsOn\":[]}"
            );
        foreach (
            var (ids, reason) in new[]
            {
                ((string?)null, ModObjects.PartMarkerIdCount(3, 0)),
                ("[\"Mnew1\",\"Mnew2\"]", ModObjects.PartMarkerIdCount(3, 2)),
                ("[\"Mnew1\",\"Mnew1\",\"Mnew3\"]", ModObjects.PartMarkerIdsShape),
                ("\"Mnew1\"", ModObjects.PartMarkerIdsShape),
                ("[\"Mnew1\",7,\"Mnew3\"]", ModObjects.PartMarkerIdsShape),
                (
                    "[\"Mnew1\",\"Mpad2\",\"Mnew3\"]",
                    ReplacementMarkerIds.UsedBy("Mpad2", new MarkerIdUser(CrossingPath + "/Crossing Pad 2")).Text
                ),
            }
        )
        {
            var world = new World();
            var outcome = world.Engine.Apply(ModDoc(ids), "author/pack").Outcomes["mod-object-crossing"];
            Assert(
                !outcome.Applied
                    && outcome.Error == reason
                    && outcome.Failure == FailureKind.Refused
                    && world.Builder.BuiltFrom.Count == 0,
                "Part marker IDs " + (ids ?? "none") + " fail before build"
            );
            Assert(
                Enumerable.Range(0, 3).All(i => world.Own(world.SourcePad(i)) == "Sjdl|a|" + (10 + i)),
                "The original's pads keep their registrations"
            );
        }
        var free = new World();
        var applied = free.Engine.Apply(ModDoc("[\"Mnew1\",\"Mnew2\",\"Mnew3\"]"), "author/pack").Outcomes[
            "mod-object-crossing"
        ];
        Assert(applied.Applied && free.Builder.PartIds.SequenceEqual(FreePartIds), "Free IDs build it");
        Assert(
            PadNames.All(name => free.Pad(made + "/" + name) is FakeMarker pad && free.Own(pad) == "none"),
            "An older scene patch without initial bindings still loads its pads under their saved IDs"
        );
        var plain = new World();
        var refused = plain.Engine.Apply(ModDoc("[\"Mnew1\"]", false), "author/pack").Outcomes["mod-object-crossing"];
        Assert(
            !refused.Applied
                && refused.Error == ModObjects.PartMarkerIdsOnlyModObject
                && refused.Failure == FailureKind.Refused
                && plain.Source.Circuits.Count == 2,
            "A modification of a map object holds no part marker IDs"
        );
    }

    static void ACrossingModObjectKeepsItsPlace()
    {
        var world = new World();
        var session = world.Session(out _, out _);
        var placed = Place(world, session);
        var moved = session.Edit(
            NotNull(placed.Target),
            new Placement(new double[] { 6000, 14, 6000 }, Upright),
            null,
            null,
            null
        );
        Assert(
            !moved.Applied && NotNull(world.Copy(NotNull(placed.Target))).Position.SequenceEqual(AtNewSiding),
            "A move of the duplicate's controller is refused: " + moved.Error
        );
        var original = session.Edit(
            CrossingId(CrossingPath),
            new Placement(new double[] { 6000, 14, 6000 }, Upright),
            null,
            null,
            null
        );
        Assert(
            !original.Applied && world.Source.Position[0] == 4387,
            "A move of the original's controller is refused as before: " + original.Error
        );
    }

    static void APadIsOnTheTrackOfEachModFeature()
    {
        static string Variant(string key, string features, string segment) =>
            "\""
            + key
            + "\":{\"target\":"
            + LayeredMap.TargetJson(PadId(CrossingPath + "/" + PadNames[0]))
            + ",\"modFeatures\":["
            + features
            + "],\"relationships\":{\"trackMarker\":{\"segment\":\""
            + segment
            + "\",\"end\":\"a\",\"distance\":20}},\"dependsOn\":[]}";
        var world = new World();
        world.Tracks.DefaultPose = new TrackPose(AtNewSiding, Upright);
        var result = RuntimeRuns.InPlay(
            world.Engine,
            Doc(
                Variant("pad", FeatureInstanceTests.YardItem, "S9sc"),
                Variant("pad-2", FeatureInstanceTests.DepotItem, "Nnew")
            ),
            FeatureInstanceTests.Yard,
            FeatureInstanceTests.Depot
        );
        var copy = world.Pads.Made.Cast<FakeMarker>().Single();
        Assert(
            result.Outcomes.Count == 2
                && result.Outcomes.Values.All(outcome => outcome.Applied)
                && world.Own(world.SourcePad(0)) == "Nnew|a|20"
                && world.SourcePad(0).Id == "Mpad1"
                && world.Own(copy) == "S9sc|a|20"
                && copy.Id != "Mpad1",
            "A crossing pad is on the track of each mod feature, with an ID of its own: "
                + String.Join(" ", result.Outcomes.Values.Select(outcome => outcome.Error))
        );
    }

    static JObject CrossingVariant(
        TargetIdentity target,
        string features,
        double[]? position,
        string? coverage = null,
        bool? active = null
    )
    {
        var item = new JObject { ["target"] = JToken.Parse(LayeredMap.TargetJson(target)) };
        item["modFeatures"] = JToken.Parse("[" + features + "]");
        if (position != null)
            item["placement"] = new JObject
            {
                ["mode"] = "fixed",
                ["position"] = new JArray(position.Cast<object>().ToArray()),
                ["rotation"] = new JArray(Upright.Cast<object>().ToArray()),
            };
        if (coverage != null)
            item["relationships"] = new JObject { ["crossingCoverage"] = JToken.Parse("{" + coverage + "}") };
        if (active is { } state)
            item["active"] = state;
        item["dependsOn"] = new JArray();
        return item;
    }

    static string Items(params (string Key, JObject Item)[] items) =>
        Doc(items.Select(item => "\"" + item.Key + "\":" + item.Item).ToArray());

    static void ACrossingHasPadsOfItsOwnForEachModFeature(bool modObject)
    {
        const string Key = "mod-object-crossing";
        var made = CrossingId(CrossingPath + " [mod object author:pack " + Key + "]");
        var atYard = new double[] { 5000, 14, 5900 };
        JObject Variant(string features, double[] position, bool? active = null)
        {
            if (!modObject)
                return CrossingVariant(
                    CrossingId(CrossingPath),
                    features,
                    ReferenceEquals(position, atYard) ? null : position,
                    active: active
                );
            var item = CrossingVariant(made, features, position, active: active);
            item["source"] = JToken.Parse(LayeredMap.TargetJson(CrossingId(CrossingPath)));
            item[ModObjects.PartMarkerIdsMember] = new JArray(FreePartIds.Cast<object>().ToArray());
            return item;
        }
        string File(bool disabled) =>
            Items(
                (Key, Variant(FeatureInstanceTests.YardItem, atYard)),
                (Key + "-2", Variant(FeatureInstanceTests.DepotItem, AtNewSiding, disabled ? false : null))
            );
        var (yard, depot) = (FeatureInstanceTests.Yard, FeatureInstanceTests.Depot);
        string[] MarkerIds(ModFeature[] on, int places, bool disabled = false)
        {
            var world = new World();
            var played = RuntimeRuns.InPlay(world.Engine, File(disabled), on);
            var name = (modObject ? "Mod object, " : "Existing target, ") + String.Join("+", on.Select(f => f.Setting));
            Assert(
                played.Outcomes.Values.All(outcome => outcome.Applied),
                name + ": " + String.Join(" ", played.Outcomes.Values.Select(outcome => outcome.Error))
            );
            var crossings = world.Crossings.Objects.Values.Select(found => (FakeCrossing)found.Single()).ToArray();
            var standing = crossings.Where(crossing => !modObject || crossing != world.Source).ToArray();
            Assert(standing.Length == places, name + ": one crossing for each place: " + standing.Length);
            var pads = crossings.SelectMany(crossing => world.PadsOf[crossing]).Select(pad => pad.Value).ToArray();
            var all = world.Pads.Objects.Values.SelectMany(found => found).Cast<FakeMarker>().ToArray();
            Assert(
                pads.Length == 3 * crossings.Length
                    && pads.All(all.Contains)
                    && all.Select(pad => pad.Id).Distinct().Count() == all.Length,
                name + ": each crossing has its pads, with marker IDs that no other marker has"
            );
            if (!modObject && places == 2)
                Assert(
                    world
                        .PadsOf[standing.Single(crossing => crossing != world.Source)]
                        .Select(pad => world.Own(pad.Value))
                        .SequenceEqual(SidingPads)
                        && world.Own(world.SourcePad(0)) == "Sjdl|a|10",
                    "The pads are on the track at their own place"
                );
            return all.Select(pad => pad.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }
        MarkerIds(Array.Empty<ModFeature>(), modObject ? 0 : 1);
        MarkerIds(new[] { yard }, 1);
        var ids = MarkerIds(new[] { yard, depot }, 2);
        Assert(ids.SequenceEqual(MarkerIds(new[] { yard, depot }, 2)), "The next load gives the pads the same IDs");
        MarkerIds(new[] { yard, depot }, 1, disabled: true);
    }

    static void TheChosenVersionOfACrossingBindsItsPads()
    {
        const string Key = "mod-object-crossing";
        var made = CrossingId(CrossingPath + " [mod object author:pack " + Key + "]");
        var ownPad = PadId(made.Path + "/" + PadNames[2]);
        static JObject Track(string segment, double distance) =>
            new()
            {
                ["segment"] = segment,
                ["end"] = "a",
                ["distance"] = distance,
            };
        JObject Version(string features, string first)
        {
            var item = CrossingVariant(made, features, AtNewSiding);
            item["source"] = JToken.Parse(LayeredMap.TargetJson(CrossingId(CrossingPath)));
            item[ModObjects.PartMarkerIdsMember] = new JArray(FreePartIds.Cast<object>().ToArray());
            item[ModObjects.PartTrackLocationsMember] = new JArray(
                new[] { first, "Nnew", "Sother" }.Select(segment => (object)Track(segment, 30)).ToArray()
            );
            return item;
        }
        var bound = new JObject
        {
            ["target"] = JToken.Parse(LayeredMap.TargetJson(ownPad)),
            ["relationships"] = new JObject { ["trackMarker"] = Track("Sjdl", 50) },
            ["dependsOn"] = new JArray(Key),
        };
        foreach (var (depotTrack, atDepot) in new[] { ("Nnew", "Nnew|a|30"), ("Sgone", "none") })
        {
            var file = Items(
                (Key, Version(FeatureInstanceTests.YardItem, "S9sc")),
                (Key + "-2", Version(FeatureInstanceTests.DepotItem, depotTrack)),
                ("pad", bound)
            );
            var world = new World();
            var applied = world.Engine.Apply(file, "author/pack");
            Assert(applied.Outcomes.Values.All(outcome => outcome.Applied), "The crossing stands");
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(
                world.Engine,
                history,
                new Store { Patch = file },
                LoadedMod.PatcherId,
                "author/pack"
            );
            history.Session = session;
            void Choose(ModFeature feature)
            {
                var chosen = session.ChooseModFeatures(made, new[] { feature });
                Assert(chosen.Applied, "Choose " + feature.Setting + ": " + chosen.Error);
            }
            void OnTrack(string first, string when)
            {
                var pad = NotNull(world.Pad(made.Path + "/" + PadNames[0]));
                Assert(
                    world.Own(pad) == first
                        && world.Pads.Geometry(pad).Generated == (first != "none")
                        && world.Own(NotNull(world.Pad(ownPad.Path))) == "Sjdl|a|50",
                    when + ": the pad is on the track of the version, and a pad with its own track keeps it"
                );
            }
            Choose(FeatureInstanceTests.Yard);
            OnTrack("S9sc|a|30", "Yard");
            if (atDepot != "none")
            {
                world.Pads.FailGenerate = true;
                Assert(
                    !session.ChooseModFeatures(made, new[] { FeatureInstanceTests.Depot }).Applied,
                    "A version whose planks can't be built isn't chosen"
                );
                OnTrack("S9sc|a|30", "After the failure");
            }
            Choose(FeatureInstanceTests.Depot);
            OnTrack(atDepot, "Depot");
            var removed = session.RemoveModFeatures(made, new[] { FeatureInstanceTests.Depot });
            Assert(removed.Applied, "Remove the depot: " + removed.Error);
            OnTrack("S9sc|a|30", "The version that is left");
            history.Undo();
            OnTrack(atDepot, "Undo");
        }
    }

    static void APadOfAnInstanceOnATrackThatAnotherPadTakesIsDisabled()
    {
        var crossing = CrossingId(CrossingPath);
        JObject Pad(string name, string more)
        {
            var item = JObject.Parse("{" + more + "}");
            item["target"] = JToken.Parse(LayeredMap.TargetJson(PadId(CrossingPath + "/" + name)));
            item["modFeatures"] = JToken.Parse("[" + FeatureInstanceTests.DepotItem + "]");
            item["dependsOn"] = new JArray();
            return item;
        }
        var world = new World();
        world.Tracks.Lookup = at => at[0] == AtNewSiding[0] + 4 ? null : new TrackLocation("Snew", "a", 20);
        var played = RuntimeRuns.InPlay(
            world.Engine,
            Items(
                ("crossing", CrossingVariant(crossing, FeatureInstanceTests.YardItem, null)),
                ("crossing-2", CrossingVariant(crossing, FeatureInstanceTests.DepotItem, AtNewSiding)),
                (
                    "pad",
                    Pad(
                        PadNames[1],
                        "\"markerId\":\"Mrepaired\",\"relationships\":{\"trackMarker\":"
                            + CoverageKit.Loc("Nnew", 30)
                            + "}"
                    )
                )
            ),
            FeatureInstanceTests.Yard,
            FeatureInstanceTests.Depot
        );
        var pads = world.PadsOf[world.Crossings.Made.Single()].Select(pad => pad.Value).ToArray();
        Assert(
            played.Outcomes.Values.All(outcome => outcome.Applied)
                && pads.Select(pad => pad.Active).SequenceEqual(ThirdPadDisabled)
                && world.Own(pads[1]) == "Nnew|a|30"
                && pads.All(pad => pad.Id != "Mrepaired")
                && world.PadsOf[world.Source].All(pad => pad.Value.Active),
            "A pad uses the track that its mod feature sets, and one on a taken track is disabled: "
                + String.Join(" ", played.Outcomes.Values.Select(outcome => outcome.Error))
        );
    }

    static void APadGoesWithItsOwnCrossingWhereSeveralShareAPath()
    {
        var crossing = CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold1");
        JObject Pad(string id, double distance)
        {
            var target = PadId(OldRiverPath + "/Crossing Pad");
            target.MarkerId = id;
            return JObject.Parse(
                "{\"target\":"
                    + LayeredMap.TargetJson(target)
                    + ",\"modFeatures\":["
                    + FeatureInstanceTests.DepotItem
                    + "],\"relationships\":{\"trackMarker\":"
                    + CoverageKit.Loc("S9sc", distance)
                    + "},\"dependsOn\":[]}"
            );
        }
        var world = new World();
        world.Scene.Keys = handle => handle is FakeMarker pad ? new TargetKey(pad.Id, null) : null;
        var played = RuntimeRuns.InPlay(
            world.Engine,
            Items(
                ("crossing", CrossingVariant(crossing, FeatureInstanceTests.YardItem, null)),
                ("crossing-2", CrossingVariant(crossing, FeatureInstanceTests.DepotItem, AtNewSiding)),
                ("first", Pad("Mold1", 31)),
                ("second", Pad("Mold2", 32))
            ),
            FeatureInstanceTests.Yard,
            FeatureInstanceTests.Depot
        );
        var made = world
            .PadsOf.Keys.OfType<FakeCrossingObject>()
            .Single(c => c != world.Alarka && !world.OldRiver.Contains(c));
        string Track(object holder) => world.Own(world.PadsOf[holder].Single().Value);
        Assert(
            played.Outcomes.Values.All(outcome => outcome.Applied)
                && Track(made) == "S9sc|a|31"
                && Track(world.OldRiver[0]) == "Nnew|a|20"
                && Track(world.OldRiver[1]) == "S9sc|a|32",
            "Each pad follows its mod feature at its own crossing: "
                + String.Join(" ", played.Outcomes.Values.Select(outcome => outcome.Error))
        );
    }

    static void ACombinationDecidesForACrossingAndItsPads()
    {
        const string key = "mod-object-crossing",
            both = "{\"all\":[" + FeatureInstanceTests.YardItem + "," + FeatureInstanceTests.DepotItem + "]}";
        var made = CrossingId(CrossingPath + " [mod object author:pack " + key + "]");
        JObject Variant(string features, double x, string segment)
        {
            var item = CrossingVariant(
                made,
                features,
                new[] { x, 14, 5900 },
                "\"additions\":{" + CoverageKit.Tracks("siding", segment) + "}"
            );
            item["source"] = JToken.Parse(LayeredMap.TargetJson(CrossingId(CrossingPath)));
            item[ModObjects.PartMarkerIdsMember] = new JArray(FreePartIds.Cast<object>().ToArray());
            return item;
        }
        var pad = new JObject
        {
            ["target"] = JToken.Parse(LayeredMap.TargetJson(PadId(made.Path + "/" + PadNames[1]))),
            ["modFeatures"] = JToken.Parse("[" + both + "]"),
            ["relationships"] = new JObject { ["trackMarker"] = JToken.Parse(CoverageKit.Loc("Nnew", 30)) },
            ["dependsOn"] = new JArray(key),
        };
        var file = Items(
            (key, Variant(FeatureInstanceTests.YardItem, 5000, "Sold")),
            (key + "-2", Variant(FeatureInstanceTests.DepotItem, 5100, "Snew")),
            (key + "-3", Variant(both, 5200, "Sspur")),
            ("pad", pad)
        );
        foreach (
            var (on, track, padMoves) in new[]
            {
                (new[] { FeatureInstanceTests.Yard }, "Sold", false),
                (new[] { FeatureInstanceTests.Depot }, "Snew", false),
                (new[] { FeatureInstanceTests.Yard, FeatureInstanceTests.Depot }, "Sspur", true),
            }
        )
        {
            var world = new World();
            var played = RuntimeRuns.InPlay(world.Engine, file, on);
            var name = String.Join("+", on.Select(feature => feature.ToString()));
            Assert(
                played.Outcomes.Values.All(outcome => outcome.Applied) && world.Crossings.Made.Count == 1,
                name + ": one crossing: " + String.Join(" ", played.Outcomes.Values.Select(outcome => outcome.Error))
            );
            var crossing = world.Crossings.Made.Cast<FakeCrossing>().Single();
            Assert(
                CrossingTracks.Where(segment => world.Triggers(crossing, segment, 300)).Single() == track,
                name + ": it answers only the track of the variant that applies"
            );
            Assert(
                world.Own(world.PadsOf[crossing][1].Value) == "Nnew|a|30" == padMoves,
                name + ": a pad follows the combination"
            );
        }
    }

    static void ASinglePadBindsOnPlace()
    {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            PadId(CrossingPath + "/" + PadNames[0]),
            new Placement(AtNewSiding, Upright),
            null,
            null,
            Draws()
        );
        Assert(
            placed.Applied
                && NotNull(placed.Target).Structure == CrossingPadScene.Structure
                && ModObjects.ParentOf(NotNull(placed.Target).Path) == ModObjects.ParentOf(CrossingPath)
                && ModObjects
                    .NameOf(NotNull(placed.Target).Path)
                    .StartsWith("Crossing Pad [mod object ", StringComparison.Ordinal),
            "Pad copy stands beside crossing"
        );
        var item = Item(session, NotNull(placed.Target));
        var copy = world.Pad(NotNull(placed.Target).Path);
        Assert(
            copy != null
                && copy.Id == Draw(0)
                && (string?)item[ReplacementMarkerIds.Member] == Draw(0)
                && (string?)item["relationships"]?["trackMarker"]?["segment"] == "S9sc",
            "Place writes ID and destination binding"
        );
        Assert(
            world.Builder.StandaloneRegistrationsAtActivation.SequenceEqual(new[] { Draw(0) + "|S9sc|a|20" })
                && world.Own(NotNull(copy)) == "S9sc|a|20"
                && world.Pads.Geometry(NotNull(copy)).Source?.Segment == "S9sc"
                && world.Own(world.SourcePad(0)) == "Sjdl|a|10"
                && world.SourcePad(0).Id == "Mpad1",
            "Copy activates on destination track while source keeps registration"
        );
        Assert(
            session.SetMarkerId(NotNull(placed.Target), "Mnew1", null).Applied
                && NotNull(copy).Id == "Mnew1"
                && world.Own(NotNull(copy)) == "S9sc|a|20",
            "SetMarkerId updates ID"
        );
        Assert(
            !session.SetMarkerId(NotNull(placed.Target), "Mpad2", null).Applied && NotNull(copy).Id == "Mnew1",
            "Map pad ID refused"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World();
        var loaded = next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
            ? next.Pad(NotNull(placed.Target).Path)
            : null;
        Assert(
            loaded?.Id == "Mnew1"
                && next.Own(loaded) == "S9sc|a|20"
                && next.Own(next.SourcePad(0)) == "Sjdl|a|10"
                && next.Builder.StandaloneRegistrationsAtActivation.SequenceEqual(ReloadedRegistrations),
            "Fresh load builds and activates with saved ID and binding"
        );
    }

    static void ACrossingCopyBindsEachPadOnPlace()
    {
        var world = new World();
        var source = world.PadsOf[world.Alarka][0].Value;
        var second = world.SourcePad(1);
        world.PadsOf[world.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", second));
        var session = world.Session(out var store, out var history);
        var placed = session.PlaceModObject(
            CrossingObjectScene.Identity(Scene, AlarkaPath),
            new Placement(AtNewSiding, Upright),
            null,
            null,
            Draws()
        );
        Assert(placed.Applied, "Place copies crossing onto two tracks: " + placed.Error);
        void CheckCopy(World target)
        {
            var first = target.Pad(NotNull(placed.Target).Path + "/Crossing Pad");
            var other = target.Pad(NotNull(placed.Target).Path + "/Crossing Pad 2");
            Assert(
                first?.Id == Draw(0)
                    && other?.Id == Draw(1)
                    && target.Own(first) == "S9sc|a|20"
                    && target.Own(other) == "Nnew|a|40"
                    && target.Pads.Geometry(first).Source?.Segment == "S9sc"
                    && target.Pads.Geometry(other).Source?.Segment == "Nnew",
                "Both pads bind and generate on destination tracks"
            );
        }
        CheckCopy(world);
        Assert(world.Own(source) == "Nnew|a|5" && world.Own(second) == "Sjdl|a|11", "Originals keep registrations");
        history.Undo();
        Assert(
            world.Group(NotNull(placed.Target)) == null
                && world.Pad(NotNull(placed.Target).Path + "/Crossing Pad 2") == null,
            "Undo removes crossing and pads"
        );
        history.Redo();
        CheckCopy(world);
        Assert(session.SetPadLength(PadId(CrossingPath + "/" + PadNames[0]), 12.5).Applied, "SetPadLength applies");
        session.BeginSave();
        session.CompleteNativeSave();
        var saved = NotNull((JObject?)JObject.Parse(NotNull(store.Patch))["modifications"]);
        var lengthItem = saved.PropertyValues().OfType<JObject>().Single(item => item["padLength"] != null);
        Assert(
            lengthItem.Properties().Select(p => p.Name).SequenceEqual(PadLengthMembers),
            "Pad length saved in canonical member order"
        );
        var fresh = new World();
        fresh.PadsOf[fresh.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", fresh.SourcePad(1)));
        var result = fresh.Engine.Apply(NotNull(store.Patch), "author/pack");
        Assert(
            result.Outcomes.Count == 2
                && result.Outcomes.Values.All(o => o.Applied)
                && fresh.Pads.Geometry(fresh.SourcePad(0)).Length == 12.5,
            "Fresh load applies copy and pad length"
        );
        CheckCopy(fresh);
    }

    static void PlaceRefusesWhenAPadHasNoTrack()
    {
        var world = new World();
        world.PadsOf[world.Alarka].Add(new KeyValuePair<string, FakeMarker>("Crossing Pad 2", world.SourcePad(1)));
        var session = world.Session(out _, out _);
        var before = session.ScenePatchFileText;
        var placed = session.PlaceModObject(
            PadId(CrossingPath + "/" + PadNames[0]),
            new Placement(new double[] { 9000, 14, 9000 }, Upright),
            null,
            null,
            Draws()
        );
        var crossing = session.PlaceModObject(
            CrossingObjectScene.Identity(Scene, AlarkaPath),
            new Placement(new double[] { 5208, 14, 5900 }, Upright),
            null,
            null,
            Draws()
        );
        var setup = session.PlaceModObject(
            CrossingId(CrossingPath),
            new Placement(new double[] { 5204, 14, 5900 }, Upright),
            null,
            null,
            Draws()
        );
        Assert(
            !placed.Applied
                && placed.Failure == FailureKind.Refused
                && !crossing.Applied
                && crossing.Failure == FailureKind.Refused
                && !setup.Applied
                && setup.Failure == FailureKind.Refused,
            "Pad, crossing and setup refuse without track"
        );
        Assert(
            session.ScenePatchFileText == before
                && world.Builder.BuiltFrom.Count == 0
                && world.Own(world.SourcePad(0)) == "Sjdl|a|10",
            "Refusal leaves patch and scene unchanged"
        );
    }

    static double[] Yaw(double degrees) =>
        new[] { 0, Math.Sin(degrees * Math.PI / 360), 0, Math.Cos(degrees * Math.PI / 360) };

    static double[] Turn(double[] q, double[] v)
    {
        double x = q[0],
            y = q[1],
            z = q[2],
            w = q[3];
        double tx = 2 * (y * v[2] - z * v[1]),
            ty = 2 * (z * v[0] - x * v[2]),
            tz = 2 * (x * v[1] - y * v[0]);
        return new[]
        {
            v[0] + w * tx + (y * tz - z * ty),
            v[1] + w * ty + (z * tx - x * tz),
            v[2] + w * tz + (x * ty - y * tx),
        };
    }

    static bool Near(double[] a, double[] b, double within) =>
        Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum()) < within;

    sealed class PlacementRow
    {
        public required string Case;
        public required bool Signals;
        public double[] Rotation = Upright;
        public double[] FirstPad = { 0, 0, 0 };
        public double SourceHeading;
        public double[] PadFromTrack = { 0, 0, 0 };
        public string? Clicked;
        public bool PadSource;
        public required double[] Position;
        public required double[] Expected;
    }

    static void ACrossingCopyStandsToTheClickedTrackAsItsSourceToItsOwn()
    {
        var track = new[] { 5201, 14.2, 5899 };
        var rows = new[]
        {
            new PlacementRow
            {
                Case = "Crossing with signals and three pads, track at an angle",
                Signals = true,
                Clicked = "Sangle",
                Position = track,
                Expected = Yaw(60),
            },
            new PlacementRow
            {
                Case = "Track that runs the other way: the shorter turn",
                Signals = true,
                Clicked = "Sreverse",
                Position = track,
                Expected = Yaw(30),
            },
            new PlacementRow
            {
                Case = "Track at an angle to the other side",
                Signals = true,
                Clicked = "Sleft",
                Position = track,
                Expected = Yaw(-60),
            },
            new PlacementRow
            {
                Case = "Track in the same direction: no turn",
                Signals = true,
                Clicked = "Ssame",
                Position = track,
                Expected = Upright,
            },
            new PlacementRow
            {
                Case = "Curve: the direction at the clicked point",
                Signals = true,
                Clicked = "Scurve",
                Position = track,
                Expected = Yaw(20),
            },
            new PlacementRow
            {
                Case = "A tilted source keeps its tilt",
                Signals = true,
                Rotation = new[] { 0, 0, Math.Sin(5 * Math.PI / 360), Math.Cos(5 * Math.PI / 360) },
                Clicked = "Sangle",
                Position = track,
                Expected = new[] { 0.021809693682668, 0.499524110790929, 0.037775497555895, 0.865201139495554 },
            },
            new PlacementRow
            {
                Case = "Source track at 30 degrees, source at 40, clicked track at 70",
                Signals = true,
                Rotation = Yaw(40),
                SourceHeading = 30,
                Clicked = "S70",
                Position = track,
                Expected = new[] { 0, 0.642787609686539, 0, 0.766044443118978 },
            },
            new PlacementRow
            {
                Case = "Crossing without signals whose pad lies 90 m from its root",
                Signals = false,
                FirstPad = new[] { 2.533, 0, -90.688 },
                SourceHeading = -35.23,
                PadFromTrack = new[] { 0.3, 0.1, 0 },
                Clicked = "Ssame",
                Position = new[] { 5251.490277786846, 14.3, 5974.365983586808 },
                Expected = new[] { 0, 0.302619425118825, 0, 0.953111474876235 },
            },
            new PlacementRow
            {
                Case = "No track near the clicked point: the click and the source rotation",
                Signals = true,
                Position = AtNewSiding,
                Expected = Upright,
            },
            new PlacementRow
            {
                Case = "A crossing pad keeps the click and the source rotation",
                Signals = true,
                PadSource = true,
                Clicked = "Sangle",
                Position = AtNewSiding,
                Expected = Upright,
            },
        };
        var headings = new Dictionary<string, double>
        {
            ["Sangle"] = 60,
            ["Sreverse"] = 210,
            ["Sleft"] = 300,
            ["Ssame"] = 180,
            ["Scurve"] = 20,
            ["S70"] = 70,
        };
        foreach (var row in rows)
        {
            var world = new World();
            object crossing = row.Signals ? world.Source : world.Alarka;
            var root = row.Signals ? world.Source.Position : world.Alarka.Position;
            world.FirstPad[crossing] = row.FirstPad;
            var turned = Turn(row.Rotation, row.FirstPad);
            var sourcePad = new[] { root[0] + turned[0], root[1] + turned[1], root[2] + turned[2] };
            world.Tracks.Lookup = at =>
                Near(at, sourcePad, 0.01) ? new TrackLocation("Ssource", "a", 10)
                : row.Clicked != null && (Near(at, AtNewSiding, 25) || Near(at, track, 25))
                    ? new TrackLocation(row.Clicked, "a", 35)
                : null;
            world.Tracks.Poses["Ssource|a|10"] = new TrackPose(
                new[]
                {
                    sourcePad[0] - row.PadFromTrack[0],
                    sourcePad[1] - row.PadFromTrack[1],
                    sourcePad[2] - row.PadFromTrack[2],
                },
                Yaw(row.SourceHeading)
            );
            foreach (var heading in headings)
                world.Tracks.Poses[heading.Key + "|a|35"] = new TrackPose(track, Yaw(heading.Value));
            world.Tracks.Poses["Scurve|a|0"] = new TrackPose(track, Yaw(0));
            world.Tracks.Poses["Scurve|a|70"] = new TrackPose(track, Yaw(40));
            var session = world.Session(out _, out _);
            var source =
                row.PadSource ? PadId(CrossingPath + "/" + PadNames[0])
                : row.Signals ? CrossingId(CrossingPath)
                : CrossingObjectScene.Identity(Scene, AlarkaPath);
            var placement = session
                .DuplicatePlacementFrom(source, new Placement((double[])root.Clone(), (double[])row.Rotation.Clone()))
                .At(AtNewSiding);
            Assert(
                Near(placement.Position, row.Position, 1e-9) && Near(placement.Rotation, row.Expected, 1e-9),
                row.Case
                    + ": expected "
                    + String.Join(" ", row.Position.Concat(row.Expected))
                    + ", got "
                    + String.Join(" ", placement.Position.Concat(placement.Rotation))
            );
            if (row.Clicked == null || row.PadSource)
                continue;
            var placed = session.PlaceModObject(source, placement, null, null, Draws());
            var made = NotNull(placed.Target);
            var (position, rotation) = row.Signals
                ? (world.Copy(made)?.Position, world.Copy(made)?.Rotation)
                : (world.Group(made)?.Position, world.Group(made)?.Rotation);
            Assert(
                placed.Applied
                    && position != null
                    && rotation != null
                    && position.SequenceEqual(placement.Position)
                    && rotation.SequenceEqual(placement.Rotation)
                    && (string?)NotNull(Item(session, made)[ModObjects.PartTrackLocationsMember])[0]?["segment"]
                        == row.Clicked,
                row.Case + ": the placed copy stands there with its pad on the clicked track: " + placed.Error
            );
        }
    }

    static void APadOnATrackThatAnotherPadTakesIsDisabledInThePlacementStep()
    {
        var rows = new (string Case, double[] FirstPad, string[] Tracks, int[] Disabled)[]
        {
            ("Three pads on one track", new double[] { 0, 0, 0 }, new[] { "Sone", "Sone", "Sone" }, new[] { 1, 2 }),
            (
                "Three pads on one track across a plain joint",
                new double[] { 0, 0, 0 },
                new[] { "Sone", "Sjoined", "Sjoined" },
                new[] { 1, 2 }
            ),
            (
                "Three pads on three tracks",
                new double[] { 0, 0, 0 },
                new[] { "Sone", "Stwo", "Sthree" },
                Array.Empty<int>()
            ),
            ("Three pads on two tracks", new double[] { 0, 0, 0 }, new[] { "Sone", "Sone", "Stwo" }, new[] { 1 }),
            (
                "The pad nearest the placement point stays enabled",
                new double[] { -8, 0, 0 },
                new[] { "Sone", "Sone", "Sone" },
                new[] { 0, 1 }
            ),
        };
        foreach (var row in rows)
        {
            var world = new World();
            world.FirstPad[world.Source] = row.FirstPad;
            world.Tracks.Joints.Add(("Sone", "Sjoined"));
            world.Tracks.Lookup = at =>
            {
                var index = (int)Math.Round((at[0] - AtNewSiding[0] - row.FirstPad[0]) / 4);
                return index >= 0 && index < row.Tracks.Length && at[2] == AtNewSiding[2]
                    ? new TrackLocation(row.Tracks[index], "a", 20 + index)
                    : null;
            };
            var session = world.Session(out _, out var editor);
            var before = session.ScenePatchFileText;
            var placed = session.PlaceModObject(
                CrossingId(CrossingPath),
                new Placement(AtNewSiding, Upright),
                null,
                null,
                Draws()
            );
            var made = NotNull(placed.Target);
            string[] Disabled() =>
                NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
                    .Properties()
                    .Select(p => (JObject)p.Value)
                    .Where(v => v["active"]?.Type == JTokenType.Boolean && !(bool)NotNull(v["active"]))
                    .Select(v => NotNull((string?)NotNull(v["target"])["path"]))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
            var expected = row.Disabled.Select(i => made.Path + "/" + PadNames[i]).ToArray();
            bool Stands() =>
                PadNames
                    .Select(
                        (name, i) =>
                            world.Pad(made.Path + "/" + name) is { } pad && pad.Active != row.Disabled.Contains(i)
                    )
                    .All(ok => ok);
            Assert(
                placed.Applied && Disabled().SequenceEqual(expected) && Stands(),
                row.Case + ": the pads on a taken track are disabled, the others stay enabled: " + placed.Error
            );
            editor.Undo();
            Assert(
                world.Copy(made) == null && session.ScenePatchFileText == before,
                row.Case + ": one Undo removes the copy and its disabled pads"
            );
            editor.Redo();
            Assert(
                world.Copy(made) != null && Disabled().SequenceEqual(expected) && Stands(),
                row.Case + ": Redo brings back the copy with the same disabled pads"
            );
        }
    }

    static void APlacementWhosePadCannotBeDisabledLeavesNothingBehind()
    {
        const string reason = "injected pad failure";
        var rows = new (string Case, bool Refused, int FailedCalls)[]
        {
            ("The game refuses the second disable", true, 0),
            ("The second disable fails and the pad is restored", false, 1),
            ("The second disable fails and the pad can't be restored", false, 3),
        };
        foreach (var row in rows)
        {
            var world = new World();
            world.Tracks.Lookup = at => at[2] == AtNewSiding[2] ? new TrackLocation("Sother", "a", 20) : null;
            var session = world.Session(out _, out var editor);
            Assert(Place(world, session).Applied, row.Case + ": the crossing can be placed without the failure");
            editor.Undo();
            var before = session.ScenePatchFileText;
            var objects = world.Pads.Objects.Count;
            FakeMarker? first = null;
            var failed = 0;
            world.Pads.OnSetActive = pad =>
            {
                if (!pad.Active && first == null)
                {
                    first = pad;
                    if (row.Refused)
                        world.Pads.DisableRefused = Refusal.Custom(reason);
                }
                else if (!ReferenceEquals(pad, first) && failed < row.FailedCalls)
                {
                    failed++;
                    pad.Active = false;
                    world.Pads.Unregister(pad);
                    throw new InjectedFailureException(reason);
                }
            };
            var placed = Place(world, session);
            var made = NotNull(placed.Target);
            Assert(
                first != null && failed == row.FailedCalls,
                row.Case + ": the second disable fails after the first succeeded"
            );
            Assert(
                !placed.Applied
                    && placed.Failure == FailureKind.Restored
                    && NotNull(placed.Error).Contains(reason)
                    && session.ScenePatchFileText == before
                    && world.Copy(made) == null
                    && world.Pads.Objects.Count == objects
                    && !editor.CanUndo
                    && editor.CanRedo,
                row.Case + ": file, world and history are as before Place: " + placed.Failure + ": " + placed.Error
            );
            world.Pads.OnSetActive = null;
            world.Pads.DisableRefused = null;
            Assert(Place(world, session).Applied, row.Case + ": the crossing can be placed again");
        }
    }

    static void ACrossingWithoutSignalsIsDuplicatedAsOneGroup()
    {
        foreach (var name in new[] { "Crossing Pad", "Sign-Crossing0 (1)", "Sign-Crossing0 (2)" })
            Assert(Map.Objects.Count(o => o.Listed && o.Path == AlarkaPath + "/" + name) == 1, "Fixture lists " + name);
        var world = new World();
        var session = world.Session(out var store, out var editor);
        var placed = session.PlaceModObject(
            CrossingObjectScene.Identity(Scene, AlarkaPath),
            new Placement(AtNewSiding, Upright),
            null,
            null,
            Draws()
        );
        Assert(
            placed.Applied
                && NotNull(placed.Target).Structure == CrossingObjectScene.Structure
                && ModObjects.IsRootPath(NotNull(placed.Target).Path)
                && ModObjects.ParentOf(NotNull(placed.Target).Path) == ModObjects.ParentOf(AlarkaPath),
            "Crossing duplicated beside original"
        );
        var copy = world.Group(NotNull(placed.Target));
        var item = Item(session, NotNull(placed.Target));
        var ids = (item[ModObjects.PartMarkerIdsMember] as JArray)?.Select(t => (string?)t).ToArray();
        var pad = world.Pad(NotNull(placed.Target).Path + "/Crossing Pad");
        var original = world.PadsOf[world.Alarka][0].Value;
        Assert(
            copy != null
                && !ReferenceEquals(copy, world.Alarka)
                && copy.Position.SequenceEqual(AtNewSiding)
                && copy.Crossbucks.SequenceEqual(world.Alarka.Crossbucks),
            "Copy holds crossbucks at placement"
        );
        Assert(
            ids != null
                && ids.SequenceEqual(new[] { Draw(0) })
                && pad != null
                && pad.Id == Draw(0)
                && world.Own(pad) == "S9sc|a|20",
            "Copy pad holds own ID and binds"
        );
        Assert(
            original.Id == "Malk"
                && world.Own(original) == "Nnew|a|5"
                && world.Alarka.Crossbucks.Count == 2
                && world.Unprotected.Objects[AlarkaPath].Single() == world.Alarka,
            "Original keeps crossbucks and pad"
        );
        Assert(
            (string?)NotNull(item["source"])["path"] == AlarkaPath
                && (string?)NotNull(item["source"])["structure"] == CrossingObjectScene.Structure
                && NotNull(item["source"])["padMarkerId"] == null,
            "Unique crossing omits padMarkerId in source"
        );
        Assert(
            session
                .Bind(
                    PadId(NotNull(placed.Target).Path + "/Crossing Pad"),
                    MarkerBinding.At(new TrackLocation("S9sc", "a", 25))
                )
                .Applied
                && world.Own(NotNull(pad)) == "S9sc|a|25"
                && world.Own(original) == "Nnew|a|5",
            "Rebind affects copy pad alone"
        );
        Assert(
            !session
                .Edit(NotNull(placed.Target), new Placement(new double[] { 6000, 14, 6000 }, Upright), null, null, null)
                .Applied
                && !session.Edit(NotNull(placed.Target), null, false, null, null).Applied
                && NotNull(copy).Position.SequenceEqual(AtNewSiding),
            "Crossing object cannot be moved or disabled directly"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World();
        var loaded = next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
            ? next.Pad(NotNull(placed.Target).Path + "/Crossing Pad")
            : null;
        Assert(
            next.Group(NotNull(placed.Target)) != null && loaded?.Id == Draw(0) && next.Own(loaded) == "S9sc|a|25",
            "Reload builds duplicate with edited binding"
        );
        var removed = session.Remove(NotNull(placed.Target), null);
        Assert(
            removed.Applied
                && world.Group(NotNull(placed.Target)) == null
                && world.Pad(NotNull(placed.Target).Path + "/Crossing Pad") == null
                && !NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Any()
                && world.Own(original) == "Nnew|a|5",
            "Remove deletes copy and binding while leaving original"
        );
        editor.Undo();
        Assert(
            world.Group(NotNull(placed.Target)) != null
                && world.Own(NotNull(world.Pad(NotNull(placed.Target).Path + "/Crossing Pad"))) == "S9sc|a|25",
            "Undo restores duplicate and binding"
        );
    }

    static void CrossingsAtOnePathAreToldApartByPadMarkerId()
    {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold2"),
            new Placement(AtNewSiding, Upright),
            null,
            null,
            Draws()
        );
        Assert(
            placed.Applied
                && world.Builder.BuiltFrom.SequenceEqual(new object[] { world.OldRiver[1] })
                && NotNull(placed.Target).PadMarkerId == null
                && (string?)NotNull(Item(session, NotNull(placed.Target))["source"])["padMarkerId"] == "Mold2",
            "PadMarkerId selects crossing and stays in source"
        );
        Assert(
            world.Unprotected.Objects[OldRiverPath].SequenceEqual(world.OldRiver)
                && Enumerable
                    .Range(0, 3)
                    .All(i => world.Own(world.PadsOf[world.OldRiver[i]][0].Value) == "Nnew|a|" + (20 + 10 * i)),
            "Shared crossings keep place and pad registrations"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new World();
        Assert(
            next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && next.Builder.BuiltFrom.SequenceEqual(new object[] { next.OldRiver[1] }),
            "Reload matches same crossing"
        );
        foreach (var padId in new[] { (string?)null, "Mgone" })
        {
            var test = new World();
            var refused = test.Session(out _, out _)
                .PlaceModObject(
                    CrossingObjectScene.Identity(Scene, OldRiverPath, padId),
                    new Placement(AtNewSiding, Upright),
                    null,
                    null,
                    Draws()
                );
            Assert(
                !refused.Applied && refused.Failure == FailureKind.Refused && test.Builder.BuiltFrom.Count == 0,
                "Shared path with padId=" + (padId ?? "null") + " is refused"
            );
        }
    }

    static FakeInspectionScene ListedScene() => new FakeInspectionScene { Holders = new Dictionary<object, object>() };

    sealed class Standing : ICrossingObjectWorld
    {
        public readonly Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
        public readonly Dictionary<object, string[]> Pads = new Dictionary<object, string[]>();
        public IEnumerable<string> MapIds => new[] { "map" };

        public IReadOnlyList<object> Find(string scene, string path) =>
            Objects.TryGetValue(path, out var found) ? found : new List<object>();

        public IReadOnlyList<string> PadMarkerIds(object crossing) => Pads[crossing];

        public double[] Position(object crossing) => new double[] { 0, 0, 0 };

        public double[] Rotation(object crossing) => Upright;

        public bool Active(object crossing) => true;
    }

    static SceneObservation Crossbuck(string path, string? padMarkerId = null) =>
        new SceneObservation(
            new object(),
            new TargetIdentity(Scene, path, SceneObjects.ComponentType, SceneObjects.Structure, padMarkerId),
            FamilyId.SceneObject,
            true,
            new double[] { 0, 0, 0 },
            Upright,
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "Fixed placement",
            new SceneObservationDetails { Category = SceneCategory.GradeCrossing, Crossbuck = true }
        );

    static SceneObservation PadRow(string path, string markerId, string? replacedBy = null) =>
        new SceneObservation(
            new object(),
            PadId(path),
            FamilyId.CrossingPad,
            true,
            new double[] { 0, 0, 0 },
            Upright,
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "Fixed placement",
            new SceneObservationDetails
            {
                MarkerBindings = new[] { SceneObservation.MarkerIdBinding(replacedBy ?? markerId, "Generic") },
                MarkerId = replacedBy ?? markerId,
                OriginalPadMarkerId = replacedBy == null ? null : markerId,
            }
        );

    static object Stand(
        FakeInspectionScene listed,
        Standing world,
        string path,
        string[] padIds,
        int crossbucks = 2,
        string? crossbuckPadId = null,
        bool inWorld = true,
        string? replacedBy = null
    )
    {
        var crossing = new object();
        if (inWorld)
        {
            if (!world.Objects.TryGetValue(path, out var at))
                world.Objects[path] = at = new List<object>();
            at.Add(crossing);
            world.Pads[crossing] = padIds;
        }
        for (var i = 0; i < crossbucks; i++)
            listed.Objects.Add(Crossbuck(path + "/Sign-Crossing0 (" + (i + 1) + ")", crossbuckPadId));
        foreach (var id in padIds)
        {
            var pad = PadRow(path + "/Crossing Pad", id, replacedBy);
            listed.Objects.Add(pad);
            NotNull(listed.Holders)[pad.Handle] = crossing;
        }
        return crossing;
    }

    static string ScenePatchFile(TargetIdentity target) =>
        Doc(
            "\"crossing\":{\"target\":{\"scene\":\""
                + target.Scene
                + "\",\"path\":\""
                + target.Path
                + "\",\"component\":\""
                + target.Component
                + "\",\"structure\":\""
                + target.Structure
                + "\""
                + (
                    target.PadMarkerId == null
                        ? ""
                        : ",\"" + TargetIdentity.PadMarkerMember + "\":\"" + target.PadMarkerId + "\""
                )
                + "},\"dependsOn\":[]}"
        );

    static void Agrees(
        FakeInspectionScene listed,
        Standing world,
        TargetIdentity target,
        int expected,
        object? crossing,
        string situation
    )
    {
        var inventory = new SceneInventory(listed);
        inventory.Refresh();
        var status = inventory.InspectScenePatchFile(ScenePatchFile(target)).Single();
        var resolved = new CrossingObjectScene(world, Capability.Unchecked).Resolve(target);
        Assert(
            status.MatchCount == expected
                && resolved.Count == expected
                && (
                    expected == 1
                        ? status.Problems.Count == 0 && ReferenceEquals(resolved[0], crossing)
                        : status.Problems.Count > 0
                ),
            situation + ": inventory=" + status.MatchCount + ", engine=" + resolved.Count + ", expected=" + expected
        );
    }

    static void TheSuppliedDefinitionOfACopiedCrossingMatchesItsCopy()
    {
        var world = new World();
        var session = world.Session(out var store, out _);
        var placed = session.PlaceModObject(
            CrossingObjectScene.Identity(Scene, AlarkaPath),
            new Placement(AtNewSiding, Upright),
            null,
            null,
            Draws()
        );
        Assert(placed.Applied, "The crossing is duplicated: " + placed.Error);
        session.BeginSave();
        session.CompleteNativeSave();
        var copy = NotNull(placed.Target).Path;
        var listed = ListedScene();
        var standing = new Standing();
        var alarka = Stand(listed, standing, AlarkaPath, AlarkaPadIds);
        var copied = Stand(listed, standing, copy, new[] { Draw(0) });
        var inventory = new SceneInventory(listed);
        inventory.Refresh();
        var definition = inventory.InspectScenePatchFile(NotNull(store.Patch)).Single();
        Assert(definition.MatchCount == 1 && definition.Problems.Count == 0, "The saved duplicate matches its copy");
        var elsewhere = ListedScene();
        Stand(
            elsewhere,
            new Standing(),
            String.Concat("World/Roads Elsewhere/", copy.AsSpan(copy.LastIndexOf('/') + 1)),
            new[] { Draw(0) }
        );
        var built = new SceneInventory(elsewhere);
        built.Refresh();
        Assert(
            built.InspectScenePatchFile(NotNull(store.Patch)).Single().MatchCount == 1,
            "A copy at another parent matches by its mark"
        );
        var gone = new SceneInventory(ListedScene());
        gone.Refresh();
        definition = gone.InspectScenePatchFile(NotNull(store.Patch)).Single();
        Assert(definition.MatchCount == 0 && definition.Problems.Count > 0, "Without the copy's rows it matches none");

        var padless = ListedScene();
        var padlessWorld = new Standing();
        var padlessCopy = Stand(padless, padlessWorld, copy, Array.Empty<string>());
        var noPad = ListedScene();
        var noPadWorld = new Standing();
        Stand(noPad, noPadWorld, AlarkaPath, Array.Empty<string>(), inWorld: false);
        var shared = ListedScene();
        var sharedWorld = new Standing();
        var sharedFirst = Stand(shared, sharedWorld, OldRiverPath, FirstOldRiverPadIds, crossbuckPadId: "Mold1");
        var sharedSecond = Stand(shared, sharedWorld, OldRiverPath, SecondAndThirdOldRiverPadIds);
        var unnamed = ListedScene();
        var unnamedWorld = new Standing();
        Stand(unnamed, unnamedWorld, OldRiverPath, FirstOldRiverPadIds, crossbucks: 1);
        var unnamedSecond = Stand(unnamed, unnamedWorld, OldRiverPath, SecondOldRiverPadIds, crossbucks: 0);
        var replaced = ListedScene();
        var replacedWorld = new Standing();
        var siblings = OldRiverPadIds.ToDictionary(
            id => id,
            id =>
                Stand(
                    replaced,
                    replacedWorld,
                    OldRiverPath,
                    new[] { id },
                    crossbuckPadId: id,
                    replacedBy: id == "Mold2" ? "Mreplacement" : null
                )
        );
        foreach (
            var (inv, w, target, expected, crossing, label) in new (
                FakeInspectionScene,
                Standing,
                TargetIdentity,
                int,
                object?,
                string
            )[]
            {
                (listed, standing, NotNull(placed.Target), 1, copied, "The copy"),
                (
                    listed,
                    standing,
                    CrossingObjectScene.Identity(Scene, AlarkaPath, "Malk"),
                    1,
                    alarka,
                    "A pad marker ID at its own path"
                ),
                (
                    listed,
                    standing,
                    CrossingObjectScene.Identity(Scene, AlarkaPath, "Mgone"),
                    0,
                    null,
                    "A missing pad marker ID"
                ),
                (padless, padlessWorld, NotNull(placed.Target), 1, padlessCopy, "A mod object without a pad"),
                (
                    padless,
                    padlessWorld,
                    CrossingObjectScene.Identity(Scene, copy, Draw(0)),
                    0,
                    null,
                    "A pad marker ID in a padless mod object"
                ),
                (
                    noPad,
                    noPadWorld,
                    CrossingObjectScene.Identity(Scene, AlarkaPath),
                    0,
                    null,
                    "Crossbucks without a pad outside a mod object"
                ),
                (
                    shared,
                    sharedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath),
                    2,
                    null,
                    "Shared path with two crossings"
                ),
                (
                    shared,
                    sharedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold3"),
                    1,
                    sharedSecond,
                    "Second pad ID of a crossing"
                ),
                (
                    shared,
                    sharedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold1"),
                    1,
                    sharedFirst,
                    "Pad ID of a crossing at a shared path"
                ),
                (
                    unnamed,
                    unnamedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath),
                    2,
                    null,
                    "Shared path without crossbuck pad IDs"
                ),
                (
                    unnamed,
                    unnamedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold2"),
                    1,
                    unnamedSecond,
                    "Pad ID at shared path without crossbuck IDs"
                ),
                (
                    replaced,
                    replacedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold2"),
                    1,
                    siblings["Mold2"],
                    "Original pad ID of a crossing whose pad ID was replaced"
                ),
                (
                    replaced,
                    replacedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mreplacement"),
                    0,
                    null,
                    "Replacement pad ID names no crossing"
                ),
                (
                    replaced,
                    replacedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold1"),
                    1,
                    siblings["Mold1"],
                    "Sibling beside a replaced pad ID"
                ),
                (
                    replaced,
                    replacedWorld,
                    CrossingObjectScene.Identity(Scene, OldRiverPath, "Mold3"),
                    1,
                    siblings["Mold3"],
                    "Other sibling beside a replaced pad ID"
                ),
            }
        )
            Agrees(inv, w, target, expected, crossing, label);
        Assert(PadRow("p", "Mx").MarkerId == "Mx", "A pad's marker ID is the one the inventory observed");
    }

    static void ACopyHoldsAGameStateIdOfItsOwn()
    {
        var made = ModObjects.Path(CrossingPath, "author/pack", "mod-object-crossing");
        var own = ModObjects.OwnGlobalId("bryson-everett", made);
        Assert(
            own == "bryson-everett [mod object author:pack mod-object-crossing]"
                && ModObjects.OwnGlobalId("bryson-everett", made + "/Signal 1") == own
                && ModObjects.OwnGlobalId(
                    "bryson-everett",
                    ModObjects.Path(CrossingPath, "author/pack", "mod-object-other")
                ) != own
                && ModObjects.OwnGlobalId("", made) == ""
                && ModObjects.OwnGlobalId(null, made) == null
                && ModObjects.OwnGlobalId("bryson-everett", CrossingPath) == "bryson-everett",
            "Copy global ID is scoped to its mod object"
        );
    }

    static readonly (string Name, Action<Dictionary<string, List<double>>> Apply)[] PadTrackEdits =
    {
        ("segment removed", segments => segments.Remove("S9sc")),
        ("segment too short", segments => segments["S9sc"] = new List<double> { 10 }),
    };

    static void ACopiedPadIsKeptUpWithItsTrack()
    {
        foreach (var separate in new[] { false, true })
        foreach (var underlying in new[] { false, true })
        foreach (var (edit, apply) in PadTrackEdits)
        foreach (var repair in new[] { false, true })
        {
            var when =
                (underlying ? "underlying " : "edited ")
                + (separate ? "copied pad, " : "copied crossing, ")
                + edit
                + (repair ? ", repaired" : "");
            var maker = new World();
            var making = maker.Session(out var store, out _, underlying ? LayeredMap.Underlying : LayeredMap.Edited);
            var placed = separate
                ? making.PlaceModObject(
                    PadId(CrossingPath + "/" + PadNames[0]),
                    new Placement(AtNewSiding, Upright),
                    null,
                    null,
                    Draws()
                )
                : Place(maker, making);
            Assert(placed.Applied, when + ", placed: " + placed.Error);
            making.BeginSave();
            making.CompleteNativeSave();
            var world = new World();
            var map = new LayeredMap(
                world.Scene,
                underlying ? store.Patch : null,
                underlying ? Doc() : NotNull(store.Patch)
            );
            var path = NotNull(placed.Target).Path + (separate ? "" : "/" + PadNames[0]);
            var id = PadId(path);
            foreach (var outcome in map.Loaded.SelectMany(file => NotNull(file.Result).Outcomes.Values))
                Assert(outcome.Applied, when + ", loaded: " + outcome.Error);
            var pad = NotNull(world.Pad(path));
            var supplier = underlying ? LayeredMap.Underlying : null;
            void Reconcile()
            {
                for (var pass = 0; pass < 3 && map.Session.HasTrackUpdates; pass++)
                    _ = map.Session.ReconcileFollowingAndPads();
            }
            void Off(string step)
            {
                Reconcile();
                ListedProblemTests.Lists(map, id, InspectionProblemKind.PadGeometry, when + ", " + step, supplier);
                var mutations = world.Pads.Mutations;
                Reconcile();
                Assert(
                    !world.Pads.Geometry(pad).Generated && world.Pads.Mutations == mutations,
                    when + ", " + step + ": no road surface, and no retry"
                );
            }
            void Stands(string segment, double distance, string step)
            {
                Reconcile();
                ListedProblemTests.Lists(map, id, null, when + ", " + step);
                Assert(
                    world.Own(pad) == segment + "|a|" + distance
                        && world.Pads.Geometry(pad).Source is { } source
                        && source.Segment == segment
                        && source.Distance == distance
                        && map.Session.IncompleteOperation == null,
                    when + ", " + step + ": " + world.Own(pad) + ", drawn at " + world.Pads.Geometry(pad).Source
                );
            }
            Stands("S9sc", 20, "loaded");
            apply(world.Pads.Segments);
            Off("off the track");
            if (repair)
            {
                var bound = map.Session.Bind(id, MarkerBinding.At(new TrackLocation("Nnew", "a", 60)));
                Assert(bound.Applied, when + ": " + bound.Error);
                Stands("Nnew", 60, "bound elsewhere");
                map.MapEditor.Undo();
                Off("Undo");
                map.MapEditor.Redo();
                ListedProblemTests.Lists(map, id, null, when + ", Redo, before the next track check");
                Stands("Nnew", 60, "Redo");
                Assert(map.MapEditor.Save() == null, when + " saves");
                map.MapEditor.Undo();
                Off("Undo after Save");
            }
            world.Pads.Segments["S9sc"] = new List<double> { 300 };
            Stands("S9sc", 20, "the track is back");
            world = new World();
            apply(world.Pads.Segments);
            map = new LayeredMap(
                world.Scene,
                underlying ? store.Patch : null,
                underlying ? Doc() : NotNull(store.Patch)
            );
            pad = NotNull(world.Pad(path));
            Off("off the track after a reload");
            if (repair)
            {
                world.Pads.Segments["S9sc"] = new List<double> { 300 };
                var other = map.Session.Bind(id, MarkerBinding.At(new TrackLocation("Nnew", "a", 60)));
                Assert(other.Applied, when + ", bound elsewhere before the track check: " + other.Error);
                Stands("Nnew", 60, "bound elsewhere after a reload");
                map.MapEditor.Undo();
            }
            world.Pads.Segments["S9sc"] = new List<double> { 300 };
            Stands("S9sc", 20, "the track is back after a reload");
            if (repair && !underlying && !separate)
            {
                Assert(map.Session.Edit(id, null, false).Applied, when + " is disabled");
                Assert(map.Session.Remove(NotNull(placed.Target)).Applied, when + " is removed");
                Reconcile();
                ListedProblemTests.Lists(map, id, null, when + ", removed");
            }
        }
    }

    static World Reloaded(string? patch, Action<World> lose, string when)
    {
        var world = new World();
        lose(world);
        for (var load = 0; load < 2; load++)
        {
            if (load == 1)
                world.Engine.Reenter();
            foreach (var outcome in world.Engine.Apply(NotNull(patch), "author/pack").Outcomes)
                Assert(
                    outcome.Value.Applied,
                    when + ", load " + load + ", " + outcome.Key + ": " + outcome.Value.Error
                );
        }
        return world;
    }

    static void ACrossingCopyKeepsItsPlaceWithoutItsTrack()
    {
        foreach (var (edit, apply) in PadTrackEdits)
        foreach (var connected in new[] { false, true })
        {
            var when = edit + (connected ? "" : ", detection route broken");
            var maker = new World();
            var making = maker.Session(out var store, out var editor);
            var id = NotNull(Place(maker, making).Target);
            Assert(
                making.AddDetection(id, "siding", NewTrack("Snew")).Applied
                    && making.AddDetection(id, "spur", NewTrack("Sspur")).Applied
                    && making.AddDetection(id, "main", NewTrack("Sold")).Applied
                    && editor.Save() == null,
                when + " is saved"
            );
            void Lose(World world)
            {
                apply(world.Pads.Segments);
                foreach (var segment in new[] { "Snew", "Sspur" })
                    if (connected)
                        world.Crossings.Segments.Remove(segment);
                    else
                        world.Crossings.Disconnected.Add(segment);
            }
            var world = Reloaded(store.Patch, Lose, when);
            var copy = NotNull(world.Copy(id));
            var lost = NotNull(world.Pad(id.Path + "/" + PadNames[0]));
            Assert(
                copy.Position.SequenceEqual(AtNewSiding)
                    && world.Builder.BuiltFrom.Count == 1
                    && copy.Circuits.Count == 3
                    && world.Triggers(copy, "Sold", 300)
                    && !world.Triggers(copy, "Snew", 300)
                    && !world.Triggers(copy, "Sspur", 300)
                    && world.Triggers(world.Source, "Sold", 300),
                when + ": the copy stands with the detection that has track"
            );
            Assert(
                world.Own(lost) == "none"
                    && lost.Segment == "S9sc"
                    && !world.Pads.Geometry(lost).Generated
                    && world.Own(NotNull(world.Pad(id.Path + "/" + PadNames[1]))) == "Nnew|a|40"
                    && world.Pads.Geometry(NotNull(world.Pad(id.Path + "/" + PadNames[1]))).Generated,
                when + ": only the pad without track is missing"
            );
            var history = new NativeMapEditor();
            var next = new Store { Patch = store.Patch, Info = store.Info };
            var session = new PatchEditingSession(world.Engine, history, next, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            Assert(session.Remove(id).Applied && world.Copy(id) == null, when + " is removed");
            history.Undo();
            copy = NotNull(world.Copy(id));
            lost = NotNull(world.Pad(id.Path + "/" + PadNames[0]));
            Assert(
                copy.Circuits.Count == 3 && session.IncompleteOperation == null,
                when + ", Undo of the removal: " + session.IncompleteOperation
            );
            _ = session.ReconcileFollowingAndPads();
            Assert(
                session.Problems(ListedProblemTests.Seen(PadId(id.Path + "/" + PadNames[0]), true)).Count == 1,
                when + ": the pad is listed"
            );
            var bound = session.Bind(
                PadId(id.Path + "/" + PadNames[0]),
                MarkerBinding.At(new TrackLocation("Nnew", "a", 60))
            );
            Assert(
                bound.Applied && world.Own(lost) == "Nnew|a|60" && world.Pads.Geometry(lost).Generated,
                when + ": other track gives the pad back: " + bound.Error
            );
            var covered = session.AddDetection(id, "siding", NewTrack("Sother2"));
            Assert(covered.Applied && world.Triggers(copy, "Sother2", 300), when + ": siding " + covered.Error);
            var deleted = session.DeleteDetection(id, "spur");
            Assert(deleted.Applied && copy.Circuits.Count == 2, when + ": spur " + deleted.Error);
            Assert(history.Save() == null, when + " is saved again");
            var again = Reloaded(next.Patch, Lose, when + ", repaired");
            Assert(
                again.Own(NotNull(again.Pad(id.Path + "/" + PadNames[0]))) == "Nnew|a|60"
                    && again.Triggers(NotNull(again.Copy(id)), "Sother2", 300),
                when + ": the repair stays"
            );
        }
    }

    static void ACopyWithOnlyPadsKeepsItsPlaceWithoutItsTrack()
    {
        foreach (var (edit, apply) in PadTrackEdits)
        {
            var when = edit + ", crossing without signals";
            var maker = new World();
            var making = maker.Session(out var store, out var editor);
            var placed = making.PlaceModObject(
                CrossingObjectScene.Identity(Scene, AlarkaPath),
                new Placement(AtNewSiding, Upright),
                null,
                null,
                Draws()
            );
            var id = NotNull(placed.Target);
            Assert(placed.Applied && editor.Save() == null, when + " is saved: " + placed.Error);
            var world = Reloaded(store.Patch, w => apply(w.Pads.Segments), when);
            var pad = NotNull(world.Pad(id.Path + "/Crossing Pad"));
            Assert(
                NotNull(world.Group(id)).Position.SequenceEqual(AtNewSiding)
                    && pad.Segment == "S9sc"
                    && world.Own(pad) == "none"
                    && !world.Pads.Geometry(pad).Generated,
                when + " stands without its pad"
            );
            var history = new NativeMapEditor();
            var next = new Store { Patch = store.Patch, Info = store.Info };
            var session = new PatchEditingSession(world.Engine, history, next, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            var bound = session.Bind(
                PadId(id.Path + "/Crossing Pad"),
                MarkerBinding.At(new TrackLocation("Nnew", "a", 60))
            );
            Assert(
                bound.Applied && world.Own(pad) == "Nnew|a|60" && world.Pads.Geometry(pad).Generated,
                when + " gets its pad back: " + bound.Error
            );
        }
    }
}
