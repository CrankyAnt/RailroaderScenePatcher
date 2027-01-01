// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Fixture = ChildObjectTests.Fixture;

static class PartCullingTests
{
    const string SceneName = "BushnellWhittier-MapManager",
        Mill = "World/Large Scenery/Whittier/Whittier Saw Mill";
    static readonly double[] Identity =  { 0, 0, 0, 1 },
        FarPost =  { 1160, 10, 14 };
    static readonly TargetIdentity GroupId = new TargetIdentity(
        SceneName,
        Mill,
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );

    static TargetIdentity PartId(string name) =>
        new TargetIdentity(SceneName, Mill + "/" + name, ChildObjects.ComponentType, ChildObjects.Structure);

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(string id, string path, string structure, double[]? position = null, bool? active = null) =>
        SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, position, active: active);

    static string Part(string id, string name, double[]? position = null, bool? active = null) =>
        Mod(id, Mill + "/" + name, ChildObjects.Structure, position, active);

    static (Store, NativeMapEditor, PatchEditingSession) Session(Fixture f)
    {
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        return (store, mapEditor, session);
    }

    static FakeCuller Root(Fixture f) => f.Group.Cullers.Single(c => c.OnRoot);

    static FakeCuller OnJetty(Fixture f) => f.Group.Cullers.Single(c => c.On == f.Jetty);

    static Fixture Plain()
    {
        var f = new Fixture();
        f.Group.Cullers.RemoveAll(c => c.On == f.Jetty);
        return f;
    }

    static bool Applies(Fixture f, params string[] items) =>
        f.Engine.Apply(Doc(items)).Outcomes.Values.All(o => o.Applied);

    static Outcome ApplyOne(Fixture f, string id, params string[] items) => f.Engine.Apply(Doc(items)).Outcomes[id];

    static List<FakeRegistration> Spheres(Fixture f) => f.World.Native.Registered;

    static bool Idle(Fixture f)
    {
        var calls = f.World.Native.ManagerCalls + f.World.Native.Writes;
        var spheres = Spheres(f).Count;
        f.World.Culling.Tick();
        return f.World.Native.ManagerCalls + f.World.Native.Writes == calls && Spheres(f).Count == spheres;
    }

    static FakeCuller Lister(Fixture f, double radius = 8)
    {
        var lister = new FakeCuller
        {
            Id = ".|Helpers.Culling.GameObjectCuller",
            Switcher = true,
            Lists = { f.Jetty },
            Radius = radius,
            Serialized = radius,
        };
        f.Group.Cullers.Add(lister);
        return lister;
    }

    static FakePart BelowJetty(Fixture f, string name, double[] offset, FakePart? parent = null)
    {
        var path =
            parent == null
                ? "Jetty/" + name
                : string.Concat(
                    f.World.PartsAt.Single(p => p.Value.Contains(parent)).Key.AsSpan(Mill.Length + 1),
                    "/",
                    name
                );
        var part = f.Group.Add(
            new FakePart
            {
                Id = path + "#" + (f.Group.Parts.Count + 1),
                Offset = offset,
                Parent = parent ?? f.Jetty,
            }
        );
        f.World.PartsAt[Mill + "/" + path] = new List<object> { part };
        return part;
    }

    static (Fixture, FakeRegistration) WithFarPost()
    {
        var f = Plain();
        Assert(Applies(f, Part("far-post", "Jetty/Post", FarPost)), "Far post applies");
        return (f, Spheres(f).Single());
    }

    public static void Run()
    {
        PureRules();
        SpherePlacementAndRadiusRules();
        WholeGroupMoveRecomputesOwnSpheres();
        NestedMovedPartsFollowTheFirstEnclosingSphere();
        PartWithItsOwnSimpleCullerKeepsIt();
        ActivityFollowsTheSpheresEachObjectNeeds();
        DisabledPartAndGroupPauseOwnSpheres();
        ObservedActivityIsTheModdersValue();
        FailureAndCancellationRestoreSpheres();
        HistoryRemovalReleaseAndReload();
        RendererCullersKeepTheirCulling();
        ListedObjectHandOver();
        MovedPartBelowListedObjectShows();
        StandInAndEmptyListedObjectCases();
        NestedListedObjectsPlanTheSameInAnyOrder();
        PresenceMayBeEmptyAndTheAnchorStandsInForIt();
        SeveralMovedPartsBelowAnEmptyListedObject();
        MovedPartBelowAMovedListedObjectShows();
        PartInsideAListedSphereButOutsideTheSimpleSphereGetsItsOwn();
        GameObjectCullersAndListedChildObjects();
        EndingThePatcherReturnsTheCullingToTheGame();
        InstallWaitsForTheGamesCuller();
        StaleCallbacksWriteNothing();
        AGroupThatLeavesUnregistersItsCulling();
        UnloadReadsNoCullingManager();
        ReplacedHandlerIsRetained();
        Console.WriteLine(
            "PASS: own culling of moved parts: spheres, activity, renderer and listed hand-over, load order, liveness, unload and scene patch editing"
        );
    }

    static void PureRules()
    {
        foreach (
            var (desired, aboveSimple, any, gate, expected) in new[]
            {
                (true, false, new[] { false, true }, true, true),
                (true, false, new[] { false, false }, true, false),
                (false, false, new[] { true }, true, false),
                (false, true, Array.Empty<bool>(), true, false),
                (true, true, Array.Empty<bool>(), true, true),
                (true, true, Array.Empty<bool>(), false, false),
            }
        )
            Assert(
                CullingActivity.Active(desired, aboveSimple, any, gate) == expected,
                $"Active({desired},{aboveSimple},{gate})"
            );
        foreach (
            var (serialized, owned, expected) in new[]
            {
                (false, (bool?)true, true),
                (true, false, false),
                (true, null, true),
                (false, null, false),
            }
        )
            Assert(CullingActivity.Desired(serialized, owned) == expected, $"Desired({serialized},{owned})");
        foreach (
            var (kind, band, visible, dist, max, expected) in new[]
            {
                (CullerKind.Simple, false, true, 3, 0, true),
                (CullerKind.Simple, false, false, 0, 3, false),
                (CullerKind.Renderer, false, true, 1, 1, true),
                (CullerKind.Renderer, false, true, 2, 1, false),
                (CullerKind.Renderer, false, false, 0, 1, false),
                (CullerKind.GameObject, true, false, 1, 1, true),
                (CullerKind.GameObject, true, true, 2, 1, false),
                (CullerKind.GameObject, false, false, 1, 1, false),
            }
        )
            Assert(CullingActivity.Shows(kind, band, visible, dist, max) == expected, $"Shows({kind})");
        object a = new object(),
            b = new object(),
            c = new object();
        Assert(
            ListedObjects.Union(new[] { a, null, b }, new[] { b, c }).SequenceEqual(new[] { a, b, c })
                && ListedObjects.Union(null, null).Count == 0,
            "Union"
        );
    }

    static void SpherePlacementAndRadiusRules()
    {
        foreach (var distance in new[] { 60.0, 5000, 50000 })
        {
            var f = Plain();
            var root = Root(f);
            Assert(Applies(f, Part("far-jetty", "Jetty", new[] { 1100 + distance, 10, 20 })), "Move " + distance);
            var own = f.World.Observe(f.Group).Cullers.Single(c => c.Id == root.Id).Regions.Single();
            Assert(
                ReferenceEquals(own.Owner, f.Jetty)
                    && Near(own.Centre, new[] { 1100.5 + distance, 10, 20 })
                    && Math.Abs(own.Radius - 1.2247) < 0.001
                    && root.Radius == 10
                    && root.Serialized == 10,
                "Own sphere bounds at " + distance + ": " + N(NotNull(own.Centre)) + " r=" + own.Radius
            );
        }
        var two = new Fixture();
        Assert(
            Applies(
                two,
                Part("far-jetty", "Jetty", new[] { 6100.0, 10, 20 }),
                Part("far-ramp", "Ramp", new[] { 1100.0, 10, 5020 })
            ) && two.Group.Cullers.All(c => c.Radius == 10),
            "Culler keeps radius"
        );
        var changed = new Fixture();
        Root(changed).Radius = 25;
        var radiusFail = ApplyOne(changed, "far-jetty", Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }));
        Assert(
            !radiusFail.Applied && radiusFail.Failure == FailureKind.IncompleteCleanup,
            "Changed culler radius fails verification: " + radiusFail.Failure + " / " + radiusFail.Error
        );
        foreach (
            var (part, pos, platformSize, jettySize, expectSphere) in new[]
            {
                ("Jetty", new[] { 1102.0, 10, 20 }, 1.0, 1.0, false),
                ("Ramp", new[] { 1103.0, 10, 20 }, 40.0, 1.0, false),
                ("Jetty", new[] { 1100.0, 10, 14 }, 1.0, 40.0, false),
                ("Jetty", new[] { 1101.0, 10, 14 }, 1.0, 40.0, true),
            }
        )
        {
            var f = Plain();
            f.Platform.Size = platformSize;
            f.Jetty.Size = jettySize;
            Assert(
                Applies(f, Part("p", part, pos))
                    && (Spheres(f).Count == 1) == expectSphere
                    && (!expectSphere || Spheres(f).Single().Owner == f.Jetty),
                part + " sphere=" + expectSphere
            );
        }
    }

    static void WholeGroupMoveRecomputesOwnSpheres()
    {
        var f = Plain();
        var root = Root(f);
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Ramp"), new Placement(new[] { 1103.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Count == 0,
            "Inside sphere gets none"
        );
        Assert(
            session.Edit(GroupId, new Placement(new[] { 1200.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Count == 0
                && Near(root.Registered, new[] { 200.0, 10, 20 })
                && root.Radius == 10,
            "Group move keeps inside"
        );
        Assert(
            session.Edit(GroupId, new Placement(new[] { 1100.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Count == 0
                && root.Handler == null,
            "Moved back stays clear"
        );
        Assert(
            session.Edit(PartId("Jetty"), new Placement(new[] { 1160.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Single().Owner == f.Jetty,
            "Outside gets own sphere"
        );
        var carried = Spheres(f).Single();
        Assert(
            session.Edit(GroupId, new Placement(new[] { 1158.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Single() == carried
                && Near(f.World.Native.Sphere(carried).Take(3).ToArray(), new[] { 1218.5, 10, 20 }),
            "Group move carries sphere"
        );
        Assert(
            session.Edit(GroupId, new Placement(new[] { 1100.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Single() == carried,
            "Group move back keeps sphere"
        );
        Assert(
            session.Edit(PartId("Jetty"), new Placement(new[] { 1170.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Single() == carried
                && Near(f.World.Native.Sphere(carried).Take(3).ToArray(), new[] { 1170.5, 10, 20 }),
            "Sphere follows part"
        );
    }

    static void NestedMovedPartsFollowTheFirstEnclosingSphere()
    {
        var f = Plain();
        Assert(
            Applies(
                f,
                Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }),
                Part("post", "Jetty/Post", new[] { 1160.0, 10, 20 })
            )
                && Spheres(f).Single().Owner == f.Jetty,
            "Post shares jetty sphere"
        );
        var g = Plain();
        var root = Root(g);
        Assert(
            Applies(
                g,
                Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }),
                Part("post", "Jetty/Post", new[] { 1101.0, 10, 20 })
            ),
            "Post back inside root"
        );
        var jetty = Spheres(g).Single();
        Assert(jetty.Owner == g.Jetty, "Post needs no sphere");
        FakeGroupWorld.Show(jetty, false);
        Assert(g.Jetty.Active && g.Post.Active && g.Group.Active, "Root sphere shows both");
        FakeGroupWorld.See(g.Group, root, false);
        FakeGroupWorld.Show(jetty, true);
        Assert(g.Jetty.Active && !g.Post.Active && g.Group.Active, "Jetty sphere shows jetty only");
        FakeGroupWorld.Show(jetty, false);
        Assert(!g.Group.Active, "Both hidden hides group");
        var h = Plain();
        Assert(
            Applies(
                h,
                Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }),
                Part("post", "Jetty/Post", new[] { 1100.0, 10, 5020 })
            )
                && Spheres(h).Count == 2
                && Spheres(h).Any(s => s.Owner == h.Post)
                && Spheres(h).Any(s => s.Owner == h.Jetty),
            "Post outside both gets own"
        );
    }

    static void PartWithItsOwnSimpleCullerKeepsIt()
    {
        var f = new Fixture();
        var root = Root(f);
        var own = OnJetty(f);
        own.Simple = true;
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(new[] { 1160.0, 10, 20 }, Identity), null).Applied
                && Spheres(f).Count == 0
                && own.Radius == 10
                && own.Handler != null
                && root.Handler != null,
            "Own simple culler kept and wrapped"
        );
        FakeGroupWorld.See(f.Group, own, false);
        Assert(!f.Jetty.Active && f.Group.Active, "Own culler hides jetty");
        FakeGroupWorld.See(f.Group, root, false);
        Assert(!f.Group.Active, "Both hidden hides group");
        FakeGroupWorld.See(f.Group, own, true);
        Assert(f.Jetty.Active && f.Group.Active && !f.Platform.Active, "Own culler keeps group active");
        FakeGroupWorld.See(f.Group, root, true);
        Assert(
            session.Remove(PartId("Jetty")).Applied && own.Handler == null && root.Handler == null,
            "Remove restores handlers"
        );
    }

    static void ActivityFollowsTheSpheresEachObjectNeeds()
    {
        var f = Plain();
        var root = Root(f);
        var rail = f.Group.Add(
            new FakePart
            {
                Id = "Jetty/Rail#6",
                Offset = new[] { 0.0, 0, -7 },
                Parent = f.Jetty,
            }
        );
        Assert(Applies(f, Part("far-post", "Jetty/Post", FarPost)), "Post moves out");
        var own = Spheres(f).Single();
        string Now() =>
            (f.Group.Active ? "root " : "")
            + (f.Jetty.Active ? "jetty " : "")
            + (rail.Active ? "rail " : "")
            + (f.Post.Active ? "post " : "")
            + (f.Platform.Active ? "platform" : "");
        foreach (
            var (rootOn, ownOn, expected) in new[]
            {
                (false, false, ""),
                (false, true, "root jetty post "),
                (true, false, "root jetty rail platform"),
                (true, true, "root jetty rail post platform"),
            }
        )
        {
            FakeGroupWorld.See(f.Group, root, rootOn);
            FakeGroupWorld.Show(own, ownOn);
            Assert(expected == "" ? !f.Group.Active : Now() == expected, $"({rootOn},{ownOn}) -> {Now()}");
        }
    }

    static void DisabledPartAndGroupPauseOwnSpheres()
    {
        var f = Plain();
        Assert(
            Applies(f, Part("far-post", "Jetty/Post", FarPost, active: false))
                && Spheres(f).Count == 0
                && !f.Post.Active,
            "Disabled part gets no sphere"
        );
        Assert(
            Applies(f, Part("far-post", "Jetty/Post", FarPost, active: true)) && Spheres(f).Count == 1 && f.Post.Active,
            "Enabled part gets sphere"
        );
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty/Post"), null, false).Applied && !f.Post.Active && Spheres(f).Count == 0,
            "Disabling releases sphere"
        );
        var (g, sphere) = WithFarPost();
        Assert(g.World.Culling.SetDesired(g.Post, false), "Owned by culling");
        FakeGroupWorld.Show(sphere, false);
        FakeGroupWorld.Show(sphere, true);
        Assert(!g.Post.Active && g.Jetty.Active, "Undesired part stays off");

        var (d, _) = WithFarPost();
        var root = Root(d);
        var (_, _, ds) = Session(d);
        Assert(
            ds.Edit(GroupId, null, false).Applied
                && Spheres(d).Count == 0
                && root.Handler == null
                && !d.Group.Active
                && d.Post.Active
                && d.Platform.Active,
            "Disabled group releases own spheres"
        );
        root.Visible = false;
        Assert(
            ds.Edit(GroupId, null, true).Applied
                && Spheres(d).Count == 1
                && d.Group.Active
                && d.Post.Active
                && d.Jetty.Active
                && !d.Platform.Active,
            "Re-enabling applies current visibility"
        );
    }

    static void ObservedActivityIsTheModdersValue()
    {
        var (f, own) = WithFarPost();
        var root = Root(f);
        var (_, _, session) = Session(f);
        var inventory = new SceneInventory(f);
        inventory.Refresh();
        FakeGroupWorld.Show(own, false);
        Assert(
            !f.Post.Active
                && f.Parts.Read(f.Post).Active == true
                && f.World.Observe(f.Group).Parts.Single(p => ReferenceEquals(p.Handle, f.Post)).ActiveSelf,
            "Part reads modder activity"
        );
        FakeGroupWorld.See(f.Group, root, false);
        Assert(!f.Group.Active && f.World.Observe(f.Group).Root.Active == true, "Group reads modder activity");
        inventory.CheckFreshness();
        Assert(
            !inventory.IsStale
                && session.Edit(PartId("Ramp"), new Placement(new[] { 1103.0, 10, 20 }, Identity), null).Applied,
            "Not stale while culled"
        );
        FakeGroupWorld.See(f.Group, root, true);
        FakeGroupWorld.Show(Spheres(f).Single(), true);
        inventory.CheckFreshness();
        Assert(f.Post.Active && f.Platform.Active, "Camera shows both again");
    }

    static void FailureAndCancellationRestoreSpheres()
    {
        var (f, own) = WithFarPost();
        f.World.SkipCullingRefresh = true;
        var outcome = ApplyOne(f, "far-post", Part("far-post", "Jetty/Post", new[] { 1170.0, 10, 14 }));
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && Near(f.MapOf(f.Post).Position, FarPost)
                && Spheres(f).Single() == own
                && Near(f.World.Native.Sphere(own).Take(3).ToArray(), FarPost),
            "Restores placement and sphere"
        );

        var g = Plain();
        var root = Root(g);
        var (_, _, session) = Session(g);
        var inventory = new SceneInventory(g.Scene);
        inventory.Refresh();
        var gesture = OneObjectGesture.Begin(
            g.Engine,
            session,
            PartId("Jetty/Post"),
            inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, g.Post)))
        );
        foreach (var x in new[] { 1160.0, 1180.0 })
            Assert(
                gesture.Preview(new Placement(new[] { x, 10.0, 14 }, Identity)).Applied
                    && Spheres(g).Count == 1
                    && root.Handler != null,
                "Preview creates sphere"
            );
        Assert(
            gesture.Cancel().Applied
                && Spheres(g).Count == 0
                && root.Handler == null
                && Idle(g)
                && Near(g.MapOf(g.Post).Position, new[] { 1101.0, 10, 14 })
                && g.Post.Active
                && g.Group.Active,
            "Cancel releases and restores"
        );
    }

    static void HistoryRemovalReleaseAndReload()
    {
        var f = Plain();
        var root = Root(f);
        var (store, mapEditor, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty/Post"), new Placement(FarPost, Identity), null).Applied && Spheres(f).Count == 1,
            "Edit registers sphere"
        );
        mapEditor.Undo();
        Assert(
            Spheres(f).Count == 0 && root.Handler == null && Near(f.MapOf(f.Post).Position, new[] { 1101.0, 10, 14 }),
            "Undo releases"
        );
        mapEditor.Redo();
        Assert(
            Spheres(f).Count == 1
                && Near(f.World.Native.Sphere(Spheres(f).Single()).Take(3).ToArray(), FarPost)
                && mapEditor.Save() == null,
            "Redo restores and saves"
        );
        var fresh = Plain();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied) && Spheres(fresh).Count == 1,
            "Reload reproduces"
        );
        var first = Spheres(fresh).Single();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && Spheres(fresh).Single() == first,
            "Reapply keeps single sphere"
        );
        Assert(
            session.Remove(PartId("Jetty/Post")).Applied
                && Spheres(f).Count == 0
                && root.Handler == null
                && Near(f.MapOf(f.Post).Position, new[] { 1101.0, 10, 14 }),
            "Remove releases"
        );
        var (g, _) = WithFarPost();
        g.Group.Parts.Remove(g.Post);
        g.Parts.Release(g.Post);
        Assert(Spheres(g).Count == 0 && Root(g).Handler == null, "Release of destroyed part frees sphere");
    }

    static void RendererCullersKeepTheirCulling()
    {
        var f = new Fixture();
        var own = OnJetty(f);
        Assert(
            Applies(f, Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }))
                && own.Renders.Count == 2
                && own.Radius == 10
                && Near(own.Registered, new[] { 160.0, 10, 20 })
                && Spheres(f).Single().Kind == CullerKind.Simple
                && NotNull(f.World.Plan).HandOvers.Count == 0,
            "Part renderer culler stays local"
        );

        var g = Plain();
        var container = new FakeCuller
        {
            Id = ".|Helpers.Culling.RendererCuller",
            Simple = false,
            Radius = 100,
            Serialized = 100,
            Renders = { g.Platform.Renderer, g.Jetty.Renderer, g.Post.Renderer },
        };
        g.Group.Cullers.Add(container);
        Assert(Applies(g, Part("far-jetty", "Jetty", new[] { 6100.0, 10, 20 })), "Leaves both spheres");
        var simple = Spheres(g).Single(s => s.Kind == CullerKind.Simple);
        var renderer = Spheres(g).Single(s => s.Kind == CullerKind.Renderer);
        Assert(
            container.Renders.Count == 1 && container.Renders[0] == g.Platform.Renderer && container.Radius == 100,
            "Moved renderers left container"
        );
        foreach (var (sOn, rOn, draws) in new[] { (false, true, false), (true, false, false), (true, true, true) })
        {
            FakeGroupWorld.Show(simple, sOn);
            FakeGroupWorld.Show(renderer, rOn);
            Assert((g.Group.Active && g.Jetty.Active && g.Jetty.Renderer.Enabled) == draws, $"Draws({sOn},{rOn})");
        }
        container.Shows = false;
        Assert(
            Applies(g, Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }))
                && Spheres(g).Single() == simple
                && container.Renders.Count == 3
                && !g.Jetty.Renderer.Enabled
                && !g.Post.Renderer.Enabled
                && g.Platform.Renderer.Enabled,
            "Return restores renderers with culler state"
        );
    }

    static void ListedObjectHandOver()
    {
        var f = Plain();
        var lamps = new FakeCuller
        {
            Id = ".|Helpers.Culling.GameObjectCuller",
            Switcher = true,
            Lists = { f.Lamp, f.Ramp },
            Radius = 6,
            Serialized = 6,
        };
        f.Group.Cullers.Add(lamps);
        Outcome HideLamp(string id) => ApplyOne(f, id, Part(id, "Lamp", active: false));
        var before = HideLamp("hide-lamp");
        Assert(
            !before.Applied && before.Failure == FailureKind.Refused && f.Parts.Read(f.Lamp).Active == null,
            "Listed part refuses Enabled"
        );
        Assert(
            Applies(f, Part("far-lamp", "Lamp", new[] { 1160.0, 12, 30 }))
                && lamps.Lists.Count == 1
                && lamps.Lists[0] == f.Ramp
                && lamps.Radius == 6,
            "Handed over"
        );
        var observed = f.World.Observe(f.Group);
        Assert(
            observed.Cullers.Single(c => c.Id == lamps.Id).Listed.SequenceEqual(new object[] { f.Ramp, f.Lamp })
                && observed.Parts.Single(p => ReferenceEquals(p.Handle, f.Lamp)).CullerSwitched,
            "Readers still see listing"
        );
        var after = HideLamp("hide-lamp-after");
        Assert(
            !after.Applied
                && after.Failure == FailureKind.Refused
                && after.Error == before.Error
                && f.Parts.Read(f.Lamp).Active == null,
            "Refusal unchanged"
        );
        var sphere = Spheres(f).Single(s => s.Kind == CullerKind.GameObject);
        FakeGroupWorld.Show(sphere, false);
        Assert(!f.Lamp.Active && f.Ramp.Active, "Sphere hides lamp");
        FakeGroupWorld.Show(sphere, true);
        Assert(f.Lamp.Active, "Sphere shows lamp");
        lamps.Lists.Add(f.Platform);
        Assert(
            Applies(f, Part("far-lamp", "Lamp", new[] { 1170.0, 12, 30 }))
                && lamps.Lists.SequenceEqual(new[] { f.Ramp, f.Platform })
                && f.World.Culling.HandedOver(lamps).SequenceEqual(new object[] { f.Lamp }),
            "External list untouched"
        );
        lamps.Shows = false;
        Assert(
            Applies(f, Part("far-lamp", "Lamp", new[] { 1097.0, 12, 20 }))
                && !f.Lamp.Active
                && lamps.Lists.Count(l => l == f.Lamp) == 1
                && lamps.Lists[0] == f.Lamp
                && lamps.Lists.Count == 3
                && !Spheres(f).Any(s => s.Kind == CullerKind.GameObject),
            "Returns once with culler state"
        );
        Assert(
            Applies(f, Part("far-lamp", "Lamp", new[] { 1097.0, 12, 20 })) && lamps.Lists.Count(l => l == f.Lamp) == 1,
            "No duplicate on reapply"
        );

        var g = Plain();
        var root = Root(g);
        var unmoved = new FakeCuller
        {
            Id = ".|Helpers.Culling.GameObjectCuller",
            Switcher = true,
            Lists = { g.Ramp },
            Radius = 6,
            Serialized = 6,
        };
        g.Group.Cullers.Add(unmoved);
        Assert(Applies(g, Part("far-post", "Jetty/Post", FarPost)), "Other part moves");
        unmoved.Shows = false;
        g.Ramp.Active = false;
        FakeGroupWorld.See(g.Group, root, false);
        FakeGroupWorld.See(g.Group, root, true);
        Assert(
            !g.Ramp.Active && g.Platform.Active && unmoved.Lists.Single() == g.Ramp,
            "Unmoved listed part stays its culler's"
        );
        Assert(
            Applies(g, Part("far-post", "Jetty/Post", new[] { 1170.0, 10, 14 }))
                && !g.Ramp.Active
                && !NotNull(g.World.Plan).Nodes.Any(n => n.Handle == g.Ramp),
            "Later edit leaves it to culler"
        );
    }

    static void MovedPartBelowListedObjectShows()
    {
        foreach (var empty in new[] { false, true })
        foreach (var simple in new[] { true, false })
        {
            var f = Plain();
            f.Jetty.Empty = empty;
            if (!simple)
            {
                f.Group.Cullers.Clear();
                f.Group.RootCulling = null;
            }
            var lister = Lister(f);
            Assert(
                Applies(f, Part("far-post", "Jetty/Post", FarPost))
                    && lister.Lists.Count == 0
                    && lister.Radius == 8
                    && f.World.Culling.HandedOver(lister).Single() == f.Jetty,
                "Jetty handed over"
            );
            var own = Spheres(f).Single(s => s.Owner == f.Post);
            if (empty)
            {
                Assert(
                    Spheres(f).Count == 1
                        && !Spheres(f).Any(s => s.Owner == f.Jetty)
                        && Near(f.World.Native.Sphere(own).ToArray(), new[] { 1160.0, 10, 14, Math.Sqrt(0.75) })
                        && f.World.Culling.Regions(f.Group).Select(r => r.Owner).SequenceEqual(new object[] { f.Post }),
                    "Empty parent uses part sphere only"
                );
                lister.Shows = false;
                Assert(f.Jetty.Active && f.Post.Active, "Post sphere keeps jetty on");
                FakeGroupWorld.Show(own, false);
                Assert(!f.Jetty.Active, "Hidden own sphere hides jetty");
                FakeGroupWorld.Show(own, true);
                Assert(f.Jetty.Active && f.Post.Active, "Visible own sphere restores");
            }
            else
            {
                var standIn = Spheres(f).Single(s => s.Owner == f.Jetty);
                Assert(
                    Near(f.World.Native.Sphere(standIn).ToArray(), new[] { 1100.0, 10, 20, 8 }),
                    "Stand-in uses culler sphere"
                );
                FakeGroupWorld.Show(standIn, false);
                Assert(f.Jetty.Active && f.Post.Active, "Post sphere shows");
                FakeGroupWorld.Show(own, false);
                Assert(!f.Jetty.Active, "Both hidden hides jetty");
                FakeGroupWorld.Show(standIn, true);
                Assert(f.Jetty.Active && !f.Post.Active, "Stand-in only hides post");
                lister.Shows = false;
            }
            Assert(
                Applies(f, Part("far-post", "Jetty/Post", new[] { 1101.0, 10, 14 }))
                    && Spheres(f).Count == 0
                    && lister.Lists.Single() == f.Jetty
                    && !f.Jetty.Active,
                "Return restores list and state"
            );
        }
    }

    static void StandInAndEmptyListedObjectCases()
    {
        foreach (var kind in new[] { "renderer", "collider", "child", "light", "own-collider" })
        {
            var f = Plain();
            f.Jetty.Empty = true;
            if (kind == "renderer" || kind == "collider")
            {
                f.Jetty.Unreadable = true;
                if (kind == "renderer")
                    f.Jetty.Renders = true;
                else
                    f.Jetty.Collides = true;
                var corners = f.World.Presence(f.Jetty, new object[] { f.Post });
                Assert(corners.Count == 1 && Near(corners[0], new[] { 1100.0, 10, 14 }), kind + " unreadable -> point");
            }
            else if (kind == "child")
                BelowJetty(f, "Rail", new[] { -1.0, 0, -6 });
            else if (kind == "light")
                f.Jetty.Lights = true;
            else
                f.Jetty.Collides = true;
            Lister(f);
            Assert(Applies(f, Part("far-post", "Jetty/Post", FarPost)), "Applies");
            var standIn = Spheres(f).SingleOrDefault(s => s.Owner == f.Jetty);
            Assert(
                standIn != null && Near(f.World.Native.Sphere(standIn).ToArray(), new[] { 1100.0, 10, 20, 8 }),
                kind + " keeps stand-in"
            );
        }
        var g = Plain();
        g.Jetty.Empty = true;
        var gl = Lister(g);
        Assert(Applies(g, Part("near-post", "Jetty/Post", new[] { 1100.0, 10, 28.8 })), "Moves into simple sphere");
        var gs = Spheres(g).SingleOrDefault(s => s.Owner == g.Jetty);
        Assert(
            gs != null
                && Near(g.World.Native.Sphere(gs).ToArray(), new[] { 1100.0, 10, 20, 8 })
                && !Spheres(g).Any(s => s.Owner == g.Post)
                && gl.Lists.Count == 0
                && g.World.Culling.HandedOver(gl).Single() == g.Jetty,
            "Keeps stand-in for game sphere"
        );
        gl.Shows = false;
        FakeGroupWorld.Show(NotNull(gs), false);
        Assert(g.Jetty.Active && g.Post.Active, "Simple sphere keeps post shown");

        var h = Plain();
        h.Jetty.Empty = true;
        var hl = Lister(h);
        var (_, mapEditor, session) = Session(h);
        Assert(
            session.Edit(PartId("Jetty/Post"), new Placement(FarPost, Identity), null).Applied
                && Spheres(h).Single().Owner == h.Post
                && hl.Lists.Count == 0,
            "Edit hands over"
        );
        mapEditor.Undo();
        Assert(Spheres(h).Count == 0 && hl.Lists.Single() == h.Jetty, "Undo returns");
        mapEditor.Redo();
        Assert(
            Spheres(h).Single().Owner == h.Post
                && hl.Lists.Count == 0
                && h.World.Culling.Regions(h.Group).Single().Owner == h.Post,
            "Redo restores"
        );
        Assert(
            session.Remove(PartId("Jetty/Post")).Applied && Spheres(h).Count == 0 && hl.Lists.Single() == h.Jetty,
            "Remove returns"
        );
    }

    static void NestedListedObjectsPlanTheSameInAnyOrder()
    {
        foreach (var wideFirst in new[] { true, false })
        {
            var f = Plain();
            f.Group.Cullers.Clear();
            f.Group.RootCulling = null;
            var frame = BelowJetty(f, "Frame", new[] { 0.0, 0, -6 });
            frame.Empty = true;
            var pin = BelowJetty(f, "Pin", new[] { 0.0, 0, -6 }, frame);
            var wide = new FakeCuller
            {
                Id = ".|Wide|Helpers.Culling.GameObjectCuller",
                Switcher = true,
                Lists = { f.Jetty },
                Radius = 100,
                Serialized = 100,
            };
            var narrow = new FakeCuller
            {
                Id = ".|Narrow|Helpers.Culling.GameObjectCuller",
                Switcher = true,
                Lists = { frame },
                Radius = 2,
                Serialized = 2,
            };
            if (wideFirst)
            {
                f.Group.Cullers.Add(wide);
                f.Group.Cullers.Add(narrow);
            }
            else
            {
                f.Group.Cullers.Add(narrow);
                f.Group.Cullers.Add(wide);
            }
            Assert(
                Applies(
                    f,
                    Part("far-post", "Jetty/Post", new[] { 1100.0, 10, 5020 }),
                    Part("near-pin", "Jetty/Frame/Pin", new[] { 1100.0, 10, 40 })
                ),
                "Applies"
            );
            var owners = Spheres(f).Select(s => s.Owner).ToList();
            var own = Spheres(f).Single(s => s.Owner == frame);
            var jetty = Spheres(f).Single(s => s.Owner == f.Jetty);
            Assert(
                owners.Count == 3
                    && owners.Contains(f.Post)
                    && !owners.Contains(pin)
                    && Near(f.World.Native.Sphere(own).ToArray(), new[] { 1100.0, 10, 20, 2 })
                    && wide.Lists.Count == 0
                    && narrow.Lists.Count == 0,
                "Stand-ins order independent"
            );
            FakeGroupWorld.Show(own, false);
            Assert(frame.Active && pin.Active, "Wide stand-in shows pin");
            FakeGroupWorld.Show(jetty, false);
            Assert(!pin.Active, "Both hidden hides pin");
        }
    }

    static void PresenceMayBeEmptyAndTheAnchorStandsInForIt()
    {
        var f = Plain();
        f.Jetty.Empty = true;
        f.Post.Empty = true;
        Assert(
            f.World.Presence(f.Jetty, null).Count == 0 && f.World.Presence(f.Post, null).Count == 0,
            "Empty has no corners"
        );
        f.Post.Lights = true;
        Assert(
            f.World.Presence(f.Jetty, null).Count == 1
                && Near(f.World.Presence(f.Jetty, null)[0], new[] { 1101.0, 10, 14 }),
            "Light is point"
        );
        f.Jetty.Renders = true;
        Assert(f.World.Presence(f.Jetty, null).Count == 8, "Renderer overrides light");
        f.Jetty.Empty = true;
        f.Post.Empty = true;
        f.Post.Collides = true;
        Assert(
            f.World.Presence(f.Jetty, null).Count == 8 && f.World.Presence(f.Jetty, new object[] { f.Post }).Count == 0,
            "Collider cube minus excluded"
        );
        var g = Plain();
        g.Post.Empty = true;
        Assert(
            Applies(g, Part("far-post", "Jetty/Post", FarPost))
                && Spheres(g).Single() is FakeRegistration own
                && own.Owner == g.Post
                && Near(g.World.Native.Sphere(own).ToArray(), new[] { 1160.0, 10, 14, 0 }),
            "Zero-radius sphere at anchor"
        );
    }

    static void SeveralMovedPartsBelowAnEmptyListedObject()
    {
        foreach (var emptyReturning in new[] { false, true })
        foreach (var returning in new[] { "Post", "Rail" })
        {
            var f = Plain();
            f.Jetty.Empty = true;
            var rail = BelowJetty(f, "Rail", new[] { -1.0, 0, -6 });
            if (emptyReturning)
                (returning == "Post" ? f.Post : rail).Empty = true;
            var lister = Lister(f);
            Assert(
                Applies(
                    f,
                    Part("far-post", "Jetty/Post", FarPost),
                    Part("far-rail", "Jetty/Rail", new[] { 1100.0, 10, 5020 })
                ),
                "Both move out"
            );
            var post = Spheres(f).Single(s => s.Owner == f.Post);
            var far = Spheres(f).Single(s => s.Owner == rail);
            Assert(
                Spheres(f).Count == 2
                    && !Spheres(f).Any(s => s.Owner == f.Jetty)
                    && lister.Lists.Count == 0
                    && Near(f.World.Native.Sphere(far).Take(3).ToArray(), new[] { 1100.0, 10, 5020 })
                    && Near(f.World.Native.Sphere(post).Take(3).ToArray(), FarPost),
                "Spheres at parts"
            );
            if (!emptyReturning)
            {
                lister.Shows = false;
                FakeGroupWorld.Show(post, false);
                Assert(f.Jetty.Active && rail.Active && !f.Post.Active, "One sphere keeps jetty on");
                FakeGroupWorld.Show(far, false);
                Assert(!f.Jetty.Active, "Both hidden hides jetty");
                FakeGroupWorld.Show(post, true);
                FakeGroupWorld.Show(far, true);
            }
            var stays = returning == "Post" ? rail : f.Post;
            Assert(
                Applies(
                    f,
                    Part("far-post", "Jetty/Post", returning == "Post" ? new[] { 1101.0, 10, 14 } : FarPost),
                    Part(
                        "far-rail",
                        "Jetty/Rail",
                        returning == "Rail" ? new[] { 1099.0, 10, 14 } : new[] { 1100.0, 10, 5020 }
                    )
                ),
                returning + " returns"
            );
            var left = Spheres(f).SingleOrDefault(s => s.Owner == stays);
            var controller = emptyReturning ? left : Spheres(f).SingleOrDefault(s => s.Owner == f.Jetty);
            Assert(
                left != null
                    && controller != null
                    && Spheres(f).Count == (emptyReturning ? 1 : 2)
                    && lister.Lists.Count == 0
                    && f.World.Culling.HandedOver(lister).Single() == f.Jetty,
                "Stand-in iff returned has presence"
            );
            if (!emptyReturning)
                FakeGroupWorld.Show(NotNull(left), false);
            FakeGroupWorld.Show(NotNull(controller), false);
            Assert(!f.Jetty.Active && f.World.Culling.HandedOver().Single().Item3 == false, "Hand-over hides");
            FakeGroupWorld.Show(NotNull(controller), true);
            Assert(f.Jetty.Active && f.World.Culling.HandedOver().Single().Item3, "Hand-over shows");
        }
    }

    static void MovedPartBelowAMovedListedObjectShows()
    {
        foreach (var simple in new[] { true, false })
        {
            var f = Plain();
            if (!simple)
            {
                f.Group.Cullers.Clear();
                f.Group.RootCulling = null;
            }
            Lister(f);
            Assert(
                Applies(
                    f,
                    Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }),
                    Part("far-post", "Jetty/Post", new[] { 1100.0, 10, 5020 })
                ),
                "Both move out"
            );
            var gate = Spheres(f).Single(s => s.Owner == f.Jetty && s.Kind == CullerKind.GameObject);
            var post = Spheres(f).Single(s => s.Owner == f.Post);
            FakeGroupWorld.Show(gate, false);
            Assert(f.Jetty.Active && f.Post.Active && f.Group.Active, "Post sphere keeps jetty on");
            FakeGroupWorld.Show(post, false);
            Assert(!f.Jetty.Active, "Both hidden hides jetty");
            FakeGroupWorld.Show(gate, true);
            Assert(f.Jetty.Active && !f.Post.Active, "Gate only hides post");
        }
    }

    static void PartInsideAListedSphereButOutsideTheSimpleSphereGetsItsOwn()
    {
        var f = Plain();
        var root = Root(f);
        Lister(f, 100);
        Assert(Applies(f, Part("far-post", "Jetty/Post", FarPost)), "Applies");
        var own = Spheres(f).SingleOrDefault(s => s.Owner == f.Post);
        Assert(own != null && own.Culler == root && own.Kind == CullerKind.Simple, "Gets simple sphere stand-in");
        FakeGroupWorld.See(f.Group, root, false);
        Assert(
            f.Group.Active && f.Jetty.Active && f.Post.Active && !f.Platform.Active,
            "Simple sphere hides platform only"
        );
        FakeGroupWorld.Show(NotNull(own), false);
        Assert(!f.Group.Active, "Both hidden hides group");
    }

    static (Func<string, Node> At, IReadOnlyList<SceneObjectVerdict> verdicts, string[] parts) BuildExtractWorld(
        IEnumerable<string[]> rows,
        IEnumerable<string> listed,
        bool markAll
    )
    {
        var world = new Node("World");
        Node At(string path)
        {
            var node = world;
            foreach (var name in path.Split('/').Skip(1))
            {
                var next = node.Kids.FirstOrDefault(k => k.Name == name);
                if (next == null)
                    node.Kids.Add(next = new Node(name));
                node = next;
            }
            return node;
        }
        foreach (var row in rows)
            At(row[1]).With(row[0]);
        foreach (var path in listed)
            At(path);
        void Mark(Node node)
        {
            node.Physical = markAll || node.Kids.Count == 0;
            node.HasFamily = node.Own.Contains(SceneObjectRules.CrossingController);
            foreach (var kid in node.Kids)
                Mark(kid);
        }
        Mark(world);
        var verdicts = SceneObjectRules.Classify(world);
        return (
            At,
            verdicts,
            SceneObjectRules
                .Parts(verdicts)
                .Where(v => v.Disposition == PartDisposition.Part)
                .Select(v => v.Path)
                .ToArray()
        );
    }

    static void GameObjectCullersAndListedChildObjects()
    {
        const string culler = "Helpers.Culling.GameObjectCuller",
            crossing = "World/Roads Bryson/Grade Crossing - Main";
        var rows = new[]
        {
            new[] { culler, crossing },
            new[] { SceneObjectRules.CrossingController, crossing },
            new[] { "Track.TrackCurveMeshBuilder", crossing + "/Crossing Pad" },
            new[] { "Track.TrackMarker", crossing + "/Crossing Pad" },
            new[] { "Track.KeyValueLampMaterialController", crossing + "/Signal 1/Signal 1" },
            new[] { "Track.KeyValueLampMaterialController", crossing + "/Signal 2/Signal 2" },
            new[] { "Track.TrackSpan", crossing + "/Track 1 Island" },
        };
        var listed = new[] { new[] { crossing, crossing + "/Signal 1" }, new[] { crossing, crossing + "/Signal 2" } };
        var (at, verdicts, parts) = BuildExtractWorld(rows, Array.Empty<string>(), markAll: true);
        Assert(
            at(crossing).Own.Contains(SceneObjectRules.CrossingController)
                && !verdicts.Any(v =>
                    v.Disposition == GroupDisposition.Group
                    && (crossing == v.Path || crossing.StartsWith(v.Path + "/", StringComparison.Ordinal))
                )
                && !parts.Any(p => p == crossing || p.StartsWith(crossing + "/", StringComparison.Ordinal)),
            "Crossing culler is not a scene-object group or part"
        );
        var (_, _, listedParts) = BuildExtractWorld(rows, listed.Select(l => l[1]), markAll: false);
        Assert(
            !listed
                .Select(l => l[1])
                .Any(p => listedParts.Any(part => p == part || p.StartsWith(part + "/", StringComparison.Ordinal))),
            "No listed signal is a child object"
        );
        const string lamp = "World/Large Scenery/Town/Shed/Lamp";
        var withLampRows = rows.Concat(
            new[]
            {
                new[] { "UnityEngine.MeshRenderer", lamp },
                new[] { culler, "World/Large Scenery/Town/Shed" },
                new[] { SceneObjectRules.AreaProgression, "World/Large Scenery/Town" },
            }
        );
        var allListed = listed.Select(l => l[1]).Append(lamp).ToArray();
        var (_, _, foundParts) = BuildExtractWorld(withLampRows, allListed, markAll: false);
        Assert(
            allListed
                .Where(p => foundParts.Any(part => p == part || p.StartsWith(part + "/", StringComparison.Ordinal)))
                .SequenceEqual(new[] { lamp }),
            "Detects listed child object"
        );
    }

    static void EndingThePatcherReturnsTheCullingToTheGame()
    {
        var f = Plain();
        var root = Root(f);
        var lamps = new FakeCuller
        {
            Id = ".|Helpers.Culling.GameObjectCuller",
            Switcher = true,
            Lists = { f.Lamp, f.Ramp },
            Radius = 6,
            Serialized = 6,
        };
        f.Group.Cullers.Add(lamps);
        var container = new FakeCuller
        {
            Id = ".|Helpers.Culling.RendererCuller",
            Simple = false,
            Radius = 100,
            Serialized = 100,
            Renders = { f.Platform.Renderer, f.Jetty.Renderer, f.Post.Renderer },
        };
        f.Group.Cullers.Add(container);
        Assert(
            Applies(
                f,
                Part("far-lamp", "Lamp", new[] { 1160.0, 12, 30 }),
                Part("far-jetty", "Jetty", new[] { 6100.0, 10, 20 })
            )
                && lamps.Lists.Count == 1
                && container.Renders.Count == 1
                && root.Handler != null
                && Spheres(f).Count > 0,
            "Own culling active"
        );
        FakeGroupWorld.See(f.Group, root, false);
        Assert(f.Group.Active, "Moved parts keep root on");
        f.Scene.Dispose();
        Assert(
            Spheres(f).Count == 0
                && root.Handler == null
                && lamps.Lists.Count == 2
                && lamps.Lists.Count(l => l == f.Lamp) == 1
                && container.Renders.Count == 3
                && !f.Group.Active,
            "Dispose restores game culling"
        );
        FakeGroupWorld.See(f.Group, root, true);
        FakeGroupWorld.See(f.Group, root, false);
        Assert(!f.Group.Active, "Game handler active");
        var (g, _) = WithFarPost();
        var other = Root(g);
        g.World.Culling.Unload();
        FakeGroupWorld.See(g.Group, other, false);
        Assert(!g.Group.Active, "Unowned handler forwards to game");
    }

    static void InstallWaitsForTheGamesCuller()
    {
        void WaitStart(Fixture fx, FakeCuller culler, string mod, Action beforeWake, Action afterWake)
        {
            Assert(Applies(fx, mod), "Applied while waiting");
            beforeWake();
            var calls = fx.World.Native.ManagerCalls + fx.World.Native.Writes;
            fx.World.Culling.Tick();
            fx.World.Culling.Tick();
            Assert(fx.World.Native.ManagerCalls + fx.World.Native.Writes == calls, "Idle while asleep");
            FakeGroupWorld.Start(culler);
            fx.World.Culling.Tick();
            Assert(Idle(fx), "Installed on start leaves nothing pending");
            afterWake();
        }
        var f = Plain();
        var root = Root(f);
        root.Started = false;
        WaitStart(
            f,
            root,
            Part("far-post", "Jetty/Post", FarPost),
            () => Assert(root.Handler == null && f.Post.Active, "Root waits"),
            () =>
            {
                Assert(root.Handler != null, "Root wrapped");
                FakeGroupWorld.See(f.Group, root, false);
                Assert(f.Group.Active && !f.Platform.Active, "Operates");
            }
        );
        var g = new Fixture();
        var own = OnJetty(g);
        own.Simple = true;
        own.Started = false;
        WaitStart(
            g,
            own,
            Part("far-jetty", "Jetty", new[] { 1160.0, 10, 20 }),
            () => Assert(own.Handler == null && Root(g).Handler != null, "Part waits"),
            () => Assert(own.Handler != null, "Part wrapped")
        );
        var h = Plain();
        var asleep = new FakeCuller
        {
            Id = ".|Helpers.Culling.RendererCuller",
            Simple = false,
            Radius = 100,
            Serialized = 100,
            Started = false,
            Renders = { h.Jetty.Renderer, h.Post.Renderer },
        };
        h.Group.Cullers.Add(asleep);
        WaitStart(
            h,
            asleep,
            Part("far-jetty", "Jetty", new[] { 6100.0, 10, 20 }),
            () =>
                Assert(
                    asleep.Renders.Count == 2 && !Spheres(h).Any(s => s.Kind == CullerKind.Renderer),
                    "Renderer waits"
                ),
            () =>
                Assert(
                    asleep.Renders.Count == 0 && Spheres(h).Any(s => s.Kind == CullerKind.Renderer),
                    "Renderer hands over"
                )
        );
        var k = Plain();
        k.World.Native.NoManager = true;
        Assert(Applies(k, Part("far-post", "Jetty/Post", FarPost)) && Spheres(k).Count == 0, "NoManager waits");
        k.World.Native.NoManager = false;
        k.World.Culling.Tick();
        Assert(Spheres(k).Count == 1 && Idle(k), "Registers when ready");
    }

    static void StaleCallbacksWriteNothing()
    {
        var (f, own) = WithFarPost();
        var (_, _, session) = Session(f);
        var writes = f.World.Native.Writes;
        f.World.Native.ManagersGone = true;
        FakeGroupWorld.Show(own, false);
        f.World.Native.ManagersGone = false;
        Assert(f.World.Native.Writes == writes && f.Post.Active, "Gone manager ignored");
        f.Group.Parts.Remove(f.Post);
        FakeGroupWorld.Show(own, false);
        f.Group.Parts.Add(f.Post);
        Assert(f.World.Native.Writes == writes, "Destroyed part ignored");
        Assert(
            session.Edit(PartId("Jetty/Post"), new Placement(FarPost, Identity), null).Applied
                && session.Remove(PartId("Jetty/Post")).Applied
                && own.Removed,
            "Removal releases"
        );
        writes = f.World.Native.Writes;
        FakeGroupWorld.Show(own, false);
        Assert(f.World.Native.Writes == writes && f.Post.Active, "Removed registration ignored");
        var (g, sphere) = WithFarPost();
        var faults = new List<string>();
        g.World.Culling.Fault = (text, _) => faults.Add(text);
        g.World.Native.FailWrites = true;
        FakeGroupWorld.Show(sphere, false);
        FakeGroupWorld.Show(sphere, false);
        Assert(faults.Count == 1, "Failure reported once");
        g.World.Native.FailWrites = false;
        g.World.Culling.Tick();
        Assert(!g.Post.Active && Idle(g), "Next tick repairs");
    }

    static void AGroupThatLeavesUnregistersItsCulling()
    {
        const string Other = "World/Large Scenery/Whittier/Whittier Saw Mill Culled";
        var (f, post) = WithFarPost();
        var second = new FakeGroup();
        f.World.Objects[Other] = new List<object> { second };
        f.World.PartsAt[Other + "/Lamp"] = new List<object> { second.Parts[2] };
        Assert(
            Applies(
                f,
                Part("far-post", "Jetty/Post", FarPost),
                Mod("far-lamp", Other + "/Lamp", ChildObjects.Structure, new[] { 1160.0, 10, 30 })
            )
                && Spheres(f).Count == 2,
            "Both register"
        );
        f.World.Native.FailAlive = target =>
            ReferenceEquals(target, f.Group) ? new InvalidOperationException("only the mill") : null;
        f.World.Objects.Remove(Other);
        RecordingLog.Capture(false, () => f.World.Culling.Tick());
        Assert(
            Spheres(f).Count == 1 && Spheres(f).Single() == post,
            "Only the surviving group's sphere stays registered"
        );
    }

    static void UnloadReadsNoCullingManager()
    {
        var (f, _) = WithFarPost();
        f.World.Native.Unloading = true;
        var calls = f.World.Native.ManagerCalls;
        f.World.RefreshCulling(f.Group, NotNull(f.World.Plan));
        f.World.Observe(f.Group);
        f.World.Culling.Tick();
        f.World.Culling.Unload();
        Assert(f.World.Native.ManagerCalls == calls && Idle(f), "Unload avoids manager calls");
        f.World.Native.Unloading = false;
        f.World.Native.Registered.Clear();
        Assert(
            new PatchEngine(f.Scene)
                .Apply(Doc(Part("far-post", "Jetty/Post", FarPost)))
                .Outcomes.Values.All(o => o.Applied)
                && Spheres(f).Count == 1,
            "Next load registers"
        );
    }

    static void ReplacedHandlerIsRetained()
    {
        var f = new Fixture();
        var own = OnJetty(f);
        own.Simple = true;
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(new[] { 1160.0, 10, 20 }, Identity), null).Applied
                && own.Handler != null,
            "Wrapped"
        );
        Action other = () => { };
        own.Handler = other;
        Assert(session.Remove(PartId("Jetty")).Applied && own.Handler == other, "Replaced handler retained");
    }
}
