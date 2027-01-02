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
    static readonly string[] Trestle =  { "bridgeWood", "ties", "rails" },
        Unlocked =  { "old", "kept" },
        Unlinkable =  { "kept", "mask" },
        Sections =  { "nativeObjects", "milestones" };
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");

    static SegmentBuild? Missing => null;

    static readonly SegmentBuild? Absent = new SegmentBuild(false, Trestle, Array.Empty<string>()),
        Started = new SegmentBuild(true, Trestle, Trestle),
        Halfway = new SegmentBuild(true, Trestle, new[] { "ties", "rails" }),
        Built = new SegmentBuild(true, Trestle, Array.Empty<string>());

    const string Starts = "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"started\"}}",
        Wood =
            "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeWood\"}}",
        Ties = "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"ties\"}}",
        Rails = "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"rails\"}}",
        Steel =
            "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeSteel\"}}",
        UntilWood =
            "{\"disappears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeWood\"}}",
        UntilSteel =
            "{\"disappears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeSteel\"}}",
        WoodUntilTies =
            "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeWood\"},\"disappears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"ties\"}}",
        WoodUntilDelivered =
            "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeWood\"},\"disappears\":{\"milestone\":\"M1\",\"moment\":\"completed\"}}",
        DeliveryStarts = "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"started\"}}",
        Delivered = "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"completed\"}}",
        UntilStarted = "{\"disappears\":{\"milestone\":\"M1\",\"moment\":\"started\"}}",
        UntilDelivered = "{\"disappears\":{\"milestone\":\"M1\",\"moment\":\"completed\"}}",
        DuringDelivery =
            "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"started\"},\"disappears\":{\"milestone\":\"M1\",\"moment\":\"completed\"}}",
        Replacement = "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"completed\"},\"replaces\":\"old\"}",
        ReplacementUntilWood =
            "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"completed\"},\"disappears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\",\"phase\":\"bridgeWood\"},\"replaces\":\"old\"}",
        WrongReplacement = "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"completed\"},\"replaces\":\"other\"}",
        Removed = "\"nativeObjects\":{\"old\":{\"removed\":true}},",
        Marked = "\"milestones\":{\"M1\":{\"completed\":true}},";

    static (FakeTrackScene Scene, Box Box) LinkScene()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        scene.TrackMilestones["S1"] = new TrackMilestone("C1", "C", true);
        scene.Unlocks["M1"] = Unlocked;
        return (scene, box);
    }

    static MilestoneMoment Phase(string phase) => MilestoneMoment.BuildPhase("C1", "S1", phase);

    static MilestoneLink Link(string phase) => new MilestoneLink(Phase(phase));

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

    static string Natives(params (string Name, string Link)[] links) =>
        "\"nativeObjects\":{"
        + String.Join(",", links.Select(native => "\"" + native.Name + "\":{\"milestoneLink\":" + native.Link + "}"))
        + "},";

    static string Completes(params string[] milestones) =>
        "\"milestones\":{" + String.Join(",", milestones.Select(id => "\"" + id + "\":{\"completed\":true}")) + "},";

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
        public readonly Box Box,
            Native = new Box();
        public readonly Visibility Visibility = new Visibility();
        readonly TestDiagnostics messages = new TestDiagnostics();
        readonly PatchRuntime runtime;

        public int Messages { get; private set; }

        public Play(SegmentBuild? build, params string[] mods)
            : this(build, MilestoneProgress.NotStarted, mods) { }

        public Play(SegmentBuild? build, MilestoneProgress? delivery, params string[] mods)
        {
            (Scene, Box) = LinkScene();
            Scene.Natives["n"] = Native;
            Set(build);
            Set(delivery);
            runtime = new PatchRuntime(new PatchEngine(Scene), messages, "1.1.0", "game");
            runtime.HideUntilLinked(Visibility);
            Load(mods);
        }

        public void Load(params string[] mods) => Load(ModFeaturesOn.Of(Array.Empty<ModFeature>()), mods);

        public void Load(ModFeaturesOn on, params string[] mods)
        {
            var loaded = runtime.ApplyLoaded(
                mods.Select(
                    (json, i) => RuntimeRuns.Mod(new PatchSource("mod/" + i, null, "1.0"), json).Following(() => on)
                ),
                null
            );
            var log = RecordingLog.Capture(true, () =>
            {
                foreach (var file in loaded)
                    file.WriteLog(1, null);
            });
            Messages = messages.Rows.Count + log.PlayerLines.Count();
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

        void Set(MilestoneProgress? delivery)
        {
            Scene.Progressions.Remove("M1");
            if (delivery == null)
                Scene.Unlocks.Remove("M1");
            else
                Scene.Unlocks["M1"] = Unlocked;
            if (delivery is { } progress and not MilestoneProgress.NotStarted)
                Scene.Progressions["M1"] = (progress, Array.Empty<string>());
        }

        public void Reach(MilestoneProgress? delivery)
        {
            Set(delivery);
            runtime.UpdateLinkedObjects();
        }

        public bool AccountsFor(string missing) => runtime.AccountsForMissing(missing);

        public void Reach(SegmentBuild? build)
        {
            Set(build);
            runtime.UpdateLinkedObjects();
        }

        public string Completed => String.Join(", ", Scene.CompletionCalls);

        public void CompleteMarked() => runtime.CompleteMarkedMilestones();

        public void Unload() => runtime.SuspendMilestoneEffects();

        public bool Shown(Box? box = null) => (box ?? Box).Active && !Visibility.Hidden.Contains(box ?? Box);
    }

    public static void Run()
    {
        AnObjectShowsFromItsMoment();
        AnObjectFollowsTheStateOfItsMilestone();
        TheTwoMomentsCanBelongToDifferentMilestones();
        ALinkThatNeverShowsItsObjectIsRefused();
        OnlyAReplacedOrRemovedObjectIsNoLongerExpected();
        ALinkFollowsTheNativeObjectOfItsName();
        TheGameAndTheModderCanStillHideALinkedObject();
        EveryObjectOfAMomentShows();
        TheLastModThatSetsALinkDecides();
        ALinkKeepsThePlaceAndEndsWithTheLoad();
        HidingALinkedObjectIsNoEdit();
        EditedLinksTakeEffectAtOnce();
        ASegmentOffersTheMomentsThatItHas();
        OnlyTheMilestonesListALinkWithoutItsTrack();
        EveryLinkAndMarkIsUnderItsMilestoneOrTheLastGroup();
        ALinkOfANativeObjectWithoutEffectIsListed();
        OnlyAFileWithALinkNeedsTheNewerPatcher();
        LinksSurviveReadingEditingAndSaving();
        EditedLinksAreUndoneRedoneAndSaved();
        EditedEntriesAreUndoneRedoneAndSaved();
        SaveRecordsTheModsThatSupplyLinkedProps();
        ALinkFollowsARenameOfItsObject();
        AnUnlockedObjectIsMissingUntilItIsReplacedOrMarked();
        AMarkWithoutItsMilestoneAndAnUnreadableEntryAreListed();
        ImportNeverDropsUnsavedEntries();
        OnlyAMilestoneThatCanStartCompletes();
        MarkedMilestonesCompleteInTheirOrder();
        AMarkAppliesWhileOneOfItsModFeaturesIsOn();
        ACompletedMilestoneStaysCompletedWithoutItsModFeature();
        TheModFeaturesOfAMarkAreEditedUndoneAndSaved();
        ALinkAppliesWhileOneOfItsModFeaturesIsOn();
        TheModFeaturesOfALinkAreEditedUndoneAndSaved();
        LinksOfModFeaturesThatCanBeOnTogetherAreAProblem();
        AMissingModFeatureOfALinkIsRepaired();
        AMissingModFeatureOfAMarkIsRepaired();
        LinksTakePartInImportAndFileChoice();
        AFileWithOnlyLinksOrMarksIsNotEmpty();
        UnreadableLinksAreRefused();
        UnreadableNativeLinksLeaveTheRestInEffect();
        Console.WriteLine("PASS: milestone links");
    }

    static void AnObjectShowsFromItsMoment()
    {
        var states = new[] { Absent, Started, Halfway, Built, Missing };
        foreach (
            var (link, shown) in new[]
            {
                (Wood, new[] { false, false, true, true, true }),
                (Rails, new[] { false, false, false, true, true }),
                (Ties, new[] { false, false, false, true, true }),
                (Steel, new[] { true, true, true, true, true }),
                (Wood.Replace("C1", "M1"), new[] { true, true, true, true, true }),
                (UntilWood, new[] { true, true, false, false, true }),
                (UntilSteel, new[] { true, true, true, true, true }),
                (WoodUntilTies, new[] { false, false, true, false, true }),
            }
        )
        {
            var file = DocWith(Item("a", link), Natives(("n", link)));
            var played = new Play(Absent, file);
            for (var i = 0; i < states.Length; i++)
            {
                var loaded = new Play(states[i], file);
                played.Reach(states[i]);
                foreach (
                    var (play, when) in new[] { (loaded, " after loading a save in"), (played, " when play reaches") }
                )
                {
                    Assert(play.Shown() == shown[i], link + when + " state " + i);
                    Assert(play.Shown(play.Native) == shown[i], link + ", native object," + when + " state " + i);
                }
            }
            var calls = played.Visibility.Calls;
            played.Reach(Missing);
            Assert(played.Visibility.Calls == calls, link + " writes nothing while nothing changes");
        }
    }

    static void AnObjectFollowsTheStateOfItsMilestone()
    {
        var states = new MilestoneProgress?[]
        {
            MilestoneProgress.NotStarted,
            MilestoneProgress.InProgress,
            MilestoneProgress.Completed,
            null,
        };
        foreach (
            var (link, shown) in new[]
            {
                (DeliveryStarts, new[] { false, true, true, true }),
                (Delivered, new[] { false, false, true, true }),
                (Replacement, new[] { false, false, true, true }),
                (WrongReplacement, new[] { true, true, true, true }),
                (UntilStarted, new[] { true, false, false, true }),
                (UntilDelivered, new[] { true, true, false, true }),
                (DuringDelivery, new[] { false, true, false, true }),
            }
        )
        {
            var file = DocWith(Item("a", link) + "," + Item("b", link, path: "q"), Natives(("n", link)));
            var played = new Play(Absent, states[0], file);
            for (var i = 0; i < states.Length; i++)
            {
                var loaded = new Play(Absent, states[i], file);
                played.Reach(states[i]);
                foreach (var play in new[] { loaded, played })
                    Assert(
                        new[] { play.Box, (Box)play.Scene.Objects["q"].Single(), play.Native }.All(box =>
                            play.Shown(box) == shown[i]
                        ),
                        link + " in state " + i
                    );
            }
        }
    }

    static void TheTwoMomentsCanBelongToDifferentMilestones()
    {
        foreach (
            var (build, delivery, shown) in new (SegmentBuild?, MilestoneProgress?, bool)[]
            {
                (Started, MilestoneProgress.NotStarted, false),
                (Halfway, MilestoneProgress.InProgress, true),
                (Built, MilestoneProgress.Completed, false),
                (Started, MilestoneProgress.Completed, false),
                (Missing, MilestoneProgress.Completed, true),
                (Started, null, true),
            }
        )
            Assert(
                new Play(build, delivery, Doc(Item("a", WoodUntilDelivered))).Shown() == shown,
                "The build phase of one milestone and the completion of another: " + build + ", " + delivery
            );
    }

    static void ALinkThatNeverShowsItsObjectIsRefused()
    {
        const string same = "same moment",
            before = "before it appears";
        var started = MilestoneMoment.Started("C1");
        var completed = MilestoneMoment.Completed("C1");
        var otherSegment = MilestoneMoment.BuildPhase("C1", "S2", "bridgeWood");
        foreach (
            var (appears, disappears, reason) in new (MilestoneMoment?, MilestoneMoment?, string?)[]
            {
                (started, started, same),
                (Phase("ties"), Phase("ties"), same),
                (completed, completed, same),
                (Phase("bridgeWood"), started, before),
                (completed, started, before),
                (completed, Phase("rails"), before),
                (Phase("rails"), Phase("bridgeWood"), before),
                (MilestoneMoment.Started("later"), completed, before),
                (MilestoneMoment.Started("last"), completed, before),
                (MilestoneMoment.Completed("last"), started, before),
                (started, Phase("bridgeWood"), null),
                (started, completed, null),
                (Phase("bridgeWood"), Phase("rails"), null),
                (Phase("rails"), otherSegment, null),
                (otherSegment, Phase("rails"), null),
                (completed, MilestoneMoment.Started("last"), null),
                (completed, MilestoneMoment.Started("M1"), null),
                (MilestoneMoment.Completed("M1"), started, null),
                (null, started, null),
            }
        )
        {
            var (map, scene, _, _, _) = InMapEditor(Built, null, Doc());
            scene.TrackMilestones["S2"] = scene.TrackMilestones["S1"];
            scene.Builds["S2"] = NotNull(Built);
            scene.Progressions["later"] = (MilestoneProgress.NotStarted, new[] { "C1" });
            scene.Progressions["last"] = (MilestoneProgress.NotStarted, new[] { "M1", "later" });
            var link = new MilestoneLink(appears, disappears);
            foreach (
                var outcome in new[]
                {
                    map.Session.SetMilestoneLink(P, link),
                    map.Session.Milestones.SetNativeLink("n", link),
                }
            )
                Assert(
                    outcome.Applied == (reason == null)
                        && (reason == null ? outcome.Error == null : NotNull(outcome.Error).Contains(reason)),
                    link.Describe() + ": " + outcome.Error
                );
            Assert(
                NotNull(map.Session.ScenePatchFileText).Contains(MilestoneLink.Member) == (reason == null),
                "A refused link changes nothing: " + link.Describe()
            );
        }
    }

    static void OnlyAReplacedOrRemovedObjectIsNoLongerExpected()
    {
        foreach (
            var (what, accounted, mods) in new[]
            {
                ("no link or mark", false, new[] { Doc() }),
                ("a mark", true, new[] { DocWith("", Removed) }),
                ("a mark in an earlier mod", true, new[] { DocWith("", Removed), Doc() }),
                ("a link that names no replaced object", false, new[] { DocWith("", Natives(("n", Delivered))) }),
                ("a native replacement", true, new[] { DocWith("", Natives(("n", Replacement))) }),
                ("a native replacement that is missing", false, new[] { DocWith("", Natives(("gone", Replacement))) }),
                ("a scene object as replacement", true, new[] { Doc(Item("a", Replacement)) }),
                (
                    "a later link of the replacement to something else",
                    false,
                    new[] { Doc(Item("a", Replacement)), Doc(Item("a", Ties)) }
                ),
                (
                    "a replacement of an object that the milestone doesn't unlock",
                    false,
                    new[] { Doc(Item("a", WrongReplacement)) }
                ),
            }
        )
        foreach (var completed in new[] { false, true })
        {
            var play = new Play(Built, completed ? MilestoneProgress.Completed : MilestoneProgress.NotStarted, mods);
            Assert(play.AccountsFor("old") == accounted, "The missing object with " + what);
            Assert(!play.AccountsFor("kept"), "Another missing object of the same milestone with " + what);
            Assert(!play.AccountsFor("other"), "A missing object of another milestone with " + what);
            play.Load(Doc());
            Assert(!play.AccountsFor("old"), "The next load without " + what);
        }
    }

    static void ALinkFollowsTheNativeObjectOfItsName()
    {
        var play = new Play(Started, DocWith(Item("a", Wood), Natives(("gone", Wood), ("n", Ties))));
        Assert(
            play.Visibility.Hidden.SetEquals(new object[] { play.Box, play.Native }),
            "A name that is not in the map changes nothing else"
        );
        var rebuilt = new Box();
        play.Scene.Natives["n"] = rebuilt;
        play.Reach(Halfway);
        Assert(
            play.Shown() && play.Visibility.Hidden.SetEquals(new object[] { rebuilt }),
            "The game rebuilt the native object while it was hidden"
        );
        play.Scene.Natives["n"] = null;
        play.Reach(Halfway);
        play.Scene.Natives["n"] = play.Native;
        play.Reach(Halfway);
        Assert(play.Visibility.Hidden.SetEquals(new object[] { play.Native }), "It was away for a while");
        play.Reach(Built);
        Assert(play.Visibility.Hidden.Count == 0, "The rebuilt object shows at the moment of the link");
        play.Reach(Started);
        play.Load(Doc());
        Assert(play.Visibility.Hidden.Count == 0, "A reload without the link shows the native object");
    }

    static void TheGameAndTheModderCanStillHideALinkedObject()
    {
        var disabled = new Play(Started, Doc(Item("a", Ties, "\"active\":false,")));
        disabled.Reach(Built);
        Assert(!disabled.Shown(), "A disabled object stays hidden after its moment");

        var play = new Play(Started, Doc(Item("a", Ties)));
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
        Assert(!new Play(Halfway, Doc(Item("a", Ties)), Doc(moved)).Shown(), "Another edit keeps the link");
        Assert(new Play(Halfway, Doc(Item("a", Ties)), Doc(Item("b", Wood))).Shown(), "The later link is used");
    }

    static void ALinkKeepsThePlaceAndEndsWithTheLoad()
    {
        var play = new Play(Started, Doc(Item("a", Ties)));
        Assert(play.Box.X == 1 && !play.Shown(), "A link leaves the place of an object without another edit");
        play.Load(Doc());
        Assert(play.Shown(), "A reload without the link shows the object");
        play.Load(Doc(Item("a", Ties)));
        play.Unload();
        var calls = play.Visibility.Calls;
        play.Reach(Built);
        Assert(play.Visibility.Calls == calls, "Nothing is written after the map unloads");
        play.Load(Doc(Item("a", Ties)));
        Assert(play.Shown(), "The next load follows the link again");
    }

    static (LayeredMap Map, FakeTrackScene Scene, Box Box, Box Native, Visibility Visibility) InMapEditor(
        SegmentBuild? build,
        string? underlying,
        string edited
    )
    {
        var (scene, box) = LinkScene();
        var native = new Box();
        scene.Natives["n"] = native;
        scene.Builds["S1"] = NotNull(build);
        var visibility = new Visibility();
        var map = new LayeredMap(scene, underlying, edited, beforeLoad: runtime => runtime.HideUntilLinked(visibility));
        return (map, scene, box, native, visibility);
    }

    static void HidingALinkedObjectIsNoEdit()
    {
        var file = DocWith(Item("a", Ties), Natives(("n", Ties)));
        var saves = new List<(string?, string?)>();
        foreach (var build in new[] { Started, Built })
        {
            var (map, scene, box, native, visibility) = InMapEditor(build, null, file);
            var hidden = new object[] { box, native };
            Assert(map.MapEditor.Save() == null, "Fixture save");
            var writes = scene.MutationCalls;
            var active = scene.Read(box).Active;
            var text = map.Session.ScenePatchFileText;
            void Unedited(string when) =>
                Assert(
                    !map.MapEditor.IsDirty
                        && !map.MapEditor.CanUndo
                        && !map.MapEditor.CanRedo
                        && scene.MutationCalls == writes
                        && scene.Read(box).Active == active
                        && map.Session.ScenePatchFileText == text,
                    "A link changes nothing that is recorded " + when
                );
            foreach (var step in new[] { Started, Built, build })
            {
                scene.Builds["S1"] = NotNull(step);
                map.Runtime.UpdateLinkedObjects();
                Unedited("at " + NotNull(step).Unfinished.Count + " unfinished phases");
            }
            Assert(
                visibility.Hidden.SetEquals(build is { Unfinished: { Count: > 0 } } ? hidden : Array.Empty<object>()),
                "The linked objects follow the track in the map editor"
            );
            Assert(
                map.Session.Edit(P, new Placement(new[] { 30.0, 0, 0 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                    && box.X == 30
                    && map.MapEditor.Save() == null,
                "A hidden object is edited and saved"
            );
            saves.Add((map.Store.Patch, map.Store.Info));
        }
        Assert(saves[0] == saves[1], "Save writes the same while linked objects are hidden");
    }

    static void EditedLinksTakeEffectAtOnce()
    {
        var (map, scene, box, native, visibility) = InMapEditor(
            Halfway,
            Doc(Item("u", Rails)),
            DocWith(Item("a", Wood) + "," + Item("b", Ties, path: "q"), Natives(("n", Ties)))
        );
        var other = (Box)scene.Objects["q"].Single();
        void Hides(string when, params object[] hidden)
        {
            map.Runtime.UpdateLinkedObjects();
            Assert(visibility.Hidden.SetEquals(hidden), "Hidden objects " + when);
        }
        Hides("after loading", other, native);
        Assert(map.Session.RemoveAll(null, ShownFile.Version(map.Session)).Applied, "Remove all modifications");
        Hides("after removing the links of the edited mod: the underlying link counts", box, native);
        map.MapEditor.Undo();
        Hides("after Undo", other, native);
        map.MapEditor.Redo();
        Hides("after Redo", box, native);
        map.MapEditor.Undo();
        Assert(!map.Runtime.AccountsForMissing("old"), "No link or mark accounts for the missing object yet");
        map.Store.Patch = DocWith(Item("a", Ties) + "," + Item("b", Wood, path: "q"), Removed);
        Assert(map.Session.UseFileVersion(ShownFile.Version(map.Session)).Applied, "The file version is used");
        Hides("after changing one link, reaching another and removing the native one", box);
        Assert(map.Runtime.AccountsForMissing("old"), "A new mark accounts for the missing object at the next update");
        map.Repeat();
        Hides("after loading the map again", box);
    }

    static void ASegmentOffersTheMomentsThatItHas()
    {
        var (scene, _) = LinkScene();
        var session = new LayeredMap(scene, null, Doc()).Session;
        foreach (
            var (milestone, moments) in new[]
            {
                (new TrackMilestone("C1", "M", true), new[] { Wood, Ties, Rails }),
                (new TrackMilestone("C1", "M", false), Array.Empty<string>()),
                ((TrackMilestone?)null, Array.Empty<string>()),
            }
        )
        foreach (var build in new[] { Absent, Halfway, Built })
        {
            scene.Builds["S1"] = NotNull(build);
            scene.TrackMilestones.Clear();
            if (milestone is { } known)
                scene.TrackMilestones["S1"] = known;
            var offered = NotNull(session.Milestones.LinkableSegment("S1")).Moments;
            Assert(
                offered.Count == moments.Length
                    && offered.Zip(moments, (moment, json) => Sets(session, moment, json)).All(same => same),
                "The moments of a segment: " + String.Join(", ", offered.Select(moment => moment.Phase))
            );
        }
        Assert(session.Milestones.LinkableSegment("gone") == null, "A missing segment offers nothing");
        scene.TrackMilestones["S1"] = new TrackMilestone("C1", "M", true);
        scene.TrackMilestones["S2"] = new TrackMilestone("C2", "N", true);
        foreach (
            var (kind, milestone, offered) in new[]
            {
                (
                    MilestoneKind.Construction,
                    "C1",
                    new[] { MomentKind.Started, MomentKind.BuildPhase, MomentKind.Completed }
                ),
                (MilestoneKind.Construction, "C2", new[] { MomentKind.Started, MomentKind.Completed }),
                (MilestoneKind.Delivery, "M1", new[] { MomentKind.Started, MomentKind.Completed }),
                (MilestoneKind.Activation, "A1", new[] { MomentKind.Completed }),
            }
        )
            Assert(
                MilestoneEditing.MomentsOf(kind, session.Milestones.SegmentsOf(milestone)).SequenceEqual(offered),
                "The moments of a milestone: " + kind + " " + milestone
            );
    }

    static bool Sets(PatchEditingSession session, MilestoneMoment moment, string json) =>
        session.SetMilestoneLink(P, new MilestoneLink(moment)).Applied
        && JToken.DeepEquals(
            JObject
                .Parse(NotNull(session.ScenePatchFileText))
                .SelectToken("modifications.*.relationships.milestoneLink"),
            JObject.Parse(json)
        );

    static IReadOnlyList<MilestoneGroup> Groups(LayeredMap map)
    {
        var groups = map.Session.Milestones.Groups();
        string[] Texts(IEnumerable<InspectionProblem> problems) =>
            problems.Select(problem => problem.Text).Distinct().OrderBy(text => text, StringComparer.Ordinal).ToArray();
        var listed = Texts(
            groups.SelectMany(group => group.Problems.Concat(group.Objects.SelectMany(found => found.Problems)))
        );
        var checkedAlone = Texts(map.Session.Milestones.Problems());
        Assert(
            listed.SequenceEqual(checkedAlone),
            "The groups list "
                + String.Join(" | ", listed)
                + ", and the problems alone are "
                + String.Join(" | ", checkedAlone)
        );
        return groups;
    }

    static MilestoneObject[] Faulty(LayeredMap map) =>
        Groups(map).SelectMany(group => group.Objects).Where(found => found.Problems.Count != 0).ToArray();

    static void OnlyTheMilestonesListALinkWithoutItsTrack()
    {
        foreach (var underlying in new[] { false, true })
        foreach (
            var (link, build, listed) in new[]
            {
                (Ties, Built, false),
                (Ties, Absent, false),
                (Ties, Missing, true),
                (Steel, Built, true),
                (Delivered, Missing, false),
                (Replacement, Missing, false),
                (WrongReplacement, Missing, true),
                (Delivered.Replace("M1", "M2"), Missing, true),
                (UntilWood, Built, false),
                (UntilWood, Missing, true),
                (UntilSteel, Built, true),
                (WoodUntilDelivered, Built, false),
                (WoodUntilDelivered.Replace("M1", "M2"), Built, true),
            }
        )
        {
            var (scene, _) = LinkScene();
            if (build is { } known)
                scene.Builds["S1"] = known;
            var file = Doc(Item("a", link));
            var map = underlying ? new LayeredMap(scene, file, Doc()) : new LayeredMap(scene, null, file);
            var when = link + (underlying ? ", underlying" : "");
            ListedProblemTests.Lists(map, P, null, when);
            var faulty = Faulty(map).Where(found => found.Native == null).ToArray();
            Assert(
                faulty.Length == (listed ? 1 : 0)
                    && faulty.All(found =>
                        TargetIdentity.SameObject(found.Target, P)
                        && found.Problems.Single() is { Kind: InspectionProblemKind.MilestoneLink } problem
                        && problem.Supplier?.Identifier == (underlying ? LayeredMap.Underlying : null)
                    ),
                when + ": " + String.Join(" | ", faulty.SelectMany(found => found.Problems))
            );
        }
    }

    static void ALinkOfANativeObjectWithoutEffectIsListed()
    {
        foreach (var underlying in new[] { false, true })
        foreach (
            var (name, link, build, listed) in new[]
            {
                ("n", Ties, Built, false),
                ("n", Ties, Absent, false),
                ("n", Ties, Missing, true),
                ("n", Steel, Built, true),
                ("gone", Ties, Built, true),
                ("mask", Ties, Built, true),
                ("n", Replacement, Missing, false),
                ("n", Delivered.Replace("M1", "M2"), Missing, true),
                ("n", UntilSteel, Built, true),
            }
        )
        {
            var (scene, _) = LinkScene();
            scene.Natives["n"] = null;
            scene.Unlinkable.Add("mask");
            if (build is { } known)
                scene.Builds["S1"] = known;
            var file = DocWith("", Natives((name, link)));
            var map = underlying ? new LayeredMap(scene, file, Doc()) : new LayeredMap(scene, null, file);
            var faulty = Faulty(map).Where(found => found.State != UnlockedState.Missing).ToArray();
            Assert(
                faulty.Length == (listed ? 1 : 0)
                    && faulty.All(found =>
                        found.Native == name
                        && found.Problems.Single() is { Kind: InspectionProblemKind.MilestoneLink } problem
                        && problem.Supplier?.Identifier == (underlying ? LayeredMap.Underlying : null)
                    ),
                name
                    + " "
                    + link
                    + (underlying ? ", underlying: " : ": ")
                    + String.Join(" | ", faulty.SelectMany(found => found.Problems))
            );
        }
    }

    static (PatchEditingSession Session, ActionMapEditor History, Store Store, Box Box) Editing(string file)
    {
        var (scene, box) = LinkScene();
        var (session, history, store) = Editing(scene, file);
        return (session, history, store, box);
    }

    static (PatchEditingSession Session, ActionMapEditor History, Store Store) Editing(
        FakeTrackScene scene,
        string file
    )
    {
        scene.Builds["S1"] = NotNull(Built);
        var store = new Store { Patch = file };
        var engine = new PatchEngine(scene);
        engine.Apply(file);
        var history = new ActionMapEditor();
        var session = new PatchEditingSession(engine, history, store);
        history.Session = session;
        return (session, history, store);
    }

    static JToken? LinkIn(Store store, string id = "a") =>
        JObject.Parse(NotNull(store.Patch))["modifications"]?[id]?["relationships"]?["milestoneLink"];

    static void OnlyAFileWithALinkNeedsTheNewerPatcher()
    {
        foreach (
            var (link, native, expected) in new[]
            {
                (true, "", "1.1.0"),
                (false, Natives(("n", Wood)), "1.1.0"),
                (false, Removed, "1.1.0"),
                (false, Marked, "1.1.0"),
                (false, "", "0.5.0"),
            }
        )
        {
            var other =
                "\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},"
                + FollowingPlacementJson(TrackNodeAnchor("N1"), "[0,0,0]", "[0,0,0,1]")
                + ",\"dependsOn\":[]}";
            var (session, history, store, _) = Editing(DocWith((link ? Item("a", Wood) + "," : "") + other, native));
            Assert(
                session.Edit(new TargetIdentity("s", "q", "c"), null, false).Applied && history.Save() == null,
                "Fixture save"
            );
            Assert(
                NotNull(store.Info).Contains(LoadedMod.PatcherId + " >=" + expected),
                (link ? "A linked scene object " : "No linked scene object ") + native + ": " + store.Info
            );
        }
    }

    static void SaveRecordsTheModsThatSupplyLinkedProps()
    {
        const string bridge = "author/bridge";
        static string Info(string entries) =>
            "{\n  \"identifier\": \"author/pack\",\n  \"later\": {\"cost\": 1.50},\n  \"dependencies\": {\"required\": [\"rr/game >=0.6.3\", \"crankyant/scene-patcher >=1.1.0\""
            + entries
            + "], \"optional\": []}\n}\n";
        foreach (
            var (what, version, before, after, warned) in new (string, string?, string, string, bool)[]
            {
                ("a new dependency", "1.0.0", "", "author/bridge >=1.0.0", false),
                ("an update and no other change", "1.2.0", "author/bridge >=1.0.0", "author/bridge >=1.2.0", false),
                ("an entry without a version", "1.0.0", "author/bridge", "author/bridge >=1.0.0", false),
                ("an equal minimum", "1.2.0", "author/bridge >=1.2.0", "author/bridge >=1.2.0", false),
                ("a higher minimum", "1.2.0", "author/bridge >=1.3.0", "author/bridge >=1.3.0", false),
                ("another constraint", "1.2.0", "author/bridge >=1.0.0 <2.0.0", "author/bridge >=1.2.0 <2.0.0", false),
                ("a constraint that excludes it", "2.0.0", "author/bridge <2.0.0", "author/bridge <2.0.0", true),
                ("an unreadable version", "later", "", "", true),
                ("a Prop without a supplying mod", null, "", "", false),
            }
        )
        {
            static string Entry(string text) => text.Length == 0 ? "" : ", \"" + text + "\"";
            var (scene, _) = LinkScene();
            var (session, history, store) = Editing(
                scene,
                DocWith("", Natives(("n", Wood), ("same", Wood), ("m", UntilWood)))
            );
            store.Info = Info(Entry(before));
            if (version != null)
                scene.PropMods["n"] = scene.PropMods["same"] = (bridge, version);
            scene.PropMods["m"] = ("author/other", "3.0.0");
            scene.PropMods["unlinked"] = ("author/unlinked", "1.0.0");
            session.CheckFileVersion();
            Assert(!history.IsDirty, "Nothing to save because of " + what);
            var log = RecordingLog.Capture(false, () => Assert(history.Save() == null, "Save with " + what));
            var expected = Info(Entry(after) + Entry("author/other >=3.0.0"));
            Assert(
                JToken.DeepEquals(JObject.Parse(store.Info), JObject.Parse(expected))
                    && store.Info.Contains("\"cost\": 1.50"),
                what + ": " + store.Info
            );
            Assert(log.At(LogLevel.Warning).Count() == (warned ? 1 : 0), "The log with " + what);
            var writes = store.InfoWrites;
            RecordingLog.Capture(false, () => Assert(history.Save() == null, "Another Save with " + what));
            Assert(store.InfoWrites == writes, "Another Save writes nothing new with " + what);
        }

        var (tied, _) = LinkScene();
        tied.PropMods["n"] = (bridge, "1.0.0");
        var (_, tiedMap, tiedFiles) = Editing(
            tied,
            DocWith("", Tied(null, Variant(YardItem, null), Variant(LargeItem, Wood)))
        );
        tiedFiles.Info = Info("");
        Assert(
            tiedMap.Save() == null && tiedFiles.Info.Contains("author/bridge >=1.0.0"),
            "A link that the window doesn't show needs the mod of its Prop too"
        );

        var (recovering, _) = LinkScene();
        recovering.PropMods["n"] = (bridge, "1.0.0");
        var (edited, map, files) = Editing(recovering, DocWith("", Natives(("n", Wood))));
        files.Info = Info("");
        foreach (
            var (what, failInfo, link, json) in new[]
            {
                ("write of Info.json", true, Link("ties"), Ties),
                ("lookup of the Prop's mod", false, new MilestoneLink(MilestoneMoment.Started("C1")), Starts),
            }
        )
        {
            files.FailInfo = failInfo;
            recovering.FailPropMods = !failInfo;
            Assert(edited.Milestones.SetNativeLink("n", link).Applied, "Fixture edit");
            var failed = RecordingLog.Capture(false, () => Assert(map.Save() == null, "Save with a failed " + what));
            Assert(
                failed.At(LogLevel.Warning).Count() == 1
                    && files.Info == Info("")
                    && SameSections(NotNull(files.Patch), DocWith("", Natives(("n", json)))),
                "A failed " + what + " keeps the file, saves the link and is logged"
            );
        }
        recovering.FailPropMods = false;
        SaveReport Saved() => NotNull(edited.LastSave);
        Assert(
            map.Save() == null
                && files.Info.Contains("author/bridge >=1.0.0")
                && Saved().Completed.SequenceEqual(new[] { SaveItem.ModDependencies, SaveItem.MapData }),
            "The next Save records it and reports it"
        );
        files.Info = Info("");
        files.FailPatch = true;
        Assert(edited.Milestones.SetNativeLink("n", Link("ties")).Applied, "Fixture edit before a failed write");
        Assert(
            map.Save() != null
                && files.Info.Contains("author/bridge >=1.0.0")
                && Saved().Completed.SequenceEqual(new[] { SaveItem.ModDependencies })
                && Saved().Outstanding.SequenceEqual(new[] { SaveItem.MapData, SaveItem.PatchFile }),
            "A failed scene patch file write reports the recorded mod as completed"
        );
        files.FailPatch = false;
        Assert(
            map.Save() == null
                && Saved().Completed.SequenceEqual(new[] { SaveItem.PatchFile, SaveItem.MapData })
                && Saved().Outstanding.Count == 0,
            "The Save after it writes only the rest"
        );
        var recorded = files.Info;
        Assert(edited.Milestones.ClearNativeLink("n").Applied && map.Save() == null, "The link is cleared");
        Assert(files.Info == recorded, "Clearing the link keeps the dependency");
    }

    static bool SameSections(string file, string other) =>
        Sections.All(section => JToken.DeepEquals(JObject.Parse(file)[section], JObject.Parse(other)[section]));

    static void LinksSurviveReadingEditingAndSaving()
    {
        const string future = "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"futureMoment\",\"detail\":{\"x\":1}}}";
        var natives =
            "\"nativeObjects\":{\"n\":{\"milestoneLink\":"
            + Replacement
            + "},\"old\":{\"removed\":true},\"both\":{\"milestoneLink\":"
            + Wood
            + ",\"removed\":true},\"later\":{\"milestoneLink\":"
            + future
            + "}},\"milestones\":{\"M1\":{\"completed\":true},\"later\":{\"completed\":true,\"cost\":1.50}},";
        var (session, history, store, box) = Editing(
            DocWith(
                Item("a", Replacement) + "," + Item("later", future, path: "q"),
                "\"futureTop\":{\"x\":3}," + natives
            )
        );
        Assert(
            session.Edit(P, new Placement(new[] { 30.0, 0, 0 }, new[] { 0.0, 0, 0, 1 }), false).Applied
                && history.Save() == null
                && box.X == 30,
            "The linked object is edited and saved"
        );
        Assert(
            JToken.DeepEquals(LinkIn(store), JObject.Parse(Replacement))
                && JToken.DeepEquals(LinkIn(store, "later"), JObject.Parse(future))
                && NotNull(store.Patch).Contains("futureTop")
                && NotNull(store.Patch).Contains("1.50")
                && SameSections(NotNull(store.Patch), "{" + natives.TrimEnd(',') + "}"),
            "Links and unknown content survive: " + store.Patch
        );
        history.Undo();
        history.Save();
        Assert(JToken.DeepEquals(LinkIn(store), JObject.Parse(Replacement)), "The link survives Undo");
    }

    static void EditedLinksAreUndoneRedoneAndSaved()
    {
        var links = new Dictionary<string, MilestoneLink>
        {
            [Wood] = Link("bridgeWood"),
            [Steel] = Link("bridgeSteel"),
            [Ties] = Link("ties"),
            [Replacement] = Replaces,
            [UntilWood] = new MilestoneLink(null, Phase("bridgeWood")),
            [WoodUntilDelivered] = new MilestoneLink(Phase("bridgeWood"), MilestoneMoment.Completed("M1")),
            [ReplacementUntilWood] = new MilestoneLink(MilestoneMoment.Completed("M1"), Phase("bridgeWood"), "old"),
        };
        foreach (
            var (what, underlying, edited, set) in new (string, string?, string?, string?)[]
            {
                ("Adding", null, null, Wood),
                ("Changing", null, Steel, Replacement),
                ("Adding a moment to", null, Wood, WoodUntilDelivered),
                ("Changing both moments of", null, WoodUntilDelivered, ReplacementUntilWood),
                ("Keeping only the moment to disappear of", null, ReplacementUntilWood, UntilWood),
                ("Adding both moments of", null, null, WoodUntilDelivered),
                ("Removing", null, Wood, null),
                ("Removing both moments of", null, WoodUntilDelivered, null),
                ("Adding over another mod", Ties, null, Wood),
                ("Removing over another mod", Ties, Wood, null),
                ("Returning to the link of another mod", Wood, Ties, Wood),
            }
        )
        {
            var (scene, _) = LinkScene();
            scene.Builds["S1"] = NotNull(Built);
            var map = new LayeredMap(
                scene,
                underlying == null ? null : Doc(Item("u", underlying)),
                edited == null ? Doc() : Doc(Item("a", edited))
            );
            void Holds(string? own, string when)
            {
                var json = own ?? underlying;
                Assert(
                    MilestoneLink.Same(map.Session.MilestoneLinkOf(P), json == null ? null : links[json])
                        && map.Session.HasMilestoneLink(P) == (own != null),
                    what + " " + when + ": " + map.Session.ScenePatchFileText
                );
            }
            Assert(map.Session.SetMilestoneLink(P, set == null ? null : links[set]).Applied, what);
            var result = set == underlying ? null : set;
            Holds(result, "a link");
            map.MapEditor.Undo();
            Holds(edited, "a link, after Undo");
            map.MapEditor.Redo();
            Assert(map.MapEditor.Save() == null, what + " a link, Save");
            Assert(
                result == null
                    ? !NotNull(map.Store.Patch).Contains(MilestoneLink.Member)
                    : JToken.DeepEquals(
                        JObject
                            .Parse(NotNull(map.Store.Patch))
                            .SelectToken("modifications.*.relationships.milestoneLink"),
                        JObject.Parse(result)
                    ),
                what + " a link, saved: " + map.Store.Patch
            );
            map.Repeat();
            Holds(result, "a link, after reopening the map");
        }
    }

    static readonly MilestoneLink Replaces = new MilestoneLink(MilestoneMoment.Completed("M1"), replaces: "old");

    static void EditedEntriesAreUndoneRedoneAndSaved()
    {
        const string marked = "{\"removed\":true}",
            completed = "{\"completed\":true}",
            unreadable =
                "{\"milestoneLink\":{\"appears\":{\"milestone\":\"C1\",\"moment\":\"futureMoment\",\"x\":1.50}}}";
        string Linked(string link, string more = "") => "{\"milestoneLink\":" + link + more + "}";
        foreach (
            var (what, key, before, edit, after, accounts) in new (
                string,
                string,
                string?,
                Func<MilestoneEditing, Outcome>,
                string?,
                bool
            )[]
            {
                (
                    "Linking a replacement",
                    "nativeObjects/n",
                    null,
                    session => session.SetNativeLink("n", Replaces),
                    Linked(Replacement),
                    true
                ),
                (
                    "Changing a link",
                    "nativeObjects/n",
                    Linked(Ties),
                    session => session.SetNativeLink("n", Link("bridgeWood")),
                    Linked(Wood),
                    false
                ),
                (
                    "Clearing a link",
                    "nativeObjects/n",
                    Linked(Replacement),
                    session => session.ClearNativeLink("n"),
                    null,
                    false
                ),
                ("Marking", "nativeObjects/old", null, session => session.MarkRemoved("old"), marked, true),
                ("Clearing a mark", "nativeObjects/old", marked, session => session.ClearRemoved("old"), null, false),
                (
                    "Linking a marked object",
                    "nativeObjects/old",
                    marked,
                    session => session.SetNativeLink("old", Link("ties")),
                    Linked(Ties, ",\"removed\":true"),
                    true
                ),
                (
                    "Removing an unreadable entry",
                    "nativeObjects/n",
                    unreadable,
                    session => session.ClearNativeLink("n"),
                    null,
                    false
                ),
                (
                    "Marking a milestone",
                    "milestones/M1",
                    null,
                    session => session.MarkCompleted("M1"),
                    completed,
                    false
                ),
                (
                    "Clearing the mark of a missing milestone",
                    "milestones/gone",
                    completed,
                    session => session.ClearCompleted("gone"),
                    null,
                    false
                ),
                (
                    "Removing an unreadable milestone entry",
                    "milestones/M1",
                    "{\"completed\":1.50}",
                    session => session.ClearCompleted("M1"),
                    null,
                    false
                ),
            }
        )
        {
            var (section, name) = (key.Split('/')[0], key.Split('/')[1]);
            string File(string? entry) =>
                DocWith("", entry == null ? "" : "\"" + section + "\":{\"" + name + "\":" + entry + "},");
            var map = InMapEditor(Built, null, File(before)).Map;
            void Holds(string? entry, string when, bool? accounted = null)
            {
                Assert(
                    SameSections(NotNull(map.Session.ScenePatchFileText), File(entry)),
                    what + when + ": " + map.Session.ScenePatchFileText
                );
                if (accounted is not { } expected)
                    return;
                map.Runtime.UpdateLinkedObjects();
                Assert(map.Runtime.AccountsForMissing("old") == expected, what + when + ", in effect");
            }
            var accountedBefore = map.Runtime.AccountsForMissing("old");
            Assert(edit(map.Session.Milestones).Applied, what);
            Holds(after, "", accounts);
            map.MapEditor.Undo();
            Holds(before, " after Undo", accountedBefore);
            Assert(
                before?.Contains("1.50") != true || NotNull(map.Session.ScenePatchFileText).Contains("1.50"),
                "Exact number"
            );
            map.MapEditor.Redo();
            Holds(after, " after Redo", accounts);
            Assert(map.MapEditor.Save() == null && !map.MapEditor.IsDirty, what + ", Save");
            map.Repeat();
            Holds(after, " after reopening the map", accounts);
        }
        var refused = InMapEditor(Built, null, DocWith("", "\"nativeObjects\":true,\"milestones\":true,")).Map.Session;
        var text = refused.ScenePatchFileText;
        Assert(
            !refused.Milestones.MarkRemoved("old").Applied
                && !refused.Milestones.MarkCompleted("M1").Applied
                && !refused.Milestones.ClearRemoved("nativeObjects").Applied
                && !refused.Milestones.ClearCompleted("milestones").Applied
                && refused.ScenePatchFileText == text,
            "Unreadable entries are never replaced"
        );
    }

    static void Rename(LayeredMap map, FakeTrackScene scene, string from, string to)
    {
        scene.Natives.Remove(from, out var native);
        scene.Natives[to] = native;
        map.MapEditor.Register(() => Rename(map, scene, to, from), "Rename Object");
        map.Session.FollowRename(from, to);
    }

    static void ALinkFollowsARenameOfItsObject()
    {
        const string removed = "\"removed\":true",
            future = "\"milestoneLink\":{\"appears\":{\"milestone\":\"C1\",\"moment\":\"futureMoment\",\"x\":1.50}}";
        string Linked(string link, string more = "") => "\"milestoneLink\":" + link + more;
        var tied = Linked(Ties, ",\"variants\":[" + Variant(YardItem, Wood) + "," + Variant(LargeItem, null) + "]");
        string File(params (string Name, string? Members)[] entries) =>
            DocWith(
                "",
                entries.All(entry => entry.Members == null)
                    ? ""
                    : "\"nativeObjects\":{"
                        + String.Join(
                            ",",
                            entries
                                .Where(entry => entry.Members != null)
                                .Select(entry => "\"" + entry.Name + "\":{" + entry.Members + "}")
                        )
                        + "},"
            );
        foreach (
            var (what, underlying, own, taken, left, moved) in new (
                string,
                string?,
                string?,
                string?,
                string?,
                string?
            )[]
            {
                ("a linked object", null, Linked(Ties), null, null, Linked(Ties)),
                ("a replacement", null, Linked(Replacement), null, null, Linked(Replacement)),
                (
                    "an object with both moments",
                    null,
                    Linked(ReplacementUntilWood),
                    null,
                    null,
                    Linked(ReplacementUntilWood)
                ),
                ("a linked object with a removed mark", null, Linked(Ties, "," + removed), null, removed, Linked(Ties)),
                ("an object with only a removed mark", null, removed, null, removed, null),
                ("a linked object to a linked name", null, Linked(Ties), Linked(Wood), null, Linked(Ties)),
                ("a linked object to a marked name", null, Linked(Ties), removed, null, Linked(Ties, "," + removed)),
                ("a linked object to an unreadable name", null, Linked(Ties), future, Linked(Ties), future),
                ("an object without an own link to a linked name", null, null, Linked(Wood), null, Linked(Wood)),
                ("an object with links for mod features", null, tied, null, null, tied),
                ("an object with links for mod features to a linked name", null, tied, Linked(Wood), null, tied),
                ("an object that another mod links", Ties, null, null, null, null),
                ("an object that both mods link", Ties, Linked(Rails), null, null, Linked(Rails)),
            }
        )
        {
            var (map, scene, _, native, visibility) = InMapEditor(
                Started,
                underlying == null ? null : DocWith("", Natives(("n", underlying))),
                File(("n", own), ("new", taken))
            );
            var editor = map.MapEditor;
            void Holds(string file, bool hidden, string when)
            {
                Assert(
                    SameSections(NotNull(map.Session.ScenePatchFileText), file),
                    "Renaming " + what + when + ": " + map.Session.ScenePatchFileText
                );
                map.Runtime.UpdateLinkedObjects();
                Assert(visibility.Hidden.Contains(native) == hidden, "Renaming " + what + when + ", in effect");
            }
            var renamed = File(("n", left), ("new", moved));
            var before = File(("n", own), ("new", taken));
            var linkedBefore = underlying != null || own != null && own != removed;
            var linkedAfter = moved != null && moved != future;
            Assert(editor.Save() == null && !editor.IsDirty, "Fixture save");
            Holds(before, linkedBefore, " before");
            editor.Group("Rename Object", () => Rename(map, scene, "n", "new"));
            Assert(editor.UndoGroups.Count == 1 && editor.IsDirty, "Renaming " + what + " is one step");
            Holds(renamed, linkedAfter, "");
            editor.Undo();
            Assert(!editor.IsDirty, "Renaming " + what + " and back leaves nothing to save");
            Holds(before, linkedBefore, " after Undo");
            editor.Redo();
            Holds(renamed, linkedAfter, " after Redo");
            Assert(editor.Save() == null && !editor.IsDirty, "Renaming " + what + ", Save");
            Assert(SameSections(NotNull(map.Store.Patch), renamed), "Renaming " + what + ", saved: " + map.Store.Patch);
        }

        var (edited, renames, _, _, _) = InMapEditor(Started, null, Doc());
        var history = edited.MapEditor;
        var states = new List<string> { "" };
        foreach (
            var (edit, state) in new (Action, string)[]
            {
                (() => edited.Session.Milestones.SetNativeLink("n", Link("ties")), Natives(("n", Ties))),
                (
                    () => history.Group("Rename Object", () => Rename(edited, renames, "n", "new")),
                    Natives(("new", Ties))
                ),
                (() => edited.Session.Milestones.SetNativeLink("new", Link("bridgeWood")), Natives(("new", Wood))),
                (
                    () => history.Group("Rename Object", () => Rename(edited, renames, "new", "last")),
                    Natives(("last", Wood))
                ),
                (() => edited.Session.Milestones.ClearNativeLink("last"), ""),
            }
        )
        {
            edit();
            states.Add(state);
        }
        void At(int state, string when) =>
            Assert(
                SameSections(NotNull(edited.Session.ScenePatchFileText), DocWith("", states[state])),
                "Step " + state + when + ": " + edited.Session.ScenePatchFileText
            );
        At(states.Count - 1, "");
        for (var state = states.Count - 2; state >= 0; state--)
        {
            history.Undo();
            At(state, " after Undo");
        }
        for (var state = 1; state < states.Count; state++)
        {
            history.Redo();
            At(state, " after Redo");
        }
    }

    static void AnUnlockedObjectIsMissingUntilItIsReplacedOrMarked()
    {
        foreach (
            var (what, natives, items, state, marked) in new[]
            {
                ("no entry", "", "", UnlockedState.Missing, false),
                ("a mark", Removed, "", UnlockedState.Removed, true),
                ("a native replacement", Natives(("n", Replacement)), "", UnlockedState.Replaced, false),
                ("a missing replacement", Natives(("gone", Replacement)), "", UnlockedState.Missing, false),
                (
                    "a replacement that can't be linked",
                    Natives(("mask", Replacement)),
                    "",
                    UnlockedState.Missing,
                    false
                ),
                ("a scene object as replacement", "", Item("a", Replacement), UnlockedState.Replaced, false),
                ("a link that replaces nothing", Natives(("n", Delivered)), "", UnlockedState.Missing, false),
                ("a replacement of another object", Natives(("n", WrongReplacement)), "", UnlockedState.Missing, false),
            }
        )
        foreach (var underlying in new[] { false, true })
        {
            var (scene, _) = LinkScene();
            scene.Natives["n"] = null;
            scene.Unlinkable.UnionWith(Unlinkable);
            var file = DocWith(items, natives);
            var map = underlying ? new LayeredMap(scene, file, Doc()) : new LayeredMap(scene, null, file);
            var unlocked = Groups(map)
                .Single(group => group.Id == "M1")
                .Objects.Where(found => found.State != null)
                .ToArray();
            Assert(
                unlocked.Select(found => found.Native).SequenceEqual(Unlocked)
                    && unlocked[0].State == state
                    && unlocked[0].Problems.Any(problem => problem.Kind == InspectionProblemKind.MissingObject)
                        == (state == UnlockedState.Missing)
                    && unlocked[0].Marked == (marked && !underlying)
                    && unlocked[1].State == UnlockedState.InMap,
                what + (underlying ? ", underlying: " : ": ") + unlocked[0].State
            );
            Assert(
                map.Runtime.AccountsForMissing("old") == (state != UnlockedState.Missing),
                "The game's warning agrees with " + what
            );
        }
    }

    static void AMarkWithoutItsMilestoneAndAnUnreadableEntryAreListed()
    {
        foreach (
            var (entries, listed) in new[]
            {
                (Marked, false),
                (Completes("gone"), true),
                ("\"milestones\":{\"M1\":{\"completed\":false}},", true),
                (Removed, false),
                (Removed.Replace("old", "other"), true),
                ("\"nativeObjects\":{\"n\":{\"active\":false}},", true),
            }
        )
            Assert(
                InMapEditor(Built, null, DocWith("", entries))
                    .Map.Session.Milestones.Problems()
                    .Count(problem => problem.Kind != InspectionProblemKind.MissingObject) == (listed ? 1 : 0),
                entries
            );
    }

    static void EveryLinkAndMarkIsUnderItsMilestoneOrTheLastGroup()
    {
        foreach (
            var (natives, items, name, expected) in new (string, string, string?, string?[])[]
            {
                (Natives(("n", Wood)), "", "n", new[] { "C1" }),
                (Natives(("n", Delivered)), "", "n", new[] { "M1" }),
                (Natives(("n", Replacement)), "", "n", new[] { "M1" }),
                (Natives(("kept", Wood)), "", "kept", new[] { "C1", "M1" }),
                (Natives(("n", UntilWood)), "", "n", new[] { "C1" }),
                (Natives(("n", WoodUntilTies)), "", "n", new[] { "C1" }),
                (Natives(("n", WoodUntilDelivered)), "", "n", new[] { "C1", "M1" }),
                (Natives(("kept", WoodUntilDelivered)), "", "kept", new[] { "C1", "M1" }),
                (Natives(("n", WoodUntilDelivered.Replace("M1", "M2"))), "", "n", new[] { "C1" }),
                (Natives(("n", WoodUntilDelivered.Replace("C1", "C2"))), "", "n", new[] { "M1" }),
                ("", Item("a", WoodUntilDelivered), null, new[] { "C1", "M1" }),
                (Natives(("n", Wood.Replace("S1", "gone"))), "", "n", new[] { "C1" }),
                (Natives(("n", Delivered.Replace("M1", "M2"))), "", "n", new string?[] { null }),
                (Removed, "", "old", new[] { "M1" }),
                (Removed.Replace("old", "other"), "", "other", new string?[] { null }),
                ("\"nativeObjects\":{\"kept\":{\"active\":false}},", "", "kept", new[] { "M1" }),
                ("\"nativeObjects\":{\"n\":{\"active\":false}},", "", "n", new string?[] { null }),
                ("", Item("a", Wood), null, new[] { "C1" }),
                ("", Item("a", Delivered), null, new[] { "M1" }),
                ("", Item("a", Wood.Replace("C1", "gone")), null, new string?[] { null }),
            }
        )
        {
            var (scene, _) = LinkScene();
            scene.Natives["n"] = null;
            scene.Unlinkable.UnionWith(Unlinkable);
            scene.Builds["S1"] = NotNull(Built);
            var groups = Groups(new LayeredMap(scene, null, DocWith(items, natives)));
            Assert(
                groups
                    .SelectMany(group =>
                        group
                            .Objects.Where(found =>
                                found.Native == name && (name != null || TargetIdentity.SameObject(found.Target, P))
                            )
                            .Select(_ => group.Id)
                    )
                    .SequenceEqual(expected),
                natives + items + ": " + String.Join(", ", groups.Select(group => group.Name))
            );
        }
    }

    static void ImportNeverDropsUnsavedEntries()
    {
        var other = Natives(("other", Wood));
        var changed = Natives(("n", Rails));
        var before = Natives(("n", Ties));
        const string unreadable = "\"milestones\":{\"M1\":{\"completed\":false}},";
        Func<MilestoneEditing, Outcome> link = milestones => milestones.SetNativeLink("n", Link("bridgeWood")),
            mark = milestones => milestones.MarkCompleted("M1"),
            clear = milestones => milestones.ClearCompleted("M1");
        foreach (
            var (what, edit, start, file, useFile, expected, undone) in new (
                string,
                Func<MilestoneEditing, Outcome>,
                string,
                string,
                bool?,
                string,
                string
            )[]
            {
                (
                    "The file leaves the edited entry alone",
                    link,
                    "",
                    other,
                    null,
                    Natives(("n", Wood), ("other", Wood)),
                    other
                ),
                ("The file adds the same entry", link, "", changed, false, Natives(("n", Wood)), ""),
                ("The file adds the same entry", link, "", changed, true, changed, changed),
                ("The file changes the edited entry", link, before, changed, false, Natives(("n", Wood)), before),
                ("The file removes the edited entry", link, before, "", false, Natives(("n", Wood)), before),
                ("The file removes the edited entry", link, before, "", true, "", ""),
                (
                    "The file marks another milestone",
                    mark,
                    "",
                    Completes("M2"),
                    null,
                    Completes("M1", "M2"),
                    Completes("M2")
                ),
                ("The file holds an unreadable entry", mark, "", unreadable, false, Marked, ""),
                ("The file holds an unreadable entry", mark, "", unreadable, true, unreadable, unreadable),
                (
                    "The file also removes the mark",
                    clear,
                    Marked,
                    Completes("M2"),
                    null,
                    Completes("M2"),
                    Completes("M1", "M2")
                ),
            }
        )
        {
            var (session, history, store, _) = Editing(DocWith("", start));
            Assert(edit(session.Milestones).Applied, "Fixture edit");
            store.Patch = DocWith("", file);
            session.CheckFileVersion();
            Assert(session.OpenImport().Applied, what + ": " + session.VersionMessage);
            var import = NotNull(session.Import);
            Assert(import.Conflicts.Count == (useFile == null ? 0 : 1), what);
            if (useFile is { } choice)
            {
                Assert(!session.ApplyImport().Applied, what + " needs a choice");
                session.ChooseImportVersion(1, choice);
            }
            Assert(session.ApplyImport().Applied && history.Save() == null, what + ", import");
            Assert(SameSections(NotNull(store.Patch), DocWith("", expected)), what + ": " + store.Patch);
            history.Undo();
            Assert(
                SameSections(NotNull(session.ScenePatchFileText), DocWith("", undone)),
                what + ", Undo: " + session.ScenePatchFileText
            );
        }
        var (unread, _, damaged, _) = Editing(Doc());
        Assert(unread.Milestones.MarkRemoved("old").Applied, "Fixture mark");
        damaged.Patch = DocWith("", "\"nativeObjects\":true,");
        unread.CheckFileVersion();
        Assert(
            unread.OpenImport().Applied
                && !unread.ApplyImport().Applied
                && NotNull(unread.ScenePatchFileText).Contains("removed"),
            "A file with unreadable native entries can't replace an unsaved mark"
        );
    }

    static void OnlyAMilestoneThatCanStartCompletes()
    {
        foreach (
            var (what, mods, state, completes) in new (
                string,
                string[],
                (MilestoneProgress Progress, bool Ready)?,
                bool
            )[]
            {
                ("that can start", new[] { DocWith("", Marked) }, (MilestoneProgress.NotStarted, true), true),
                ("that waits", new[] { DocWith("", Marked) }, (MilestoneProgress.NotStarted, false), false),
                ("in progress", new[] { DocWith("", Marked) }, (MilestoneProgress.InProgress, true), false),
                ("in progress that waits", new[] { DocWith("", Marked) }, (MilestoneProgress.InProgress, false), false),
                ("already completed", new[] { DocWith("", Marked) }, (MilestoneProgress.Completed, true), false),
                ("without a progression here", new[] { DocWith("", Marked) }, null, false),
                ("without a mark", new[] { Doc() }, (MilestoneProgress.NotStarted, true), false),
                (
                    "that two mods mark",
                    new[] { DocWith("", Marked), DocWith("", Marked) },
                    (MilestoneProgress.NotStarted, true),
                    true
                ),
                (
                    "with an unreadable entry",
                    new[] { DocWith("", "\"milestones\":{\"M1\":{\"completed\":true,\"later\":1}},") },
                    (MilestoneProgress.NotStarted, true),
                    false
                ),
            }
        )
        {
            var play = new Play(Built, mods);
            play.Scene.Progressions["M0"] = (MilestoneProgress.NotStarted, Array.Empty<string>());
            if (state is { } given)
                play.Scene.Progressions["M1"] = (given.Progress, given.Ready ? Array.Empty<string>() : new[] { "M0" });
            play.CompleteMarked();
            play.CompleteMarked();
            Assert(play.Completed == (completes ? "M1" : ""), "A milestone " + what + ": " + play.Completed);
        }
    }

    static void MarkedMilestonesCompleteInTheirOrder()
    {
        var play = new Play(Built, DocWith("", Completes("M3", "M2", "broken", "M1")));
        var progressions = play.Scene.Progressions;
        progressions["player"] = (MilestoneProgress.InProgress, Array.Empty<string>());
        progressions["broken"] = (MilestoneProgress.NotStarted, Array.Empty<string>());
        progressions["M1"] = (MilestoneProgress.NotStarted, new[] { "player" });
        progressions["M2"] = (MilestoneProgress.NotStarted, new[] { "M1" });
        progressions["M3"] = (MilestoneProgress.NotStarted, new[] { "M2" });
        play.Scene.FailingCompletions.Add("broken");
        play.CompleteMarked();
        play.CompleteMarked();
        Assert(play.Completed == "broken", "A failure is tried once per load");
        progressions["player"] = (MilestoneProgress.Completed, Array.Empty<string>());
        play.Unload();
        play.CompleteMarked();
        Assert(play.Completed == "broken", "Nothing completes after the map unloads");
        play.Load(DocWith("", Completes("M3", "M2", "M1")));
        for (var i = 0; i < 4; i++)
            play.CompleteMarked();
        Assert(
            play.Completed == "broken, M1, M2, M3",
            "The chain completes after the player's milestone: " + play.Completed
        );
    }

    static readonly ModFeature Yard = new ModFeature("yard"),
        LargeStation = new ModFeature("station", "large");
    static readonly ModFeature[] YardAndLargeStation = { Yard, LargeStation };
    const string YardMark = "{\"modFeatures\":[{\"setting\":\"yard\"}]}",
        BothMark = "{\"modFeatures\":[{\"setting\":\"yard\"},{\"setting\":\"station\",\"equals\":\"large\"}]}",
        YardAndTrackItem = "{\"all\":[{\"setting\":\"yard\"},{\"track\":\"S1\"}]}",
        CombinedMark = "{\"modFeatures\":[" + YardAndTrackItem + "]}";

    static string Marks(string mark) =>
        "\"nativeObjects\":{\"old\":{\"removed\":"
        + mark
        + "},\"n\":{\"milestoneLink\":"
        + Delivered
        + ",\"removed\":"
        + mark
        + "}},\"milestones\":{\"M1\":{\"completed\":"
        + mark
        + "}},";

    static void AMarkAppliesWhileOneOfItsModFeaturesIsOn()
    {
        foreach (
            var (what, mark, on, applies, messages) in new[]
            {
                ("none of its two", BothMark, ModFeaturesOn.Of(Array.Empty<ModFeature>()), false, 0),
                ("the first of its two", BothMark, ModFeaturesOn.Of(new[] { Yard }), true, 0),
                ("the second of its two", BothMark, ModFeaturesOn.Of(new[] { LargeStation }), true, 0),
                ("both", BothMark, ModFeaturesOn.Of(YardAndLargeStation), true, 0),
                ("another option", BothMark, ModFeaturesOn.Of(new[] { new ModFeature("station", "small") }), false, 0),
                ("no mod feature named and none", "true", ModFeaturesOn.Of(Array.Empty<ModFeature>()), true, 0),
                ("half of its combination", CombinedMark, ModFeaturesOn.Of(new[] { Yard }, _ => false), false, 0),
                ("all of its combination", CombinedMark, ModFeaturesOn.Of(new[] { Yard }, id => id == "S1"), true, 0),
                ("unreadable settings", BothMark, ModFeaturesOn.Unreadable("the module is gone"), false, 1),
                ("no mod feature named and unreadable settings", "true", ModFeaturesOn.Unreadable("gone"), true, 0),
            }
        )
        {
            var play = new Play(Built, MilestoneProgress.Completed);
            play.Scene.Progressions["M1"] = (MilestoneProgress.NotStarted, Array.Empty<string>());
            play.Load(on, DocWith("", Marks(mark)));
            play.CompleteMarked();
            Assert(play.Completed == (applies ? "M1" : ""), "The completed mark with " + what + " on");
            Assert(play.AccountsFor("old") == applies, "The removed mark with " + what + " on");
            Assert(play.Messages == messages, "Messages with " + what + " on: " + play.Messages);
            play.Reach(MilestoneProgress.NotStarted);
            Assert(!play.Shown(play.Native), "The link beside a mark applies with " + what + " on");
        }
    }

    static void ACompletedMilestoneStaysCompletedWithoutItsModFeature()
    {
        var file = DocWith("", Marks(YardMark));
        var play = new Play(Built);
        play.Scene.Progressions["M1"] = (MilestoneProgress.NotStarted, Array.Empty<string>());
        play.Load(ModFeaturesOn.Of(new[] { Yard }), file);
        play.CompleteMarked();
        play.Load(ModFeaturesOn.Of(Array.Empty<ModFeature>()), file);
        play.CompleteMarked();
        Assert(
            play.Completed == "M1" && play.Scene.Progressions["M1"].Progress == MilestoneProgress.Completed,
            "The milestone stays completed after the mod feature is off"
        );
    }

    static void TheModFeaturesOfAMarkAreEditedUndoneAndSaved()
    {
        foreach (
            var (mark, name, section, member, other) in new[]
            {
                (MilestoneMark.Removed, "old", "nativeObjects", "removed", ",\"milestoneLink\":" + Delivered),
                (MilestoneMark.Completed, "M1", "milestones", "completed", ""),
            }
        )
        {
            string File(string value) =>
                DocWith("", "\"" + section + "\":{\"" + name + "\":{\"" + member + "\":" + value + other + "}},");
            var map = InMapEditor(Built, null, File("true")).Map;
            var steps = map.MapEditor.UndoGroups.Count;
            MilestoneEditing Milestones() => map.Session.Milestones;
            IReadOnlyList<ModFeature> Named() =>
                mark == MilestoneMark.Completed
                    ? Milestones().Groups().Single(group => group.Id == name).MarkModFeatures
                    : Milestones()
                        .Groups()
                        .SelectMany(group => group.Objects)
                        .First(item => item.Native == name)
                        .MarkModFeatures;
            void Holds(string value, string when, params ModFeature[] named)
            {
                Assert(
                    SameSections(NotNull(map.Session.ScenePatchFileText), File(value)) && Named().SequenceEqual(named),
                    mark + " mark " + when + ": " + map.Session.ScenePatchFileText
                );
                Assert(
                    Milestones().Problems().All(problem => problem.Kind != InspectionProblemKind.Mark),
                    "No problem " + when
                );
            }

            Holds("true", "at the start");
            Assert(map.Session.MinimumPatcherVersion == "1.1.0", "A mark without a mod feature needs no newer version");
            Assert(Milestones().AddModFeature(mark, name, Yard).Applied, "The first is added");
            Holds(YardMark, "with one", Yard);
            Assert(Milestones().AddModFeature(mark, name, LargeStation).Applied, "The second is added");
            Assert(Milestones().AddModFeature(mark, name, Yard).Unchanged, "Adding one again changes nothing");
            Holds(BothMark, "with two", YardAndLargeStation);
            Assert(map.Session.MinimumPatcherVersion == "1.3.0", "A mark with a mod feature needs the newer version");
            Assert(Milestones().RemoveModFeatures(mark, name, new[] { LargeStation }).Applied, "One is removed");
            Holds(YardMark, "with one left", Yard);
            Assert(Milestones().RemoveModFeatures(mark, name, new[] { Yard }).Applied, "The last is removed");
            Holds("true", "without mod features");
            var combined = ModFeature.Combining(new[] { Yard, ModFeature.OfTrack("S1") });
            Assert(Milestones().AddModFeature(mark, name, combined).Applied, "A combination is added");
            Holds(CombinedMark, "with a combination", combined);
            map.MapEditor.Undo();
            Assert(map.MapEditor.UndoGroups.Count == steps + 4, "Each action is one Undo step");
            map.MapEditor.Undo();
            Holds(YardMark, "after one Undo", Yard);
            map.MapEditor.Undo();
            Holds(BothMark, "after two Undo steps", YardAndLargeStation);
            map.MapEditor.Undo();
            map.MapEditor.Undo();
            Holds("true", "after four Undo steps");
            map.MapEditor.Redo();
            map.MapEditor.Redo();
            Holds(BothMark, "after Redo", YardAndLargeStation);
            Assert(map.MapEditor.Save() == null, "Save succeeds");
            map.Repeat();
            Holds(BothMark, "after Save and reading", YardAndLargeStation);
            Assert(Milestones().RemoveModFeatures(mark, name, YardAndLargeStation).Applied, "Both are removed at once");
            Holds("true", "without both");
            Assert(
                !Milestones().AddModFeature(mark, "unmarked", Yard).Applied,
                "What this mod doesn't mark takes no mod feature"
            );
        }

        foreach (
            var mark in new[] { "{}", "{\"modFeatures\":[]}", "{\"modFeatures\":[{\"all\":[]}]}", "{\"later\":1}" }
        )
        {
            var play = new Play(Built);
            play.Scene.Progressions["M1"] = (MilestoneProgress.NotStarted, Array.Empty<string>());
            play.Load(ModFeaturesOn.Of(new[] { Yard }), DocWith("", Marks(mark)));
            play.CompleteMarked();
            Assert(play.Completed == "" && !play.AccountsFor("old"), "An unsupported mark doesn't apply: " + mark);
        }
    }

    const string YardItem = "{\"setting\":\"yard\"}",
        LargeItem = "{\"setting\":\"station\",\"equals\":\"large\"}";

    static string Variant(string features, string? link) =>
        "{\"modFeatures\":[" + features + "]" + (link == null ? "" : ",\"milestoneLink\":" + link) + "}";

    static string Tied(string? baseLink, params string[] variants) =>
        "\"nativeObjects\":{\"n\":{"
        + String.Join(
            ",",
            new[]
            {
                baseLink == null ? null : "\"milestoneLink\":" + baseLink,
                variants.Length == 0 ? null : "\"variants\":[" + String.Join(",", variants) + "]",
            }.OfType<string>()
        )
        + "}},";

    static void ALinkAppliesWhileOneOfItsModFeaturesIsOn()
    {
        ModFeature[] none = Array.Empty<ModFeature>(),
            yard =  { Yard },
            large =  { LargeStation },
            other =  { new ModFeature("station", "small") },
            largeAndYard =  { LargeStation, Yard };
        string yardTies = Variant(YardItem, Ties),
            largeWood = Variant(LargeItem, Wood),
            shared = Variant(YardItem + "," + LargeItem, Ties),
            withTrack = Tied(null, yardTies, Variant(YardAndTrackItem, Wood));
        foreach (
            var (what, natives, on, shown, lines) in new[]
            {
                ("none, without a base link", Tied(null, yardTies), none, true, 0),
                ("another option, without a base link", Tied(null, shared), other, true, 0),
                ("none, with a base link", Tied(Ties, Variant(YardItem, Wood)), none, false, 0),
                ("one, with a base link", Tied(Ties, Variant(YardItem, Wood)), yard, true, 0),
                ("one without a link, with a base link", Tied(Ties, Variant(YardItem, null)), yard, true, 0),
                ("one", Tied(null, yardTies, largeWood), yard, false, 0),
                ("the other", Tied(null, yardTies, largeWood), large, true, 0),
                ("both", Tied(null, yardTies, largeWood), YardAndLargeStation, true, 1),
                ("both, in the other order of the settings", Tied(null, yardTies, largeWood), largeAndYard, false, 1),
                (
                    "both, the last without a link",
                    Tied(null, yardTies, Variant(LargeItem, null)),
                    YardAndLargeStation,
                    true,
                    1
                ),
                ("both, with one shared link", Tied(null, shared), YardAndLargeStation, false, 0),
                ("both, with equal links", Tied(null, yardTies, Variant(LargeItem, Ties)), largeAndYard, false, 0),
                (
                    "both, with a link for their combination",
                    Tied(null, yardTies, largeWood, Variant("{\"all\":[" + YardItem + "," + LargeItem + "]}", Ties)),
                    YardAndLargeStation,
                    false,
                    0
                ),
                ("half of a combination", withTrack, yard, false, 0),
                ("all of a combination", withTrack, new[] { Yard, ModFeature.OfTrack("S1") }, true, 0),
            }
        )
        {
            var play = new Play(Halfway);
            var log = RecordingLog.Capture(false, () =>
                play.Load(ModFeaturesOn.Of(on), DocWith("", natives), DocWith(Item("b", Ties)))
            );
            Assert(play.Shown(play.Native) == shown, "The link of the right mod feature applies with on: " + what);
            Assert(!play.Shown(), "Another mod is not affected with on: " + what);
            Assert(play.Messages == 0 && log.PlayerLines.Count() == lines, "Lines in the log with on: " + what);
            Assert(
                log.PlayerLines.All(line => line.Contains(" n ") && line.Contains(on[on.Length - 1].ToString())),
                "The line names the object and the last mod feature"
            );
        }

        var unreadable = new Play(Halfway);
        unreadable.Load(ModFeaturesOn.Unreadable("gone"), DocWith("", Tied(Ties, Variant(YardItem, Wood))));
        Assert(
            !unreadable.Shown(unreadable.Native) && unreadable.Messages == 1,
            "With unreadable settings only the base link applies, with one line"
        );
    }

    static MilestoneObject NativeObject(LayeredMap map, string name = "n") =>
        Groups(map).SelectMany(group => group.Objects).First(item => item.Native == name);

    static void TheModFeaturesOfALinkAreEditedUndoneAndSaved()
    {
        var (map, _, _, native, visibility) = InMapEditor(Halfway, null, DocWith("", Tied(Ties)));
        MilestoneEditing Milestones() => map.Session.Milestones;
        var history = map.MapEditor;
        ModFeature[] none = Array.Empty<ModFeature>(),
            yard =  { Yard },
            large =  { LargeStation };
        string yardTies = Variant(YardItem, Ties),
            largeWood = Variant(LargeItem, Wood),
            shared = Variant(YardItem + "," + LargeItem, Ties);

        void Holds(string when, string file, ModFeature[] chosen, bool shown)
        {
            map.Runtime.UpdateLinkedObjects();
            Assert(
                SameSections(NotNull(map.Session.ScenePatchFileText), DocWith("", file)),
                when + ": " + map.Session.ScenePatchFileText
            );
            Assert(
                (file.Length == 0 ? none : NativeObject(map).LinkModFeatures.Chosen).SequenceEqual(chosen),
                when + ": what the window shows"
            );
            Assert(!visibility.Hidden.Contains(native) == shown, when + ": the map follows what the window shows");
        }

        var steps = new (string Name, Func<Outcome> Edit, string File, ModFeature[] Chosen, bool Shown)[]
        {
            (
                "the first takes the link",
                () => Milestones().AddModFeature("n", Yard),
                Tied(null, yardTies),
                yard,
                false
            ),
            (
                "the second shares it",
                () => Milestones().AddModFeature("n", LargeStation),
                Tied(null, shared),
                large,
                false
            ),
            (
                "an edit for one splits it off",
                () => Milestones().SetNativeLink("n", Link("bridgeWood")),
                Tied(null, yardTies, largeWood),
                large,
                true
            ),
            (
                "clearing the link keeps the mod feature",
                () => Milestones().ClearNativeLink("n"),
                Tied(null, yardTies, Variant(LargeItem, null)),
                large,
                true
            ),
            ("one is removed", () => Milestones().RemoveModFeatures("n", large), Tied(null, yardTies), yard, false),
            ("the last gives the link back", () => Milestones().RemoveModFeatures("n", yard), Tied(Ties), none, false),
        };
        Assert(map.Session.MinimumPatcherVersion == "1.1.0", "A link without a mod feature needs no newer version");
        var start = history.UndoGroups.Count;
        foreach (var (name, edit, file, chosen, shown) in steps)
        {
            Assert(edit().Applied, name);
            Holds(name, file, chosen, shown);
        }
        Assert(history.UndoGroups.Count == start + steps.Length, "Each action is one Undo step");
        for (var i = steps.Length - 2; i >= 0; i--)
        {
            history.Undo();
            Holds("Undo to: " + steps[i].Name, steps[i].File, steps[i].Chosen, steps[i].Shown);
        }
        history.Undo();
        Holds("Undo of all", Tied(Ties), none, false);
        foreach (var (name, _, file, chosen, shown) in steps.Take(3))
        {
            history.Redo();
            Holds("Redo of: " + name, file, chosen, shown);
        }

        var before = history.UndoGroups.Count;
        Assert(Milestones().AddModFeature("n", Yard).Unchanged, "Adding one again changes nothing");
        Holds("adding one again shows it", Tied(null, yardTies, largeWood), yard, false);
        Assert(Milestones().ChooseModFeatures("n", none).Applied, "The base mod is chosen");
        Holds("the base mod has no link", Tied(null, yardTies, largeWood), none, true);
        Assert(NativeObject(map).Link == null, "The base mod shows no link, and the object stays in the list");
        Assert(history.UndoGroups.Count == before, "A choice is no Undo step");
        history.Undo();
        Holds("Undo shows what was edited", Tied(null, shared), large, false);
        history.Redo();
        Milestones().ChooseModFeatures("n", none);
        Assert(Milestones().SetNativeLink("n", Link("ties")).Applied, "The base mod gets a link");
        Assert(map.Session.MinimumPatcherVersion == "1.3.0", "Mod features need the newer version");
        Assert(history.Save() == null, "Save succeeds");
        map.Repeat();
        Holds("after Save and reading", Tied(Ties, yardTies, largeWood), none, false);
        Assert(Milestones().RemoveModFeatures("n", YardAndLargeStation).Applied, "Both are removed");
        Holds("the link of the base mod stays", Tied(Ties), none, false);

        map.Session.Milestones.ClearNativeLink("n");
        Assert(Milestones().AddModFeature("n", Yard).Applied, "An object without a link takes a mod feature");
        Holds("an object without a link", Tied(null, Variant(YardItem, null)), yard, true);
        Assert(Milestones().RemoveModFeatures("n", yard).Applied, "And gives it back");
        Holds("nothing stays in the file", "", none, true);

        var combined = ModFeature.Combining(new[] { Yard, ModFeature.OfTrack("S1") });
        Assert(Milestones().AddModFeature("n", combined).Applied, "A combination is added");
        Assert(Milestones().SetNativeLink("n", Link("ties")).Applied, "It gets a link");
        Assert(map.MapEditor.Save() == null, "Save succeeds");
        map.Repeat();
        Milestones().ChooseModFeatures("n", new[] { combined });
        var saved = Tied(null, Variant(YardAndTrackItem, Ties));
        Holds("a combination after Save and reading", saved, new[] { combined }, false);
    }

    static void LinksOfModFeaturesThatCanBeOnTogetherAreAProblem()
    {
        static ModFeatureCatalogue Catalogue(string rules) =>
            ModFeatureCatalogue.Read(
                "{\"settings\":[{\"key\":\"yard\",\"type\":\"bool\"},"
                    + "{\"key\":\"station\",\"type\":\"choice\",\"options\":[\"small\",\"large\"]"
                    + rules
                    + "}]}",
                "author/pack"
            );
        const string conflict = ",\"disabledValue\":\"small\",\"conflictsWith\":\"yard\"";
        const string bothItem = "{\"all\":[" + YardItem + "," + LargeItem + "]}";
        string yardTies = Variant(YardItem, Ties);
        foreach (
            var (what, natives, rules, expected) in new[]
            {
                ("different links", Tied(null, yardTies, Variant(LargeItem, Wood)), "", true),
                ("one without a link", Tied(null, yardTies, Variant(LargeItem, null)), "", true),
                ("equal links", Tied(null, yardTies, Variant(LargeItem, Ties)), "", false),
                ("one that differs from the base mod", Tied(Wood, yardTies), "", false),
                (
                    "a combination that holds both",
                    Tied(null, yardTies, Variant(LargeItem, Wood), Variant(bothItem, Wood)),
                    "",
                    false
                ),
                ("settings that conflict", Tied(null, yardTies, Variant(LargeItem, Wood)), conflict, false),
            }
        )
        {
            var map = InMapEditor(Halfway, null, DocWith("", natives)).Map;
            map.Session.UseModFeatures(Catalogue(rules));
            foreach (var chosen in new[] { Array.Empty<ModFeature>(), new[] { Yard } })
            {
                map.Session.Milestones.ChooseModFeatures("n", chosen);
                var problems = NativeObject(map).Problems;
                Assert(
                    problems.Count == (expected ? 1 : 0)
                        && problems.All(problem => problem.Kind == InspectionProblemKind.ModFeatures),
                    what + ": " + String.Join(" | ", problems)
                );
            }
        }
    }

    static readonly ModFeature OldYard = new ModFeature("old"),
        Depot = new ModFeature("depot"),
        OldWithDepot = ModFeature.Combining(new[] { OldYard, Depot });
    const string OldItem = "{\"setting\":\"old\"}",
        DepotItem = "{\"setting\":\"depot\"}",
        OldWithDepotItem = "{\"all\":[" + OldItem + "," + DepotItem + "]}",
        YardWithDepotItem = "{\"all\":[" + YardItem + "," + DepotItem + "]}";

    static string[] MissingFeatures(IEnumerable<InspectionProblem> problems) =>
        problems
            .Where(problem => problem.Kind == InspectionProblemKind.MissingModFeature)
            .Select(problem => problem.Text)
            .ToArray();

    static void Repairs(
        LayeredMap map,
        Func<IEnumerable<InspectionProblem>> problems,
        string name,
        Func<MilestoneEditing, Outcome> repair,
        string before,
        string after
    )
    {
        map.Session.UseModFeatures(ModFeatureCatalogue.Unreadable);
        Assert(MissingFeatures(problems()).Length == 0, name + ": no such problem when the settings can't be read");
        map.Session.UseModFeatures(MissingModFeatureTests.Settings);
        Assert(
            MissingFeatures(problems()) is { Length: 1 } found
                && found[0].Contains(" old")
                && MissingFeatures(map.Session.Milestones.Problems()).Contains(found[0]),
            name + ": the milestone list has the problem, and it names the mod feature"
        );
        Assert(map.MapEditor.Save() == null, name + ": Save succeeds");
        Assert(
            SameSections(NotNull(map.Store.Patch), DocWith("", before)),
            name + ": it stays in the file after Save: " + map.Store.Patch
        );
        var steps = map.MapEditor.UndoGroups.Count;
        var outcome = repair(map.Session.Milestones);
        Assert(outcome.Applied, name + ": " + outcome.Error);
        void Holds(string file, int missing, string when) =>
            Assert(
                SameSections(NotNull(map.Session.ScenePatchFileText), DocWith("", file))
                    && MissingFeatures(problems()).Length == missing,
                name + ", " + when + ": " + map.Session.ScenePatchFileText
            );
        Holds(after, 0, "repaired");
        Assert(map.MapEditor.UndoGroups.Count == steps + 1, name + ": one Undo step");
        map.MapEditor.Undo();
        Holds(before, 1, "after Undo");
        map.MapEditor.Redo();
        Holds(after, 0, "after Redo");
    }

    static void AMissingModFeatureOfALinkIsRepaired()
    {
        string old = Variant(OldItem, Ties),
            combined = Variant(OldWithDepotItem, Wood),
            depot = Variant(DepotItem, Wood);
        foreach (
            var (name, before, by, after) in new[]
            {
                ("a link, replaced", Tied(Wood, old), Yard, Tied(Wood, Variant(YardItem, Ties))),
                (
                    "a link of a combination, replaced",
                    Tied(null, old, combined),
                    Yard,
                    Tied(null, Variant(YardItem, Ties), Variant(YardWithDepotItem, Wood))
                ),
                ("a link, removed beside another", Tied(null, old, depot), null, Tied(null, depot)),
                ("the only link, removed", Tied(null, old), null, Tied(Ties)),
                ("a link of a combination, removed", Tied(Ties, combined), null, Tied(Ties)),
            }
        )
        {
            var map = InMapEditor(Halfway, null, DocWith("", before)).Map;
            Repairs(
                map,
                () => NativeObject(map).Problems,
                name,
                editing => editing.RepairModFeature("n", OldYard, by),
                before,
                after
            );
        }
        var taken = InMapEditor(Halfway, null, DocWith("", Tied(null, old, Variant(YardItem, Wood)))).Map;
        Assert(
            !taken.Session.Milestones.RepairModFeature("n", OldYard, Yard).Applied,
            "A mod feature with a link of its own isn't put in its place"
        );
    }

    static void AMissingModFeatureOfAMarkIsRepaired()
    {
        static string Mark(params string[] items) => "{\"modFeatures\":[" + String.Join(",", items) + "]}";
        foreach (
            var (mark, name, section, member) in new[]
            {
                (MilestoneMark.Removed, "old", "nativeObjects", "removed"),
                (MilestoneMark.Completed, "M1", "milestones", "completed"),
            }
        )
        foreach (
            var (what, before, by, after) in new[]
            {
                ("replaced", Mark(OldItem, DepotItem), Yard, Mark(YardItem, DepotItem)),
                ("replaced in a combination", Mark(OldWithDepotItem), Yard, Mark(YardWithDepotItem)),
                ("removed beside another", Mark(OldItem, OldWithDepotItem, DepotItem), null, Mark(DepotItem)),
                ("removed as the last one", Mark(OldWithDepotItem), null, "true"),
            }
        )
        {
            string File(string value) => "\"" + section + "\":{\"" + name + "\":{\"" + member + "\":" + value + "}},";
            var map = InMapEditor(Built, null, DocWith("", File(before))).Map;
            Repairs(
                map,
                () =>
                    mark == MilestoneMark.Completed
                        ? Groups(map).Single(group => group.Id == name).Problems
                        : NativeObject(map, name).Problems,
                mark + " mark, " + what,
                editing => editing.RepairModFeature(mark, name, OldYard, by),
                File(before),
                File(after)
            );
            Assert(
                by == null || !map.Session.Milestones.RepairModFeature(mark, name, Yard, Depot).Applied,
                "A mod feature that the mark already names isn't put in the place of another"
            );
        }
    }

    static void LinksTakePartInImportAndFileChoice()
    {
        foreach (var import in new[] { true, false })
        {
            var (session, history, store, _) = Editing(Doc(Item("a", Wood)));
            store.Patch = Doc(Item("a", Ties));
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
                JToken.DeepEquals(LinkIn(store), JObject.Parse(Ties)),
                (import ? "Import" : "The file version") + " brings the link: " + store.Patch
            );
        }
        var (kept, keptHistory, keptStore, _) = Editing(Doc(Item("a", Wood)));
        keptStore.Patch = Doc(Item("a", Ties));
        kept.CheckFileVersion();
        Assert(
            kept.KeepEditorVersion(kept.ObservedVersion).Applied
                && keptHistory.Save() == null
                && JToken.DeepEquals(LinkIn(keptStore), JObject.Parse(Wood)),
            "Keeping the editor version keeps its link"
        );
    }

    static void AFileWithOnlyLinksOrMarksIsNotEmpty()
    {
        foreach (var kept in new[] { Natives(("n", Wood)), Marked })
        {
            var (session, history, store, _) = Editing(DocWith(Item("a", Wood), kept));
            Assert(session.CleanupForRemoveAll() == null, "Removing all modifications leaves " + kept);
            Assert(
                session.RemoveAll(null, ShownFile.Version(session)).Applied && history.Save() == null,
                "Remove all modifications"
            );
            Assert(
                SameSections(NotNull(store.Patch), DocWith("", kept))
                    && NotNull(store.Info).Contains(LoadedMod.PatcherId + " >=1.1.0")
                    && !session.CanOfferEmptyFileCleanup,
                "The file and its dependency stay: " + store.Patch + store.Info
            );
        }
    }

    static void UnreadableNativeLinksLeaveTheRestInEffect()
    {
        foreach (
            var natives in new[]
            {
                "\"nativeObjects\":true,",
                "\"nativeObjects\":{\"n\":true},",
                "\"nativeObjects\":{\"n\":{}},",
                "\"nativeObjects\":{\"n\":{\"removed\":false}},",
                "\"nativeObjects\":{\"n\":{\"removed\":\"true\"}},",
                "\"nativeObjects\":{\"n\":{\"milestoneLink\":" + Ties + ",\"active\":false}},",
                Natives(("n", "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"futureMoment\"}}")),
                "\"nativeObjects\":{\"n\":{\"milestoneLink\":" + Ties + ",\"variants\":[]}},",
                Tied(Ties, "{\"milestoneLink\":" + Ties + "}"),
                Tied(Ties, Variant("{\"later\":1}", Ties)),
                Tied(Ties, Variant(YardItem, Ties), Variant(YardItem, Wood)),
                Tied(Ties, Variant(YardItem, "{}")),
                "\"milestones\":true,",
                "\"milestones\":{\"M1\":{\"completed\":false}},",
            }
        )
        {
            var file = DocWith(Item("a", Ties), natives);
            var play = new Play(Started, file);
            Assert(
                play.Visibility.Hidden.SetEquals(new object[] { play.Box }),
                "Only the unreadable entry is off: " + natives
            );
            Assert(
                Editing(file)
                    .Session.ScenePatchFileDiagnostics.Single()
                    .Path.StartsWith(natives.Split('"')[1], StringComparison.Ordinal),
                "The fault is reported: " + natives
            );
        }
    }

    static void UnreadableLinksAreRefused()
    {
        foreach (
            var link in new[]
            {
                "true",
                "{}",
                "{\"appears\":true}",
                "{\"appears\":{}}",
                "{\"appears\":{\"moment\":\"started\"}}",
                "{\"appears\":{\"milestone\":\"\",\"moment\":\"started\"}}",
                "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"started\",\"segment\":\"S1\"}}",
                "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"phase\":\"rails\"}}",
                "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"buildPhase\",\"segment\":\"S1\"}}",
                "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"futureMoment\"}}",
                "{\"appears\":{\"milestone\":\"C1\",\"moment\":\"started\"},\"disappears\":{\"moment\":\"completed\"}}",
                "{\"replaces\":\"old\"}",
                "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"started\"},\"replaces\":\"old\"}",
                "{\"disappears\":{\"milestone\":\"M1\",\"moment\":\"completed\"},\"replaces\":\"old\"}",
                "{\"appears\":{\"milestone\":\"M1\",\"moment\":\"completed\"},\"replaces\":true}",
                "{\"milestone\":\"M1\",\"moment\":\"completed\"}",
            }
        )
        {
            var (scene, box) = LinkScene();
            var outcome = new PatchEngine(scene).Apply(Doc(Item("a", link, "\"active\":false,"))).Outcomes["a"];
            Assert(!outcome.Applied && box.Active, "Refused as a whole: " + link);
        }
    }
}
