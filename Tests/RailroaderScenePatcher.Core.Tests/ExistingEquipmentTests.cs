// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ExistingEquipmentTests
{
    const string SceneName = "BushnellWhittier-MapManager",
        Crossing = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
    const string Mast1Path = Crossing + "/Signal 1/Signal 1",
        Mast2Path = Crossing + "/Signal 2/Signal 2",
        BellPath = Crossing + "/Crossing Bell";
    static readonly double[] Identity =  { 0, 0, 0, 1 },
        Near1 =  { 1090, 10, 26 },
        Far =  { 1400, 10, 20 },
        Quarter = Turn.Yaw(90);
    static readonly string[] MastKeys = { "lights", "gates" };
    static readonly TargetIdentity BellId = new TargetIdentity(
        SceneName,
        BellPath,
        ExistingEquipmentScene.BellComponent,
        ExistingEquipmentScene.BellStructure
    );

    static TargetIdentity MastId(string path = Mast1Path) =>
        new TargetIdentity(SceneName, path, ExistingEquipmentScene.MastComponent, ExistingEquipmentScene.MastStructure);

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(
        string id,
        string path,
        string component,
        string structure,
        double[]? position = null,
        double[]? rotation = null,
        bool? active = null
    ) =>
        $"\"{id}\":{{\"target\":{{\"scene\":\"{SceneName}\",\"path\":\"{path}\",\"component\":\"{component}\",\"structure\":\"{structure}\"}}"
        + (position == null ? "" : "," + FixedPlacement(position, rotation))
        + (active == null ? "" : ",\"active\":" + (active.Value ? "true" : "false"))
        + ",\"dependsOn\":[]}";

    static string Mast(
        string id,
        string path = Mast1Path,
        double[]? position = null,
        double[]? rotation = null,
        bool? active = null
    ) =>
        Mod(
            id,
            path,
            ExistingEquipmentScene.MastComponent,
            ExistingEquipmentScene.MastStructure,
            position,
            rotation,
            active
        );

    static string Bell(string id, double[]? position = null, double[]? rotation = null, bool? active = null) =>
        Mod(
            id,
            BellPath,
            ExistingEquipmentScene.BellComponent,
            ExistingEquipmentScene.BellStructure,
            position,
            rotation,
            active
        );

    internal sealed class Fixture : FakeInspectionScene, IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public FakeGroup Controller;
        public FakePart Outer1,
            Mast1,
            Gate1,
            Outer2,
            Mast2,
            Bell;
        public FakeCuller Culler;
        public readonly PartHolds Holds = new PartHolds();
        public readonly SceneCapabilities Scene;
        public readonly PatchEngine Engine;

        public Fixture()
        {
            Build();
            Scene = new SceneCapabilities(() => World.Maps, this);
            Scene.Add(ExistingEquipmentScene.Masts(World, Holds));
            Scene.Add(ExistingEquipmentScene.Bells(World, Holds));
            Engine = new PatchEngine(Scene);
        }

        public void Dispose()
        {
            Scene.Dispose();
            World.Dispose();
        }

        [MemberNotNull(
            nameof(Controller),
            nameof(Outer1),
            nameof(Mast1),
            nameof(Gate1),
            nameof(Outer2),
            nameof(Mast2),
            nameof(Bell),
            nameof(Culler)
        )]
        void Build()
        {
            Controller = new FakeGroup();
            Controller.Parts.Clear();
            Controller.Cullers.Clear();
            Controller.RootCulling = null;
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
            Culler = new FakeCuller
            {
                Id = ".|Helpers.Culling.GameObjectCuller",
                Switcher = true,
                Radius = 30,
                Serialized = 30,
                Lists = { Outer1, Outer2 },
            };
            Controller.Cullers.Add(Culler);
            World.Objects[Crossing] = new List<object> { Controller };
            foreach (var (path, part) in new[] { (Mast1Path, Mast1), (Mast2Path, Mast2), (BellPath, Bell) })
                World.PartsAt[path] = new List<object> { part };
            World.SetActive(Controller, true);
            World.Mutations = 0;
        }

        public void Rejoin()
        {
            World.Native.Unloading = true;
            World.Culling.Unload();
            World.Native.Registered.Clear();
            World.Objects.Clear();
            World.PartsAt.Clear();
            World.Native.Unloading = false;
            Build();
        }

        public override IEnumerable<string> MapIds => World.Maps;

        public override IEnumerable<SceneObservation> Discover() => World.PartsAt.Select(pair => Of(pair.Value[0]));

        SceneObservation Of(object handle)
        {
            var part = (FakePart)handle;
            var state = World.ObservePart(part).Part;
            var path = World.PartsAt.Single(p => p.Value.Contains(part)).Key;
            var bell = part == Bell;
            return new SceneObservation(
                part,
                new TargetIdentity(
                    SceneName,
                    path,
                    bell ? ExistingEquipmentScene.BellComponent : ExistingEquipmentScene.MastComponent,
                    bell ? ExistingEquipmentScene.BellStructure : ExistingEquipmentScene.MastStructure
                ),
                bell ? FamilyId.CrossingBell : FamilyId.CrossingMast,
                state.Active == true,
                NotNull(state.Placement).Position,
                NotNull(state.Placement).Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "equipment"
            );
        }

        public override SceneObservation Observe(object handle, TargetIdentity identity) => Of(handle);

        public override IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) =>
            new[] { Of(handle) };

        public override bool Present(object handle) => true;

        public Placement MapOf(FakePart part) =>
            World.ObservePart(part).Part.Placement ?? throw new InvalidOperationException("The fake has no placement");
    }

    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;

    static string Where(Fixture f) =>
        String.Join(
            "; ",
            f.Controller.Parts.Select(p => p.Id + "=" + N(f.MapOf(p).Position.Select(v => Math.Round(v, 3))))
        );

    static (Store, NativeMapEditor, PatchEditingSession) Session(Fixture f, Store? store = null)
    {
        store = store ?? new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        return (store, mapEditor, session);
    }

    static Outcome Apply(Fixture f, params string[] items) => f.Engine.Apply(Doc(items)).Outcomes.Values.Single();

    public static void Run()
    {
        MastDuplicateUsesNearestControllerAtTheLimit();
        MastDuplicateWaitsForAnExplicitTieChoice();
        MovingADuplicatedMastKeepsItsDestination();
        AMastStandsAtItsCrossingForEachModFeature();
        MastMovesAndTurnsWithItsGate();
        BellMovesOnItsOwn();
        EnabledIsItsOwnOperation();
        MovedMastKeepsItsOwnCulling();
        DisabledFarMastNeedsNoCulling();
        FollowingPlacementApplies();
        ActivityThatACullerSwitchesIsRefused();
        GroupDrivenActivityAndTheExplicitDisable();
        RefusalsLeaveSceneAndFileUnchanged();
        FailureAfterMutationRestoresEquipmentAndCulling();
        HistorySaveReloadAndRemoval();
        RepeatedApplicationAccumulatesNothing();
        RejoinAppliesOnceToTheRebuiltCrossing();
        PatternsNameWhyEquipmentDoesNotConform();
        Assert(
            ExistingEquipmentScene.MastStructure == "existing-crossing-mast-v1"
                && ExistingEquipmentScene.BellStructure == "existing-crossing-bell-v1",
            "Structure names match"
        );
        AMastCopyStillDuplicatesFromItsNativeMastAfterReentry();
        Console.WriteLine(
            "PASS: existing crossing equipment: mast and bell placement, rotation and Enabled, own culling, refusal, restoration, history, save, reload and removal"
        );
    }

    static void MastDuplicateWaitsForAnExplicitTieChoice()
    {
        var f = new Fixture();
        var world = new MastCopyWorld(f);
        f.Controller.Position[0] += 120;
        var (_, _, session) = Session(f);
        Assert(
            session.MastControllersAt(new Placement(new[] { 1310.006, 10, 20 }, Identity)).Count == 1,
            "12 mm difference selects one controller"
        );
        var tie = new Placement(new[] { 1310.00146, 10, 20 }, Identity);
        var nearest = session.MastControllersAt(tie);
        var other = nearest.Single(id => id.Path == MastCopyWorld.OtherPath);
        var unchosen = session.PlaceModObject(MastId(), tie);
        Assert(
            nearest.Count == 2
                && !unchosen.Applied
                && unchosen.Failure == FailureKind.Refused
                && world.Copies.Count == 0
                && session.ModificationCount == 0,
            "Tie waits for explicit controller choice"
        );
        world.Other.Position[0] += 350;
        var changed = session.PlaceModObject(MastId(), tie, mastController: other);
        Assert(
            !changed.Applied
                && changed.Failure == FailureKind.Refused
                && world.Copies.Count == 0
                && session.ModificationCount == 0,
            "A chosen controller that is no longer nearest is refused"
        );
        world.Other.Position[0] -= 350;
        var chosen = session.PlaceModObject(MastId(), tie, mastController: other);
        Assert(
            chosen.Applied && world.Copies.Single().Value.Group == world.Other,
            "The mast lands on the chosen controller"
        );
    }

    static void MastDuplicateUsesNearestControllerAtTheLimit()
    {
        var f = new Fixture();
        var world = new MastCopyWorld(f);
        var (store, history, session) = Session(f);
        f.Controller.Position[0] += 250;
        var nearest = session.MastControllersAt(new Placement(new double[] { 1390, 10, 20 }, Identity));
        Assert(nearest.Count == 1 && nearest[0].Path == MastCopyWorld.OtherPath, "Closer controller wins");
        var tooFar = session.PlaceModObject(MastId(), new Placement(new[] { 1500.001, 10, 20 }, Identity));
        Assert(!tooFar.Applied && tooFar.Failure == FailureKind.Refused, "Mast beyond 100 m refused");
        var placed = session.PlaceModObject(MastId(), new Placement(new double[] { 1500, 10, 20 }, Identity));
        Assert(
            placed.Applied
                && world.Copies.Count == 1
                && world.Copies.Single().Value.Group == world.Other
                && Near(f.MapOf((FakePart)NotNull(placed.ResolvedTarget)).Position, new double[] { 1500, 10, 20 }),
            "Mast placed 100 m away joins nearest controller"
        );
        Assert(
            (string?)
                NotNull(
                    NotNull(
                        NotNull(
                            NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).First
                        ).First
                    )["destinationController"]
                )["path"] == MastCopyWorld.OtherPath,
            "File records destinationController"
        );
        history.Undo();
        Assert(world.Copies.Count == 0, "Undo removes mast copy");
        world.Other.Position[0] += 20;
        f.Controller.Position[0] += 290;
        history.Redo();
        Assert(
            world.Copies.Count == 1 && world.Copies.Single().Value.Group == world.Other,
            "Redo uses recorded controller"
        );
        var fresh = new Fixture();
        var reload = new MastCopyWorld(fresh);
        fresh.Controller.Position[0] += 380;
        Assert(
            history.Save() == null
                && fresh.Engine.Apply(NotNull(store.Patch), session.ScenePatchFileKey).Outcomes.Values.Single().Applied
                && reload.Copies.Count == 1
                && reload.Copies.Single().Value.Group == reload.Other,
            "Reload uses recorded controller"
        );
        fresh.Engine.Apply(NotNull(store.Patch), session.ScenePatchFileKey);
        Assert(reload.Copies.Count == 1, "Repeat load keeps one mast copy");
    }

    static void AMastStandsAtItsCrossingForEachModFeature()
    {
        var f = new Fixture();
        var world = new MastCopyWorld(f);
        static string Variant(string key, string features, double[] position) =>
            Mast(key, position: position)
                .Replace(
                    ",\"dependsOn\"",
                    ",\"modFeatures\":[" + features + "],\"dependsOn\"",
                    StringComparison.Ordinal
                );
        var result = RuntimeRuns.InPlay(
            f.Engine,
            Doc(
                Variant("mast", FeatureInstanceTests.YardItem, new[] { 1095.0, 10, 24 }),
                Variant("mast-2", FeatureInstanceTests.DepotItem, Near1)
            ),
            FeatureInstanceTests.Yard,
            FeatureInstanceTests.Depot
        );
        Assert(
            result.Outcomes.Count == 2
                && result.Outcomes.Values.All(outcome => outcome.Applied)
                && world.Copies.Single().Value.Group == f.Controller
                && Near(f.MapOf(world.Copies.Single().Value).Position, new[] { 1095.0, 10, 24 })
                && Near(f.MapOf(f.Mast1).Position, Near1),
            "A mast belongs to its own crossing at both places: "
                + String.Join(" ", result.Outcomes.Values.Select(outcome => outcome.Error))
        );
    }

    static void MovingADuplicatedMastKeepsItsDestination()
    {
        var f = new Fixture();
        var world = new MastCopyWorld(f);
        var (_, _, session) = Session(f);
        var placed = session.PlaceModObject(MastId(), new Placement(new[] { 1490.0, 10, 20 }, Identity));
        Assert(placed.Applied && world.Copies.Single().Value.Group == world.Other, "Placed mast joins other crossing");
        var newPosition = new[] { 1080.0, 10, 20 };
        Assert(
            session.Edit(NotNull(placed.Target), new Placement(newPosition, Quarter), null).Applied
                && world.Copies.Single().Value.Group == world.Other
                && Near(f.MapOf(world.Copies.Single().Value).Position, newPosition),
            "Moved mast keeps destination controller"
        );
        Assert(
            (string?)
                NotNull(
                    NotNull(
                        NotNull(
                            NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).First
                        ).First
                    )["destinationController"]
                )["path"] == MastCopyWorld.OtherPath,
            "File keeps destinationController"
        );
    }

    sealed class MastCopyWorld : ModObjectHost
    {
        internal const string OtherPath = "World/Large Scenery/Bryson/Other crossing";
        readonly Fixture fixture;
        internal readonly FakeGroup Other = new FakeGroup { Position = new double[] { 400, 10, 20 } };
        internal readonly Dictionary<string, FakePart> Copies = new Dictionary<string, FakePart>();
        public override bool SupportsMasts => true;

        internal MastCopyWorld(Fixture fixture)
        {
            this.fixture = fixture;
            Other.Parts.Clear();
            Other.Add(new FakePart { Id = "Native signal", Offset = new double[3] });
            Other.Cullers.Clear();
            Other.RootCulling = null;
            fixture.World.Objects[OtherPath] = new List<object> { Other };
            var crossings = new FakeCrossingWorld();
            crossings.Objects[Crossing] = new List<object> { fixture.Controller };
            crossings.Objects[OtherPath] = new List<object> { Other };
            fixture.Scene.Add(new CrossingCoverageScene(crossings, Capability.Unchecked));
            fixture.Scene.ModObjectWorld = this;
        }

        public override IEnumerable<(TargetIdentity Identity, double[] Position)> MastControllers() =>
            fixture.World.Objects.Select(pair =>
                (
                    new TargetIdentity(
                        SceneName,
                        pair.Key,
                        CrossingCoverageScene.ComponentType,
                        CrossingCoverageScene.Structure
                    ),
                    NotNull(fixture.World.Observe(pair.Value[0]).Root.Placement).Position
                )
            );

        public override object BuildMast(
            TargetIdentity identity,
            object source,
            Placement placement,
            object destination
        )
        {
            var controller = (FakeGroup)destination;
            var origin = NotNull(fixture.World.Observe(controller).Root.Placement).Position;
            var mast = controller.Add(
                new FakePart
                {
                    Id = ModObjects.NameOf(identity.Path),
                    Offset = placement.Position.Zip(origin, (x, y) => x - y).ToArray(),
                }
            );
            fixture.World.PartsAt[identity.Path] = new List<object> { mast };
            Copies.Add(identity.Path, mast);
            return mast;
        }

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId) =>
            throw new InvalidOperationException("Expected a mast copy.");

        public override void Remove(object modObject)
        {
            var mast = (FakePart)modObject;
            var path = Copies.Single(pair => pair.Value == mast).Key;
            mast.Group.Parts.Remove(mast);
            fixture.World.PartsAt.Remove(path);
            Copies.Remove(path);
        }
    }

    static void MastMovesAndTurnsWithItsGate()
    {
        var f = new Fixture();
        Assert(Apply(f, Mast("move-mast", position: Near1, rotation: Quarter)).Applied, "Mast move applies");
        Assert(
            Near(f.MapOf(f.Mast1).Position, Near1)
                && SameTurn(f.MapOf(f.Mast1).Rotation, Quarter)
                && Near(f.MapOf(f.Gate1).Position, new[] { 1090.0, 13, 26 })
                && SameTurn(f.MapOf(f.Gate1).Rotation, Quarter),
            "Mast and gate move and turn together"
        );
        Assert(
            Near(f.MapOf(f.Outer1).Position, new[] { 1094.0, 10, 24 })
                && Near(f.MapOf(f.Mast2).Position, new[] { 1106.0, 10, 16 })
                && Near(f.MapOf(f.Bell).Position, new[] { 1100.0, 10, 20 })
                && Near(NotNull(f.World.Observe(f.Controller).Root.Placement).Position, new[] { 1100.0, 10, 20 }),
            "Unedited objects stay"
        );
        Assert(
            f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 }) && f.World.Native.Registered.Count == 0,
            "Inside-culler move keeps culler list and adds no sphere"
        );
    }

    static void BellMovesOnItsOwn()
    {
        var f = new Fixture();
        Assert(
            Apply(f, Bell("move-bell", new[] { 1103.0, 12, 21 })).Applied
                && Near(f.MapOf(f.Bell).Position, new[] { 1103.0, 12, 21 }),
            "Bell move applies"
        );
        Assert(
            Near(f.MapOf(f.Mast1).Position, new[] { 1094.0, 10, 24 })
                && Near(f.MapOf(f.Mast2).Position, new[] { 1106.0, 10, 16 }),
            "Masts stay"
        );
        Assert(
            Apply(f, Bell("move-bell", Far)).Applied
                && f.World.Native.Registered.Count == 0
                && f.Culler.Lists.Count == 2,
            "Far bell gets no culling sphere"
        );
    }

    static void EnabledIsItsOwnOperation()
    {
        var f = new Fixture();
        Assert(
            f.Engine.Apply(Doc(Mast("mast-off", active: false), Bell("bell-off", active: false)))
                .Outcomes.Values.All(o => o.Applied),
            "Disabling applies"
        );
        Assert(
            !f.Mast1.Active
                && !f.Bell.Active
                && f.Gate1.Active
                && f.Outer1.Active
                && f.Mast2.Active
                && f.Controller.Active,
            "Only mast light and bell deactivate"
        );
        Assert(
            Near(f.MapOf(f.Mast1).Position, new[] { 1094.0, 10, 24 })
                && Near(f.MapOf(f.Bell).Position, new[] { 1100.0, 10, 20 }),
            "Activity change leaves placement"
        );
        Assert(
            Apply(f, Mast("mast-off", position: Near1, active: false)).Applied
                && Near(f.MapOf(f.Mast1).Position, Near1)
                && !f.Mast1.Active,
            "Placement and active combine"
        );
        var g = new Fixture();
        Assert(
            Apply(g, Mast("move", position: Near1)).Applied && g.Mast1.Active && g.Gate1.Active,
            "Placement alone keeps active"
        );
    }

    static void MovedMastKeepsItsOwnCulling()
    {
        var f = new Fixture();
        Assert(
            Apply(f, Mast("far-mast", position: Far)).Applied && f.Culler.Radius == 30 && f.Culler.Serialized == 30,
            "Far mast move applies without resizing crossing culler"
        );
        var own = f.World.Native.Registered.SingleOrDefault(r => r.Owner == f.Mast1);
        Assert(
            own != null && Near(own.Centre, new[] { 400.0, 11.5, 20 }) && own.Radius < 5,
            "Moved mast gets own sphere"
        );
        Assert(
            !f.Culler.Lists.Contains(f.Outer1)
                && f.Culler.Lists.Contains(f.Outer2)
                && f.World.Culling.HandedOver(f.Culler).Contains(f.Outer1)
                && f.World.Native.Registered.Count == 1
                && f.World.Culling.Regions(f.Controller).Select(r => r.Owner).SequenceEqual(new object[] { f.Mast1 }),
            "Outer1 handed over to own sphere"
        );
        f.Culler.Shows = false;
        Assert(f.Outer1.Active && f.Mast1.Active, "Visible own sphere keeps mast active");
        FakeGroupWorld.Show(NotNull(own), false);
        Assert(!f.Mast1.Active, "Out-of-view own sphere culls mast");
        FakeGroupWorld.Show(NotNull(own), true);
        Assert(f.Mast1.Active && f.Outer1.Active, "Back-in-view own sphere shows mast");
        Assert(
            Apply(f, Mast("far-mast", position: Near1)).Applied
                && f.World.Native.Registered.Count == 0
                && f.Culler.Lists.Contains(f.Outer1)
                && f.Culler.Lists.Count == 2,
            "Returning inside culler releases own sphere"
        );
        var g = new Fixture();
        var (_, mapEditor, session) = Session(g);
        bool OnlyTheMast() =>
            g.World.Native.Registered.Count == 1
            && g.World.Native.Registered.Single().Owner == g.Mast1
            && g.World.Culling.Regions(g.Controller).Count == 1;
        Assert(
            session.Edit(MastId(), new Placement(Far, Identity), null).Applied && OnlyTheMast(),
            "Session move holds mast sphere"
        );
        mapEditor.Undo();
        Assert(
            g.World.Native.Registered.Count == 0 && g.Culler.Lists.SequenceEqual(new[] { g.Outer1, g.Outer2 }),
            "Undo releases sphere"
        );
        mapEditor.Redo();
        Assert(OnlyTheMast() && !g.Culler.Lists.Contains(g.Outer1), "Redo restores sphere");
        Assert(
            session.Remove(MastId()).Applied
                && g.World.Native.Registered.Count == 0
                && g.Culler.Lists.SequenceEqual(new[] { g.Outer1, g.Outer2 }),
            "Remove releases sphere"
        );
    }

    static void DisabledFarMastNeedsNoCulling()
    {
        var f = new Fixture();
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(MastId(), new Placement(Far, Identity), null).Applied
                && session.Edit(MastId(), null, false).Applied,
            "Far mast disabled"
        );
        Assert(
            !f.Mast1.Active
                && f.World.ObservePart(f.Mast1).Part.Active == false
                && f.World.Native.Registered.Count == 0
                && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 })
                && f.World.Culling.HandedOver(f.Culler).Count == 0,
            "Disabled mast releases own sphere and restores culler list"
        );
        Assert(
            session.Edit(MastId(), null, true).Applied
                && f.Mast1.Active
                && f.World.Native.Registered.Any(r => r.Owner == f.Mast1)
                && !f.Culler.Lists.Contains(f.Outer1),
            "Re-enabling far mast acquires sphere"
        );
    }

    static void FollowingPlacementApplies()
    {
        var f = new Fixture();
        f.Scene.Tracks = new FakeTrackPoses(new TrackPose(new[] { 1200.0, 10, 20 }, new[] { 0.0, 0, 0, 1 }));
        string Follow(string id, string path, string component, string structure) =>
            $"\"{id}\":{{\"target\":{{\"scene\":\"{SceneName}\",\"path\":\"{path}\",\"component\":\"{component}\",\"structure\":\"{structure}\"}},{FollowingPlacementJson(TrackLocationAnchor("S1"), "[2,0,0]")},\"dependsOn\":[]}}";
        var result = f.Engine.Apply(
            Doc(
                Follow("mast", Mast1Path, ExistingEquipmentScene.MastComponent, ExistingEquipmentScene.MastStructure),
                Follow("bell", BellPath, ExistingEquipmentScene.BellComponent, ExistingEquipmentScene.BellStructure)
            )
        );
        foreach (var id in new[] { "mast", "bell" })
            Assert(result.Outcomes[id].Applied, "Following placement applies for " + id);
        Assert(
            Near(f.MapOf(f.Mast1).Position, new[] { 1202.0, 10, 20 })
                && Near(f.MapOf(f.Bell).Position, new[] { 1202.0, 10, 20 }),
            "Mast and bell stand at their track anchor"
        );
    }

    static void ActivityThatACullerSwitchesIsRefused()
    {
        var f = new Fixture();
        f.Culler.Lists.Add(f.Mast2);
        var outcome = Apply(f, Mast("off", Mast2Path, active: false));
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Mast2.Active,
            "Culler-switched activity refused without mutation"
        );
        Assert(
            Apply(f, Mast("move", Mast2Path, position: new[] { 1108.0, 10, 16 })).Applied,
            "Placement still editable"
        );
    }

    static void GroupDrivenActivityAndTheExplicitDisable()
    {
        foreach (var kind in new[] { GameSwitch.Progression, GameSwitch.MapFeature })
        {
            var f = new Fixture();
            f.Mast1.Constructed = f.Bell.Constructed = true;
            f.Mast1.Switch = f.Bell.Switch = kind;
            Assert(
                f.Engine.Apply(Doc(Mast("mast-off", active: false), Bell("bell-off", active: false)))
                    .Outcomes.Values.All(o => o.Applied)
                    && !f.Mast1.Active
                    && !f.Bell.Active,
                kind + ": explicit disable applies"
            );
            f.World.Controller(f.Mast1, true);
            f.World.Controller(f.Bell, true);
            Assert(
                !f.Mast1.Active
                    && !f.Bell.Active
                    && f.World.ObservePart(f.Mast1).Part.Active == false
                    && f.World.Constructions.Held(f.Mast1),
                kind + ": hold blocks switch on"
            );
            Assert(
                f.Engine.Apply(Doc(Mast("mast-off", active: false), Bell("bell-off", active: false)))
                    .Outcomes.Values.All(o => o.Applied)
                    && !f.Mast1.Active
                    && !f.Bell.Active,
                kind + ": repeat keeps hold"
            );
            Assert(
                Apply(f, Mast("mast-on", active: true)).Applied && f.Mast1.Active && !f.World.Diverted(f.Mast1),
                kind + ": enable returns to switch"
            );
            f.World.Controller(f.Mast1, false);
            Assert(!f.Mast1.Active, kind + ": switch controls mast again");
            var g = new Fixture();
            g.Mast1.Constructed = true;
            g.Mast1.Switch = kind;
            Assert(Apply(g, Mast("move", position: Near1)).Applied, kind + ": move without active applies");
            g.World.Controller(g.Mast1, false);
            Assert(!g.Mast1.Active && !g.World.Diverted(g.Mast1), kind + ": unheld switch disables");
            g.World.Controller(g.Mast1, true);
            Assert(g.Mast1.Active && Near(g.MapOf(g.Mast1).Position, Near1), kind + ": unheld switch enables");
        }
        foreach (var bell in new[] { false, true })
        {
            var u = new Fixture();
            u.Mast1.Constructed = u.Bell.Constructed = true;
            u.Mast1.Switch = u.Bell.Switch = GameSwitch.Progression;
            u.World.DisableRefused = GameSwitchActivity.ProgressionMembersRefusalDetail;
            var part = bell ? u.Bell : u.Mast1;
            var refusedOff = Apply(u, bell ? Bell("off", active: false) : Mast("off", active: false));
            Assert(
                !refusedOff.Applied
                    && refusedOff.Failure == FailureKind.Refused
                    && refusedOff.RefusalCode == RefusalCode.ProgressionUnread
                    && u.World.Mutations == 0
                    && part.Active,
                "Unheld disable refused before mutation with its code: " + refusedOff.RefusalCode
            );
            var (_, uEditor, uSession) = Session(u);
            var uBefore = uSession.ScenePatchFileText;
            Assert(
                !uSession.Edit(bell ? BellId : MastId(), null, false).Applied
                    && uSession.ScenePatchFileText == uBefore
                    && !uEditor.CanUndo
                    && u.World.Mutations == 0,
                "Session disable refused without file/history change"
            );
            Assert(
                Apply(
                    u,
                    bell ? Bell("move", position: new[] { 1101.0, 10, 21 }) : Mast("move", position: Near1)
                ).Applied,
                "Placement still applies"
            );
            Assert(
                Apply(u, bell ? Bell("on", active: true) : Mast("on", active: true)).Applied,
                "Enable still applies"
            );
        }
        var above = new Fixture();
        Assert(
            Apply(above, Mast("mast-off", active: false)).Applied && !above.Mast1.Active,
            "Disable below switched outer applies"
        );
        above.World.Controller(above.Outer1, false);
        Assert(Apply(above, Mast("mast-off", active: false)).Applied, "Disable while outer off applies");
        above.World.Controller(above.Outer1, true);
        Assert(above.Outer1.Active && !above.Mast1.Active, "Switch on outer keeps disabled mast off");
        var follows = new Fixture();
        follows.World.Controller(follows.Outer1, false);
        Assert(follows.Mast1.Active && !follows.Outer1.Active, "Unheld mast follows outer off");
        follows.World.Controller(follows.Outer1, true);
        Assert(follows.Outer1.Active && follows.Mast1.Active, "Unheld mast follows outer on");
        var group = new Fixture();
        var (_, editor, session) = Session(group);
        group.World.PartRefused = Refusal.Custom(
            "This mast cannot be edited: "
                + ExistingEquipmentPattern
                    .MastRefusal(
                        new MastFacts
                        {
                            Lamps =
                            {
                                new LampFacts { Name = "Signal 1", Key = "lights" },
                            },
                            FollowsTrackGroup = true,
                        },
                        MastKeys
                    )
                    ?.Detail
        );
        var refused = Apply(group, Mast("mast-off", active: false));
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && group.World.Mutations == 0
                && group.Mast1.Active,
            "Track-group follower disable refused"
        );
        var before = session.ScenePatchFileText;
        Assert(
            !session.Edit(MastId(), null, false).Applied
                && session.ScenePatchFileText == before
                && !editor.CanUndo
                && group.World.Mutations == 0,
            "Session refuses track-group follower disable"
        );
        group.World.Controller(group.Mast1, false);
        Assert(!group.Mast1.Active, "Track group switches mast off");
        group.World.Controller(group.Mast1, true);
        Assert(group.Mast1.Active, "Track group switches mast on");
    }

    static void RefusalsLeaveSceneAndFileUnchanged()
    {
        var f = new Fixture();
        f.World.PartsAt[Crossing + "/Twin/Twin"] = new List<object>
        {
            f.Controller.Add(new FakePart { Id = "Twin#8", Offset = new[] { 2.0, 0, 2 } }),
            f.Controller.Add(new FakePart { Id = "Twin#9", Offset = new[] { 2.0, 0, 3 } }),
        };
        var result = f.Engine.Apply(
            Doc(
                Mast("missing", Crossing + "/Signal 3/Signal 3", Near1),
                Mast("twin", Crossing + "/Twin/Twin", Near1),
                Mod(
                    "wrong-kind",
                    Mast1Path,
                    ExistingEquipmentScene.BellComponent,
                    ExistingEquipmentScene.MastStructure,
                    Near1
                ),
                Mast("other", Mast2Path, new[] { 1108.0, 10, 16 })
            )
        );
        Assert(
            !result.Outcomes["missing"].Applied
                && !result.Outcomes["twin"].Applied
                && !result.Outcomes["wrong-kind"].Applied
                && result.Outcomes["other"].Applied
                && f.World.Mutations == 1,
            "Invalid targets refused without blocking valid edit"
        );
        var g = new Fixture();
        var (_, editor, session) = Session(g);
        g.World.PartRefused = Refusal.Custom("nonconforming");
        var before = session.ScenePatchFileText;
        var refused = session.Edit(MastId(), new Placement(Near1, Identity), null);
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && session.ScenePatchFileText == before
                && g.World.Mutations == 0
                && !editor.CanUndo,
            "Nonconforming mast refused without mutation"
        );
        Assert(
            !session.Edit(BellId, null, false).Applied && g.World.Mutations == 0,
            "Nonconforming bell refused without mutation"
        );
    }

    static void FailureAfterMutationRestoresEquipmentAndCulling()
    {
        foreach (
            var (inject, active) in new (Action<FakeGroupWorld>, bool?)[]
            {
                (w => w.MoveSibling = true, false),
                (w => w.SkipCullingRefresh = true, null),
            }
        )
        {
            var f = new Fixture();
            inject(f.World);
            var outcome = Apply(f, Mast("far-mast", position: Far, rotation: Quarter, active: active));
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Near(f.MapOf(f.Mast1).Position, new[] { 1094.0, 10, 24 })
                    && SameTurn(f.MapOf(f.Mast1).Rotation, Identity)
                    && f.Mast1.Active
                    && Near(f.MapOf(f.Gate1).Position, new[] { 1094.0, 13, 24 })
                    && f.World.Native.Registered.Count == 0
                    && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 })
                    && f.Culler.Radius == 30,
                "Failure restored placement, activity, and culling"
            );
        }
    }

    static void HistorySaveReloadAndRemoval()
    {
        var f = new Fixture();
        var (store, mapEditor, session) = Session(f);
        Assert(
            session.Edit(MastId(), new Placement(Far, Quarter), null).Applied
                && session.Edit(MastId(), null, false).Applied,
            "Mast edits apply"
        );
        mapEditor.Undo();
        Assert(
            f.Mast1.Active
                && Near(f.MapOf(f.Mast1).Position, Far)
                && f.World.Native.Registered.Any(r => r.Owner == f.Mast1),
            "Undo disable restores own sphere"
        );
        mapEditor.Undo();
        Assert(
            Near(f.MapOf(f.Mast1).Position, new[] { 1094.0, 10, 24 })
                && f.World.Native.Registered.Count == 0
                && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 }),
            "Undo move restores culler"
        );
        mapEditor.Redo();
        mapEditor.Redo();
        Assert(mapEditor.Save() == null, "Save succeeds");
        var item = (JObject)
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"])
                .Children<JProperty>()
                .Single(p => (string?)NotNull(p.Value["target"])["path"] == Mast1Path)
                .Value;
        Assert(
            (string?)NotNull(item["target"])["structure"] == ExistingEquipmentScene.MastStructure
                && (string?)NotNull(item["target"])["component"] == ExistingEquipmentScene.MastComponent
                && (string?)NotNull(item["placement"])["mode"] == "fixed"
                && (bool)NotNull(item["active"]) == false
                && item["equipment"] == null
                && item["coverage"] == null
                && item["trackMarker"] == null,
            "File records physical placement and activity only"
        );
        Assert(
            session.Remove(MastId()).Applied
                && Near(f.MapOf(f.Gate1).Position, new[] { 1094.0, 13, 24 })
                && f.World.Native.Registered.Count == 0
                && f.Culler.Lists.SequenceEqual(new[] { f.Outer1, f.Outer2 }),
            "Remove restores gate and culling"
        );
    }

    static void RepeatedApplicationAccumulatesNothing()
    {
        var f = new Fixture();
        var doc = Doc(
            Mast("far-mast", position: Far, rotation: Quarter),
            Bell("move-bell", new[] { 1103.0, 12, 21 }),
            Mast("off", Mast2Path, active: false)
        );
        f.Engine.Apply(doc);
        var first = Where(f);
        var spheres = f.World.Native.Registered.Count;
        var listed = f.Culler.Lists.Count;
        Assert(
            f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied)
                && Where(f) == first
                && f.World.Native.Registered.Count == spheres
                && f.Culler.Lists.Count == listed
                && f.World.Culling.HandedOver(f.Culler).Count == 1,
            "Repeat apply is idempotent"
        );
        var g = new Fixture();
        g.World.Origin = 1010;
        Assert(
            new PatchEngine(g.Scene).Apply(doc).Outcomes.Values.All(o => o.Applied)
                && Near(g.MapOf(g.Mast1).Position, Far),
            "Different origin reaches same map placement"
        );
    }

    static void RejoinAppliesOnceToTheRebuiltCrossing()
    {
        var f = new Fixture();
        var doc = Doc(
            Mast("far-mast", position: Far, rotation: Quarter),
            Bell("move-bell", new[] { 1103.0, 12, 21 }),
            Mast("off", Mast2Path, active: false)
        );
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied), "Initial apply succeeds");
        var first = Where(f);
        var spheres = f.World.Native.Registered.Count;
        var listed = f.Culler.Lists.Count;
        bool Converged(string step)
        {
            Assert(
                f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied)
                    && Where(f) == first
                    && f.World.Native.Registered.Count == spheres
                    && f.Culler.Lists.Count == listed
                    && f.World.Culling.HandedOver(f.Culler).Count == 1,
                step
            );
            return true;
        }
        var kept = f.Engine.Reenter();
        Assert(
            kept.Retained == 3
                && kept.Released == 0
                && kept.Failures.Count == 0
                && Converged("Reconcile kept equipment is idempotent"),
            "Retained crossing keeps equipment"
        );
        var old = f.Mast1;
        f.Rejoin();
        var rebuilt = f.Engine.Reenter();
        Assert(
            rebuilt.Released == 3
                && rebuilt.Retained == 0
                && rebuilt.Failures.Count == 0
                && !ReferenceEquals(f.Mast1, old)
                && f.World.Native.Registered.Count == 0
                && Near(f.MapOf(f.Mast1).Position, new[] { 1094.0, 10, 24 })
                && f.Mast2.Active,
            "Rebuilt crossing starts clean"
        );
        Assert(
            Converged("Rebuilt equipment patched once")
                && !f.Mast2.Active
                && Converged("Repeat after rejoin is idempotent"),
            "Rebuilt crossing converges"
        );
    }

    static void PatternsNameWhyEquipmentDoesNotConform()
    {
        var keys = new[] { "lights", "gates" };
        MastFacts Mast() =>
            new MastFacts
            {
                Lamps =
                {
                    new LampFacts { Name = "Signal 1", Key = "lights" },
                },
                Gates =
                {
                    new GateFacts { Name = "Wishbone", Key = "gates" },
                },
            };
        Assert(ExistingEquipmentPattern.MastRefusal(Mast(), keys) == null, "Light object with child gate conforms");
        var lightOnly = Mast();
        lightOnly.Gates.Clear();
        Assert(ExistingEquipmentPattern.MastRefusal(lightOnly, keys) == null, "Mast without gate conforms");
        foreach (
            var (change, expectedCode) in new (Action<MastFacts>, RefusalCode)[]
            {
                (m => m.Lamps.Clear(), RefusalCode.Structure),
                (m => m.Lamps[0].Key = "power", RefusalCode.Structure),
                (m => m.Gates[0].Key = "door", RefusalCode.Structure),
                (m => m.BelowController = false, RefusalCode.Structure),
                (m => m.KeyValueObjects = 1, RefusalCode.Structure),
                (m => m.Cullers = 1, RefusalCode.Structure),
                (m => m.Spans = 1, RefusalCode.Structure),
                (m => m.Controllers = 1, RefusalCode.Structure),
                (m => m.Bells = 1, RefusalCode.Structure),
                (m => m.LampsBelow = 1, RefusalCode.Structure),
                (m => m.MissingScript = true, RefusalCode.Structure),
                (m => m.SharedPath = 3, RefusalCode.SharedPath),
                (m => m.FollowsTrackGroup = true, RefusalCode.Structure),
                (m => m.Lamps[0].OutsideTargets = 1, RefusalCode.Structure),
                (m => m.Rigidbodies = 1, RefusalCode.Structure),
                (m => m.GatesBeside = 1, RefusalCode.Structure),
            }
        )
        {
            var mast = Mast();
            change(mast);
            var refusal = ExistingEquipmentPattern.MastRefusal(mast, keys);
            Assert(
                refusal != null && refusal.Code == expectedCode && !String.IsNullOrEmpty(refusal.Detail),
                "Mast refusal code: " + expectedCode
            );
        }
        Assert(ExistingEquipmentPattern.BellRefusal(new ExistingBellFacts()) == null, "Controller bell conforms");
        foreach (
            var (facts, expectedCode) in new[]
            {
                (new ExistingBellFacts { ControllersOwn = false }, RefusalCode.Structure),
                (new ExistingBellFacts { ControllerActive = false }, RefusalCode.ControllerDisabled),
                (new ExistingBellFacts { SharedPath = 2 }, RefusalCode.SharedPath),
            }
        )
        {
            var refusal = ExistingEquipmentPattern.BellRefusal(facts);
            Assert(
                refusal != null && refusal.Code == expectedCode && !String.IsNullOrEmpty(refusal.Detail),
                "Bell refusal code: " + expectedCode
            );
        }
    }

    static void AMastCopyStillDuplicatesFromItsNativeMastAfterReentry()
    {
        var f = new Fixture();
        var world = new MastCopyWorld(f);
        var builder = new PatchEditingSession(
            f.Engine,
            new NativeMapEditor(),
            new Store(),
            scenePatchFileKey: "author/first"
        );
        var placed = builder.PlaceModObject(MastId(), new Placement(new[] { 1490.0, 10, 20 }, Identity));
        Assert(placed.Applied && world.Copies.Count == 1, "The first file places a mast copy");
        var copyPath = world.Copies.Single().Key;
        var copy = world.Copies.Single().Value;
        f.World.PartsAt.Remove(copyPath);
        Assert(f.Engine.Reenter().Released == 1, "Re-entry releases the mast copy that does not resolve for a moment");
        f.World.PartsAt[copyPath] = new List<object> { copy };
        var (_, _, session) = Session(f);
        var again = session.PlaceModObject(NotNull(placed.Target), new Placement(new[] { 1495.0, 10, 20 }, Identity));
        Assert(again.Applied && world.Copies.Count == 2, "Another file duplicates the mast copy after re-entry");
        var source = NotNull(
            NotNull(NotNull(NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).First).First)[
                "source"
            ]
        );
        Assert((string?)source["path"] == Mast1Path, "The duplicate names the native mast as its source");
    }
}
