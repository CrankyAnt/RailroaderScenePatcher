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

static class UnderlyingTrackTests
{
    static readonly double[] Upright = { 0, 0, 0, 1 };
    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c"),
        Q = new TargetIdentity("s", "q", "c"),
        Pad = new TargetIdentity("s", "pad", "Track.TrackMarker", CrossingPadScene.Structure),
        Marker = new TargetIdentity("s", "marker", "Track.TrackMarker", TrackMarkerScene.Structure);

    static string Entry(string id, TargetIdentity target, string value, string dependsOn = "") =>
        "\""
        + id
        + "\":{\"target\":"
        + LayeredMap.TargetJson(target)
        + ","
        + value
        + ",\"dependsOn\":["
        + dependsOn
        + "]}";

    static string Follow(double offset, string node = "N1") =>
        FollowingPlacementJson(TrackNodeAnchor(node), "[" + UnderlyingModTests.Text(offset) + ",0,0]");

    static Placement At(double x) => new Placement(new[] { x, 0, 0 }, Upright);

    static void Track(FakeTrackScene scene, double x, string node = "N1") =>
        scene.Poses["node:" + node] = new TrackPose(new[] { x, 0, 0 }, Upright);

    static (FakeTrackScene Scene, Box Box, LayeredMap Map) Following(string? edited = null)
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var map = new LayeredMap(scene, Doc(Entry("same", P, Follow(5))), edited);
        Assert(box.X == 25, "The underlying mod's following placement applies");
        return (scene, box, map);
    }

    public static void Run()
    {
        TrackEditsMoveWhatTheUnderlyingModPlaces();
        TheEditedModsPlacementWins();
        MovingKeepsFollowing();
        AMissingTrackKeepsTheLastPlace();
        AProtectedEditedFileDoesNotStopFollowing();
        EqualIdsUpdateSeparately();
        PadsAreRebuiltFromTheScene();
        UpdatesLeaveOutWhatDoesNotApply();
        AFailureBelongsToTheModThatCausesIt();
        ObjectsAreMatchedLikeEdits();
        ARefusedFollowerHasNoPart();
        AFollowerWaitsForItsTrack();
        OnlyTheModThatLostItsTrackIsReported();
        ModificationsKeepTheirOrder();
        Console.WriteLine("PASS: track updates of underlying mods");
    }

    static Outcome Single(LayeredMap map, string step)
    {
        var updates = map.Session.ReconcileFollowingAndPads();
        Assert(updates.Count == 1, step + " gives one update, not " + updates.Count);
        return updates[0].Value;
    }

    static void None(LayeredMap map, string step)
    {
        var updates = map.Session.ReconcileFollowingAndPads();
        Assert(updates.Count == 0, step + " gives no update: " + String.Join("; ", updates.Select(u => u.Value.Error)));
    }

    static void TrackEditsMoveWhatTheUnderlyingModPlaces()
    {
        foreach (var edited in new[] { null, Doc(), Doc(Entry("off", P, "\"active\":false")) })
        {
            var (scene, box, map) = Following(edited);
            Assert(
                map.Session.HasTrackUpdates && map.Session.FollowingOf(P)?.Anchor.Node == "N1",
                "The window can show that the object follows a track"
            );
            None(map, "An unchanged track");
            var text = map.Session.ScenePatchFileText;
            Track(scene, 40);
            var moved = Single(map, "A track edit");
            Assert(
                moved.Applied && moved.Supplier?.Identifier == LayeredMap.Underlying && box.X == 45,
                "The object follows: " + moved.Error
            );
            Assert(box.Active == (edited?.Contains("active") != true), "The edited mod's activity stays");
            Assert(
                map.Session.ScenePatchFileText == text && !map.MapEditor.CanUndo && !map.MapEditor.IsDirty,
                "The update changes neither the edited file nor the history"
            );
            None(map, "A second pass");
        }
    }

    static void TheEditedModsPlacementWins()
    {
        var (scene, box, map) = Following();
        Assert(map.Session.StopFollowing(P).Applied && box.X == 25, "Stop following works at the same position");
        Assert(
            (string?)map.Entry(P)?["placement"]?["mode"] == "fixed" && map.Session.FollowingOf(P) == null,
            "A fixed placement at the same position is stored"
        );
        Track(scene, 40);
        None(map, "A fixed placement of the edited mod");
        Assert(box.X == 25, "The object stays in place");
        map.MapEditor.Undo();
        Assert(box.X == 45 && map.Session.FollowingOf(P) != null, "Undo resumes following at the current track");
        map.MapEditor.Redo();
        Assert(box.X == 25, "Redo stops following again");
        Assert(map.MapEditor.Save() == null, "Save succeeds");
        map.Repeat();
        Assert(box.X == 25 && map.Session.FollowingOf(P) == null, "A reload keeps the fixed placement");
        Assert(map.Session.Remove(P).Applied && box.X == 45, "Remove modification returns to following");
        Assert(
            map.Session.StopFollowing(P).Applied && !map.Session.StopFollowing(P).Applied,
            "Stop following is refused once the object doesn't follow"
        );
    }

    static void MovingKeepsFollowing()
    {
        var (scene, box, map) = Following();
        var same = map.Session.Edit(P, At(25), null);
        Assert(
            same.Applied && same.Unchanged && map.Entries.Count == 0,
            "The placement that the object already has isn't stored"
        );
        Assert(map.Session.Edit(P, At(32), null).Applied && box.X == 32, "The object moves");
        Assert(
            (string?)map.Entry(P)?["placement"]?["anchor"]?["node"] == "N1"
                && (double?)map.Entry(P)?["placement"]?["offset"]?[0] == 12,
            "The edited file stores the same track with the new offset"
        );
        Track(scene, 40);
        var moved = Single(map, "A track edit");
        Assert(moved.Applied && moved.Supplier == null && box.X == 52, "The edited mod's offset follows");
        Assert(
            map.Session.Edit(P, At(45), null).Applied && box.X == 45 && map.Entries.Count == 0,
            "The underlying offset removes the stored one"
        );
        Assert(
            map.Session.Follow(P, FollowAnchor.Endpoint("N1")).Applied && map.Entries.Count == 0,
            "Following the same track at the same offset isn't stored"
        );
    }

    static void AMissingTrackKeepsTheLastPlace()
    {
        var (scene, box, map) = Following();
        Track(scene, 40);
        Assert(Single(map, "A track edit").Applied && box.X == 45, "The object follows");
        scene.Poses.Clear();
        var lost = Single(map, "A removed track");
        Assert(
            !lost.Applied && lost.Supplier?.Identifier == LayeredMap.Underlying && box.X == 45,
            "The missing track belongs to the underlying mod"
        );
        Assert(
            map.Session.FollowingOf(P) != null && map.Session.Edit(P, null, false).Applied && box.X == 45,
            "Another setting stays editable at the last place"
        );
        Assert(map.Session.Edit(P, At(60), null).Applied && box.X == 60, "The placement stays editable");
        Assert((string?)map.Entry(P)?["placement"]?["mode"] == "fixed", "Without a track it becomes fixed");
        None(map, "The edited mod's placement hides the missing track");
        Track(scene, 50);
        None(map, "The track's return");
        Assert(box.X == 60, "The fixed placement stays when the track is back");
        Assert(map.Session.Remove(P).Applied && box.X == 55 && box.Active, "Removal follows the track again");
        scene.Poses.Clear();
        Assert(!Single(map, "A track removed again").Applied, "The missing track is reported again");
        Assert(map.Session.Edit(P, At(70), null).Applied, "The object moves");
        Assert(map.Session.Remove(P).Applied && box.X == 55, "Removal returns to the last place");
        map.MapEditor.Undo();
        Assert(box.X == 70, "Undo returns to the edited place");
        map.MapEditor.Redo();
        Assert(map.Session.Recheck(P).Applied && box.X == 55, "Recheck keeps the last place");
        Track(scene, 80);
        Assert(Single(map, "The track's return").Applied && box.X == 85, "The object follows again");
    }

    static void AProtectedEditedFileDoesNotStopFollowing()
    {
        var (scene, box, map) = Following("{\"formatVersion\":99}");
        Assert(map.Session.Blocked != null, "The edited file is protected");
        Assert(map.Session.HasTrackUpdates && map.Session.FollowingOf(P) != null, "The object still follows its track");
        Track(scene, 40);
        Assert(Single(map, "A track edit").Applied && box.X == 45, "The object moves with the track");
    }

    static void EqualIdsUpdateSeparately()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var other = (Box)scene.Objects["q"].Single();
        var map = new LayeredMap(scene, Doc(Entry("same", P, Follow(5))), Doc(Entry("same", Q, Follow(7))));
        Track(scene, 40);
        var updates = map.Session.ReconcileFollowingAndPads();
        Assert(
            updates.Count == 2 && updates.Count(u => u.Value.Supplier == null) == 1 && box.X == 45 && other.X == 47,
            "Two modifications with the same ID follow separately"
        );
        None(map, "A second pass");
    }

    static void PadsAreRebuiltFromTheScene()
    {
        foreach (var edited in new[] { null, Doc(Entry("same", Pad, "\"padLength\":15")) })
        {
            var (world, pad, scene) = UnderlyingModTests.PadWorld();
            world.Segments["Sj7c"] = new List<double> { 400 };
            var map = new LayeredMap(
                scene,
                Doc(
                    Entry(
                        "same",
                        Pad,
                        "\"relationships\":{\"trackMarker\":{\"segment\":\"Sj7c\",\"end\":\"a\",\"distance\":40}}"
                    )
                ),
                edited
            );
            None(map, "An unchanged track");
            world.Shapes["Sj7c"] = "bent";
            _ = map.Session.ReconcileFollowingAndPads();
            var generations = world.Generations;
            var updates = map.Session.ReconcileFollowingAndPads();
            Assert(
                map.Session.HasTrackUpdates
                    && world.MeshText(pad).Contains("~bent")
                    && world.Generations <= generations + 1
                    && updates.All(u => u.Value.Applied && u.Value.UpdatesPadGeometry),
                "The pad is rebuilt once: " + world.MeshText(pad)
            );
            None(map, "A rebuilt pad");
            Assert(
                pad.Segment == "Sj7c" && world.PadLength(pad) == (edited == null ? 20 : 15),
                "The rebuild keeps the pad's binding and length"
            );
            world.SetPadLength(pad, 18);
            _ = map.Session.ReconcileFollowingAndPads();
            _ = map.Session.ReconcileFollowingAndPads();
            Assert(world.PadLength(pad) == 18, "The rebuild takes the state in the scene");
            world.Segments.Remove("Sj7c");
            _ = map.Session.ReconcileFollowingAndPads();
            _ = map.Session.ReconcileFollowingAndPads();
            var lost = Single(map, "A removed track");
            Assert(
                !lost.Applied && lost.UpdatesPadGeometry && lost.Supplier?.Identifier == LayeredMap.Underlying,
                "The missing track belongs to the underlying mod"
            );
            Assert(
                map.Session.Bind(Pad, MarkerBinding.At(new TrackLocation("Nnew", "a", 50))).Applied
                    && map.Session.ReconcileFollowingAndPads().All(u => u.Value.Applied),
                "Another binding ends the report"
            );
        }
    }

    static (FakeMarker Marker, SceneCapabilities Scene, FakeTrackScene Tracks) MarkerOnTrack()
    {
        var (_, marker, scene) = UnderlyingModTests.MarkerWorld();
        var tracks = new FakeTrackScene { Origin = 0 };
        Track(tracks, 20);
        scene.Tracks = tracks;
        return (marker, scene, tracks);
    }

    static void UpdatesLeaveOutWhatDoesNotApply()
    {
        const string lostTrack =
                "\"relationships\":{\"trackMarker\":{\"segment\":\"Sgone\",\"end\":\"a\",\"distance\":5}}",
            usedId = "\"markerId\":\"Mtwin\",\"active\":false";
        foreach (var refused in new[] { lostTrack, usedId })
        foreach (var underlying in new[] { true, false })
        {
            var (marker, scene, tracks) = MarkerOnTrack();
            var follower = Entry("a", Marker, Follow(5));
            var other = Entry("b", Marker, refused);
            var map = new LayeredMap(
                scene,
                underlying ? Doc(follower) : null,
                underlying ? Doc(other) : Doc(follower, other)
            );
            void Unchanged(string when) =>
                Assert(
                    marker.Segment == "Sjdl" && marker.Id == "Mraw" && marker.Active,
                    refused + " stays out " + when + ", follower in the underlying mod: " + underlying
                );
            Unchanged("at the load");
            _ = map.Session.ReconcileFollowingAndPads();
            Unchanged("after an update");
            Track(tracks, 40);
            var moved = Single(map, "A track edit");
            Assert(
                moved.Applied && scene.Read(marker).Placement?.Position[0] == 45,
                "The object follows its track: " + moved.Error
            );
            Unchanged("after a track edit");
            None(map, "A second pass");
        }

        var (boxes, box) = UnderlyingModTests.BoxScene();
        boxes.RefuseState = state => state.Active == false;
        var rejected = new LayeredMap(boxes, Doc(Entry("a", P, Follow(5))), Doc(Entry("b", P, "\"active\":false")));
        Assert(rejected.Session.NotApplied(P) != null, "The game rejects the activity");
        None(rejected, "An unchanged track");
        Track(boxes, 40);
        Assert(Single(rejected, "A track edit").Applied && box.X == 45 && box.Active, "The object keeps following");
    }

    static void AFailureBelongsToTheModThatCausesIt()
    {
        foreach (var edited in new[] { false, true })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var inactive = Entry("b", P, "\"active\":false");
            var map = new LayeredMap(
                scene,
                edited ? Doc(Entry("a", P, Follow(5))) : Doc(Entry("a", P, Follow(5)), inactive),
                edited ? Doc(inactive) : null
            );
            box.Active = true;
            scene.RefuseState = state => state.Active == false;
            var update = map.Session.ReconcileFollowingAndPads().Single();
            Assert(
                !update.Value.Applied
                    && update.Key == "b"
                    && update.Value.Supplier?.Identifier == (edited ? null : LayeredMap.Underlying),
                "The refused activity belongs to its own modification, in the edited mod: " + edited
            );
        }
    }

    static void ObjectsAreMatchedLikeEdits()
    {
        foreach (var placed in new[] { true, false })
        {
            var (marker, scene, _) = MarkerOnTrack();
            scene.Keys = target => new TargetKey(((FakeMarker)target).Id, null);
            var keyed = Entry("a", Marker, Follow(5)).Replace("\"structure\"", "\"markerId\":\"Mraw\",\"structure\"");
            var map = new LayeredMap(scene, Doc(keyed));
            Assert(scene.Read(marker).Placement?.Position[0] == 25, "The underlying mod's keyed target applies");
            var stopped = placed && map.Session.StopFollowing(Marker).Applied;
            Assert(
                stopped == placed && map.Session.Edit(Marker, placed ? At(60) : null, placed ? null : false).Applied,
                "The edited mod changes the object"
            );
            None(map, "An edit of an object that the underlying mod names by its marker ID");
            Assert(
                placed ? scene.Read(marker).Placement?.Position[0] == 60 : !marker.Active,
                "The edit stays, placement: " + placed
            );
        }
    }

    static void ARefusedFollowerHasNoPart()
    {
        const string lostTrack =
                ",\"active\":false,\"relationships\":{\"trackMarker\":{\"segment\":\"Sgone\",\"end\":\"a\",\"distance\":5}}",
            usedId = ",\"active\":false,\"markerId\":\"Mtwin\"";
        foreach (var refused in new[] { lostTrack, usedId })
        foreach (var layered in new[] { true, false })
        foreach (var lost in new[] { true, false })
        {
            var (marker, scene, tracks) = MarkerOnTrack();
            if (!lost)
                Track(tracks, 100, "N2");
            var map = new LayeredMap(
                scene,
                layered ? Doc(Entry("a", Marker, Follow(5))) : null,
                Doc(Entry("b", Marker, Follow(1, "N2") + refused))
            );
            var place = scene.Read(marker).Placement?.Position[0];
            Assert(!layered || place == 25, "The underlying mod's placement applies");
            void Rests(string when)
            {
                Assert(
                    marker.Segment == "Sjdl"
                        && marker.Id == "Mraw"
                        && marker.Active
                        && scene.Read(marker).Placement?.Position[0] == place,
                    refused + " stays out " + when + ", layered: " + layered + ", track lost at load: " + lost
                );
                Assert(map.Session.NotApplied(Marker) != null, "The modification shows as not applied " + when);
            }
            Rests("at the load");
            Track(tracks, 100, "N2");
            None(map, "The existing track");
            Rests("after an update");
            Assert(!map.Session.Recheck(Marker).Applied, "Recheck refuses it too");
            Track(tracks, 200, "N2");
            None(map, "An edit of the edited mod's track");
            Rests("after a track edit");
            if (!layered)
                continue;
            Assert(map.Session.FollowingOf(Marker)?.Anchor.Node == "N1", "The object follows the underlying track");
            Track(tracks, 40);
            place = 45;
            Assert(Single(map, "An edit of the underlying track").Applied, "The object follows the underlying mod");
            Rests("after an edit of the underlying track");
            None(map, "A second pass");
        }

        var (boxes, box) = UnderlyingModTests.BoxScene();
        Track(boxes, 100, "N2");
        boxes.RefuseState = state => state.Active == false;
        var rejected = new LayeredMap(
            boxes,
            Doc(Entry("a", P, Follow(5))),
            Doc(Entry("b", P, Follow(1, "N2") + ",\"active\":false"))
        );
        None(rejected, "A follower that the game rejects");
        Assert(box.X == 25 && box.Active, "The object stays with the underlying mod");
    }

    static void AFollowerWaitsForItsTrack()
    {
        foreach (var layered in new[] { true, false })
        foreach (var returns in new[] { "update", "recheck" })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var map = new LayeredMap(
                scene,
                layered ? Doc(Entry("a", P, Follow(5))) : null,
                Doc(Entry("b", P, Follow(1, "N2") + ",\"active\":false"))
            );
            var waiting = Single(map, "A missing track");
            Assert(
                !waiting.Applied && waiting.Supplier == null && box.Active && (!layered || box.X == 25),
                "The modification waits for its track"
            );
            Track(scene, 100, "N2");
            Assert(
                (returns == "update" ? Single(map, "The track's return") : map.Session.Recheck(P)).Applied,
                "The modification recovers by " + returns
            );
            Assert(
                box.X == 101 && !box.Active && map.Session.NotApplied(P) == null,
                "It applies as a whole and no longer shows as not applied"
            );
            None(map, "A recovered object");
            Track(scene, 60);
            None(map, "An edit of the track that the object left");
            Track(scene, 200, "N2");
            Assert(Single(map, "An edit of its track").Applied && box.X == 201, "The object follows again");
            None(map, "A second pass");
        }

        var (rejecting, kept) = UnderlyingModTests.BoxScene();
        var rejected = new LayeredMap(
            rejecting,
            Doc(Entry("a", P, Follow(5))),
            Doc(Entry("b", P, Follow(1, "N2") + ",\"active\":false"))
        );
        rejecting.RefuseState = state => state.Active == false;
        Track(rejecting, 100, "N2");
        Assert(!Single(rejected, "A recovery that the game rejects").Applied, "The rejection is reported");
        None(rejected, "A rejected recovery");
        Assert(kept.X == 25 && kept.Active, "The object stays with the underlying mod");
    }

    static void OnlyTheModThatLostItsTrackIsReported()
    {
        var (scene, box, map) = Following();
        Track(scene, 100, "N2");
        Assert(map.Session.Follow(P, FollowAnchor.Endpoint("N2")).Applied && box.X == 25, "The edited mod follows");
        _ = scene.Poses.Remove("node:N2");
        var lost = Single(map, "The edited mod's removed track");
        Assert(!lost.Applied && lost.Supplier == null && box.X == 25, "The missing track belongs to the edited mod");
    }

    static void ModificationsKeepTheirOrder()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var map = new LayeredMap(
            scene,
            Doc(Entry("a", Q, Follow(7)), Entry("b", P, Follow(5))),
            Doc(
                Entry("a", P, "\"active\":false"),
                Entry("c", P, "\"active\":true"),
                Entry("x", Q, "\"active\":false", "\"c\"")
            )
        );
        Assert(box.Active, "The last modification wins at the load");
        None(map, "An unchanged track");
        Track(scene, 40);
        var updates = map.Session.ReconcileFollowingAndPads();
        Assert(updates.Count == 2 && box.X == 45 && box.Active, "The last modification still wins after a track edit");
    }
}
