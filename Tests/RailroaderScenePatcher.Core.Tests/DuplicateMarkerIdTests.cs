// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class DuplicateMarkerIdTests
{
    static TargetIdentity Marker(string path) => FakeMarkerIdWorld.Marker(path);

    static string Item(string key, string path, string body) => FakeMarkerIdWorld.Item(key, path, body);

    public static void Run()
    {
        RefusalsBeforeMutation();
        AnotherHoldersRegistrationNeverCountsAsThisMarkers();
        PlacementOfAHolderKeepsEveryRegistration();
        LoadFailsChangingModificationsOfHoldersAndKeepsTheRest();
        PadHoldersRefuseActivityBindingAndFollowing();
        RegistrationOwnerOutsideTheLoadedMarkersIsAHolder();
        OneObjectWithTwoMarkersIsOneHolder();
        StaleDependentCacheOfAHolderIsRefusedBeforeMutation();
        WriteRefusesARestoreThatWouldReRegisterAHolder();
        Console.WriteLine("PASS: duplicate marker IDs are named and their unsafe edits are refused before mutation");
    }

    static void AssertRefused(FakeMarkerIdWorld w, Outcome outcome, string before, string? file, string scenario)
    {
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused, scenario + " refused: " + outcome.Error);
        Assert(
            w.Registrations() == before
                && w.Markers.Mutations == 0
                && w.Session.ScenePatchFileText == file
                && !w.MapEditor.CanUndo,
            scenario + ": unchanged"
        );
    }

    static void RefusalsBeforeMutation()
    {
        var w = new FakeMarkerIdWorld();
        var before = w.Registrations();
        var file = w.Session.ScenePatchFileText;
        foreach (
            var (name, attempt) in new (string, Func<Outcome>)[]
            {
                ("enable yard", () => w.Session.Edit(Marker(FakeMarkerIdWorld.YardPath), null, true)),
                ("rebind yard", () =>
                    w.Session.Bind(
                        Marker(FakeMarkerIdWorld.YardPath),
                        MarkerBinding.At(new TrackLocation("pi3pzp", "a", 3))
                    )
                ),
                ("detach yard", () => w.Session.Bind(Marker(FakeMarkerIdWorld.YardPath), MarkerBinding.Detached)),
                ("rebind speed", () =>
                    w.Session.Bind(
                        Marker(FakeMarkerIdWorld.SpeedPath),
                        MarkerBinding.At(new TrackLocation("Sjdl", "a", 12))
                    )
                ),
                ("disable speed", () => w.Session.Edit(Marker(FakeMarkerIdWorld.SpeedPath), null, false)),
                ("disable whistle", () => w.Session.Edit(Marker(FakeMarkerIdWorld.WhistlePaths[1]), null, false)),
                ("rebind whistle", () =>
                    w.Session.Bind(
                        Marker(FakeMarkerIdWorld.WhistlePaths[0]),
                        MarkerBinding.At(new TrackLocation("Sb", "a", 30))
                    )
                ),
                ("follow whistle", () =>
                    w.Session.Follow(Marker(FakeMarkerIdWorld.WhistlePaths[2]), FollowAnchor.Endpoint("N1"))
                ),
            }
        )
            AssertRefused(w, attempt(), before, file, name);

        Assert(
            w.Session.Bind(
                Marker(FakeMarkerIdWorld.UnrelatedPath),
                MarkerBinding.At(new TrackLocation("Nnew", "b", 7))
            ).Applied
                && w.Unrelated.End == "b",
            "Unique marker binds"
        );

        var f = new FakeMarkerIdWorld();
        f.Markers.Groups["Sb"] = "bryson";
        f.Markers.EnabledGroups.Add("bryson");
        f.Markers.LoadFollower(f.Whistles[1]);
        AssertRefused(
            f,
            f.Session.Edit(Marker(FakeMarkerIdWorld.WhistlePaths[1]), null, false),
            f.Registrations(),
            f.Session.ScenePatchFileText,
            "group follower disable"
        );
        Assert(
            !f.Whistles[1].Held && f.Whistles[1].Active && f.Whistles[1].Subscriptions == 1,
            "Group subscription preserved"
        );
    }

    static void AnotherHoldersRegistrationNeverCountsAsThisMarkers()
    {
        var w = new FakeMarkerIdWorld();
        var regs = w.Markers.Registrations(w.Yard);
        Assert(
            regs.Count == 1 && !regs[0].HoldsMarker && ReferenceEquals(regs[0].Owner, w.Speed),
            "Graph entry under Mg6m owned by speed sign"
        );
        Assert(
            w.Session.Edit(Marker(FakeMarkerIdWorld.YardPath), FakeMarkerIdWorld.Place(1045), null).Applied,
            "Coherent registration allows placement"
        );
    }

    static void PlacementOfAHolderKeepsEveryRegistration()
    {
        var w = new FakeMarkerIdWorld();
        var before = w.Registrations();
        Assert(
            w.Session.Edit(Marker(FakeMarkerIdWorld.WhistlePaths[0]), FakeMarkerIdWorld.Place(1090), null).Applied
                && w.Whistles[0].Position[0] == 90
                && w.Registrations() == before,
            "Fixed placement keeps registrations"
        );
        w.MapEditor.Undo();
        Assert(w.Whistles[0].Position[0] == 80 && w.Registrations() == before, "Undo keeps registrations");

        var failPlacement = true;
        var failed = new FakeMarkerIdWorld(
            markers: new FakeMarkerWorld
            {
                OnSetPlacement = _ =>
                {
                    if (failPlacement)
                    {
                        failPlacement = false;
                        throw new InvalidOperationException("placement injected");
                    }
                },
            }
        );
        var prior = failed.Registrations();
        var placed = failed.Session.Edit(
            Marker(FakeMarkerIdWorld.WhistlePaths[1]),
            FakeMarkerIdWorld.Place(1041),
            null
        );
        Assert(
            !placed.Applied
                && placed.Failure == FailureKind.Restored
                && failed.Whistles[1].Position[0] == 81
                && failed.Registrations() == prior,
            "Failed edit restores position and registrations"
        );
        failPlacement = true;
        var load = new PatchEngine(failed.Capabilities).Apply(
            Doc(Item("move-yard", FakeMarkerIdWorld.YardPath, FakeMarkerIdWorld.Fix(1041)))
        );
        Assert(
            !load.Outcomes["move-yard"].Applied
                && load.Outcomes["move-yard"].Failure == FailureKind.Restored
                && failed.Yard.Position[0] == 40
                && failed.Registrations() == prior,
            "Failed load restores position and registrations"
        );
    }

    static void LoadFailsChangingModificationsOfHoldersAndKeepsTheRest()
    {
        var w = new FakeMarkerIdWorld();
        var messages = new TestDiagnostics();
        var before = w.Registrations();
        var json = Doc(
            String.Join(
                ",",
                Item("enable-yard", FakeMarkerIdWorld.YardPath, "\"active\":true"),
                Item(
                    "rebind-yard",
                    FakeMarkerIdWorld.YardPath,
                    "\"relationships\":{\"trackMarker\":{\"segment\":\"pi3pzp\",\"end\":\"a\",\"distance\":3}}"
                ),
                Item("disable-whistle", FakeMarkerIdWorld.WhistlePaths[0], "\"active\":false"),
                Item(
                    "follow-whistle",
                    FakeMarkerIdWorld.WhistlePaths[1],
                    FollowingPlacementJson(TrackNodeAnchor("N1"))
                ),
                Item("same-activity", FakeMarkerIdWorld.WhistlePaths[2], "\"active\":true"),
                Item("move-speed", FakeMarkerIdWorld.SpeedPath, FakeMarkerIdWorld.Fix(1030)),
                Item(
                    "rebind-unrelated",
                    FakeMarkerIdWorld.UnrelatedPath,
                    "\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"b\",\"distance\":9}}"
                )
            )
        );
        var outcomes = RuntimeRuns
            .Load(
                new PatchRuntime(new PatchEngine(w.Capabilities), messages, "0.5.0", "game-build"),
                json,
                new PatchSource("example/mod", "Example Mod", "1.0")
            )
            .Outcomes;
        foreach (var key in new[] { "rebind-yard", "disable-whistle", "follow-whistle" })
            Assert(
                !outcomes[key].Applied
                    && outcomes[key].Cause == FailureCause.InvalidDefinition
                    && messages.Rows.Count(r => r.Operation == key) == 1,
                key + " fails with one diagnostic"
            );
        Assert(!outcomes["enable-yard"].Applied, "Enable yard fails");
        Assert(
            outcomes["same-activity"].Applied
                && outcomes["move-speed"].Applied
                && w.Speed.Position[0] == 30
                && outcomes["rebind-unrelated"].Applied
                && w.Unrelated.End == "b",
            "Safe edits apply"
        );
        Assert(
            w.Registrations() == before.Replace("Mown:True:Nnew:Nnew|a|5", "Mown:True:Nnew:Nnew|b|9"),
            "Holders keep registrations"
        );
    }

    static void PadHoldersRefuseActivityBindingAndFollowing()
    {
        var (world, pad, other, caps, editor, session) = FakeMarkerIdWorld.PadWorld(padActive: true);
        string Registered() =>
            String.Join(
                " ",
                new[] { pad, other }.Select(m =>
                    m.Active
                    + ":"
                    + String.Join(",", world.Registrations(m).Select(r => r.Bucket + "|" + r.ObservedLocation.Distance))
                )
            );
        var before = Registered();
        var load = new PatchEngine(caps).Apply(
            Doc(
                String.Join(
                    ",",
                    FakeMarkerIdWorld.PadItem("disable-pad", FakeMarkerIdWorld.PadPath, "\"active\":false"),
                    FakeMarkerIdWorld.PadItem(
                        "rebind-pad",
                        FakeMarkerIdWorld.PadPath,
                        "\"relationships\":{\"trackMarker\":{\"segment\":\"Sj7c\",\"end\":\"a\",\"distance\":186}}"
                    ),
                    FakeMarkerIdWorld.PadItem(
                        "detach-pad",
                        FakeMarkerIdWorld.PadPath,
                        "\"relationships\":{\"trackMarker\":{\"detach\":true}}"
                    )
                )
            )
        );
        foreach (var key in new[] { "disable-pad", "rebind-pad", "detach-pad" })
            Assert(!load.Outcomes[key].Applied && load.Outcomes[key].Failure == FailureKind.Refused, key + " fails");
        var id = FakeMarkerIdWorld.PadMarker(FakeMarkerIdWorld.PadPath);
        Assert(
            !session.Edit(id, null, false).Applied
                && !session.Bind(id, MarkerBinding.At(new TrackLocation("Sj7c", "a", 186))).Applied
                && world.Mutations == 0
                && Registered() == before
                && !editor.CanUndo,
            "Pad edits refused without mutation"
        );

        var inactive = FakeMarkerIdWorld.PadWorld(padActive: false);
        var enable = inactive.Session.Edit(id, null, true);
        Assert(!enable.Applied && !inactive.Pad.Active, "Inactive pad refuses enable");
        var follow = new PatchEngine(inactive.Capabilities).Apply(
            Doc(
                FakeMarkerIdWorld.PadItem(
                    "follow-pad",
                    FakeMarkerIdWorld.PadPath,
                    FollowingPlacementJson(TrackNodeAnchor("N1"))
                )
            )
        );
        var refusal = follow.Outcomes["follow-pad"];
        Assert(
            !refusal.Applied
                && refusal.RefusalCode == RefusalCode.PadFollowsTrack
                && inactive.World.Mutations == 0
                && !inactive.Editor.CanUndo,
            "Pad refuses following placement even when the marker ID is duplicated"
        );
    }

    static void RegistrationOwnerOutsideTheLoadedMarkersIsAHolder()
    {
        var w = new FakeMarkerIdWorld();
        var elsewhere = new FakeMarker
        {
            Id = "Mown",
            Segment = "Sjdl",
            End = "b",
            Distance = 30,
        };
        w.Markers.Unloaded[elsewhere] = "OtherScene/World/Signs/Elsewhere";
        w.Markers.Buckets["Sjdl"]["Mown"] = ("b", 30, elsewhere);
        AssertRefused(
            w,
            w.Session.Bind(
                Marker(FakeMarkerIdWorld.UnrelatedPath),
                MarkerBinding.At(new TrackLocation("Nnew", "b", 7))
            ),
            w.Registrations(),
            w.Session.ScenePatchFileText,
            "unloaded owner"
        );
        Assert(
            ReferenceEquals(w.Markers.Buckets["Sjdl"]["Mown"].owner, elsewhere),
            "Unloaded owner keeps registration"
        );
    }

    static void OneObjectWithTwoMarkersIsOneHolder()
    {
        var handle = new object();
        var one = new MarkerIdHolders(
            "Mtwo",
            new[] { new MarkerIdHolder(handle, "Scene/Sign", true), new MarkerIdHolder(handle, "Scene/Sign", true) }
        );
        Assert(
            !one.Duplicate && one.Holders.Count == 1 && one.Dependencies(handle).Count == 0,
            "One object is one holder"
        );
        var two = new MarkerIdHolders(
            "Mtwo",
            new[]
            {
                new MarkerIdHolder(handle, "Scene/Sign", true),
                new MarkerIdHolder(handle, "Scene/Sign", false),
                new MarkerIdHolder(new object(), "Scene/Other", false),
            }
        );
        Assert(
            two.Duplicate && two.Holders.Count == 2 && two.Dependencies(handle).Count == 3,
            "Two objects count as duplicate"
        );
    }

    static void StaleDependentCacheOfAHolderIsRefusedBeforeMutation()
    {
        var w = new FakeMarkerIdWorld();
        w.Whistles[0].CachedGroup = "stale";
        var before = w.Registrations();
        var file = w.Session.ScenePatchFileText;
        var moved = w.Session.Edit(Marker(FakeMarkerIdWorld.WhistlePaths[0]), FakeMarkerIdWorld.Place(1090), null);
        Assert(!moved.Applied && moved.Failure == FailureKind.Refused, "Stale cache placement refused");
        Assert(
            w.Registrations() == before
                && w.Markers.Mutations == 0
                && w.Session.ScenePatchFileText == file
                && w.Whistles[0].Position[0] == 80,
            "Nothing changed"
        );
        var unrelated = new FakeMarkerIdWorld();
        unrelated.Unrelated.CachedGroup = "stale";
        Assert(
            unrelated.Session.Edit(Marker(FakeMarkerIdWorld.UnrelatedPath), FakeMarkerIdWorld.Place(1061), null).Applied
                && unrelated.Unrelated.CachedGroup == "extension",
            "Unique marker corrects cache"
        );
    }

    static void WriteRefusesARestoreThatWouldReRegisterAHolder()
    {
        FakeMarkerWorld Breaking(bool dropReg)
        {
            bool drop = dropReg,
                stale = !dropReg;
            var created = new FakeMarkerWorld();
            created.OnSetPlacement = m =>
            {
                if (drop)
                {
                    drop = false;
                    foreach (
                        var b in created
                            .Buckets.Values.Where(b => b.TryGetValue(m.Id, out var e) && ReferenceEquals(e.owner, m))
                            .ToList()
                    )
                        b.Remove(m.Id);
                    throw new InvalidOperationException("registration lost");
                }
                if (stale)
                {
                    stale = false;
                    m.CachedGroup = "stale";
                    throw new InvalidOperationException("cache lost");
                }
            };
            return created;
        }
        foreach (var registration in new[] { true, false })
        {
            string Others(FakeMarkerIdWorld t) =>
                String.Join(
                    " ",
                    t.Whistles.Skip(1)
                        .Select(m =>
                            String.Join(",", t.Markers.Registrations(m).Where(r => r.HoldsMarker).Select(r => r.Bucket))
                        )
                );
            var w = new FakeMarkerIdWorld(markers: Breaking(registration));
            var others = Others(w);
            Assert(
                w.Session.Edit(Marker(FakeMarkerIdWorld.WhistlePaths[0]), FakeMarkerIdWorld.Place(1090), null).Failure
                    == FailureKind.IncompleteCleanup
                    && Others(w) == others,
                "Edit leaves other holders registered"
            );
            var load = new FakeMarkerIdWorld(markers: Breaking(registration));
            others = Others(load);
            var result = new PatchEngine(load.Capabilities).Apply(
                Doc(Item("move", FakeMarkerIdWorld.WhistlePaths[0], FakeMarkerIdWorld.Fix(1090)))
            );
            Assert(
                result.Outcomes["move"].Failure == FailureKind.IncompleteCleanup && Others(load) == others,
                "Load leaves other holders registered"
            );
        }
    }
}
