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

static class ModFeatureTests
{
    const string Info =
        "{\"name\":\"Yard map\",\"version\":\"1.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=1.3.0\"]}}";
    const string Key = "mod-object-alarka-jct-station";
    static readonly ModFeature Yard = new ModFeature("yard"),
        LargeStation = new ModFeature("station", "large");
    const string YardItem = "{\"setting\":\"yard\"}",
        LargeStationItem = "{\"setting\":\"station\",\"equals\":\"large\"}";
    static readonly double[] AtBryson = { 4493, 12, 5415 };
    static readonly string[] LoadedMap =  { "map" },
        ShownFeatures =
        {
            "yard=: Extended yard",
            "shed=: Shed",
            "station=small: Station: small",
            "station=large: Station: Large station",
            "signs=: Old signs",
        },
        YardAndLargeStation =  { "Extended yard", "Station: Large station" };

    public static void Run()
    {
        AChangeAppliesWhileOneOfItsModFeaturesIsOn();
        AModObjectStandsWhileOneOfItsModFeaturesIsOn();
        AChangeAppliesWithoutTheLeftOutChangeThatItNames();
        WhatCannotExistWithoutALeftOutObjectStaysOut();
        EachModFollowsItsOwnSettings();
        UnreadableSettingsKeepOutWhatNamesAModFeature();
        ContentOfANewerVersionIsNotApplied();
        TheCatalogueHoldsWhatThePlayerSees();
        TheValuesThatCountDecideWhichAreOn();
        TheFirstModFeatureTakesWhatIsSetAndTheLastGivesItBack();
        AModObjectIsKeptWithoutModFeatures();
        EditsKeepTheModFeatures();
        AnUntouchedObjectCanGoWithAModFeature();
        SaveKeepsTheModFeaturesAndRaisesTheVersionOnlyForThem();
        Console.WriteLine("PASS: mod features");
    }

    static string Move(string id, string path, double x, string features = "", string dependsOn = "") =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\"},"
        + (features == "" ? "" : "\"modFeatures\":[" + features + "],")
        + "\"placement\":"
        + FixedPlacement(new[] { x, 0, 0 }, "[0,0,0,1]")
        + ",\"dependsOn\":["
        + dependsOn
        + "]}";

    static string StationTarget(string path) =>
        "{\"scene\":\""
        + ModObjectTests.SceneName
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + ModObjectTests.Component
        + "\",\"structure\":\""
        + SceneObjects.Structure
        + "\"}";

    static LoadedMod Mod(string json, ModFeaturesOn on, string id = "author/pack") =>
        LoadedMod.Read(id, Info, json).Following(() => on);

    static (string[] Player, LoadedScenePatchFile[] Files) Play(SceneTargetHandler scene, params LoadedMod[] mods)
    {
        LoadedScenePatchFile[] files = Array.Empty<LoadedScenePatchFile>();
        var messages = new TestDiagnostics();
        var log = RecordingLog.Capture(true, () =>
        {
            files = new PatchRuntime(new PatchEngine(scene), messages, "1.3.0", "game")
                .ApplyLoaded(mods, null)
                .ToArray();
            foreach (var file in files)
                file.WriteLog(1, LoadedMap);
        });
        Assert(messages.Rows.Count == 0, "The player gets no message");
        return (log.PlayerLines.ToArray(), files);
    }

    static (Scene Scene, Box First, Box Second) World()
    {
        var scene = new Scene { Origin = 0 };
        Box first = new Box { Position = new[] { 7.0, 0, 0 } },
            second = new Box { Position = new[] { 8.0, 0, 0 } };
        scene.Objects["first"] = new List<object> { first };
        scene.Objects["second"] = new List<object> { second };
        return (scene, first, second);
    }

    static void AChangeAppliesWhileOneOfItsModFeaturesIsOn()
    {
        var cases = new (string Name, ModFeature[] On, bool Applies)[]
        {
            ("none", Array.Empty<ModFeature>(), false),
            ("the setting", new[] { Yard }, true),
            ("the option", new[] { LargeStation }, true),
            ("both", new[] { Yard, LargeStation }, true),
            ("another option of the choice", new[] { new ModFeature("station", "small") }, false),
            ("another setting", new[] { new ModFeature("mine") }, false),
        };
        foreach (var (name, on, applies) in cases)
        {
            var (scene, first, second) = World();
            var played = Play(
                scene,
                Mod(
                    Doc(Move("a", "first", 1, YardItem + "," + LargeStationItem), Move("b", "second", 2)),
                    ModFeaturesOn.Of(on)
                )
            );
            Assert(first.X == (applies ? 1 : 7), "With " + name + " on, the object follows its mod features");
            Assert(second.X == 2, "With " + name + " on, a change without a mod feature applies");
            Assert(played.Player.Length == 0, "With " + name + " on, the log has no line");
        }
    }

    static void AModObjectStandsWhileOneOfItsModFeaturesIsOn()
    {
        foreach (var on in new[] { false, true })
        {
            var world = new ModObjectTests.Loaded();
            var before = world.At(world.Building);
            var json = Doc(
                "\""
                    + Key
                    + "\":{\"target\":"
                    + StationTarget(ModObjectTests.Made)
                    + ",\"modFeatures\":["
                    + YardItem
                    + "],\"source\":"
                    + StationTarget(ModObjectTests.Station)
                    + ",\"placement\":"
                    + FixedPlacement(AtBryson, "[0,0,0,1]")
                    + ",\"dependsOn\":[]}"
            );
            var played = Play(
                world.Scene,
                Mod(json, ModFeaturesOn.Of(on ? new[] { Yard } : Array.Empty<ModFeature>()))
            );
            Assert((world.ModObject != null) == on, "The mod object is there only with its mod feature");
            Assert(Near(world.At(world.Building), before), "The source stays");
            Assert(played.Player.Length == 0, "Neither state gives a line in the log");
        }
    }

    static void AChangeAppliesWithoutTheLeftOutChangeThatItNames()
    {
        foreach (var features in new[] { "", LargeStationItem })
        {
            var (scene, first, second) = World();
            var played = Play(
                scene,
                Mod(
                    Doc(Move("a", "first", 1, YardItem), Move("b", "second", 2, features, dependsOn: "\"a\"")),
                    ModFeaturesOn.Of(new[] { LargeStation })
                )
            );
            Assert(
                first.X == 7 && second.X == 2 && played.Player.Length == 0,
                "The change applies, and the left-out change that it names doesn't: " + features
            );
        }
    }

    static void WhatCannotExistWithoutALeftOutObjectStaysOut()
    {
        const string crossing = "World/Crossing [mod object author_pack mod-object-crossing]";
        static string Target(string path, string component, string structure) =>
            "{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\""
            + component
            + "\",\"structure\":\""
            + structure
            + "\"}";
        var controller = Target(crossing, "Track.CrossingController", "crossing-coverage-v1");
        var made =
            "\"mod-object-crossing\":{\"target\":"
            + controller
            + ",\"modFeatures\":["
            + YardItem
            + "],\"source\":"
            + Target("World/Crossing", "Track.CrossingController", "crossing-coverage-v1")
            + ",\"placement\":"
            + FixedPlacement(AtBryson, "[0,0,0,1]")
            + ",\"dependsOn\":[]}";
        var needing = new (string Name, string Item)[]
        {
            (
                "a part",
                "\"part\":{\"target\":"
                    + Target(crossing + "/Sign", "c", "p")
                    + ",\"active\":false,\"dependsOn\":[\"mod-object-crossing\"]}"
            ),
            (
                "a mast",
                "\"mod-object-mast\":{\"target\":"
                    + Target("World/Mast [mod object author_pack mod-object-mast]", "c", "existing-mast-v1")
                    + ",\"source\":"
                    + Target("World/Mast", "c", "existing-mast-v1")
                    + ",\"destinationController\":"
                    + controller
                    + ",\"placement\":"
                    + FixedPlacement(AtBryson, "[0,0,0,1]")
                    + ",\"dependsOn\":[\"mod-object-crossing\"]}"
            ),
        };
        foreach (var (name, item) in needing)
        foreach (var on in new[] { false, true })
        {
            var (scene, _, _) = World();
            var played = RuntimeRuns.InPlay(
                new PatchEngine(scene),
                Doc(made, item),
                on ? new[] { Yard } : Array.Empty<ModFeature>()
            );
            Assert(
                played.Outcomes.Count == (on ? 2 : 0),
                name + " of a mod object is tried only together with that object"
            );
        }
    }

    static void EachModFollowsItsOwnSettings()
    {
        var (scene, first, second) = World();
        Play(
            scene,
            Mod(Doc(Move("a", "first", 1, YardItem)), ModFeaturesOn.Of(new[] { Yard }), "a/one"),
            Mod(Doc(Move("a", "second", 2, YardItem)), ModFeaturesOn.Of(Array.Empty<ModFeature>()), "b/two")
        );
        Assert(first.X == 1 && second.X == 8, "Each mod follows its own settings, also with equal setting names");
    }

    static void UnreadableSettingsKeepOutWhatNamesAModFeature()
    {
        var (scene, first, second) = World();
        var json = Doc(
            Move("a", "first", 1, YardItem),
            Move("c", "first", 3, LargeStationItem),
            Move("b", "second", 2)
        );
        var played = Play(scene, Mod(json, ModFeaturesOn.Unreadable("the module is gone")));
        Assert(first.X == 7 && second.X == 2, "Only what names a mod feature stays out");
        Assert(
            played.Player.Length == 1 && played.Player[0].Contains("the module is gone"),
            "The log gets one line with the reason"
        );
        var asked = false;
        LoadedMod
            .Read("author/pack", Info, Doc(Move("b", "second", 2)))
            .Following(() =>
            {
                asked = true;
                return ModFeaturesOn.Unreadable("not needed");
            });
        Assert(!asked, "A file without mod features doesn't ask for the settings");
    }

    const string Settings = """
        {
          "schemaVersion": 1,
          "settings": [
            { "key": "signs", "label": "Old signs", "type": "bool", "default": true, "order": 30, "section": "Extras", },
            { "key": "yard", "label": "Extended yard", "type": "bool", "default": false, "order": 10, "section": "Track" },
            { "key": "volume", "label": "Volume", "type": "int", "default": 5, "order": 15, "section": "Track" },
            { "key": "shed", "label": "Shed", "type": "bool", "default": false, "order": 40, "section": "Track" },
            {
              "key": "station", "label": "Station", "type": "choice", "default": "small", "order": 20,
              "options": ["small", { "value": "large", "label": "Large station" },]
            },
          ],
        }
        """;

    static void TheCatalogueHoldsWhatThePlayerSees()
    {
        var catalogue = ModFeatureCatalogue.Read(Settings, "author/pack");
        Assert(
            catalogue
                .Features.Select(feature => feature.Setting + "=" + feature.Option + ": " + catalogue.NameOf(feature))
                .SequenceEqual(ShownFeatures),
            "On/off settings and options, by section and order, also from a file with trailing commas"
        );
        Assert(
            catalogue.NameOf(new ModFeature("gone", "old")) == "gone: old",
            "A mod feature that no longer exists is named by its key"
        );
    }

    static void TheValuesThatCountDecideWhichAreOn()
    {
        var catalogue = ModFeatureCatalogue.Read(Settings, "author/pack");
        string[] On(Dictionary<string, object> values)
        {
            var on = catalogue.On(key => values.TryGetValue(key, out var value) ? value : null);
            Assert(on.Problem == null, "The values can be read");
            return catalogue.Features.Where(on.Contains).Select(catalogue.NameOf).ToArray();
        }
        Assert(
            On(
                    new Dictionary<string, object>
                    {
                        ["signs"] = false,
                        ["yard"] = true,
                        ["shed"] = false,
                        ["station"] = "large",
                    }
                )
                .SequenceEqual(YardAndLargeStation),
            "A setting counts when it is on, and an option when it is the value"
        );
        Assert(
            catalogue
                .On(key =>
                    key == "shed" ? null
                    : key == "station" ? "small"
                    : true
                )
                .Problem != null,
            "When a setting has no value, the settings can't be read"
        );
    }

    static void ContentOfANewerVersionIsNotApplied()
    {
        foreach (
            var item in new[]
            {
                "{\"later\":\"T1\"}",
                "{\"setting\":5}",
                "{\"track\":\"\"}",
                "{\"track\":\"T1\",\"equals\":\"a\"}",
                "{\"all\":[" + YardItem + "]}",
                "{\"all\":[" + YardItem + "," + YardItem + "]}",
                "{\"all\":[" + LargeStationItem + ",{\"all\":[" + YardItem + ",{\"track\":\"T1\"}]}]}",
                "\"yard\"",
            }
        )
        {
            var (scene, first, second) = World();
            var mod = Mod(
                Doc(Move("a", "first", 1, YardItem + "," + item), Move("b", "second", 2)),
                ModFeaturesOn.Of(new[] { Yard })
            );
            var result = NotNull(
                new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "1.3.0", "game")
                    .ApplyLoaded(new[] { mod }, null)
                    .Single()
                    .Result
            );
            Assert(
                !result.Outcomes["a"].Applied && first.X == 7 && second.X == 2,
                "A change with a condition that this version doesn't know isn't applied: " + item
            );
        }
    }

    static readonly TargetIdentity P = new TargetIdentity("s", "p", "c");

    static Placement At(double x) => new Placement(new[] { x, 0.0, 0 }, new[] { 0.0, 0, 0, 1 });

    static JObject? Entry(PatchEditingSession session) =>
        (JObject?)
            ((JObject)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]))
                .Properties()
                .SingleOrDefault()
                ?.Value;

    static bool AppliesWith(PatchEditingSession session, params ModFeature[] on)
    {
        var (scene, _, _) = World();
        var box = new Box();
        scene.Objects["p"] = new List<object> { box };
        Play(scene, Mod(NotNull(session.ScenePatchFileText), ModFeaturesOn.Of(on)));
        return box.X == 112;
    }

    static void TheFirstModFeatureTakesWhatIsSetAndTheLastGivesItBack()
    {
        var w = new EditSessionWorld();
        w.Session.Edit(P, At(112), null);
        var before = w.Session.ScenePatchFileText;
        Assert(w.Session.AddModFeature(P, Yard).Applied && w.Box.X == 12, "The object stays in the map editor");
        Assert(
            w.Session.ModFeaturesOf(P).All.SequenceEqual(new[] { Yard })
                && !AppliesWith(w.Session)
                && AppliesWith(w.Session, Yard),
            "What was set belongs to the mod feature, and the base mod has no change"
        );
        Assert(w.Session.AddModFeature(P, LargeStation).Applied, "A second mod feature is added");
        Assert(AppliesWith(w.Session, Yard) && AppliesWith(w.Session, LargeStation), "Any one of them is enough");
        Assert(w.Session.AddModFeature(P, LargeStation).Unchanged, "Adding it again changes nothing");
        var both = w.Session.ScenePatchFileText;

        Assert(
            w.Session.RemoveModFeatures(P, new[] { Yard }).Applied && !AppliesWith(w.Session, Yard),
            "One is removed"
        );
        Assert(w.Session.RemoveModFeatures(P, new[] { LargeStation }).Applied, "The last one is removed");
        Assert(
            w.Session.ScenePatchFileText == before && AppliesWith(w.Session) && w.Box.X == 12,
            "Without mod features the change always applies again"
        );
        Assert(w.MapEditor.UndoGroups.Count == 5, "Each action is one Undo step");
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        Assert(w.Session.ScenePatchFileText == both && w.Box.X == 12, "Undo gives both mod features back");
        w.MapEditor.Undo();
        w.MapEditor.Undo();
        Assert(w.Session.ScenePatchFileText == before && w.Box.X == 12, "Undo gives the state before the first one");
        w.MapEditor.Redo();
        w.MapEditor.Redo();
        Assert(w.Session.ScenePatchFileText == both, "Redo adds both again");
    }

    static void AModObjectIsKeptWithoutModFeatures()
    {
        var world = new ModObjectTests.Loaded();
        var session = ModObjectTests.Session(world, out _, out var editor);
        session.PlaceModObject(ModObjectTests.Id(ModObjectTests.Station), new Placement(AtBryson, At(0).Rotation));
        var made = ModObjectTests.Id(ModObjectTests.Made);
        var before = session.ScenePatchFileText;
        Assert(session.AddModFeature(made, Yard).Applied && world.ModObject != null, "A mod object takes one");
        Assert(
            session.Edit(made, At(5), null).Applied && session.ModFeaturesOf(made).All.SequenceEqual(new[] { Yard }),
            "Moving a mod object keeps its mod feature"
        );
        editor.Undo();
        Assert(
            session.RemoveModFeatures(made, new[] { Yard }).Applied
                && session.ScenePatchFileText == before
                && world.ModObject is { } kept
                && Near(world.At(kept), AtBryson),
            "Removing the last mod feature keeps the mod object"
        );
        editor.Undo();
        Assert(session.ModFeaturesOf(made).All.Count() == 1 && world.ModObject != null, "Undo adds it again");
    }

    static void EditsKeepTheModFeatures()
    {
        var edits = new (string Name, Func<PatchEditingSession, Outcome> Run)[]
        {
            ("move", session => session.Edit(P, At(113), null)),
            ("disable", session => session.Edit(P, null, false)),
            ("remove the last setting", session => session.Edit(P, At(7), null)),
        };
        foreach (var (name, run) in edits)
        {
            var w = new EditSessionWorld();
            w.Session.Edit(P, At(112), null);
            w.Session.AddModFeature(P, Yard);
            Assert(
                run(w.Session).Applied && w.Session.ModFeaturesOf(P).All.SequenceEqual(new[] { Yard }),
                "The mod feature stays after: " + name
            );
        }
    }

    static void AnUntouchedObjectCanGoWithAModFeature()
    {
        var w = new EditSessionWorld();
        Assert(
            w.Session.AddModFeature(P, Yard).Applied
                && Entry(w.Session) is { } entry
                && entry["placement"] == null
                && w.AtUnderlying,
            "An object without changes takes a mod feature and stays as it is"
        );
        var (scene, _, _) = World();
        var box = new Box { Position = new[] { 5.0, 0, 0 } };
        scene.Objects["p"] = new List<object> { box };
        var played = Play(scene, Mod(NotNull(w.Session.ScenePatchFileText), ModFeaturesOn.Of(new[] { Yard })));
        Assert(box.X == 5 && played.Player.Length == 0, "Such a change does nothing in play, without a message");
        Assert(
            w.Session.RemoveModFeatures(P, new[] { Yard }).Applied && Entry(w.Session) == null,
            "Nothing stays in the file after the mod feature is removed"
        );
    }

    static void SaveKeepsTheModFeaturesAndRaisesTheVersionOnlyForThem()
    {
        var w = new EditSessionWorld();
        w.Session.Edit(P, At(112), null);
        Assert(w.Session.MinimumPatcherVersion == "0.1.0", "A file without mod features needs no newer version");
        w.Session.AddModFeature(P, Yard);
        w.Session.AddModFeature(P, LargeStation);
        Assert(
            w.Session.MinimumPatcherVersion == "1.3.0",
            "A file with mod features needs the version that reads them"
        );
        Assert(w.MapEditor.Save() == null, "Save succeeds");
        Assert(
            NotNull(NotNull(Entry(w.Session))["modFeatures"]).ToString(Newtonsoft.Json.Formatting.None)
                == "[" + YardItem + "," + LargeStationItem + "]",
            "The file names both mod features"
        );
        Assert(w.Store.Info.Contains("crankyant/scene-patcher >=1.3.0"), "Save raises the required version");
        var again = new EditSessionWorld(w.Store.Patch, w.Store.Info);
        Assert(
            again.Session.ModFeaturesOf(P).All.SequenceEqual(new[] { Yard, LargeStation }) && again.Box.X == 12,
            "Reading the saved file gives the same mod features, and the change applies in the map editor"
        );
        Assert(
            again.Session.Edit(P, At(113), null).Applied
                && again.MapEditor.Save() == null
                && again.Session.ModFeaturesOf(P).All.Count() == 2,
            "A later edit and Save keep them, also when the settings no longer have them"
        );
    }
}
