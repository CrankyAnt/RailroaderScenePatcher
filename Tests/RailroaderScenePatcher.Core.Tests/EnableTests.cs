// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class EnableTests
{
    enum Kind
    {
        Ordinary,
        Construction,
        Progression,
        MapFeature,
        TrackGroup,
    }

    enum OffThrough
    {
        ThisMod,
        AnotherMod,
        Map,
    }

    static readonly TargetIdentity BoxTarget = new TargetIdentity("s", "p", "c");
    static readonly TargetIdentity GroupTarget = new TargetIdentity(
        "s",
        "World/Large Scenery/Bryson/Bryson Depot",
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );
    static readonly TargetIdentity MarkerTarget = new TargetIdentity(
        "s",
        "marker",
        "Track.TrackMarker",
        TrackMarkerScene.Structure
    );

    sealed class World
    {
        internal required LayeredMap Map;
        internal required TargetIdentity Target;
        internal required Func<bool> Active;
        internal required Action<bool> Game;

        internal bool? Stored => (bool?)Map.Entry(Target)?["active"];
    }

    public static void Run()
    {
        EnableHandsTheObjectBackOrStoresThatItIsOn();
        Console.WriteLine("PASS: Enable for every cause that keeps an object off");
    }

    static World Open(Kind kind, OffThrough off, string? edited)
    {
        string? Under(TargetIdentity target) =>
            off == OffThrough.AnotherMod
                ? Doc("\"hide\":{\"target\":" + LayeredMap.TargetJson(target) + ",\"active\":false,\"dependsOn\":[]}")
                : null;
        if (kind == Kind.Ordinary)
        {
            var (boxes, box) = UnderlyingModTests.BoxScene();
            box.Active = off != OffThrough.Map;
            return new World
            {
                Map = new LayeredMap(boxes, Under(BoxTarget), edited),
                Target = BoxTarget,
                Active = () => box.Active,
                Game = _ => { },
            };
        }
        if (kind == Kind.TrackGroup)
        {
            var markers = new FakeMarkerWorld { Origin = 0 };
            var marker = new FakeMarker
            {
                Id = "Msign",
                Segment = "S9sc",
                Distance = 20,
            };
            markers.Objects[MarkerTarget.Path] = new List<object> { marker };
            markers.Relative(marker);
            markers.LoadFollower(marker);
            var tracks = new SceneCapabilities(() => markers.MapIds);
            tracks.Add(new TrackMarkerScene(markers, Capability.Unchecked));
            return new World
            {
                Map = new LayeredMap(tracks, Under(MarkerTarget), edited),
                Target = MarkerTarget,
                Active = () => marker.Active,
                Game = on => markers.SetGroupEnabled("ela", on),
            };
        }
        var groups = new FakeGroupWorld();
        var group = new FakeGroup
        {
            Parts = new List<FakePart>(),
            Cullers = new List<FakeCuller>(),
            RootCulling = null,
            Constructed = true,
            Switch =
                kind == Kind.Construction ? GameSwitch.Construction
                : kind == Kind.Progression ? GameSwitch.Progression
                : GameSwitch.MapFeature,
        };
        groups.Objects[GroupTarget.Path] = new List<object> { group };
        var scene = new SceneCapabilities(() => groups.Maps, null);
        scene.Add(new SceneObjects(groups, holds: new PartHolds()));
        return new World
        {
            Map = new LayeredMap(scene, Under(GroupTarget), edited),
            Target = GroupTarget,
            Active = () => group.Active,
            Game = on => groups.Controller(group, on),
        };
    }

    static void EnableHandsTheObjectBackOrStoresThatItIsOn()
    {
        foreach (
            var (kind, off, gameOn, active, stored) in new (Kind, OffThrough, bool, bool, bool?)[]
            {
                (Kind.Ordinary, OffThrough.ThisMod, true, true, null),
                (Kind.Ordinary, OffThrough.AnotherMod, true, true, true),
                (Kind.Ordinary, OffThrough.Map, true, true, true),
                (Kind.Construction, OffThrough.ThisMod, true, true, null),
                (Kind.Construction, OffThrough.ThisMod, false, false, null),
                (Kind.Construction, OffThrough.AnotherMod, true, true, true),
                (Kind.Construction, OffThrough.AnotherMod, false, false, true),
                (Kind.Progression, OffThrough.ThisMod, true, true, null),
                (Kind.Progression, OffThrough.ThisMod, false, false, null),
                (Kind.Progression, OffThrough.AnotherMod, true, true, true),
                (Kind.Progression, OffThrough.AnotherMod, false, false, true),
                (Kind.MapFeature, OffThrough.ThisMod, true, true, null),
                (Kind.MapFeature, OffThrough.ThisMod, false, false, null),
                (Kind.MapFeature, OffThrough.AnotherMod, true, true, true),
                (Kind.MapFeature, OffThrough.AnotherMod, false, false, true),
                (Kind.TrackGroup, OffThrough.ThisMod, true, true, null),
                (Kind.TrackGroup, OffThrough.ThisMod, false, false, null),
                (Kind.TrackGroup, OffThrough.AnotherMod, true, true, true),
                (Kind.TrackGroup, OffThrough.AnotherMod, false, false, true),
            }
        )
        {
            var what = kind + " object, off through " + off + ", game " + (gameOn ? "on" : "off") + ": ";
            var w = Open(kind, off, null);
            var session = w.Map.Session;
            var editor = w.Map.MapEditor;
            void Stands(bool expected, bool? entry, string when) =>
                Assert(
                    w.Active() == expected && w.Stored == entry,
                    what + when + ": active " + w.Active() + ", stored " + (w.Stored?.ToString() ?? "nothing")
                );
            w.Game(gameOn);
            if (off == OffThrough.ThisMod)
            {
                Assert(session.Edit(w.Target, null, false).Applied, what + "Disable applies");
                Stands(false, false, "Disable");
                w.Game(!gameOn);
                w.Game(gameOn);
            }
            var before = w.Stored;
            Stands(false, before, "before Enable");
            var steps = editor.UndoGroups.Count;
            var enabled = session.Edit(w.Target, null, true);
            Assert(
                enabled.Applied && editor.UndoGroups.Count == steps + 1,
                what + "Enable is one Undo step: " + enabled.Error
            );
            Stands(active, stored, "Enable");
            editor.Undo();
            Stands(false, before, "Undo");
            editor.Redo();
            Stands(active, stored, "Redo");
            Assert(
                session.MinimumPatcherVersion
                    == TrackMarkerScene.EnabledFollowerVersion
                    == (kind == Kind.TrackGroup && stored == true),
                what + "required patcher version: " + session.MinimumPatcherVersion
            );
            Assert(editor.Save() == null, what + "Save");

            w = Open(kind, off, w.Map.Store.Patch);
            w.Game(gameOn);
            Stands(active, stored, "reading");
            if (kind == Kind.Ordinary)
                continue;
            w.Game(!gameOn);
            Stands(!active, stored, "the game's next switch");
            w.Game(gameOn);
            Stands(active, stored, "the game's switch back");
        }
    }
}
