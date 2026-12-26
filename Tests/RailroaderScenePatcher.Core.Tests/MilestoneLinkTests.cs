// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class MilestoneLinkTests
{
    static readonly string[] Trestle = { "rails", "ties", "bridgeWood" };
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");

    static SegmentBuild? Missing => null;

    static readonly SegmentBuild? Absent = new SegmentBuild(false, Trestle, Array.Empty<string>()),
        Started = new SegmentBuild(true, Trestle, Trestle),
        Halfway = new SegmentBuild(true, Trestle, new[] { "rails", "ties" }),
        Built = new SegmentBuild(true, Trestle, Array.Empty<string>());

    const string Appears = "{\"segment\":\"S1\",\"moment\":\"trackAppears\"}",
        Wood = "{\"segment\":\"S1\",\"moment\":\"buildPhase\",\"phase\":\"bridgeWood\"}",
        Rails = "{\"segment\":\"S1\",\"moment\":\"buildPhase\",\"phase\":\"rails\"}",
        Steel = "{\"segment\":\"S1\",\"moment\":\"buildPhase\",\"phase\":\"bridgeSteel\"}",
        Complete = "{\"segment\":\"S1\",\"moment\":\"fullyBuilt\"}";

    static string Item(string id, string link, string extra = "", string path = "p") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},"
        + extra
        + "\"relationships\":{\"milestoneLink\":"
        + link
        + "},\"dependsOn\":[]}";

    sealed class Visibility : IObjectVisibility
    {
        public readonly HashSet<object> Hidden = new HashSet<object>();
        public int Calls;

        public void Hide(object target)
        {
            Calls++;
            Assert(Hidden.Add(target), "An object is hidden once");
        }

        public void Show(object target)
        {
            Calls++;
            Hidden.Remove(target);
        }

        public void Refresh() { }
    }

    sealed class Play
    {
        public readonly FakeTrackScene Scene;
        public readonly Box Box;
        public readonly Visibility Visibility = new Visibility();
        readonly PatchRuntime runtime;

        public Play(SegmentBuild? build, params string[] mods)
        {
            (Scene, Box) = UnderlyingModTests.BoxScene();
            Set(build);
            runtime = new PatchRuntime(new PatchEngine(Scene), new TestDiagnostics(), "1.1.0", "game");
            runtime.HideUntilLinked(Visibility);
            Load(mods);
        }

        public void Load(params string[] mods)
        {
            var loaded = runtime.ApplyLoaded(
                mods.Select((json, i) => RuntimeRuns.Mod(new PatchSource("mod/" + i, null, "1.0"), json)),
                null
            );
            Assert(
                loaded.All(file => NotNull(file.Result).Outcomes.Values.All(outcome => outcome.Applied)),
                "Every modification with a link applies"
            );
        }

        void Set(SegmentBuild? build)
        {
            if (build is { } known)
                Scene.Builds["S1"] = known;
            else
                Scene.Builds.Remove("S1");
        }

        public void Reach(SegmentBuild? build)
        {
            Set(build);
            runtime.UpdateLinkedObjects();
        }

        public void Unload() => runtime.SuspendLinkedObjects();

        public bool Shown(Box? box = null) => (box ?? Box).Active && !Visibility.Hidden.Contains(box ?? Box);
    }

    public static void Run()
    {
        AnObjectShowsFromItsMoment();
        TheGameAndTheModderCanStillHideALinkedObject();
        EveryObjectOfAMomentShows();
        TheLastModThatSetsALinkDecides();
        ALinkKeepsThePlaceAndEndsWithTheLoad();
        ALinkWithoutItsTrackIsListed();
        OnlyAFileWithALinkNeedsTheNewerPatcher();
        LinksSurviveReadingEditingAndSaving();
        LinksTakePartInImportAndFileChoice();
        UnreadableLinksAreRefused();
        Console.WriteLine("PASS: milestone links");
    }

    static void AnObjectShowsFromItsMoment()
    {
        var states = new[] { Absent, Started, Halfway, Built, Missing };
        foreach (
            var (link, shown) in new[]
            {
                (Appears, new[] { false, true, true, true, true }),
                (Wood, new[] { false, false, true, true, true }),
                (Rails, new[] { false, false, false, true, true }),
                (Complete, new[] { false, false, false, true, true }),
                (Steel, new[] { true, true, true, true, true }),
            }
        )
        {
            var played = new Play(Absent, Doc(Item("a", link)));
            for (var i = 0; i < states.Length; i++)
            {
                Assert(
                    new Play(states[i], Doc(Item("a", link))).Shown() == shown[i],
                    link + " after loading a save in state " + i
                );
                played.Reach(states[i]);
                Assert(played.Shown() == shown[i], link + " when play reaches state " + i);
            }
            var calls = played.Visibility.Calls;
            played.Reach(Missing);
            Assert(played.Visibility.Calls == calls, link + " writes nothing while nothing changes");
        }
    }

    static void TheGameAndTheModderCanStillHideALinkedObject()
    {
        var disabled = new Play(Started, Doc(Item("a", Complete, "\"active\":false,")));
        disabled.Reach(Built);
        Assert(!disabled.Shown(), "A disabled object stays hidden after its moment");

        var play = new Play(Started, Doc(Item("a", Complete)));
        var writes = play.Scene.MutationCalls;
        play.Box.Active = false;
        play.Reach(Built);
        Assert(!play.Shown(), "An object that the game hides stays hidden after its moment");
        play.Box.Active = true;
        Assert(play.Shown(), "The object shows once the game shows it too");
        play.Reach(Started);
        play.Reach(Built);
        Assert(
            play.Shown() && play.Scene.MutationCalls == writes,
            "A link leaves the activity of the object to the game and the modder"
        );
    }

    static void EveryObjectOfAMomentShows()
    {
        var play = new Play(Started, Doc(Item("a", Wood), Item("b", Wood, path: "q")));
        var other = (Box)play.Scene.Objects["q"].Single();
        Assert(!play.Shown() && !play.Shown(other), "Both objects wait for the build phase");
        play.Reach(Halfway);
        Assert(play.Shown() && play.Shown(other), "Both objects show at the build phase");
    }

    static void TheLastModThatSetsALinkDecides()
    {
        var moved =
            "\"m\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"active\":true,\"dependsOn\":[]}";
        Assert(!new Play(Halfway, Doc(Item("a", Complete)), Doc(moved)).Shown(), "Another edit keeps the link");
        Assert(new Play(Halfway, Doc(Item("a", Complete)), Doc(Item("b", Wood))).Shown(), "The later link is used");
    }

    static void ALinkKeepsThePlaceAndEndsWithTheLoad()
    {
        var play = new Play(Started, Doc(Item("a", Complete)));
        Assert(play.Box.X == 1 && !play.Shown(), "A link leaves the place of an object without another edit");
        play.Load(Doc());
        Assert(play.Shown(), "A reload without the link shows the object");
        play.Load(Doc(Item("a", Complete)));
        play.Unload();
        var calls = play.Visibility.Calls;
        play.Reach(Built);
        Assert(play.Visibility.Calls == calls, "Nothing is written after the map unloads");
        play.Load(Doc(Item("a", Complete)));
        Assert(play.Shown(), "The next load follows the link again");
    }

    static void ALinkWithoutItsTrackIsListed()
    {
        foreach (var underlying in new[] { false, true })
        foreach (
            var (link, build, listed) in new[]
            {
                (Complete, Built, false),
                (Complete, Absent, false),
                (Complete, Missing, true),
                (Steel, Built, true),
            }
        )
        {
            var (scene, _) = UnderlyingModTests.BoxScene();
            if (build is { } known)
                scene.Builds["S1"] = known;
            var file = Doc(Item("a", link));
            var map = underlying ? new LayeredMap(scene, file, Doc()) : new LayeredMap(scene, null, file);
            ListedProblemTests.Lists(
                map,
                P,
                listed ? InspectionProblemKind.MilestoneLink : null,
                link + (underlying ? ", underlying" : ""),
                listed && underlying ? LayeredMap.Underlying : null
            );
        }
    }

    static (PatchEditingSession Session, ActionMapEditor History, Store Store, Box Box) Editing(string file)
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        scene.Builds["S1"] = NotNull(Built);
        var store = new Store { Patch = file };
        var engine = new PatchEngine(scene);
        engine.Apply(file);
        var history = new ActionMapEditor();
        var session = new PatchEditingSession(engine, history, store);
        history.Session = session;
        return (session, history, store, box);
    }

    static JToken? LinkIn(Store store, string id = "a") =>
        JObject.Parse(NotNull(store.Patch))["modifications"]?[id]?["relationships"]?["milestoneLink"];

    static void OnlyAFileWithALinkNeedsTheNewerPatcher()
    {
        foreach (var (link, expected) in new[] { (true, "1.1.0"), (false, "0.5.0") })
        {
            var other =
                "\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},"
                + FollowingPlacementJson(TrackNodeAnchor("N1"), "[0,0,0]", "[0,0,0,1]")
                + ",\"dependsOn\":[]}";
            var (session, history, store, _) = Editing(link ? Doc(Item("a", Wood), other) : Doc(other));
            Assert(
                session.Edit(new TargetIdentity("s", "q", "c"), null, false).Applied && history.Save() == null,
                "Fixture save"
            );
            Assert(
                NotNull(store.Info).Contains(LoadedMod.PatcherId + " >=" + expected),
                (link ? "With" : "Without") + " a link: " + store.Info
            );
        }
    }

    static void LinksSurviveReadingEditingAndSaving()
    {
        const string future = "{\"segment\":\"S1\",\"moment\":\"futureMoment\",\"detail\":{\"x\":1}}";
        var (session, history, store, box) = Editing(
            DocWith(Item("a", Wood) + "," + Item("later", future, path: "q"), "\"futureTop\":{\"x\":3},")
        );
        Assert(
            session.Edit(P, new Placement(new[] { 30.0, 0, 0 }, new[] { 0.0, 0, 0, 1 }), false).Applied
                && history.Save() == null
                && box.X == 30,
            "The linked object is edited and saved"
        );
        Assert(
            JToken.DeepEquals(LinkIn(store), JObject.Parse(Wood))
                && JToken.DeepEquals(LinkIn(store, "later"), JObject.Parse(future))
                && NotNull(store.Patch).Contains("futureTop"),
            "Links and unknown content survive: " + store.Patch
        );
        history.Undo();
        history.Save();
        Assert(JToken.DeepEquals(LinkIn(store), JObject.Parse(Wood)), "The link survives Undo");
    }

    static void LinksTakePartInImportAndFileChoice()
    {
        foreach (var import in new[] { true, false })
        {
            var (session, history, store, _) = Editing(Doc(Item("a", Wood)));
            store.Patch = Doc(Item("a", Complete));
            session.CheckFileVersion();
            Assert(session.VersionState == FileVersionState.Changed, "Another link is a changed file");
            if (import)
                Assert(
                    session.OpenImport().Applied
                        && NotNull(session.Import).Changes.Single().Key == "a"
                        && session.ApplyImport().Applied,
                    "The changed link is imported"
                );
            else
                Assert(session.UseFileVersion(session.ObservedVersion).Applied, "The file version is used");
            Assert(session.Edit(P, null, false).Applied && history.Save() == null, "Fixture save");
            Assert(
                JToken.DeepEquals(LinkIn(store), JObject.Parse(Complete)),
                (import ? "Import" : "The file version") + " brings the link: " + store.Patch
            );
        }
        var (kept, keptHistory, keptStore, _) = Editing(Doc(Item("a", Wood)));
        keptStore.Patch = Doc(Item("a", Complete));
        kept.CheckFileVersion();
        Assert(
            kept.KeepEditorVersion(kept.ObservedVersion).Applied
                && keptHistory.Save() == null
                && JToken.DeepEquals(LinkIn(keptStore), JObject.Parse(Wood)),
            "Keeping the editor version keeps its link"
        );
    }

    static void UnreadableLinksAreRefused()
    {
        foreach (
            var link in new[]
            {
                "true",
                "{}",
                "{\"moment\":\"trackAppears\"}",
                "{\"segment\":\"\",\"moment\":\"fullyBuilt\"}",
                "{\"segment\":\"S1\",\"moment\":\"buildPhase\"}",
                "{\"segment\":\"S1\",\"moment\":\"fullyBuilt\",\"phase\":\"rails\"}",
                "{\"segment\":\"S1\",\"moment\":\"futureMoment\"}",
            }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var outcome = new PatchEngine(scene).Apply(Doc(Item("a", link, "\"active\":false,"))).Outcomes["a"];
            Assert(!outcome.Applied && box.Active, "Refused as a whole: " + link);
        }
    }
}
