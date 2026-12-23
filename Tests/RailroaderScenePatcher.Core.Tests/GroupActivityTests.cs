// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class GroupActivityTests
{
    const string SignPath = "World/Large Scenery/Alarka Signs/Speed Sign",
        OtherPath = "World/Large Scenery/Alarka Signs/Yard Limit";
    internal static readonly TargetIdentity Sign = new TargetIdentity(
        "BushnellWhittier",
        SignPath,
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );
    static readonly TargetIdentity Other = new TargetIdentity(
        "BushnellWhittier",
        OtherPath,
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );

    static string Target(string path = SignPath) =>
        "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\""
        + path
        + "\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"}";

    static string Item(string id, string content, string path = SignPath) =>
        "\"" + id + "\":{" + Target(path) + "," + content + ",\"dependsOn\":[]}";

    const string ToExtension =
        "\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"a\",\"distance\":5}}";
    const string Moved = "\"placement\":{\"mode\":\"fixed\",\"position\":[1030,1,2],\"rotation\":[0,0,0,1]}";

    internal static (FakeMarkerWorld world, FakeMarker sign, FakeMarker other, TrackMarkerScene scene) Setup()
    {
        var world = new FakeMarkerWorld();
        var sign = new FakeMarker
        {
            Id = "Mwp1",
            Segment = "S9sc",
            End = "a",
            Distance = 120,
        };
        var other = new FakeMarker
        {
            Id = "Mkwd",
            Segment = "Sjdl",
            End = "b",
            Distance = 38.6,
            Position = new double[] { 70, 3, 4 },
        };
        world.Objects[SignPath] = new List<object> { sign };
        world.Objects[OtherPath] = new List<object> { other };
        world.Relative(sign);
        world.Relative(other);
        world.Load(other);
        world.LoadFollower(sign);
        return (world, sign, other, new TrackMarkerScene(world, Capability.Unchecked));
    }

    static string Registered(FakeMarkerWorld world, FakeMarker m)
    {
        var entries = world.Registrations(m);
        return entries.Count == 0 ? "none"
            : entries.Count == 1 ? entries[0].Bucket
            : entries.Count + " entries";
    }

    static string Subscription(FakeMarker m) =>
        (m.Observing ? m.ObservedGroup ?? "-" : "unobserved") + "|" + m.Subscriptions + (m.Held ? "|held" : "");

    public static void Run()
    {
        RebindingMovesTheGroupSubscription();
        ExplicitDisableHoldsThroughGroupActivation();
        WithoutDisableGroupActivityContinues();
        ExplicitEnableOfAFollowerIsRefused();
        RemovingTheDisableReturnsActivityToTheGroup();
        FailedApplicationRestoresSubscriptionAndHold();
        FollowingPlacementKeepsGroupActivity();
        SaveAndReloadReproduceTheHoldOnce();
        OmittedActivityKeepsAnotherModsDisable();
        OmittedActivityKeepsADisableInTheSameScenePatchFile();
        GizmoPreviewKeepsTheDisable();
        Console.WriteLine(
            "PASS: group subscriptions, explicit-disable precedence, native group activity and restoration"
        );
    }

    static void RebindingMovesTheGroupSubscription()
    {
        var (world, sign, other, scene) = Setup();
        Assert(
            Subscription(sign) == "ela|1" && sign.Active && Registered(world, sign) == "S9sc",
            "follower observes bound group"
        );
        var engine = new PatchEngine(scene);
        for (var i = 0; i < 4; i++)
            Assert(engine.Apply(Doc(Item("rebind", ToExtension))).Outcomes["rebind"].Applied, "rebind " + i);
        Assert(
            Subscription(sign) == "extension|1" && sign.Active && Registered(world, sign) == "Nnew",
            "rebinding keeps single subscription on new group"
        );
        world.SetGroupEnabled("ela", false);
        Assert(sign.Active && Registered(world, sign) == "Nnew", "old group no longer controls");
        world.SetGroupEnabled("ela", true);
        world.SetGroupEnabled("extension", false);
        Assert(!sign.Active && Registered(world, sign) == "none", "new group deactivates and removes registration");
        world.SetGroupEnabled("extension", true);
        Assert(
            sign.Active
                && Registered(world, sign) == "Nnew"
                && Subscription(other) == "unobserved|0"
                && Registered(world, other) == "Sjdl",
            "new group reactivates; unrelated untouched"
        );
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Item("detach", "\"relationships\":{\"trackMarker\":{\"detach\":true}}")))
                .Outcomes["detach"]
                .Applied
                && Subscription(sign) == "unobserved|0",
            "detached follower observes no group"
        );
    }

    static void ExplicitDisableHoldsThroughGroupActivation()
    {
        var (world, sign, _, scene) = Setup();
        var engine = new PatchEngine(scene);
        var doc = Doc(Item("disable", ToExtension + ",\"active\":false"));
        for (var i = 0; i < 4; i++)
            Assert(engine.Apply(doc).Outcomes["disable"].Applied, "disable " + i);
        Assert(
            !sign.Active
                && sign.Held
                && Subscription(sign) == "extension|1|held"
                && Registered(world, sign) == "none"
                && sign.Activations == 0,
            "disable holds without activating"
        );
        for (var i = 0; i < 2; i++)
        {
            world.SetGroupEnabled("extension", false);
            world.SetGroupEnabled("extension", true);
            Assert(
                !sign.Active && sign.Activations == 0 && Registered(world, sign) == "none",
                "group activation keeps disable"
            );
            if (i == 0)
                Assert(
                    engine.Apply(doc).Outcomes["disable"].Applied && sign.Activations == 0,
                    "repeat after group activation never activates"
                );
        }
    }

    static void WithoutDisableGroupActivityContinues()
    {
        var (world, sign, _, scene) = Setup();
        Assert(
            new PatchEngine(scene).Apply(Doc(Item("move", Moved))).Outcomes["move"].Applied
                && sign.Position[0] == 30
                && Subscription(sign) == "ela|1"
                && sign.Active,
            "placement leaves group activity"
        );
        world.SetGroupEnabled("ela", false);
        Assert(
            !sign.Active
                && new PatchEngine(scene).Apply(Doc(Item("move", Moved))).Outcomes["move"].Applied
                && !sign.Active,
            "group deactivates and repeat placement keeps off"
        );
        world.SetGroupEnabled("ela", true);
        Assert(sign.Active && Registered(world, sign) == "S9sc", "group reactivates");
    }

    static void ExplicitEnableOfAFollowerIsRefused()
    {
        var (world, sign, other, scene) = Setup();
        world.SetGroupEnabled("ela", false);
        world.Mutations = 0;
        var refused = new PatchEngine(scene)
            .Apply(
                Doc(
                    Item("enable", Moved + ",\"active\":true")
                        + ","
                        + Item("independent", "\"active\":false", OtherPath)
                )
            )
            .Outcomes;
        Assert(
            !refused["enable"].Applied
                && refused["enable"].Failure == FailureKind.Refused
                && refused["enable"].RefusalCode == RefusalCode.GroupEnable
                && !sign.Active
                && sign.Position[0] == 20
                && refused["independent"].Applied
                && !other.Active,
            "explicit enable of follower refused before mutation; independent applies"
        );
    }

    static (
        FakeMarkerWorld world,
        FakeMarker sign,
        FakeMarker other,
        PatchEditingSession session,
        NativeMapEditor mapEditor,
        Store store
    ) Session(string? patch = null, FakeTrackScene? tracks = null)
    {
        var (world, sign, other, markers) = Setup();
        var capabilities = new SceneCapabilities(() => world.MapIds) { Tracks = tracks };
        capabilities.Add(markers);
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(capabilities), mapEditor, store);
        mapEditor.Session = session;
        return (world, sign, other, session, mapEditor, store);
    }

    static JObject Only(PatchEditingSession session) =>
        (JObject)NotNull(NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single().First);

    static void RemovingTheDisableReturnsActivityToTheGroup()
    {
        var (world, sign, _, session, mapEditor, _) = Session();
        var enable = session.Edit(Sign, null, true);
        Assert(
            !enable.Applied && enable.Failure == FailureKind.Refused && mapEditor.UndoGroups.Count == 0,
            "editing refuses enable of follower: " + enable.Failure + " / " + enable.Error
        );
        Assert(
            session.Edit(Sign, null, false).Applied && !sign.Active && sign.Held && sign.Activations == 0,
            "editing disables with hold"
        );
        Assert(
            session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 5))).Applied
                && Subscription(sign) == "extension|1|held"
                && !sign.Active
                && sign.Activations == 0,
            "rebind moves subscription under hold"
        );
        world.SetGroupEnabled("extension", false);
        Assert(
            session.HasActivityValue(Sign) && !session.HasActivityValue(Other),
            "activity value recorded only for disabled sign"
        );
        var cleared = session.ClearActivity(Sign);
        Assert(
            !session.HasActivityValue(Sign)
                && session.IsChanged(Sign)
                && cleared.Applied
                && !sign.Held
                && !sign.Active
                && Subscription(sign) == "extension|1"
                && Only(session)["active"] == null
                && Only(session)["relationships"] != null,
            "ClearActivity returns activity to disabled group and keeps binding"
        );
        world.SetGroupEnabled("extension", true);
        Assert(sign.Active && Registered(world, sign) == "Nnew", "group then activates");
        mapEditor.Undo();
        world.SetGroupEnabled("extension", false);
        world.SetGroupEnabled("extension", true);
        Assert(!sign.Active && sign.Held, "Undo restores hold");
        Assert(!session.ClearActivity(Other).Applied, "ClearActivity on absent value refused");
        Assert(
            session.Remove(Sign).Applied
                && !sign.Held
                && sign.Active
                && Subscription(sign) == "ela|1"
                && Registered(world, sign) == "S9sc",
            "Remove returns native binding and group activity"
        );
        world.SetGroupEnabled("ela", false);
        Assert(!sign.Active, "group drives after Remove");
        world.SetGroupEnabled("ela", true);
        mapEditor.Undo();
        Assert(
            sign.Held && !sign.Active && Subscription(sign) == "extension|1|held",
            "Undo of Remove restores disable and subscription"
        );
    }

    static void FailedApplicationRestoresSubscriptionAndHold()
    {
        var (world, sign, _, scene) = Setup();
        world.SkipObserve = true;
        var failed = new PatchEngine(scene).Apply(Doc(Item("rebind", ToExtension))).Outcomes["rebind"];
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && Subscription(sign) == "ela|1"
                && sign.Active
                && Registered(world, sign) == "S9sc"
                && sign.Segment == "S9sc",
            "lost subscription restores"
        );
        var (w2, s2, _, session, _, _) = Session();
        Assert(session.Edit(Sign, null, false).Applied && s2.Held, "disabled");
        w2.FailHold = true;
        w2.SkipObserve = true;
        var unverified = session.ClearActivity(Sign);
        Assert(
            !unverified.Applied
                && unverified.Failure == FailureKind.IncompleteCleanup
                && Only(session)["active"] != null,
            "unverified hold release keeps disable"
        );
        var blocked = session.Edit(Sign, null, false);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked, "unverified follower blocks edits");
        w2.FailHold = null;
        Assert(
            session.Recheck(Sign).Applied
                && s2.Held
                && !s2.Active
                && session.ClearActivity(Sign).Applied
                && !s2.Held
                && s2.Active,
            "Recheck unblocks"
        );
    }

    static void FollowingPlacementKeepsGroupActivity()
    {
        var tracks = new FakeTrackScene();
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1050.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        var (world, sign, _, session, _, _) = Session(tracks: tracks);
        Assert(
            session.Follow(Sign, FollowAnchor.Endpoint("N1")).Applied && Subscription(sign) == "ela|1" && sign.Active,
            "Follow keeps group subscription"
        );
        Assert(session.Edit(Sign, null, false).Applied && !sign.Active && sign.Activations == 0, "disabled");
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1060.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && sign.Position[0] == 30
                && !sign.Active
                && sign.Activations == 0
                && Subscription(sign) == "ela|1|held",
            "moved track keeps hold"
        );
        world.SetGroupEnabled("ela", false);
        world.SetGroupEnabled("ela", true);
        Assert(
            !sign.Active
                && sign.Activations == 0
                && session.ClearActivity(Sign).Applied
                && sign.Active
                && Subscription(sign) == "ela|1",
            "ClearActivity restores group activity"
        );
        tracks.Poses["node:N1"] = new TrackPose(new[] { 1070.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        world.SetGroupEnabled("ela", false);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied && sign.Position[0] == 40 && !sign.Active,
            "reconcile does not override disabled group"
        );
    }

    static void SaveAndReloadReproduceTheHoldOnce()
    {
        var (_, _, _, session, mapEditor, store) = Session();
        session.Bind(Sign, MarkerBinding.At(new TrackLocation("Nnew", "a", 5)));
        session.Edit(Sign, null, false);
        Assert(
            session.MinimumPatcherVersion == "0.5.0"
                && mapEditor.Save() == null
                && store.Info.Contains("crankyant/scene-patcher >=0.5.0"),
            "Save raises dependency to 0.5.0"
        );
        var (fresh, freshSign, _, freshScene) = Setup();
        var engine = new PatchEngine(freshScene);
        for (var i = 0; i < 2; i++)
            Assert(engine.Apply(NotNull(store.Patch)).Outcomes.Values.Single().Applied, "reload " + i);
        Assert(
            !freshSign.Active
                && Subscription(freshSign) == "extension|1|held"
                && freshSign.Activations == 0
                && fresh.Buckets.Values.Sum(b => b.Count) == 1,
            "reload converges without activating"
        );
        Assert(
            Session(NotNull(store.Patch).Replace(SignPath, "World/Absent")).session.MinimumPatcherVersion == "0.5.0",
            "unloaded target keeps 0.5.0"
        );
    }

    static void OmittedActivityKeepsAnotherModsDisable()
    {
        var (world, sign, _, scene) = Setup();
        var engine = new PatchEngine(scene);
        Assert(
            engine.Apply(Doc(Item("disable", "\"active\":false")), "packA").Outcomes["disable"].Applied
                && sign.Held
                && !sign.Active,
            "first mod disables"
        );
        Assert(
            engine.Apply(Doc(Item("move", Moved)), "packB").Outcomes["move"].Applied
                && sign.Position[0] == 30
                && sign.Held
                && !sign.Active
                && sign.Activations == 0
                && Subscription(sign) == "ela|1|held",
            "omitted active preserves other mod disable"
        );
        world.SetGroupEnabled("ela", false);
        world.SetGroupEnabled("ela", true);
        Assert(!sign.Active && sign.Activations == 0, "group activation keeps disable");
        Assert(
            engine.Apply(Doc(Item("rebind", ToExtension)), "packC").Outcomes["rebind"].Applied
                && Subscription(sign) == "extension|1|held"
                && !sign.Active
                && sign.Activations == 0,
            "rebind moves subscription under hold"
        );
        for (var i = 0; i < 2; i++)
        {
            Assert(
                engine.Apply(Doc(Item("disable", "\"active\":false")), "packA").Outcomes["disable"].Applied
                    && engine.Apply(Doc(Item("move", Moved)), "packB").Outcomes["move"].Applied
                    && sign.Held
                    && !sign.Active
                    && sign.Activations == 0,
                "repeat preserves disable"
            );
        }
    }

    static void OmittedActivityKeepsADisableInTheSameScenePatchFile()
    {
        var disable = Item("disable", "\"active\":false");
        var move = Item("move", Moved);
        foreach (
            var items in new[]
            {
                disable + "," + move,
                move + "," + disable,
                disable + "," + move.Replace("\"dependsOn\":[]", "\"dependsOn\":[\"disable\"]"),
            }
        )
        {
            var (world, sign, _, scene) = Setup();
            var engine = new PatchEngine(scene);
            for (var i = 0; i < 2; i++)
            {
                var outcomes = engine.Apply(Doc(items)).Outcomes;
                Assert(
                    outcomes.Count == 2
                        && outcomes.Values.All(o => o.Applied)
                        && sign.Position[0] == 30
                        && sign.Held
                        && !sign.Active
                        && sign.Activations == 0
                        && Subscription(sign) == "ela|1|held",
                    "same-file disable preserved"
                );
            }
            world.SetGroupEnabled("ela", false);
            world.SetGroupEnabled("ela", true);
            Assert(!sign.Active && sign.Activations == 0, "group activation keeps disable");
        }
    }

    static void GizmoPreviewKeepsTheDisable()
    {
        var (world, sign, _, markers) = Setup();
        var capabilities = new SceneCapabilities(() => world.MapIds, new FakeMarkerInspection(world));
        capabilities.Add(markers);
        var mapEditor = new NativeMapEditor();
        var engine = new PatchEngine(capabilities);
        var session = new PatchEditingSession(engine, mapEditor, new Store());
        mapEditor.Session = session;
        var inventory = new SceneInventory(capabilities);
        PlacementGesture Begin()
        {
            inventory.Refresh();
            return new PlacementGesture(
                engine,
                session,
                Sign,
                inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, sign)))
            );
        }
        Assert(
            session.Edit(Sign, null, false).Applied && sign.Held && !sign.Active && sign.Activations == 0,
            "disabled"
        );
        var cancelled = Begin();
        foreach (var x in new[] { 1035.0, 1036, 1037 })
            Assert(
                cancelled.Preview(new Placement(new[] { x, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                    && sign.Position[0] == x - 1000
                    && sign.Held
                    && !sign.Active
                    && sign.Activations == 0
                    && Subscription(sign) == "ela|1|held",
                "preview keeps hold"
            );
        world.SetGroupEnabled("ela", false);
        world.SetGroupEnabled("ela", true);
        Assert(
            !sign.Active
                && sign.Activations == 0
                && cancelled.Cancel().Applied
                && sign.Position[0] == 20
                && sign.Held
                && !sign.Active
                && sign.Activations == 0,
            "Cancel restores under hold"
        );
        var completed = Begin();
        Assert(
            completed.Preview(new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                && completed.Complete().Applied
                && sign.Position[0] == 40
                && sign.Held
                && !sign.Active
                && sign.Activations == 0
                && (bool?)Only(session)["active"] == false
                && Only(session)["placement"] != null,
            "Complete keeps disable"
        );
        Assert(session.ClearActivity(Sign).Applied && !sign.Held && sign.Active, "ClearActivity releases hold");
        var free = Begin();
        Assert(
            free.Preview(new Placement(new[] { 1045.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied
                && !sign.Held
                && sign.Active
                && Subscription(sign) == "ela|1"
                && free.Cancel().Applied
                && sign.Active
                && !sign.Held,
            "free preview leaves group-driven activity"
        );
        world.SetGroupEnabled("ela", false);
        Assert(!sign.Active, "group drives after gesture");
    }
}
