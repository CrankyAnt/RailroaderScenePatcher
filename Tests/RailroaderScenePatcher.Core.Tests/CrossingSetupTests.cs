// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class CrossingSetupTests
{
    const string SceneName = "BushnellWhittier",
        Crossing = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
    const string Mast1Path = Crossing + "/Signal 1/Signal 1";

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));

    static readonly double[] Identity =  { 0, 0, 0, 1 },
        Quarter = Turn.Yaw(90);
    static readonly double[] Home =  { 1100, 10, 20 },
        Shifted =  { 1110, 10, 25 };
    static readonly string[] NativeSpanIds = { "T1E", "T1I", "T1W" };

    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;

    internal static TargetIdentity ControllerId(string path = Crossing) =>
        new TargetIdentity(SceneName, path, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure);

    static readonly TargetIdentity Mast1Id = new TargetIdentity(
        SceneName,
        Mast1Path,
        ExistingEquipmentScene.MastComponent,
        ExistingEquipmentScene.MastStructure
    );

    static string Move(
        string id,
        double[]? position,
        double[]? rotation = null,
        string mode = "fixed",
        bool? active = null
    ) =>
        $"\"{id}\":{{\"target\":{{\"scene\":\"{SceneName}\",\"path\":\"{Crossing}\",\"component\":\"{CrossingCoverageScene.ComponentType}\",\"structure\":\"{CrossingCoverageScene.Structure}\"}}"
        + (
            position == null ? ""
            : mode == "fixed" ? "," + FixedPlacement(position, rotation)
            : $",\"placement\":{{\"mode\":\"{mode}\",\"position\":[{String.Join(",", position.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}],\"rotation\":[{String.Join(",", (rotation ?? Identity).Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}]}}"
        )
        + (active == null ? "" : ",\"active\":" + (active.Value ? "true" : "false"))
        + ",\"dependsOn\":[]}";

    static Outcome ApplyOne(Fixture f, string item) => f.Engine.Apply(Doc(item)).Outcomes.Values.Single();

    internal sealed class Crossings : FakeCrossingWorld
    {
        readonly FakeGroupWorld groups;
        public FakeCrossingWorld Inner => this;
        public readonly Dictionary<object, FakeCrossing> Of = new Dictionary<object, FakeCrossing>();

        public Crossings(FakeGroupWorld groups)
        {
            this.groups = groups;
        }

        public override IEnumerable<string> MapIds => groups.Maps;

        protected override FakeCrossing CrossingOf(object controller) => Of[controller];

        public override IReadOnlyList<object> Resolve(TargetIdentity identity)
        {
            if (
                identity.Component != CrossingCoverageScene.ComponentType
                || (identity.Structure != null && identity.Structure != CrossingCoverageScene.Structure)
            )
                return Array.Empty<object>();
            return groups.Objects.TryGetValue(identity.Path, out var found)
                ? found.Where(Of.ContainsKey).ToArray()
                : Array.Empty<object>();
        }

        public override double[] Position(object controller) =>
            NotNull(groups.Observe(controller).Root.Placement).Position;

        public override double[] Rotation(object controller) =>
            NotNull(groups.Observe(controller).Root.Placement).Rotation;
    }

    sealed class Builder : ModObjectHost
    {
        readonly Fixture f;

        public Builder(Fixture f)
        {
            this.f = f;
        }

        public override bool SupportsMasts => true;

        public override IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() =>
            f.World.Objects.Select(pair => (ControllerId(pair.Key), f.Root((FakeGroup)pair.Value.Single())));

        public override object BuildMast(
            TargetIdentity identity,
            object source,
            Placement placement,
            object destination
        )
        {
            var crossing = (FakeGroup)destination;
            var root = NotNull(f.World.Observe(crossing).Root.Placement);
            var back = new[] { -root.Rotation[0], -root.Rotation[1], -root.Rotation[2], root.Rotation[3] };
            var mast = new FakePart
            {
                Id = ModObjects.NameOf(identity.Path),
                Offset = Turn.Rotate(back, placement.Position.Zip(root.Position, (x, y) => x - y).ToArray()),
            };
            var lamp = new FakePart
            {
                Id = mast.Id + "/Lamp",
                Offset = (double[])mast.Offset.Clone(),
                Parent = mast,
            };
            f.World.PartsAt[identity.Path] = new List<object> { crossing.Add(mast) };
            f.World.PartsAt[identity.Path + "/Lamp"] = new List<object> { crossing.Add(lamp) };
            return mast;
        }

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (f.World.Objects.TryGetValue(identity.Path, out var there) && there.Count != 0)
                throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeGroup)source;
            var copy = new FakeGroup
            {
                Position = new[]
                {
                    placement.Position[0] - f.World.Origin,
                    placement.Position[1],
                    placement.Position[2],
                },
                Rotation = (double[])placement.Rotation.Clone(),
                RootCulling = null,
            };
            copy.Parts.Clear();
            copy.Cullers.Clear();
            var made = new Dictionary<FakePart, FakePart>();
            foreach (var part in from.Parts)
            {
                var twin = copy.Add(
                    new FakePart
                    {
                        Id = part.Id,
                        Offset = (double[])part.Offset.Clone(),
                        Rotation = (double[])part.Rotation.Clone(),
                        Parent = part.Parent == null ? null : made[part.Parent],
                        Empty = part.Empty,
                    }
                );
                made[part] = twin;
                if (f.World.Staying.Contains(part))
                    f.World.Staying.Add(twin);
            }
            foreach (var culler in from.Cullers)
            {
                var twin = new FakeCuller
                {
                    Id = culler.Id,
                    Switcher = culler.Switcher,
                    Radius = culler.Radius,
                    Serialized = culler.Serialized,
                };
                twin.Lists.AddRange(culler.Lists.Select(part => made[part]));
                copy.Cullers.Add(twin);
            }
            f.World.Objects[identity.Path] = new List<object> { copy };
            if (made.TryGetValue(f.Mast1, out var mast))
                f.World.PartsAt[Mast1Path.Replace(Crossing, identity.Path, StringComparison.Ordinal)] = new List<object>
                {
                    mast,
                };
            f.Crossings.Of[copy] = new FakeCrossing();
            f.Crossings.Made.Add(copy);
            f.World.ModObjects.Add(copy);
            f.World.SetActive(copy, true);
            return copy;
        }

        public override void Remove(object modObject)
        {
            if (modObject is FakePart mast)
            {
                mast.Group.Parts.RemoveAll(part => part == mast || part.Parent == mast);
                foreach (
                    var pair in f
                        .World.PartsAt.Where(p =>
                            ((FakePart)p.Value[0]).Id.StartsWith(mast.Id, StringComparison.Ordinal)
                        )
                        .ToArray()
                )
                    f.World.PartsAt.Remove(pair.Key);
                return;
            }
            foreach (var pair in f.World.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                f.World.Objects.Remove(pair.Key);
            f.Crossings.Of.Remove(modObject);
            f.Crossings.Made.Remove(modObject);
            f.World.ModObjects.Remove(modObject);
        }
    }

    internal sealed class Fixture : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly Crossings Crossings;
        public readonly FakeGroup Controller = new FakeGroup { RootCulling = null };
        public readonly FakeCrossing Crossing = new FakeCrossing();
        public readonly FakePart Outer1,
            Mast1,
            Gate1,
            Outer2,
            Mast2,
            Bell,
            Pad1,
            Pad2,
            East,
            Island,
            West,
            Sign;
        public readonly FakeCuller Culler;
        public readonly FakeSpan[] NativeSpans;
        public readonly PartHolds Holds = new PartHolds();
        public readonly PatchEngine Engine;
        public readonly SceneCapabilities Scene;
        public readonly CrossingCoverageScene Coverage;

        public Fixture()
        {
            Crossings = new Crossings(World);
            Controller.Parts.Clear();
            Controller.Cullers.Clear();
            Outer1 = Controller.Add(
                new FakePart
                {
                    Id = "Signal 1#1",
                    Offset = new[] { -6.0, 0, 4 },
                    Empty = true,
                }
            );
            Mast1 = Controller.Add(
                new FakePart
                {
                    Id = "Signal 1/Signal 1#2",
                    Offset = new[] { -6.0, 0, 4 },
                    Parent = Outer1,
                }
            );
            Gate1 = Controller.Add(
                new FakePart
                {
                    Id = "Signal 1/Signal 1/Wishbone#3",
                    Offset = new[] { -6.0, 3, 4 },
                    Parent = Mast1,
                }
            );
            Outer2 = Controller.Add(
                new FakePart
                {
                    Id = "Signal 2#4",
                    Offset = new[] { 6.0, 0, -4 },
                    Empty = true,
                }
            );
            Mast2 = Controller.Add(
                new FakePart
                {
                    Id = "Signal 2/Signal 2#5",
                    Offset = new[] { 6.0, 0, -4 },
                    Parent = Outer2,
                }
            );
            Bell = Controller.Add(new FakePart { Id = "Crossing Bell#6", Offset = new[] { 0.0, 0, 0 } });
            Pad1 = Controller.Add(new FakePart { Id = "Crossing Pad#7", Offset = new[] { 0.0, 0, -3 } });
            Pad2 = Controller.Add(new FakePart { Id = "Crossing Pad 2#8", Offset = new[] { 0.0, 0, 3 } });
            East = Controller.Add(
                new FakePart
                {
                    Id = "Track 1 East#9",
                    Offset = new[] { 0.0, 0, 0 },
                    Empty = true,
                }
            );
            Island = Controller.Add(
                new FakePart
                {
                    Id = "Track 1 Island#10",
                    Offset = new[] { 0.0, 0, 0 },
                    Empty = true,
                }
            );
            West = Controller.Add(
                new FakePart
                {
                    Id = "Track 1 West#11",
                    Offset = new[] { 0.0, 0, 0 },
                    Empty = true,
                }
            );
            Sign = Controller.Add(new FakePart { Id = "Whistle Sign E#12", Offset = new[] { 400.0, 0, 60 } });
            foreach (var kept in new[] { Pad1, Pad2, East, Island, West, Sign })
                World.Staying.Add(kept);
            Culler = new FakeCuller
            {
                Id = ".|Helpers.Culling.GameObjectCuller",
                Switcher = true,
                Radius = 30,
                Serialized = 30,
                Lists = { Outer1, Outer2 },
            };
            Controller.Cullers.Add(Culler);
            World.Objects[CrossingSetupTests.Crossing] = new List<object> { Controller };
            World.PartsAt[Mast1Path] = new List<object> { Mast1 };
            World.SetActive(Controller, true);
            World.Mutations = 0;
            NativeSpans = new[]
            {
                Crossings.Inner.Span("T1E", "Sold", 308, 550),
                Crossings.Inner.Span("T1I", "Sold", 292, 308),
                Crossings.Inner.Span("T1W", "Sold", 292, 50),
            };
            Crossing.Circuits.Add(new FakeCircuit { Spans = NativeSpans });
            Crossings.Of[Controller] = Crossing;
            Scene = new SceneCapabilities(() => World.Maps) { ModObjectWorld = new Builder(this) };
            Scene.Add(ExistingEquipmentScene.Masts(World, Holds));
            Scene.Add(new ChildObjects(World, Holds));
            Scene.Add(
                Coverage = new CrossingCoverageScene(Crossings, Capability.Unchecked, new WholeMove(World, Holds))
            );
            Engine = new PatchEngine(Scene);
        }

        public void Dispose()
        {
            Scene.Dispose();
            World.Dispose();
        }

        public double[] At(FakePart part) => NotNull(World.ObservePart(part).Part.Placement).Position;

        public double[] Facing(FakePart part) => NotNull(World.ObservePart(part).Part.Placement).Rotation;

        public double[] Root(FakeGroup? group = null) =>
            NotNull(World.Observe(group ?? Controller).Root.Placement).Position;

        public string Where(FakeGroup? group = null) =>
            "root="
            + N(Root(group))
            + "; "
            + String.Join("; ", (group ?? Controller).Parts.Select(p => p.Id + "=" + N(At(p))));

        public bool Together(double[] root, double degrees = 0, FakeGroup? group = null)
        {
            var turn = Turn.Yaw(degrees);
            var parts = (group ?? Controller).Parts;
            bool Stands(int index, double[] offset)
            {
                var t = Turn.Rotate(turn, offset);
                return Near(At(parts[index]), new[] { root[0] + t[0], root[1] + t[1], root[2] + t[2] })
                    && SameTurn(Facing(parts[index]), turn);
            }
            return Stands(1, new[] { -6.0, 0, 4 })
                && Stands(2, new[] { -6.0, 3, 4 })
                && Stands(4, new[] { 6.0, 0, -4 })
                && Stands(5, new[] { 0.0, 0, 0 });
        }

        public bool Kept(double[]? place = null, FakeGroup? group = null)
        {
            place = place ?? Home;
            var parts = (group ?? Controller).Parts;
            bool Stands(int index, double[] offset) =>
                Near(At(parts[index]), new[] { place[0] + offset[0], place[1] + offset[1], place[2] + offset[2] })
                && SameTurn(Facing(parts[index]), Identity);
            return Stands(6, new[] { 0.0, 0, -3 })
                && Stands(7, new[] { 0.0, 0, 3 })
                && Stands(8, new[] { 0.0, 0, 0 })
                && Stands(9, new[] { 0.0, 0, 0 })
                && Stands(10, new[] { 0.0, 0, 0 })
                && Stands(11, new[] { 400.0, 0, 60 });
        }

        public bool Triggers(string segment, double distance, FakeCrossing? crossing = null) =>
            Crossings.Inner.Detects(crossing ?? Crossing, segment, distance);

        public PatchEditingSession Session(out Store store, out NativeMapEditor editor, string? file = null)
        {
            store = new Store { Patch = file };
            editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            return session;
        }

        public FakeGroup? Copy(TargetIdentity made) =>
            World.Objects.TryGetValue(made.Path, out var found) && found.Count == 1 ? (FakeGroup)found[0] : null;
    }

    internal static void Run()
    {
        AWholeMoveCarriesMastsGatesAndBellAboutTheSetup();
        PadsSpansAndDetectionStayAfterAWholeMove();
        AMastWithItsOwnPlacementMovesWithTheSetup();
        AFollowingMastKeepsItsPlaceWhenTheSetupMoves();
        AMovedSetupKeepsItsCulling();
        RefusalsLeaveSceneAndFileUnchanged();
        AFailureAfterMutationRestoresTheSetup();
        HistorySaveReloadAndRemoval();
        ADuplicatedCrossingMovesAndRotatesAsAWhole();
        NoTwoPlacesShareDetection();
        APlaceAndItsDetectionAreOneStep();
        MissingDetectionIsAProblemWhateverIsShown();
        TheLastModFeatureStaysUntilACrossingHasDetection();
        foreach (var (native, made) in new[] { (false, false), (true, false), (false, true) })
            ACrossingWorksAtThePlaceOfEachModFeature(native, made);
        Console.WriteLine("PASS: crossing setups");
    }

    static void AWholeMoveCarriesMastsGatesAndBellAboutTheSetup()
    {
        foreach (
            var (name, place, degrees, mast1, gate1, mast2) in new[]
            {
                ("move", Shifted, 0.0, new[] { 1104.0, 10, 29 }, new[] { 1104.0, 13, 29 }, new[] { 1116.0, 10, 21 }),
                ("rotation", Home, 90.0, new[] { 1104.0, 10, 26 }, new[] { 1104.0, 13, 26 }, new[] { 1096.0, 10, 14 }),
            }
        )
        {
            var f = new Fixture();
            Assert(
                ApplyOne(f, Move("whole-" + name, place, Turn.Yaw(degrees))).Applied
                    && Near(f.Root(), place)
                    && Near(f.At(f.Mast1), mast1)
                    && Near(f.At(f.Gate1), gate1)
                    && Near(f.At(f.Mast2), mast2)
                    && Near(f.At(f.Bell), place)
                    && f.Together(place, degrees)
                    && f.Kept(),
                "A whole " + name + " carries masts, gate, and bell while stationary parts stay"
            );
        }
    }

    static void PadsSpansAndDetectionStayAfterAWholeMove()
    {
        var f = new Fixture();
        var session = f.Session(out _, out _);
        f.Pad1.Offset = new[] { -410.0, 0, -3 };
        f.East.Offset = new[] { 520.0, 0, 0 };
        var stationary = new[] { f.Pad1, f.Pad2, f.East, f.Island, f.West, f.Sign };
        var positions = stationary.Select(f.At).ToArray();
        bool StationaryPartsStay() =>
            stationary.Select(f.At).Zip(positions, (after, original) => Near(after, original)).All(same => same)
            && stationary.All(part => SameTurn(f.Facing(part), Identity));
        var before = session.Coverage(ControllerId()).Circuits.Single();
        Assert(f.Triggers("Sold", 300) && f.Triggers("Sold", 60) && f.Triggers("Sold", 540), "Initial detection works");
        Assert(
            session.Edit(ControllerId(), new Placement(Shifted, Quarter), null).Applied
                && f.Together(Shifted, 90)
                && StationaryPartsStay(),
            "Whole move leaves pads, spans, and whistle sign in place"
        );
        var after = session.Coverage(ControllerId()).Circuits.Single();
        Assert(
            after.Key == before.Key
                && after.Value.Kind == CircuitKind.Native
                && after.Value.SpanIdList().SequenceEqual(NativeSpanIds)
                && f.Crossing.Circuits.Single().Spans.SequenceEqual(f.NativeSpans)
                && f.NativeSpans.All(s => f.Crossings.Inner.Registered(s))
                && f.Crossings.Inner.Graph.Count == 3
                && f.Crossings.Inner.Mutations == 0
                && f.Triggers("Sold", 300)
                && f.Triggers("Sold", 60)
                && f.Triggers("Sold", 540)
                && !f.Triggers("Snew", 300),
            "Move leaves native detection unchanged"
        );
        Assert(
            session
                .AddDetection(
                    ControllerId(),
                    "siding",
                    CircuitCoverage.Added(Range("Snew", 308, 550), Range("Snew", 292, 308), Range("Snew", 292, 50))
                )
                .Applied
                && f.Triggers("Snew", 300)
                && f.Triggers("Sold", 300)
                && f.Together(Shifted, 90)
                && StationaryPartsStay(),
            "Added detection keeps moved setup"
        );
        Assert(
            session.Edit(ControllerId(), new Placement(Home, Identity), null).Applied
                && f.Together(Home)
                && StationaryPartsStay()
                && f.Triggers("Snew", 300)
                && f.Triggers("Sold", 300),
            "Moving back keeps added detection"
        );
    }

    static SpanRange Range(string segment, double from, double to) =>
        new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to));

    static void AMastWithItsOwnPlacementMovesWithTheSetup()
    {
        var f = new Fixture();
        var session = f.Session(out _, out _);
        var held = new[] { 1090.0, 10, 26 };
        Assert(
            session.Edit(Mast1Id, new Placement(held, Identity), null).Applied
                && session.Edit(ControllerId(), new Placement(Shifted, Quarter), null).Applied
                && Near(f.At(f.Mast1), new[] { 1116.0, 10, 35 })
                && SameTurn(f.Facing(f.Mast1), Quarter)
                && Near(f.At(f.Gate1), new[] { 1116.0, 13, 35 }),
            "Held mast and gate move and turn with setup"
        );
        var item = NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Children<JProperty>()
            .Select(p => (JObject)p.Value)
            .Single(m => (string?)NotNull(m["target"])["structure"] == ExistingEquipmentScene.MastStructure);
        Assert(
            Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), held)
                && Near(f.At(f.Mast2), new[] { 1106.0, 10, 19 })
                && SameTurn(f.Facing(f.Mast2), Quarter)
                && Near(f.At(f.Bell), Shifted)
                && f.Kept(),
            "File keeps relative mast placement while other parts move"
        );
    }

    static void AMovedSetupKeepsItsCulling()
    {
        var f = new Fixture();
        var far = new[] { 1500.0, 10, 20 };
        Assert(
            ApplyOne(f, Move("far", far)).Applied
                && Near(f.Culler.Registered, new[] { 500.0, 10, 20 })
                && f.Culler.Radius == 30
                && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 })
                && f.World.Native.Registered.Count == 0,
            "Setup culler follows far move"
        );
        var g = new Fixture();
        var session = g.Session(out _, out _);
        Assert(
            session.Edit(Mast1Id, new Placement(new[] { 1090.0, 10, 26 }, Identity), null).Applied
                && g.World.Native.Registered.Count == 0
                && session.Edit(ControllerId(), new Placement(far, Identity), null).Applied
                && Near(g.At(g.Mast1), new[] { 1490.0, 10, 26 })
                && g.World.Native.Registered.Count == 0,
            "Held inside-culler mast needs no own sphere"
        );
        var h = new Fixture();
        var edits = h.Session(out _, out _);
        Assert(
            edits.Edit(Mast1Id, new Placement(new[] { 1150.0, 10, 20 }, Identity), null).Applied
                && h.World.Native.Registered.Count == 1
                && h.World.Native.Registered[0].Owner == h.Mast1
                && !h.Culler.Lists.Contains(h.Outer1)
                && h.Culler.Lists.Contains(h.Outer2),
            "Held outside-culler mast gets own sphere"
        );
        Assert(
            edits.Edit(ControllerId(), new Placement(far, Identity), null).Applied
                && Near(h.At(h.Mast1), new[] { 1550.0, 10, 20 })
                && h.World.Native.Registered.Count == 1
                && h.World.Native.Registered[0].Owner == h.Mast1,
            "Own sphere follows setup move"
        );
    }

    static void AFollowingMastKeepsItsPlaceWhenTheSetupMoves()
    {
        var f = new Fixture();
        var tracks = new FakeTrackPoses(new TrackPose(new[] { 1090.0, 10, 26 }, Identity));
        f.Scene.Tracks = tracks;
        var session = f.Session(out _, out _);
        Assert(
            session.Follow(Mast1Id, FollowAnchor.At(new TrackLocation("S1", "a", 10))).Applied,
            "Mast follows track"
        );
        var mast = f.At(f.Mast1);
        var moved = session.Edit(ControllerId(), new Placement(Shifted, Identity), null);
        Assert(
            moved.Applied && Near(f.At(f.Mast1), mast) && Near(f.At(f.Mast2), new[] { 1116.0, 10, 21 }),
            "Following mast stays at its track while the setup moves: " + moved.Error
        );
        tracks.DefaultPose = new TrackPose(new[] { 1095.0, 10, 26 }, Identity);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(f.At(f.Mast1), new[] { mast[0] + 5, mast[1], mast[2] }),
            "Following mast follows its track after the setup move"
        );
    }

    static void RefusalsLeaveSceneAndFileUnchanged()
    {
        var f = new Fixture();
        f.Scene.Tracks = new FakeTrackPoses(new TrackPose(new[] { 1200.0, 10, 20 }, new[] { 0.0, 0, 0, 1 }));
        var following =
            $"\"follow\":{{\"target\":{{\"scene\":\"{SceneName}\",\"path\":\"{Crossing}\",\"component\":\"{CrossingCoverageScene.ComponentType}\",\"structure\":\"{CrossingCoverageScene.Structure}\"}},{FollowingPlacementJson(TrackLocationAnchor("Sold"), "[2,0,0]")},\"dependsOn\":[]}}";
        var off = ApplyOne(f, Move("off", null, active: false));
        Assert(
            !off.Applied
                && off.Failure == FailureKind.Refused
                && off.RefusalCode == RefusalCode.CrossingNoActivity
                && f.World.Mutations == 0
                && f.Together(Home)
                && f.Controller.Active,
            "Controller activity refused with its code"
        );
        var follows = ApplyOne(f, following);
        Assert(
            follows.Applied && f.Together(new[] { 1202.0, 10, 20 }) && f.Controller.Active,
            "Following placement moves the whole setup to its track"
        );
        var g = new Fixture();
        g.World.Refused = Refusal.Custom(
            "The game's ground mask members are unavailable, so you can't move, enable, or disable this group or its parts."
        );
        var session = g.Session(out _, out var editor);
        var text = session.ScenePatchFileText;
        var refused = session.Edit(ControllerId(), new Placement(Shifted, Identity), null);
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && g.World.Mutations == 0
                && session.ScenePatchFileText == text
                && !editor.CanUndo,
            "World-refused move changes neither scene nor file"
        );
        var h = new Fixture();
        h.World.Refused = new Refusal(RefusalCode.Members, "The game's ground mask members are unavailable.");
        var applied = ApplyOne(h, Move("move-setup", Shifted));
        Assert(
            !applied.Applied
                && applied.Failure == FailureKind.Refused
                && applied.RefusalCode == RefusalCode.Members
                && h.World.Mutations == 0
                && h.Together(Home),
            "World-refused setup move keeps its refusal code: " + applied.RefusalCode + " " + applied.Error
        );
    }

    static void AFailureAfterMutationRestoresTheSetup()
    {
        foreach (
            var inject in new Action<FakeGroupWorld>[]
            {
                w => w.ThrowAfterPlacement = true,
                w => w.LeavePartBehind = true,
                w => w.ThrowAfterPartPlacement = true,
                w => w.SkipCullingRefresh = true,
            }
        )
        {
            var f = new Fixture();
            inject(f.World);
            var outcome = ApplyOne(f, Move("move-setup", new[] { 1500.0, 10, 20 }, Quarter));
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Near(f.Root(), Home)
                    && f.Together(Home)
                    && f.Kept()
                    && f.World.Native.Registered.Count == 0
                    && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 })
                    && Near(f.Culler.Registered, new[] { 100.0, 10, 20 })
                    && f.Triggers("Sold", 300)
                    && f.Crossings.Inner.Mutations == 0,
                "Failure restores setup, culling, and detection"
            );
        }
        var kept = new Fixture();
        kept.World.LeavePartBehind = kept.World.KeepPartBehind = true;
        var stuck = ApplyOne(kept, Move("move-setup", Shifted));
        Assert(
            !stuck.Applied && stuck.Failure == FailureKind.IncompleteCleanup && stuck.Remaining.Count > 0,
            "Incomplete cleanup reported"
        );
    }

    static void HistorySaveReloadAndRemoval()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        Assert(
            session.Edit(ControllerId(), new Placement(Shifted, Identity), null).Applied
                && session.Edit(ControllerId(), new Placement(Shifted, Quarter), null).Applied,
            "Move and rotation apply"
        );
        editor.Undo();
        Assert(f.Together(Shifted) && f.Kept(), "Undo reverts rotation");
        editor.Undo();
        Assert(Near(f.Root(), Home) && f.Together(Home) && f.Kept(), "Undo reverts move");
        editor.Redo();
        editor.Redo();
        Assert(f.Together(Shifted, 90) && f.Kept() && editor.Save() == null, "Redo reapplies both and saves");
        var item = (JObject)
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value;
        Assert(
            (string?)NotNull(item["target"])["structure"] == CrossingCoverageScene.Structure
                && (string?)NotNull(item["target"])["path"] == Crossing
                && (string?)NotNull(item["placement"])["mode"] == "fixed"
                && item["active"] == null
                && item["relationships"] == null
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), Shifted),
            "File stores fixed placement only"
        );
        var fresh = new Fixture();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && fresh.Together(Shifted, 90)
                && fresh.Kept()
                && fresh.Triggers("Sold", 300),
            "Reload reproduces whole move"
        );
        var first = fresh.Where();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && fresh.Where() == first
                && fresh.Controller.Parts.Count == 12,
            "Repeat apply is idempotent"
        );
        fresh.World.Origin = 1010;
        Assert(
            new PatchEngine(Later(fresh)).Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && Near(fresh.Root(), Shifted),
            "Different origin reaches same map placement"
        );
        Assert(
            session.Remove(ControllerId()).Applied
                && Near(f.Root(), Home)
                && f.Together(Home)
                && f.Kept()
                && f.Triggers("Sold", 300),
            "Remove restores scene placement"
        );
    }

    static SceneCapabilities Later(Fixture f)
    {
        var scene = new SceneCapabilities(() => f.World.Maps);
        scene.Add(ExistingEquipmentScene.Masts(f.World, f.Holds));
        scene.Add(new CrossingCoverageScene(f.Crossings, Capability.Unchecked, new WholeMove(f.World, f.Holds)));
        return scene;
    }

    static readonly string[] DetectedTracks = { "Sold", "Snew", "Sspur" };
    static readonly ModFeature[] Yard =  { FeatureInstanceTests.Yard },
        Depot =  { FeatureInstanceTests.Depot };

    static CircuitCoverage Siding(string segment) =>
        CircuitCoverage.Added(Range(segment, 308, 550), Range(segment, 292, 308), Range(segment, 292, 50));

    static void Done(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);

    static readonly double[] AtYard = { 1140.0, 10, 20 };

    sealed class Variants : IDisposable
    {
        readonly Fixture f = new();
        readonly PatchEditingSession session;
        public readonly NativeMapEditor Editor;
        public readonly TargetIdentity Crossing = ControllerId();

        public Variants(bool made = false, string? file = null)
        {
            if (file != null)
                f.Engine.Apply(file, "author/pack");
            session = f.Session(out _, out Editor, file);
            session.UseModFeatures(
                ModFeatureCatalogue.Read(
                    "{\"settings\":[{\"key\":\"yard\",\"label\":\"Yard\",\"type\":\"bool\"},{\"key\":\"depot\",\"label\":\"Depot\",\"type\":\"bool\"}]}",
                    "author/pack"
                )
            );
            if (!made)
                return;
            var copy = session.PlaceModObject(ControllerId(), new Placement(new[] { 1400.0, 10, 20 }, Identity));
            Done(copy, "A crossing that the mod makes");
            Crossing = NotNull(copy.Target);
        }

        public void Dispose() => f.Dispose();

        public void Add(ModFeature[] feature) => Done(session.AddModFeature(Crossing, feature[0]), "Add a mod feature");

        public Outcome Remove(ModFeature[] feature) => session.RemoveModFeatures(Crossing, feature);

        public void Choose(ModFeature[] features) => Done(session.ChooseModFeatures(Crossing, features), "Choose");

        public void Move(double[] to) => Done(session.Edit(Crossing, new Placement(to, Identity), null), "Move");

        public void Detect(string segment) =>
            Done(session.AddDetection(Crossing, segment.ToLowerInvariant(), Siding(segment)), "Add detection");

        FakeGroup Group => Crossing.Path == ControllerId().Path ? f.Controller : NotNull(f.Copy(Crossing));

        public double[] Place => f.Root(Group);

        public string Detected =>
            String.Join(" ", DetectedTracks.Where(track => f.Triggers(track, 300, f.Crossings.Of[Group])));

        public string[] Problems =>
            session
                .Problems(ListedProblemTests.Seen(Crossing, true))
                .Where(problem => problem.Kind == InspectionProblemKind.CrossingDetection)
                .Select(problem => problem.Text)
                .ToArray();

        public bool Redraws(string problem) => session.ProblemStamp().Contains(problem);

        public Variants Reopened() => new(file: session.ScenePatchFileText);
    }

    static void NoTwoPlacesShareDetection()
    {
        var cases = new (string Name, Action<Variants> Edit, string Yard, string Depot)[]
        {
            (
                "the second one moves from the shared place",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Move(Shifted);
                },
                "Sold",
                ""
            ),
            (
                "with more detection for it at the shared place",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Detect("Sspur");
                    v.Move(Shifted);
                },
                "Sold",
                ""
            ),
            (
                "the first one moves from the shared place",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Choose(Yard);
                    v.Move(AtYard);
                },
                "Sold",
                ""
            ),
            (
                "the first one moves with more detection",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Choose(Yard);
                    v.Detect("Sspur");
                    v.Move(AtYard);
                },
                "Sold Sspur",
                ""
            ),
            (
                "the first one moves, and the second one has detection of its own",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Detect("Snew");
                    v.Choose(Yard);
                    v.Move(AtYard);
                },
                "Sold",
                "Snew"
            ),
            (
                "the second one is added from the base mod",
                v =>
                {
                    v.Add(Yard);
                    v.Move(AtYard);
                    v.Choose(Array.Empty<ModFeature>());
                    v.Add(Depot);
                },
                "Sold",
                ""
            ),
            (
                "the second one is added from the base mod and moves",
                v =>
                {
                    v.Add(Yard);
                    v.Move(AtYard);
                    v.Choose(Array.Empty<ModFeature>());
                    v.Add(Depot);
                    v.Move(Shifted);
                },
                "Sold",
                ""
            ),
            (
                "the second one is added from the base mod at the place of the first one, and moves",
                v =>
                {
                    v.Add(Yard);
                    v.Choose(Array.Empty<ModFeature>());
                    v.Add(Depot);
                    v.Move(Shifted);
                },
                "Sold",
                ""
            ),
            (
                "the second one moves again after detection is set for it",
                v =>
                {
                    v.Add(Yard);
                    v.Add(Depot);
                    v.Move(Shifted);
                    v.Detect("Snew");
                    v.Move(AtYard);
                },
                "Sold",
                "Snew"
            ),
        };
        foreach (var (name, edit, yard, depot) in cases)
        {
            using var v = new Variants();
            edit(v);
            v.Choose(Yard);
            var atYard = v.Detected;
            v.Choose(Depot);
            Assert((atYard, v.Detected) == (yard, depot), "Detection, " + name + ": " + atYard + " and " + v.Detected);
        }
    }

    static void APlaceAndItsDetectionAreOneStep()
    {
        using var v = new Variants();
        v.Add(Yard);
        v.Add(Depot);
        v.Move(Shifted);
        v.Editor.Undo();
        Assert(Near(v.Place, Home) && v.Detected == "Sold", "One Undo takes back the place and the detection");
        v.Editor.Redo();
        Assert(Near(v.Place, Shifted) && v.Detected == "", "Redo repeats both");
    }

    static void MissingDetectionIsAProblemWhateverIsShown()
    {
        foreach (var made in new[] { false, true })
        {
            using var v = new Variants(made);
            v.Add(Yard);
            if (made)
                v.Detect("Sspur");
            v.Add(Depot);
            Assert(v.Problems.Length == 0, "A shared variant with detection is no problem");
            v.Move(Shifted);
            Assert(v.Problems.Length == 0, "The crossing on the map gives the problem of the variant that is shown");
            v.Choose(Yard);
            void ForDepot(Variants shown, string when) =>
                Assert(
                    shown.Problems is [var problem] && problem.Contains("Depot") && shown.Redraws(problem),
                    when + ": " + String.Join(" | ", shown.Problems)
                );
            ForDepot(v, "The variant that isn't shown has no detection");
            if (!made)
            {
                v.Choose(Array.Empty<ModFeature>());
                ForDepot(v, "Also with the base mod shown");
                using var next = v.Reopened();
                ForDepot(next, "Also after opening the map again");
            }
            v.Choose(Depot);
            v.Detect("Snew");
            v.Choose(Yard);
            Assert(v.Problems.Length == 0, "With detection the problem is gone: " + String.Join(" | ", v.Problems));
        }
    }

    static void TheLastModFeatureStaysUntilACrossingHasDetection()
    {
        using var v = new Variants();
        v.Add(Yard);
        v.Add(Depot);
        v.Move(Shifted);
        Done(v.Remove(Yard), "Remove the first mod feature");
        var refused = v.Remove(Depot);
        Assert(
            refused is { Applied: false, Failure: FailureKind.Refused } && Near(v.Place, Shifted),
            "A change that always applies needs detection: " + refused.Error
        );
        v.Detect("Snew");
        Done(v.Remove(Depot), "Remove the last mod feature");
        Assert(Near(v.Place, Shifted) && v.Detected == "Snew", "The change always applies, with its detection");
        using var made = new Variants(made: true);
        made.Add(Yard);
        Done(made.Remove(Yard), "A crossing that the mod makes always applies without detection too");
    }

    static void ACrossingWorksAtThePlaceOfEachModFeature(bool native, bool made)
    {
        using var f = new Fixture();
        var session = f.Session(out _, out _);
        var start = made ? new[] { 1400.0, 10, 20 } : Home;
        var crossing = ControllerId();
        if (made)
        {
            var copy = session.PlaceModObject(ControllerId(), new Placement(start, Identity));
            Done(copy, "A crossing that the mod makes");
            crossing = NotNull(copy.Target);
        }
        TargetIdentity AddMast(double[] offset, params ModFeature[] features)
        {
            var at = start.Zip(offset, (x, y) => x + y).ToArray();
            var placed = session.PlaceModObject(Mast1Id, new Placement(at, Identity));
            Done(placed, "Duplicate a mast");
            var mast = NotNull(placed.Target);
            foreach (var feature in features)
                Done(session.AddModFeature(mast, feature), "Tie the mast");
            return mast;
        }
        double[] shared =  { -12, 0, 6 },
            forYard =  { 14, 0, 2 },
            forDepot =  { 9, 0, -7 };
        var sharedMast = AddMast(shared);
        Done(
            session.Edit(
                new TargetIdentity(
                    sharedMast.Scene,
                    sharedMast.Path + "/Lamp",
                    ChildObjects.ComponentType,
                    ChildObjects.Structure
                ),
                null,
                false
            ),
            "Disable a child object of the mast"
        );
        AddMast(forYard, Yard);
        AddMast(forDepot, Depot);
        Done(session.AddModFeature(crossing, Yard[0]), "First mod feature");
        Done(session.AddModFeature(crossing, Depot[0]), "Second mod feature");
        Done(session.Edit(crossing, new Placement(Shifted, Quarter), null), "Place for the depot");
        Done(session.AddDetection(crossing, "siding", Siding("Snew")), "Detection for the depot");
        Done(session.ChooseModFeatures(crossing, Yard), "Choose the yard");
        Done(session.Edit(crossing, new Placement(AtYard, Identity), null), "Place for the yard");
        var yardTrack = native ? "Sold" : "Sspur";
        if (made)
            Done(session.AddDetection(crossing, "siding", Siding("Sspur")), "Detection for the yard");
        else if (!native)
            Done(
                session.Cover(
                    ControllerId(),
                    "T1I",
                    CircuitCoverage.Tracks(Range("Sspur", 308, 550), Range("Sspur", 292, 308), Range("Sspur", 292, 50))
                ),
                "Detection for the yard"
            );
        if (!made)
            Done(session.Edit(Mast1Id, new Placement(new[] { 1130.0, 10, 20 }, Identity), null), "Move a mast");
        var file = session.ScenePatchFileText;
        foreach (
            var (on, places) in new (ModFeature[] On, (double[] Place, string Track)[] Expected)[]
            {
                (Array.Empty<ModFeature>(), made ? Array.Empty<(double[], string)>() : new[] { (Home, "Sold") }),
                (Yard, new[] { (AtYard, yardTrack) }),
                (Depot, new[] { (Shifted, "Snew") }),
                (Yard.Concat(Depot).ToArray(), new[] { (AtYard, yardTrack), (Shifted, "Snew") }),
            }
        )
        {
            var expected = made ? places.Prepend((Home, "Sold")).ToArray() : places;
            using var next = new Fixture();
            var played = RuntimeRuns.InPlay(next.Engine, file, on);
            Assert(
                played.Outcomes.Values.All(outcome => outcome.Applied) && next.Crossings.Of.Count == expected.Length,
                "One crossing for each place: " + String.Join(" ", played.Outcomes.Values.Select(o => o.Error))
            );
            var additions = next
                .Crossings.Of.Values.SelectMany(standing => standing.Circuits)
                .Select(circuit => circuit.Addition)
                .Where(addition => addition != null)
                .ToArray();
            Assert(
                additions.Distinct().Count() == additions.Length,
                "No two crossings share the ID of an addition: " + String.Join(" ", additions)
            );
            foreach (var (place, track) in expected)
            {
                var (group, standing) = next.Crossings.Of.Single(pair => Near(next.Root((FakeGroup)pair.Key), place));
                var turn = place == Shifted ? Quarter : Identity;
                double[] Beside(double[] offset) => Turn.Rotate(turn, offset).Zip(place, (x, y) => x + y).ToArray();
                var mast = next.At(((FakeGroup)group).Parts[1]);
                Assert(
                    DetectedTracks.All(other => next.Triggers(other, 300, standing) == (other == track)),
                    "A train on " + track + " works only the crossing at its own place"
                );
                Assert(
                    Near(mast, Beside(made ? new[] { -6.0, 0, 4 } : new[] { -10.0, 0, 0 })),
                    "A moved mast stands in the same way at each place: " + N(mast)
                );
                var added = ((FakeGroup)group)
                    .Parts.Where(part => ModObjects.IsRootPath(part.Id) && part.Parent == null)
                    .ToArray();
                var wanted =
                    made && place == Home ? Array.Empty<double[]>()
                    : place == AtYard ? new[] { shared, forYard }
                    : place == Shifted ? new[] { shared, forDepot }
                    : new[] { shared };
                Assert(
                    added.Length == wanted.Length
                        && wanted.All(offset =>
                            added.Count(part =>
                                Near(next.At(part), Beside(offset)) && SameTurn(next.Facing(part), turn)
                            ) == 1
                        ),
                    "A mast that the mod added stands at each place of its own mod features, not "
                        + String.Join(" and ", added.Select(part => N(next.At(part))))
                );
                Assert(
                    added.All(part =>
                        next.World.ObservePart(
                            ((FakeGroup)group).Parts.Single(child => child.Parent == part)
                        ).Part.Active != Near(next.At(part), Beside(shared))
                    ),
                    "The child object of the shared mast is disabled at each place"
                );
            }
            RuntimeRuns.InPlay(next.Engine, file);
            Assert(
                next.Crossings.Of.Count == 1
                    && next.Controller.Parts.Count(part => ModObjects.IsRootPath(part.Id) && part.Parent == null)
                        == (made ? 0 : 1)
                    && next.World.PartsAt.Keys.Count(ModObjects.IsRootPath) == (made ? 0 : 1),
                "With every mod feature off, no crossing or mast of a mod feature is left"
            );
        }
    }

    static void ADuplicatedCrossingMovesAndRotatesAsAWhole()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        var built = new[] { 5200.0, 14, 5900 };
        var moved = new[] { 5230.0, 14, 5910 };
        var placed = session.PlaceModObject(ControllerId(), new Placement(built, Identity));
        Assert(placed.Applied && ModObjects.IsRootPath(NotNull(placed.Target).Path), "Crossing duplicated");
        var copy = f.Copy(NotNull(placed.Target));
        Assert(copy != null && f.Together(built, 0, copy) && f.Kept(built, copy), "Duplicate placed at target");
        Assert(
            session.Edit(NotNull(placed.Target), new Placement(moved, Identity), null).Applied
                && Near(f.Root(copy), moved)
                && f.Together(moved, 0, copy)
                && f.Kept(built, copy),
            "Duplicate moves while pads stay"
        );
        Assert(
            session.Edit(NotNull(placed.Target), new Placement(moved, Quarter), null).Applied
                && f.Together(moved, 90, copy)
                && f.Kept(built, copy)
                && Near(f.Root(), Home)
                && f.Together(Home)
                && f.Kept()
                && f.Triggers("Sold", 300),
            "Duplicate rotates without touching source"
        );
        editor.Undo();
        editor.Undo();
        Assert(f.Together(built, 0, copy) && f.Kept(built, copy), "Undo returns duplicate");
        editor.Redo();
        editor.Redo();
        var item = NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Properties()
            .Select(p => (JObject)p.Value)
            .Single(v => (string?)NotNull(v["target"])["path"] == NotNull(placed.Target).Path);
        Assert(
            (string?)NotNull(item["source"])["path"] == Crossing
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), moved)
                && editor.Save() == null,
            "File saves duplicate move"
        );
        var fresh = new Fixture();
        var reload = fresh.Engine.Apply(NotNull(store.Patch), "author/pack");
        var loaded = fresh.Copy(NotNull(placed.Target));
        Assert(
            reload.Error == null
                && reload.Outcomes.Values.All(o => o.Applied)
                && loaded != null
                && fresh.Together(moved, 90, loaded)
                && fresh.Together(Home),
            "Reload rebuilds moved duplicate"
        );
    }
}
