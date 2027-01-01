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

sealed class FakeEditorTools(string? editedMod) : IEditorTools
{
    sealed class Known(
        EditorToolsKind kind,
        string id,
        object target,
        Func<EditorToolsEntry> read,
        Action<Placement, bool?> write,
        Func<Func<Placement>>? inGroup,
        object[] above,
        Action? restored
    )
    {
        internal readonly EditorToolsKind Kind = kind;
        internal readonly string Id = id;
        internal readonly object Target = target;
        internal readonly Func<EditorToolsEntry> Read = read;
        internal readonly Action<Placement, bool?> Write = write;
        internal readonly object[] Above = above;
        internal readonly Action? Restored = restored;
        internal EditorToolsEntry Original { get; private set; } = read();
        Func<Placement>? home = inGroup?.Invoke();

        internal Placement Home => home?.Invoke() ?? Original.Placement;

        internal void Record() => (Original, home) = (Read(), inGroup?.Invoke());
    }

    readonly string[] Order = new[]
    {
        LayeredMap.Underlying,
        LayeredMap.Overriding,
        editedMod ?? LayeredMap.Edited,
        "c/last",
    };
    string Edited => editedMod ?? LayeredMap.Edited;
    readonly List<Known> known = new List<Known>();
    internal readonly Dictionary<string, EditorToolsSection> Files = new Dictionary<string, EditorToolsSection>();
    internal EditorToolsSection? Railroad { get; set; }
    internal EditorToolsKind Kind = EditorToolsKind.Sign;

    static double[] Upright => new[] { 0.0, 0, 0, 1 };

    internal static EditorToolsEntry At(string id, double x, bool? active = null) =>
        new EditorToolsEntry(id, new Placement(new[] { x, 0, 0 }, Upright), active);

    internal static EditorToolsSection Edits(params EditorToolsEntry[] entries) => new EditorToolsSection(entries);

    internal void Finds(string id, Box box, Action? restored = null) =>
        Finds(
            id,
            box,
            () =>
                new EditorToolsEntry(
                    id,
                    new Placement((double[])box.Position.Clone(), (double[])box.Rotation.Clone()),
                    box.Active
                ),
            (placement, active) =>
            {
                (box.Position, box.Rotation) = (placement.Position, placement.Rotation);
                box.Active = active ?? box.Active;
            },
            restored: restored
        );

    internal void Finds(
        string id,
        object target,
        Func<EditorToolsEntry> read,
        Action<Placement, bool?> write,
        Func<Func<Placement>>? inGroup = null,
        object[]? above = null,
        Action? restored = null
    ) => known.Add(new Known(Kind, id, target, read, write, inGroup, above ?? [], restored));

    public object? Previewed { get; internal set; }
    public bool KnowsPreview { get; internal set; } = true;

    public IReadOnlyList<KeyValuePair<string, object>> Objects(EditorToolsKind kind) =>
        kind == EditorToolsKind.Removed
            ? Removable().Select(item => new KeyValuePair<string, object>(item.Key, item.Value.Target)).ToArray()
            : known
                .Where(item => item.Kind == kind)
                .Select(item => new KeyValuePair<string, object>(item.Id, item.Target))
                .ToArray();

    public IEnumerable<object> Above(object target) =>
        known.FirstOrDefault(item => ReferenceEquals(item.Target, target))?.Above ?? [];

    public EditorToolsEntry? Original(EditorToolsKind kind, object target) =>
        known.FirstOrDefault(item => item.Kind == kind && ReferenceEquals(item.Target, target)) is { } found
            ? new EditorToolsEntry(found.Id, found.Home, found.Original.Active)
            : null;

    public string? ListedName(EditorToolsKind kind, object target) => null;

    internal Action<Action, string>? Registers { get; set; }
    internal Action<EditorToolsKind>? Acted { get; set; }
    internal bool Unknown,
        FailsToRemove,
        LosesTheObject,
        FailsToPutBack;

    internal readonly SortedSet<string> Removed = new SortedSet<string>(StringComparer.Ordinal);
    internal readonly SortedSet<string> RemovedBelow = new SortedSet<string>(StringComparer.Ordinal);
    readonly Dictionary<Known, bool> hidden = new Dictionary<Known, bool>();
    internal bool RemovalsUnknown,
        FailsToEndRemoval;
    internal bool? RemovalsSupported = true;
    internal bool HidesOnlyRenderers;

    IEnumerable<KeyValuePair<string, Known>> Removable() =>
        known.SelectMany(item =>
            EditorToolsFormat
                .RemovalIds(kind => kind == item.Kind ? item.Id : null)
                .Select(id => new KeyValuePair<string, Known>(id, item))
        );

    static void SetActive(Known item, bool active) => item.Write(item.Read().Placement, active);

    internal void ApplyRemovals()
    {
        var listed = Removable().Where(item => Removed.Contains(item.Key)).Select(item => item.Value).ToArray();
        foreach (var released in hidden.Keys.Except(listed).ToArray())
        {
            if (!HidesOnlyRenderers)
                SetActive(released, hidden[released]);
            _ = hidden.Remove(released);
        }
        foreach (var item in listed.Except(hidden.Keys).ToArray())
            hidden.Add(item, !HidesOnlyRenderers && item.Read().Active != false);
        HideRemoved();
    }

    internal void HideRemoved()
    {
        if (!HidesOnlyRenderers)
            foreach (var item in hidden.Keys)
                SetActive(item, false);
    }

    internal void RemoveOrRestore(string id)
    {
        if (!Removed.Remove(id))
            _ = Removed.Add(id);
        ApplyRemovals();
        NotNull(Acted)(EditorToolsKind.Removed);
    }

    void EndRemoval(string id, bool ends)
    {
        if (ends ? !Removed.Remove(id) : !Removed.Add(id))
            throw new InvalidOperationException("The removal changed in between");
        ApplyRemovals();
        NotNull(Acted)(EditorToolsKind.Removed);
        NotNull(Registers)(() => EndRemoval(id, !ends), "Restore base scenery");
    }

    public bool? ActiveBeforeRemoval(object target) =>
        hidden
            .Where(item => ReferenceEquals(item.Key.Target, target))
            .Select(item => (bool?)item.Value)
            .FirstOrDefault();

    public bool CanRemove(EditorToolsKind kind) => kind == EditorToolsKind.Removed ? !RemovalsUnknown : !Unknown;

    public Action Remove(EditorToolsKind kind, string id)
    {
        if (kind == EditorToolsKind.Removed)
        {
            if (FailsToEndRemoval)
                throw new InvalidOperationException("the removal couldn't be ended");
            EndRemoval(id, true);
            if (LosesTheObject)
                SetActive(Removable().Single(item => item.Key == id).Value, true);
            return () =>
            {
                if (FailsToPutBack)
                    throw new InvalidOperationException("the removal couldn't be put back");
                EndRemoval(id, false);
            };
        }
        var before = Files[Edited];
        var after = new EditorToolsSection(NotNull(before.Entries).Where(entry => entry.Id != id).ToArray());
        Replace(before, after);
        if (LosesTheObject)
            NotNull(known.Single(item => item.Id == id)).Write(At(id, 77).Placement, null);
        return () =>
        {
            if (FailsToPutBack)
                throw new InvalidOperationException("the edits couldn't be put back");
            Replace(after, before);
        };
    }

    void Replace(EditorToolsSection before, EditorToolsSection after)
    {
        void Applies(EditorToolsSection section)
        {
            Files[Edited] = section;
            PlaceAll();
            NotNull(Acted)(Kind);
        }
        Applies(after);
        if (FailsToRemove)
        {
            Applies(before);
            throw new InvalidOperationException("the edits couldn't be applied");
        }
        NotNull(Registers)(() => Replace(after, before), "Edit signs");
    }

    public void Place(object target, Placement placement) =>
        known.First(item => ReferenceEquals(item.Target, target)).Write(placement, null);

    public EditorToolsData Read()
    {
        Dictionary<EditorToolsKind, EditorToolsSection> Of(EditorToolsSection section) =>
            new Dictionary<EditorToolsKind, EditorToolsSection> { [Kind] = section };
        EditorToolsLayer Layer(string mod)
        {
            var sections = Files.TryGetValue(mod, out var file) ? Of(file) : new();
            var removed =
                mod == Edited ? Removed
                : mod == LayeredMap.Underlying ? RemovedBelow
                : null;
            if (removed != null)
                sections.Add(
                    EditorToolsKind.Removed,
                    new EditorToolsSection(
                        null,
                        RemovalsSupported,
                        new EditorToolsRemovals(removed.ToDictionary(id => id, id => (string?)id), mod == Edited)
                    )
                );
            return new EditorToolsLayer(mod, sections);
        }
        return new EditorToolsData(
            Order,
            Order.Select(Layer).ToArray(),
            editedMod,
            Railroad == null ? null : Of(Railroad)
        );
    }

    public string? IdOf(EditorToolsKind kind, object target) =>
        known.FirstOrDefault(item => item.Kind == kind && ReferenceEquals(item.Target, target))?.Id;

    internal void LoadWorld()
    {
        foreach (var item in known)
            item.Record();
    }

    internal void PlaceAll()
    {
        var edits = new Dictionary<string, EditorToolsEntry>();
        foreach (var entry in Order.Where(Files.ContainsKey).Select(mod => Files[mod]).LastOrDefault()?.Entries ?? [])
            edits[entry.Id] = entry;
        foreach (var entry in Railroad?.Entries ?? [])
            edits[entry.Id] = entry;
        foreach (var item in known)
        {
            var place = edits.TryGetValue(item.Id, out var edit) ? edit : item.Original;
            item.Write(
                new Placement((double[])place.Placement.Position.Clone(), (double[])place.Placement.Rotation.Clone()),
                item.Kind == EditorToolsKind.LightPole ? place.Active : null
            );
            if (edit == null)
                item.Restored?.Invoke();
        }
        HideRemoved();
    }
}

static class EditorToolsTests
{
    const string Last = "c/last";
    static readonly TargetIdentity Target = new TargetIdentity("s", "p", "c");

    static readonly TargetIdentity Other = new TargetIdentity("s", "q", "c");

    static string Patch(string value) =>
        Doc("\"m\":{\"target\":" + LayeredMap.TargetJson(Target) + "," + value + ",\"dependsOn\":[]}");

    static string Fixed(double x) => FixedPlacement(new[] { x, 0, 0 });

    static string Following => FollowingPlacementJson(TrackNodeAnchor("N1"));

    public static void Run()
    {
        TheModOnTopPlacesTheObject();
        AnEditOnTopPlacesTheObjectAndLeavesEveryOtherValue();
        RemovingAModificationReturnsToTheUnderlyingEdit();
        SavingKeepsThePlaceInTheFile();
        AnotherFileVersionLeavesTheObjectWhereTheEditPutIt();
        AnotherFileVersionPlacesAnObjectWithAnOldCopy();
        AnotherFileVersionUnderAnEditKeepsItsPlaceOnTheTrack();
        AnOverriddenPlaceGivesNoOverlapNotice();
        ACopiedEditStaysWithItsMod();
        OnlyANewEditInTheRailroadWinsOverEveryMod();
        TheVisibilityOfALightPoleFollowsTheSameRules();
        AMilepostFollowsItsTrackOnlyWhenItsModIsOnTop();
        AnEditOfACrossbuckLeavesItsCrossing();
        ABuildingAndItsPartTakeThePlaceOfTheModOnTop();
        AnUnknownVersionGivesOneWarningAndChangesNothing();
        EveryOtherObjectKeepsItsPlace();
        ARemovedModificationStaysRemoved();
        AMilepostThatOnlyTheMapPlacesIsLeftAlone();
        MixedUndoAndRedoShowThePlaceOfEachStep();
        AnObjectFirstEditedUnderAnEditReturnsToItsUnpatchedPlace();
        AFollowingObjectWithoutItsTrackKeepsItsLastPlace();
        AnOpenPreviewIsLeftAlone();
        AMovedCrossingKeepsItsCrossbucks();
        ModObjectTests.BesideEditorTools();
        TheScenePatchFilesHoldInPlay();
        AnObjectIsManagedWhileAnEditPlacesIt();
        EveryEditOfAManagedObjectIsRefusedUntilItsRestore();
        OnlyTheFaultsThatCountForAManagedObjectAreListed();
        ARemovalOfSeveralModificationsKeepsTheManagedOne();
        OnlyTheObjectsOfAChangedEditAreReported();
        TheOutlinerTakesOverOnlyThePlacesOfRREditorTools();
        TakingOverMovesOneEditIntoTheScenePatchFile();
        TakingOverAnUnderlyingEditChangesOnlyTheScenePatchFile();
        AFailedTakeOverChangesNothing();
        ATakeOverThatCannotBeReversedKeepsTheScenePatch();
        TakingOverIsRefusedWithItsReason();
        TakingOverARemovedObjectKeepsItDisabled();
        ARestoreInRREditorToolsShowsTheObjectAsTheModsHaveIt();
        AFailedTakeOverKeepsTheRemoval();
        ARemovalThatCannotBePutBackLeavesTheObjectDisabledInTheFile();
        TakingOverARemovedObjectIsRefusedWithItsReason();
        AnUnreadableListOfRemovedObjectsGivesOneWarning();
        AnOldCopyStaysACopy();
        AnOldCopyStaysACopyBeforeTheMapEditorOpens();
        EveryPlaceOverAnUnderlyingEditRemembersIt();
        EnableOverAnUnderlyingEditStoresOnlyWhatTheEditDoesNotGive();
        APlaceFromBeforeTheUnderlyingEditRemembersItOnSave();
        AMalformedOverriddenEditIsRefused();
        Console.WriteLine("PASS: scene patches beside RR Editor Tools edits");
    }

    static void Opened(LayeredMap map, FakeEditorTools tools)
    {
        tools.LoadWorld();
        tools.PlaceAll();
        map.Runtime.EditorToolsActed(tools.Kind);
        tools.ApplyRemovals();
        map.Runtime.EditorToolsActed(EditorToolsKind.Removed);
        tools.PlaceAll();
        tools.Registers = map.MapEditor.Register;
        tools.Acted = kind => map.Session.EditorToolsActed(kind);
        map.Session.EditorToolsActed(tools.Kind);
        map.Session.EditorToolsActed(EditorToolsKind.Removed);
    }

    static void TheModOnTopPlacesTheObject()
    {
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.Structure, EditorToolsKind.LightPole })
        foreach (var (value, place) in new[] { (Fixed(30), 30.0), (Following, 20.0) })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = kind };
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            var map = new LayeredMap(scene, null, Patch(value), editorTools: tools);
            Opened(map, tools);
            Assert(box.X == place, kind + ": the edited mod's modification places the object: " + box.X);
        }
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.Structure, EditorToolsKind.LightPole })
        foreach (var (value, place) in new[] { (Fixed(30), 30.0), (Following, 20.0) })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(null) { Kind = kind };
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            Played(scene, tools, (Last, Patch(value)));
            Assert(box.X == place, kind + ": the last mod's modification places the object in play: " + box.X);
        }
    }

    static void AnEditOnTopPlacesTheObjectAndLeavesEveryOtherValue()
    {
        foreach (var placement in new[] { Fixed(30), Following })
        foreach (var top in new[] { LayeredMap.Overriding, LayeredMap.Edited })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            tools.Files[top] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            var file = Patch(placement + ",\"active\":false");
            var own = top == LayeredMap.Edited;
            var map = new LayeredMap(scene, own ? null : file, own ? file : null, editorTools: tools);
            void Stands(string when) =>
                Assert(box.X == 10 && !box.Active, top + ": RR Editor Tools' place holds " + when + ": " + box.X);
            Opened(map, tools);
            Stands("on opening");
            Assert(!map.Session.Edit(Target, null, true).Applied, top + ": an edit of Enabled");
            Stands("after a refused edit");
            _ = map.Session.Recheck(Target);
            Stands("after Recheck");
            scene.Poses["node:N1"] = new TrackPose(new[] { 25.0, 0, 0 }, new[] { 0.0, 0, 0, 1 });
            _ = map.Session.ReconcileFollowingAndPads();
            Stands("after a track edit");
            _ = scene.Poses.Remove("node:N1");
            Assert(map.Session.ReconcileFollowingAndPads().Count == 0, top + ": a lost track gives no problem");
            Stands("after its track is gone");
        }
        foreach (
            var (kind, value) in new[] { (EditorToolsKind.Sign, Fixed(30)), (EditorToolsKind.Structure, Following) }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(null) { Kind = kind };
            tools.Finds("sign", box);
            tools.Files[Last] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            Played(scene, tools, (LayeredMap.Underlying, Patch(value + ",\"active\":false")));
            Assert(box.X == 10 && !box.Active, kind + ": RR Editor Tools' place holds in play: " + box.X);
        }
    }

    static (Box Box, FakeTrackScene Scene, FakeEditorTools Tools, LayeredMap Map) OpenedMap(string top, string edited)
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        tools.Files[top] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
        var map = new LayeredMap(scene, null, edited, editorTools: tools);
        Opened(map, tools);
        return (box, scene, tools, map);
    }

    static void RemovingAModificationReturnsToTheUnderlyingEdit()
    {
        foreach (var placement in new[] { Fixed(30), Following })
        {
            var (box, _, _, map) = OpenedMap(LayeredMap.Underlying, Patch(placement));
            var place = box.X;
            Assert(map.Session.Remove(Target).Applied && box.X == 10, "Remove modification: " + box.X);
            map.MapEditor.Undo();
            Assert(box.X == place && place != 10, "Undo of Remove modification: " + box.X);
        }
    }

    static void SavingKeepsThePlaceInTheFile()
    {
        var (box, scene, tools, map) = OpenedMap(LayeredMap.Edited, Patch(Following + ",\"active\":false"));
        JToken? Stored() => JObject.Parse(NotNull(map.Store.Patch))["modifications"]?["m"]?["placement"];
        var before = NotNull(Stored());
        scene.Poses["node:N1"] = new TrackPose(new[] { 25.0, 0, 0 }, new[] { 0.0, 0, 0, 1 });
        _ = map.Session.ReconcileFollowingAndPads();
        Assert(map.Session.Edit(Other, null, false).Applied, "Another object is edited");
        Assert(map.MapEditor.Save() == null && map.Store.PatchWrites == 1, "Save writes the file");
        Assert(JToken.DeepEquals(before, Stored()), "Save keeps the place: " + Stored());
        map.Repeat();
        Opened(map, tools);
        Assert(box.X == 10 && !box.Active, "Reopening keeps RR Editor Tools' place: " + box.X);
        Assert(JToken.DeepEquals(before, Stored()), "Reopening keeps the place in the file: " + Stored());
    }

    static void AnotherFileVersionLeavesTheObjectWhereTheEditPutIt()
    {
        var other = Patch(Fixed(40) + ",\"active\":false");
        var (box, _, _, map) = OpenedMap(LayeredMap.Edited, Patch(Fixed(30)));
        map.Store.Patch = other;
        map.Session.CheckFileVersion();
        var used = map.Session.UseFileVersion(map.Session.ObservedVersion);
        Assert(used.Applied && box.X == 10 && !box.Active, "Use file version: " + used.Error + " " + box.X);

        (box, _, _, map) = OpenedMap(LayeredMap.Edited, Patch(Fixed(30)));
        map.Store.Patch = other;
        map.Session.CheckFileVersion();
        Assert(map.Session.OpenImport().Applied, "The import opens");
        var imported = map.Session.ApplyImport();
        Assert(imported.Applied && box.X == 10 && !box.Active, "Import: " + imported.Error + " " + box.X);
    }

    static void AnotherFileVersionPlacesAnObjectWithAnOldCopy()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 20));
        tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
        var map = new LayeredMap(scene, null, Patch(Over(30, 10)), editorTools: tools);
        Opened(map, tools);
        map.Store.Patch = Patch(Over(40, 10));
        map.Session.CheckFileVersion();
        var used = map.Session.UseFileVersion(map.Session.ObservedVersion);
        Assert(
            used.Applied && box.X == 40 && !map.Session.IsManaged(Target),
            "Use file version: " + used.Error + " " + box.X
        );
    }

    static void ACopiedEditStaysWithItsMod()
    {
        var copied = FakeEditorTools.At("sign", 10);
        foreach (
            var (what, edits, place) in new[]
            {
                ("a copy", new[] { copied, FakeEditorTools.At("other", 5) }, 30.0),
                ("a changed copy", new[] { FakeEditorTools.At("sign", 12) }, 12.0),
                ("a list without the edit", new[] { FakeEditorTools.At("other", 5) }, 30.0),
            }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(copied);
            tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(edits);
            var map = new LayeredMap(scene, null, Patch(Fixed(30)), editorTools: tools);
            Opened(map, tools);
            Assert(box.X == place, what + " in the edited mod: " + box.X);
        }
    }

    static void OnlyANewEditInTheRailroadWinsOverEveryMod()
    {
        foreach (var (stored, place) in new[] { (10.0, 30.0), (12.0, 12.0) })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(null)
            {
                Railroad = FakeEditorTools.Edits(FakeEditorTools.At("sign", stored)),
            };
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            var runtime = Played(scene, tools, (Last, Patch(Fixed(30))));
            Assert(box.X == place, "The railroad's edit at " + stored + ": " + box.X);
            tools.Railroad = FakeEditorTools.Edits(FakeEditorTools.At("sign", 15));
            tools.PlaceAll();
            runtime.EditorToolsActed(tools.Kind);
            Assert(box.X == 15, "An edit during play: " + box.X);
        }
    }

    static void TheVisibilityOfALightPoleFollowsTheSameRules()
    {
        foreach (
            var (mod, hidden, value, place, visible) in new[]
            {
                (LayeredMap.Underlying, true, Fixed(30) + ",\"active\":true", 30.0, true),
                (LayeredMap.Underlying, false, "\"active\":false", 10.0, false),
                (LayeredMap.Underlying, true, Fixed(30), 30.0, false),
                (LayeredMap.Edited, true, Fixed(30) + ",\"active\":true", 10.0, false),
                (LayeredMap.Edited, false, "\"active\":false", 10.0, true),
            }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = EditorToolsKind.LightPole };
            tools.Finds("pole", box);
            tools.Files[mod] = FakeEditorTools.Edits(FakeEditorTools.At("pole", 10, !hidden));
            var map = new LayeredMap(scene, null, Patch(value), editorTools: tools);
            Opened(map, tools);
            Assert(
                box.X == place && box.Active == visible,
                mod + (hidden ? " hides" : " shows") + " the pole beside " + value + ": " + box.X + " " + box.Active
            );
        }
    }

    static void AMilepostFollowsItsTrackOnlyWhenItsModIsOnTop()
    {
        foreach (var top in new[] { LayeredMap.Underlying, LayeredMap.Edited })
        {
            var world = new FakeMilepostWorld { Origin = 0 };
            var post = new FakeMarker
            {
                Id = "M46",
                Segment = "Sjdl",
                Distance = 10,
                Position = new[] { 1.0, 0, 0 },
            };
            world.Objects["post"] = new List<object> { post };
            world.Posts[post] = new FakeMilepostWorld.Post
            {
                Mileage = 46,
                Text = "46",
                Rendered = "46",
            };
            world.LoadFollower(post);
            world.Relative(post);
            var track = UnderlyingModTests.BoxScene().Scene;
            var scene = new SceneCapabilities(() => world.MapIds) { Tracks = track };
            scene.Add(new MilepostScene(world, world.Milepost, Capability.Unchecked));
            var target = new TargetIdentity("s", "post", "Helpers.MilePost", MilepostScene.Structure);
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds(
                "post",
                post,
                () =>
                    new EditorToolsEntry(
                        "post",
                        new Placement((double[])post.Position.Clone(), (double[])post.Rotation.Clone())
                    ),
                (placement, _) => (post.Position, post.Rotation) = (placement.Position, placement.Rotation)
            );
            tools.Files[top] = FakeEditorTools.Edits(FakeEditorTools.At("post", 10));
            var file = Doc(
                "\"m\":{\"target\":" + LayeredMap.TargetJson(target) + "," + Following + ",\"dependsOn\":[]}"
            );
            var map = new LayeredMap(scene, null, file, editorTools: tools);
            Assert(map.Loaded.Single().Result?.Outcomes["m"].Applied == true, "The milepost's modification applies");
            Opened(map, tools);
            var own = top == LayeredMap.Underlying;
            Assert(post.Position[0] == (own ? 20 : 10), top + ": the milepost on opening: " + post.Position[0]);
            track.Poses["node:N1"] = new TrackPose(new[] { 25.0, 0, 0 }, new[] { 0.0, 0, 0, 1 });
            _ = map.Session.ReconcileFollowingAndPads();
            Assert(post.Position[0] == (own ? 25 : 10), top + ": the milepost after a track edit: " + post.Position[0]);
        }
    }

    static void AnEditOfACrossbuckLeavesItsCrossing()
    {
        var (scene, crossing) = UnderlyingModTests.BoxScene();
        var crossbuck = (Box)scene.Objects["q"][0];
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("crossbuck", crossbuck);
        tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("crossbuck", 10));
        var other = "\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"q\",\"component\":\"c\"},";
        var map = new LayeredMap(
            scene,
            null,
            Doc(
                "\"m\":{\"target\":" + LayeredMap.TargetJson(Target) + "," + Following + ",\"dependsOn\":[]}",
                other + Fixed(30) + ",\"dependsOn\":[]}"
            ),
            editorTools: tools
        );
        Opened(map, tools);
        scene.Poses["node:N1"] = new TrackPose(new[] { 25.0, 0, 0 }, new[] { 0.0, 0, 0, 1 });
        _ = map.Session.ReconcileFollowingAndPads();
        Assert(crossing.X == 25 && crossbuck.X == 10, "The crossing follows its track: " + crossing.X);
        Assert(
            map.Session.Edit(Target, new Placement(new[] { 40.0, 0, 0 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && crossing.X == 40
                && crossbuck.X == 10,
            "The crossing can still be moved: " + crossing.X
        );
        Assert(!map.Session.Edit(Other, To(50), null).Applied && crossbuck.X == 10, "The crossbuck can't be edited");
    }

    static void ABuildingAndItsPartTakeThePlaceOfTheModOnTop()
    {
        var turn = new[] { 0.0, 0, 0, 1 };
        foreach (var top in new[] { LayeredMap.Underlying, LayeredMap.Edited })
        foreach (var part in new[] { false, true })
        {
            using var world = new ModObjectTests.Loaded();
            var child = world.Building.Parts[0];
            var target = part ? ModObjectTests.PartId(ModObjectTests.Part) : ModObjectTests.Id(ModObjectTests.Station);
            Placement Now() =>
                NotNull(
                    part
                        ? world.World.ObservePart(child).Part.Placement
                        : world.World.Observe(world.Building).Root.Placement
                );
            double[] At(double x) => new[] { x, 9, 1473 };
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = EditorToolsKind.Structure };
            tools.Finds(
                "building",
                part ? child : world.Building,
                () => new EditorToolsEntry("building", Now()),
                (placement, _) =>
                {
                    if (part)
                        world.World.SetPartPlacement(child, placement);
                    else
                        world.World.SetPlacement(world.Building, placement);
                }
            );
            tools.Files[top] = FakeEditorTools.Edits(new EditorToolsEntry("building", new Placement(At(1800), turn)));
            var file = Doc(
                "\"m\":{\"target\":"
                    + LayeredMap.TargetJson(target)
                    + ","
                    + FixedPlacement(At(1850))
                    + ",\"dependsOn\":[]}"
            );
            var map = new LayeredMap(world.Scene, null, file, editorTools: tools);
            Opened(map, tools);
            var expected = top == LayeredMap.Edited ? 1800 : 1850;
            var what = top + (part ? " part" : " building");
            Assert(Near(Now().Position, At(expected)), what + ": " + Vec(Now().Position));
            Assert(
                map.Session.Remove(target).Applied == (top == LayeredMap.Underlying),
                what + " is removed from the file only when its modification places it"
            );
            Assert(Near(Now().Position, At(1800)), what + " after Remove modification: " + Vec(Now().Position));
            Assert(map.Session.IsManaged(target), what + " is managed");
            var taken = map.Session.TakeOver(target);
            Assert(taken.Applied && !map.Session.IsManaged(target), what + " is taken over: " + taken.Error);
            Assert(Near(Now().Position, At(1800)), what + " after taking over: " + Vec(Now().Position));
            Assert(map.Session.Edit(target, new Placement(At(1850), turn), null).Applied, what + " is editable");
            map.MapEditor.Undo();
            map.MapEditor.Undo();
            Assert(
                map.Session.IsManaged(target) && Near(Now().Position, At(1800)),
                what + " after Undo of taking over: " + Vec(Now().Position)
            );
        }
    }

    static void AnUnknownVersionGivesOneWarningAndChangesNothing()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        tools.Files[LayeredMap.Underlying] = new EditorToolsSection(new[] { FakeEditorTools.At("sign", 10) }, false);
        tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 12));
        var map = new LayeredMap(scene, null, Patch(Fixed(30)), editorTools: tools);
        map.Runtime.EditorToolsActed(tools.Kind);
        map.Session.EditorToolsActed(tools.Kind);
        Assert(box.X == 30 && map.Session.Remove(Target).Applied && box.X == 1, "The object isn't managed: " + box.X);
        Assert(map.Warnings.Count == 1, "One warning: " + String.Join(" | ", map.Warnings));
        tools.Files[LayeredMap.Edited] = new EditorToolsSection(new[] { FakeEditorTools.At("sign", 12) }, true);
        map.Repeat();
        Assert(map.Warnings.Count == 1, "A list with a known version on top is read");
    }

    static void Acts(LayeredMap map, FakeEditorTools tools, params EditorToolsEntry[] edits)
    {
        tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(edits);
        tools.PlaceAll();
        map.Session.EditorToolsActed(tools.Kind);
    }

    static Placement To(double x) => new Placement(new[] { x, 0, 0 }, new[] { 0.0, 0, 0, 1 });

    static void EveryOtherObjectKeepsItsPlace()
    {
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.Structure, EditorToolsKind.LightPole })
        foreach (
            var (what, value, place, visible) in new[]
            {
                ("moved", Fixed(30), 30.0, true),
                ("following", Following, 20.0, true),
                ("moved and hidden", Fixed(30) + ",\"active\":false", 30.0, false),
                ("hidden", "\"active\":false", 1.0, false),
            }
        )
        foreach (var unsaved in new[] { false, true })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = kind };
            tools.Finds("sign", box);
            tools.Finds("other", scene.Objects["q"][0], () => FakeEditorTools.At("other", 0), (_, _) => { });
            var map = new LayeredMap(scene, null, unsaved ? null : Patch(value), editorTools: tools);
            Opened(map, tools);
            if (unsaved)
            {
                if (value.StartsWith(Following, StringComparison.Ordinal))
                    Assert(
                        map.Session.Edit(Target, To(20), null).Applied
                            && map.Session.Follow(Target, FollowAnchor.Endpoint("N1")).Applied,
                        "The object follows its track"
                    );
                else
                    Assert(
                        map.Session.Edit(Target, place == 1 ? null : To(place), visible ? null : false).Applied,
                        "The object is edited"
                    );
            }
            void Stands(string when) =>
                Assert(
                    box.X == place && box.Active == visible,
                    kind + ", " + what + (unsaved ? ", unsaved" : "") + " " + when + ": " + box.X + " " + box.Active
                );
            Stands("before");
            Acts(map, tools, FakeEditorTools.At("other", 5));
            Stands("after an edit of another object");
            Acts(map, tools);
            Stands("after its restore or Undo");
            Acts(map, tools, FakeEditorTools.At("other", 5));
            Stands("after Redo");
        }
    }

    static void ARemovedModificationStaysRemoved()
    {
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.LightPole })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = kind };
            tools.Finds("sign", box);
            var map = new LayeredMap(scene, null, Patch(Fixed(30) + ",\"active\":false"), editorTools: tools);
            Opened(map, tools);
            Assert(map.Session.Remove(Target).Applied && box.X == 1 && box.Active, "Remove modification");
            Acts(map, tools);
            Assert(box.X == 1 && box.Active, kind + ": the object stays at its unpatched place: " + box.X);
            map.MapEditor.Undo();
            Acts(map, tools);
            Assert(box.X == 30 && !box.Active, kind + ": Undo of the removal holds: " + box.X);
        }
    }

    static void AMilepostThatOnlyTheMapPlacesIsLeftAlone()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box, restored: () => box.X = 1.3);
        var map = new LayeredMap(scene, null, Patch("\"active\":false"), editorTools: tools);
        Opened(map, tools);
        Assert(box.X == 1.3 && !box.Active, "The game places the milepost on its track: " + box.X);
        Assert(map.Session.Edit(Target, To(30), null).Applied, "The milepost is moved");
        Acts(map, tools);
        Assert(box.X == 30, "The moved milepost stays: " + box.X);
    }

    static void MixedUndoAndRedoShowThePlaceOfEachStep()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        var map = new LayeredMap(scene, null, Patch(Fixed(20)), editorTools: tools);
        Opened(map, tools);
        void Stands(double x, string when) => Assert(box.X == x, when + ": " + box.X);
        Assert(map.Session.Edit(Target, To(30), null).Applied, "Scene Patcher moves the sign");
        Acts(map, tools, FakeEditorTools.At("sign", 10));
        Stands(10, "RR Editor Tools moves it");
        Acts(map, tools, FakeEditorTools.At("sign", 12));
        Stands(12, "RR Editor Tools moves it again");
        Acts(map, tools, FakeEditorTools.At("sign", 10));
        Stands(10, "Undo in RR Editor Tools");
        Acts(map, tools);
        Stands(30, "Undo of the first move in RR Editor Tools");
        map.MapEditor.Undo();
        Stands(20, "Undo of the move in Scene Patcher");
        Acts(map, tools);
        Stands(20, "Another step in RR Editor Tools");
        map.MapEditor.Redo();
        Stands(30, "Redo in Scene Patcher");
        Acts(map, tools, FakeEditorTools.At("sign", 10));
        Stands(10, "Redo in RR Editor Tools");
    }

    static void AnObjectFirstEditedUnderAnEditReturnsToItsUnpatchedPlace()
    {
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.LightPole })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = kind };
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(
                FakeEditorTools.At("sign", 10, kind == EditorToolsKind.LightPole ? false : null)
            );
            var map = new LayeredMap(scene, null, Doc(), editorTools: tools);
            Opened(map, tools);
            map.Store.Patch = Patch(Fixed(30));
            map.Session.CheckFileVersion();
            Assert(
                map.Session.UseFileVersion(map.Session.ObservedVersion).Applied && box.X == 10,
                "The edit still places it: " + box.X
            );
            Acts(map, tools);
            Assert(box.X == 30 && box.Active, kind + ": after the restore Scene Patcher places it: " + box.X);
            Assert(map.Session.Remove(Target).Applied && box.X == 1, kind + ": its unpatched place: " + box.X);
        }
    }

    static void AFollowingObjectWithoutItsTrackKeepsItsLastPlace()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        var map = new LayeredMap(scene, null, Patch(Following), editorTools: tools);
        Opened(map, tools);
        scene.Poses["node:N1"] = new TrackPose(new[] { 25.0, 0, 0 }, new[] { 0.0, 0, 0, 1 });
        _ = map.Session.ReconcileFollowingAndPads();
        _ = scene.Poses.Remove("node:N1");
        _ = map.Session.ReconcileFollowingAndPads();
        Acts(map, tools);
        Assert(box.X == 25, "The object keeps the last place on its track: " + box.X);
    }

    static void AnOpenPreviewIsLeftAlone()
    {
        foreach (var underlying in new[] { false, true })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            var file = Patch(Following);
            var map = new LayeredMap(scene, underlying ? file : null, underlying ? null : file, editorTools: tools);
            Opened(map, tools);
            _ = map.Session.ReconcileFollowingAndPads();
            tools.Previewed = box;
            box.X = 40;
            _ = map.Session.ReconcileFollowingAndPads();
            Assert(box.X == 40, "A track check leaves the preview: " + box.X);
            tools.Previewed = null;
            _ = map.Session.ReconcileFollowingAndPads();
            Assert(box.X == 20, "The object follows again without the preview: " + box.X);
        }
    }

    static void TheScenePatchFilesHoldInPlay()
    {
        foreach (var (value, place) in new[] { (Fixed(30), 30.0), (Following, 20.0) })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(null);
            tools.Finds("sign", box, restored: () => box.X = 1.3);
            var runtime = Played(scene, tools, (Last, Patch(value)));
            Assert(box.X == place, "On loading: " + box.X);
            foreach (var railroad in new[] { FakeEditorTools.At("other", 5), FakeEditorTools.At("sign", 15) })
            {
                tools.Railroad = FakeEditorTools.Edits(railroad);
                tools.PlaceAll();
                runtime.EditorToolsActed(tools.Kind);
                var expected = railroad.Id == "sign" ? 15 : place;
                Assert(box.X == expected, "After a change of " + railroad.Id + ": " + box.X);
            }
            tools.Railroad = null;
            tools.PlaceAll();
            runtime.EditorToolsActed(tools.Kind);
            Assert(box.X == place, "After a restore: " + box.X);
        }
    }

    static void AnObjectIsManagedWhileAnEditPlacesIt()
    {
        var lost = FollowingPlacementJson(TrackNodeAnchor("N9"));
        foreach (
            var (what, mod, edited, overriding, underlying, managed) in new (
                string,
                string?,
                string?,
                string?,
                string?,
                bool
            )[]
            {
                ("no edit", null, Fixed(30), null, null, false),
                ("an edit in the edited mod", LayeredMap.Edited, null, null, null, true),
                ("an edit over the edited mod's own place", LayeredMap.Edited, Fixed(30), null, null, true),
                ("an underlying edit", LayeredMap.Underlying, null, null, null, true),
                ("an underlying edit under a place", LayeredMap.Underlying, Fixed(30), null, null, false),
                ("an underlying edit under another value", LayeredMap.Underlying, "\"active\":false", null, null, true),
                ("an underlying edit under a refused place", LayeredMap.Underlying, lost, null, null, true),
                ("an edit under another underlying mod", LayeredMap.Underlying, null, Fixed(30), null, false),
                ("an edit over another underlying mod", LayeredMap.Overriding, null, null, Fixed(30), true),
            }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            if (mod != null)
                tools.Files[mod] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            string? File(string? value) => value == null ? null : Patch(value);
            var map = new LayeredMap(
                scene,
                File(underlying),
                File(edited),
                overriding: File(overriding),
                editorTools: tools
            );
            Opened(map, tools);
            Assert(map.Session.IsManaged(Target) == managed, what + " manages the object: " + !managed);
            Assert(!map.Session.IsManaged(Other), what + " doesn't manage another object");
            Assert(
                map.Session.Edit(Target, To(40), null).Applied == !managed && box.X == (managed ? 10 : 40),
                what + ": an edit: " + box.X
            );
        }
    }

    static void EveryEditOfAManagedObjectIsRefusedUntilItsRestore()
    {
        var (box, _, tools, map) = OpenedMap(LayeredMap.Edited, Patch(Fixed(30) + ",\"active\":false"));
        var file = map.Session.ScenePatchFileText;
        foreach (
            var (what, edit) in new (string, Func<PatchEditingSession, Outcome>)[]
            {
                ("Enabled", session => session.Edit(Target, null, true)),
                ("Follow", session => session.Follow(Target, FollowAnchor.Endpoint("N1"))),
                ("Stop following", session => session.StopFollowing(Target)),
                ("Recheck", session => session.Recheck(Target)),
                ("Duplicate", session => session.PlaceModObject(Target, To(50))),
                ("Remove modification", session => session.Remove(Target)),
            }
        )
        {
            var outcome = edit(map.Session);
            Assert(
                !outcome.Applied && outcome.Error?.StartsWith("RR Editor Tools", StringComparison.Ordinal) == true,
                what + ": " + outcome.Error
            );
            Assert(box.X == 10 && !box.Active && map.Session.ScenePatchFileText == file, what + " changes nothing");
        }
        Acts(map, tools);
        Assert(!map.Session.IsManaged(Target) && box.X == 30 && !box.Active, "The file's place is used: " + box.X);
        Assert(map.Session.Edit(Target, To(50), null).Applied && box.X == 50, "The object is editable: " + box.X);
    }

    static SceneObservation Observed(object handle, params InspectionProblem[] problems) =>
        new SceneObservation(
            handle,
            Target,
            FamilyId.SceneObject,
            true,
            new double[3],
            new[] { 0.0, 0, 0, 1 },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            "place",
            new SceneObservationDetails { ProblemDetails = problems, Enabled = true }
        );

    static void OnlyTheFaultsThatCountForAManagedObjectAreListed()
    {
        var fault = new InspectionProblem("fault", InspectionProblemKind.MarkerBinding);
        foreach (var underlying in new[] { false, true })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            var file = Patch(Following);
            var map = new LayeredMap(scene, underlying ? file : null, underlying ? null : file, editorTools: tools);
            Opened(map, tools);
            InspectionProblemKind[] Listed() =>
                map.Session.Problems(Observed(box, fault)).Select(problem => problem.Kind).ToArray();
            _ = scene.Poses.Remove("node:N1");
            _ = map.Session.ReconcileFollowingAndPads();
            var what = underlying ? "underlying: " : "edited: ";
            Assert(
                Listed().SequenceEqual(new[] { fault.Kind }),
                what + "a lost track isn't listed, another fault is: " + String.Join(", ", Listed())
            );
            Acts(map, tools);
            Assert(
                Listed().SequenceEqual(new[] { fault.Kind, InspectionProblemKind.FollowAnchor }),
                what + "the lost track is listed after the restore: " + String.Join(", ", Listed())
            );
        }
        var (refused, _, _, opened) = OpenedMap(
            LayeredMap.Edited,
            Patch(FollowingPlacementJson(TrackNodeAnchor("N9")))
        );
        Assert(
            opened
                .Session.Problems(Observed(refused))
                .Select(problem => problem.Kind)
                .SequenceEqual(new[] { InspectionProblemKind.Modification }),
            "A refused modification is listed"
        );
    }

    static void ARemovalOfSeveralModificationsKeepsTheManagedOne()
    {
        foreach (var all in new[] { false, true })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            string Entry(string key, TargetIdentity target) =>
                "\"" + key + "\":{\"target\":" + LayeredMap.TargetJson(target) + "," + Fixed(30) + ",\"dependsOn\":[]}";
            var map = new LayeredMap(scene, null, Doc(Entry("m", Target), Entry("o", Other)), editorTools: tools);
            Opened(map, tools);
            var targets = new[] { Other, Target };
            Assert(
                (all ? map.Session.CleanupForRemoveAll() : map.Session.CleanupForRemoval(targets)) == null,
                "The file keeps a modification, so there is no question about an empty file"
            );
            var outcome = all
                ? map.Session.RemoveAll(null, ShownFile.Version(map.Session))
                : map.Session.RemoveTogether(targets, null);
            Assert(
                outcome.Applied && outcome.Notice?.Contains(" p,") == true,
                (all ? "all" : "together") + " keeps the managed object: " + outcome.Notice + outcome.Error
            );
            Assert(map.Entry(Target) != null && map.Entry(Other) == null && box.X == 10, "Only the other is removed");
            map.MapEditor.Undo();
            Assert(map.Entry(Target) != null && map.Entry(Other) != null, "One Undo brings the other back");
        }
    }

    static void OnlyTheObjectsOfAChangedEditAreReported()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var other = scene.Objects["q"][0];
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        tools.Finds("other", other, () => FakeEditorTools.At("other", 0), (_, _) => { });
        var map = new LayeredMap(scene, null, Patch(Fixed(30)), editorTools: tools);
        Opened(map, tools);
        foreach (
            var (what, edits, expected) in new[]
            {
                ("an edit", new[] { FakeEditorTools.At("sign", 10) }, new object[] { box }),
                ("a second edit", new[] { FakeEditorTools.At("sign", 10), FakeEditorTools.At("other", 5) }, [other]),
                ("a changed edit", new[] { FakeEditorTools.At("sign", 12), FakeEditorTools.At("other", 5) }, [box]),
                ("the same edits", new[] { FakeEditorTools.At("sign", 12), FakeEditorTools.At("other", 5) }, []),
                ("a restore", new[] { FakeEditorTools.At("other", 5) }, [box]),
            }
        )
        {
            tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(edits);
            tools.PlaceAll();
            Assert(map.Session.EditorToolsActed(tools.Kind).SequenceEqual(expected), what + " reports its object");
        }
    }

    static void TheOutlinerTakesOverOnlyThePlacesOfRREditorTools()
    {
        object sign = new(),
            other = new();
        SceneObservation Row(object handle, double height, double turn = 0, bool enabled = true, string? note = null) =>
            new SceneObservation(
                handle,
                new TargetIdentity("s", ReferenceEquals(handle, sign) ? "sign" : "other", "c"),
                FamilyId.LocationSign,
                enabled,
                new[] { 10, height, 0 },
                new[] { 0, turn, 0, Math.Sqrt(1 - turn * turn) },
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "place",
                new SceneObservationDetails { Enabled = enabled, Notes = note == null ? null : new[] { note } }
            );
        foreach (
            var (what, now, otherNow, takes, stale) in new[]
            {
                ("the sign at another height", Row(sign, 5.2), Row(other, 1), true, false),
                ("the sign turned", Row(sign, 5, 0.1), Row(other, 1), true, false),
                ("nothing moved", Row(sign, 5), Row(other, 1), false, false),
                ("another object moved too", Row(sign, 5.2), Row(other, 2), true, true),
                ("only another object moved", Row(sign, 5), Row(other, 2), false, true),
                ("the sign also disabled", Row(sign, 5.2, enabled: false), Row(other, 1), false, true),
                ("the sign also changed otherwise", Row(sign, 5.2, note: "new"), Row(other, 1), false, true),
            }
        )
        {
            var scene = new FakeInspectionScene(new[] { Row(sign, 5), Row(other, 1) });
            var inventory = new SceneInventory(scene);
            inventory.Refresh();
            scene.Objects[0] = now;
            scene.Objects[1] = otherNow;
            var taken = inventory.TakePlaces(entry => ReferenceEquals(entry.Handle, sign));
            Assert(taken.Count == (takes ? 1 : 0), what + ": places taken over: " + taken.Count);
            Assert(ReferenceEquals(inventory.Entries[0], now) == takes, what + ": the outliner's sign");
            inventory.CheckFreshness();
            Assert(inventory.IsStale == stale, what + ": " + inventory.StaleReason);
        }
    }

    sealed class TakenOver
    {
        internal readonly Box Box;
        internal readonly FakeEditorTools Tools = new FakeEditorTools(LayeredMap.Edited);
        internal readonly LayeredMap Map;

        internal TakenOver(
            string? file,
            EditorToolsEntry edit,
            string mod = LayeredMap.Edited,
            EditorToolsKind kind = EditorToolsKind.Sign,
            bool enabled = true
        )
        {
            (var scene, Box) = UnderlyingModTests.BoxScene();
            Box.Active = enabled;
            Tools.Kind = kind;
            Tools.Finds("sign", Box);
            Tools.Finds("other", scene.Objects["q"][0], () => FakeEditorTools.At("other", 0), (_, _) => { });
            Tools.Files[mod] = FakeEditorTools.Edits(FakeEditorTools.At("other", 5), edit);
            Map = new LayeredMap(scene, null, file, editorTools: Tools);
            Opened(Map, Tools);
        }

        internal string Stores =>
            String.Join(
                "; ",
                Tools.Files.Select(file =>
                    file.Key + ": " + String.Join(", ", NotNull(file.Value.Entries).Select(entry => entry.Id))
                )
            );

        internal void Stands(double x, bool active, bool managed, string stores, string when)
        {
            Assert(Box.X == x && Box.Active == active, when + ": " + Box.X + " " + Box.Active);
            Assert(Map.Session.IsManaged(Target) == managed, when + ": managed is " + !managed);
            Assert(Stores == stores, when + ": " + Stores);
        }
    }

    static void TakingOverMovesOneEditIntoTheScenePatchFile()
    {
        const string both = LayeredMap.Edited + ": other, sign",
            rest = LayeredMap.Edited + ": other";
        const string off = ",\"active\":false";
        foreach (
            var (kind, file, shown, enabled, active) in new (EditorToolsKind, string?, bool?, bool, bool?)[]
            {
                (EditorToolsKind.Sign, null, null, true, null),
                (EditorToolsKind.Sign, null, null, false, null),
                (EditorToolsKind.Sign, Fixed(30) + off, null, true, false),
                (EditorToolsKind.Structure, Following + off, null, true, false),
                (EditorToolsKind.LightPole, null, true, true, null),
                (EditorToolsKind.LightPole, null, false, true, false),
                (EditorToolsKind.LightPole, Following + off, true, true, null),
                (EditorToolsKind.LightPole, Fixed(30) + ",\"active\":true", false, true, false),
            }
        )
        {
            var what = kind + " " + file + (shown == false ? " hidden: " : ": ");
            var world = new TakenOver(
                file == null ? null : Patch(file),
                FakeEditorTools.At("sign", 10, shown),
                kind: kind,
                enabled: enabled
            );
            var (map, session) = (world.Map, world.Map.Session);
            var (before, visible) = (session.ScenePatchFileText, world.Box.Active);
            var after = active ?? enabled;
            world.Stands(10, visible, true, both, what + "before");
            var outcome = session.TakeOver(Target);
            Assert(outcome.Applied && !outcome.Reverted, what + outcome.Error);
            world.Stands(10, after, false, rest, what + "after taking over");
            var entry = NotNull(map.Entry(Target));
            Assert(
                (string?)entry["placement"]?["mode"] == "fixed" && (double?)entry["placement"]?["position"]?[0] == 10,
                what + "the file holds the place: " + entry
            );
            Assert((bool?)entry["active"] == active, what + "the file's activity: " + entry);
            Assert(entry["placement"]?["rrEditorToolsEdit"] == null, what + "no underlying edit to remember");
            Assert(
                map.MapEditor.UndoGroups.Count == 1
                    && session.Outstanding(false).Take(2).SequenceEqual(new[] { SaveItem.MapData, SaveItem.PatchFile }),
                what + "one step changes both stores: " + String.Join(", ", session.Outstanding(false))
            );
            map.MapEditor.Undo();
            world.Stands(10, visible, true, both, what + "Undo");
            Assert(
                session.ScenePatchFileText == before && session.Outstanding(false).Count == 0,
                what + "Undo restores both stores: " + String.Join(", ", session.Outstanding(false))
            );
            map.MapEditor.Redo();
            world.Stands(10, after, false, rest, what + "Redo");
            Assert(map.MapEditor.Save() == null, what + "Save");
            map.Repeat();
            Opened(map, world.Tools);
            world.Stands(10, after, false, rest, what + "reopening");
            Assert(
                map.Session.Edit(Target, To(40), null).Applied && world.Box.X == 40,
                what + "the object is editable"
            );
        }
        var unpatched = new TakenOver(Patch("\"active\":false"), FakeEditorTools.At("sign", 1));
        Assert(unpatched.Map.Session.TakeOver(Target).Applied, "An edit at the unpatched place is taken over");
        unpatched.Stands(1, false, false, rest, "an edit at the unpatched place");
        Assert(unpatched.Map.Entry(Target)?["placement"] == null, "Nothing else is stored");
    }

    static void TakingOverAnUnderlyingEditChangesOnlyTheScenePatchFile()
    {
        const string stores = LayeredMap.Underlying + ": other, sign";
        foreach (
            var (shown, own) in new (bool?, bool?)[]
            {
                (null, null),
                (true, null),
                (false, null),
                (true, false),
                (false, true),
            }
        )
        {
            var world = new TakenOver(
                own is { } active ? Patch("\"active\":" + (active ? "true" : "false")) : null,
                FakeEditorTools.At("sign", 10, shown),
                LayeredMap.Underlying,
                shown == null ? EditorToolsKind.Sign : EditorToolsKind.LightPole
            );
            world.Tools.Unknown = true;
            var (map, session, visible) = (world.Map, world.Map.Session, own ?? shown ?? true);
            world.Stands(10, visible, true, stores, "before taking over");
            Assert(session.TakeOver(Target).Applied, "An underlying edit is taken over");
            world.Stands(10, visible, false, stores, "after taking over");
            var entry = NotNull(map.Entry(Target));
            Assert(
                (double?)entry["placement"]?["position"]?[0] == 10
                    && (double?)entry["placement"]?["rrEditorToolsEdit"]?["position"]?[0] == 10
                    && (bool?)entry["placement"]?["rrEditorToolsEdit"]?["active"] == shown
                    && (bool?)entry["active"] == (own ?? shown),
                "The place is stored although it equals the underlying state: " + entry
            );
            Assert(!session.Outstanding(false).Contains(SaveItem.MapData), "The map data hasn't changed");
            map.MapEditor.Undo();
            world.Stands(10, visible, true, stores, "Undo");
            map.MapEditor.Redo();
            world.Stands(10, visible, false, stores, "Redo");
            Assert(session.Edit(Target, To(40), null).Applied, "The object is editable");
            Assert(session.Remove(Target).Applied, "Its modification can be removed");
            world.Stands(10, shown != false, true, stores, "Remove modification");
            Assert(map.Entry(Target) == null, "Nothing is left in the file");
        }
    }

    static void AFailedTakeOverChangesNothing()
    {
        foreach (var file in new[] { null, Patch(Fixed(30) + ",\"active\":false") })
        foreach (var lost in new[] { false, true })
            FailedTakeOver(
                file,
                tools => (tools.FailsToRemove, tools.LosesTheObject) = (!lost, lost),
                (lost ? "The object is lost" : "The removal fails") + ": "
            );
    }

    internal static void FailedTakeOver(string? file, Action<FakeEditorTools> fail, string what)
    {
        const string stores = LayeredMap.Edited + ": other, sign";
        var world = new TakenOver(file, FakeEditorTools.At("sign", 10));
        var (map, session) = (world.Map, world.Map.Session);
        map.MapEditor.NativeEdit(1);
        map.MapEditor.Undo();
        var (before, visible, history) = (session.ScenePatchFileText, world.Box.Active, session.HistoryState);
        fail(world.Tools);
        var outcome = session.TakeOver(Target);
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored, what + outcome.Failure);
        Assert(!String.IsNullOrEmpty(outcome.Reason), what + "the reason");
        world.Stands(10, visible, true, stores, what);
        Assert(session.ScenePatchFileText == before, what + "the file: " + session.ScenePatchFileText);
        Assert(
            session.HistoryState == history && map.MapEditor.RedoGroups.Count == 1 && !map.MapEditor.IsDirty,
            what + "the history and the unsaved status"
        );
    }

    static void ATakeOverThatCannotBeReversedKeepsTheScenePatch()
    {
        const string rest = LayeredMap.Edited + ": other";
        foreach (var file in new[] { null, Patch(Fixed(30) + ",\"active\":false") })
        {
            var world = new TakenOver(file, FakeEditorTools.At("sign", 10));
            var (map, session, visible) = (world.Map, world.Map.Session, world.Box.Active);
            (world.Tools.LosesTheObject, world.Tools.FailsToPutBack) = (true, true);
            var outcome = session.TakeOver(Target);
            Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, "Failure: " + outcome.Failure);
            Assert(outcome.Reason?.Contains("put back") == true, "The reason: " + outcome.Reason);
            Assert(session.IncompleteOperation?.Contains("put back") == true, "State: " + session.IncompleteOperation);
            Assert(world.Stores == rest && !session.IsManaged(Target), "The edit is gone: " + world.Stores);
            Assert(
                (double?)map.Entry(Target)?["placement"]?["position"]?[0] == 10,
                "The file holds the place: " + map.Entry(Target)
            );
            Assert(
                session.Outstanding(false).Take(2).SequenceEqual(new[] { SaveItem.MapData, SaveItem.PatchFile }),
                "Both stores are unsaved: " + String.Join(", ", session.Outstanding(false))
            );
            Assert(map.MapEditor.UndoGroups.Count == 0, "There is no step to undo");
            Assert(session.Recheck(Target).Applied, "Recheck is available");
            world.Stands(10, visible, false, rest, "after Recheck");
            Assert(map.MapEditor.Save() == null && session.IncompleteOperation == null, "Save is available");
            map.Repeat();
            Opened(map, world.Tools);
            world.Stands(10, visible, false, rest, "after reopening");
            Assert(map.Session.Edit(Target, To(40), null).Applied && world.Box.X == 40, "The object is editable");
        }
    }

    static void TakingOverIsRefusedWithItsReason()
    {
        foreach (
            var (what, mod, prepare) in new (string, string, Action<TakenOver>)[]
            {
                ("open edit", LayeredMap.Edited, world => world.Tools.Previewed = new object()),
                ("open edit", LayeredMap.Underlying, world => world.Tools.Previewed = new object()),
                ("version", LayeredMap.Edited, world => world.Tools.Unknown = true),
                ("version", LayeredMap.Edited, world => world.Tools.KnowsPreview = false),
                ("version", LayeredMap.Underlying, world => world.Tools.KnowsPreview = false),
            }
        )
        {
            var world = new TakenOver(null, FakeEditorTools.At("sign", 10), mod);
            prepare(world);
            var (stores, block) = (world.Stores, world.Map.Session.Managed(Observed(world.Box))?.TakeOverBlock);
            var outcome = world.Map.Session.TakeOver(Target);
            Assert(!outcome.Applied && outcome.Error == block && block?.Contains(what) == true, what + ": " + block);
            world.Stands(10, true, true, stores, what);
        }
        var file = "{\"formatVersion\":99}";
        var locked = new TakenOver(file, FakeEditorTools.At("sign", 10));
        Assert(
            !locked.Map.Session.TakeOver(Target).Applied && locked.Map.Session.Blocked != null,
            "A protected file is left alone"
        );
        Assert(locked.Stores == LayeredMap.Edited + ": other, sign", "The edit stays: " + locked.Stores);
        var free = new TakenOver(null, FakeEditorTools.At("third", 10));
        Assert(!free.Map.Session.TakeOver(Target).Applied, "An object without an edit can't be taken over");
    }

    sealed class RemovedObject
    {
        const string Kept = "pole:kept";

        internal readonly string Id;
        internal readonly Box Box;
        internal readonly FakeTrackScene Scene;
        internal readonly FakeEditorTools Tools = new FakeEditorTools(LayeredMap.Edited);
        internal readonly LayeredMap Map;

        internal RemovedObject(
            string? file = null,
            EditorToolsKind kind = EditorToolsKind.Sign,
            string? movedBy = null,
            bool below = false,
            bool hidesOnlyRenderers = false
        )
        {
            Tools.HidesOnlyRenderers = hidesOnlyRenderers;
            (Scene, Box) = UnderlyingModTests.BoxScene();
            Tools.Kind = kind;
            Tools.Finds("sign", Box);
            Id = EditorToolsFormat.RemovalIds(known => known == kind ? "sign" : null).Single();
            if (movedBy != null)
                Tools.Files[movedBy] = FakeEditorTools.Edits(
                    FakeEditorTools.At("sign", 10, kind == EditorToolsKind.LightPole ? true : null)
                );
            foreach (var list in below ? new[] { Tools.Removed, Tools.RemovedBelow } : new[] { Tools.Removed })
                list.UnionWith(new[] { Kept, Id });
            Map = new LayeredMap(Scene, null, file, editorTools: Tools);
            Opened(Map, Tools);
        }

        internal void Stands(double x, bool active, bool listed, string when, bool? managed = null)
        {
            Tools.HideRemoved();
            Assert(Box.X == x && Box.Active == active, when + ": " + Box.X + " " + Box.Active);
            Assert(Map.Session.IsManaged(Target) == (managed ?? listed), when + ": managed is " + !(managed ?? listed));
            Assert(
                Tools.Removed.SequenceEqual(listed ? new[] { Kept, Id } : new[] { Kept }),
                when + ": " + String.Join(", ", Tools.Removed)
            );
        }
    }

    static void TakingOverARemovedObjectKeepsItDisabled()
    {
        foreach (
            var (file, movedBy, x, stored) in new (string?, string?, double, double?)[]
            {
                (null, null, 1, null),
                ("\"active\":true", null, 1, null),
                ("\"active\":false", null, 1, null),
                (Fixed(30), null, 30, 30),
                (Following, null, 20, null),
                (null, LayeredMap.Edited, 10, 10),
                (Fixed(30) + ",\"active\":true", LayeredMap.Edited, 10, 10),
                (null, LayeredMap.Underlying, 10, 10),
                (Fixed(30), LayeredMap.Underlying, 30, 30),
            }
        )
        foreach (var kind in new[] { EditorToolsKind.Sign, EditorToolsKind.Structure, EditorToolsKind.LightPole })
        foreach (var below in new[] { false, true })
        {
            var what = kind + (below ? " below " : " ") + file + " moved by " + movedBy + ": ";
            var world = new RemovedObject(file == null ? null : Patch(file), kind, movedBy, below);
            var (map, session) = (world.Map, world.Map.Session);
            var (before, underlying) = (session.ScenePatchFileText, String.Join(", ", world.Tools.RemovedBelow));
            world.Stands(x, false, true, what + "before");
            Assert(!session.Edit(Target, null, true).Applied, what + "Enable is refused");
            Assert(!session.Remove(Target).Applied, what + "Remove modification is refused");
            Assert(session.Managed(Observed(world.Box))?.TakeOverBlock == null, what + "taking over is available");
            var outcome = session.TakeOver(Target);
            Assert(outcome.Applied && !outcome.Reverted, what + outcome.Error);
            world.Stands(x, false, false, what + "after taking over");
            var entry = NotNull(map.Entry(Target));
            Assert((bool?)entry["active"] == false, what + "the file disables the object: " + entry);
            Assert(
                (double?)entry["placement"]?["position"]?[0] == stored && (entry["placement"] == null) == (x == 1),
                what + "the file's place: " + entry
            );
            Assert(map.MapEditor.UndoGroups.Count == 1, what + "one step");
            map.MapEditor.Undo();
            world.Stands(x, false, true, what + "Undo");
            Assert(
                session.ScenePatchFileText == before && session.Outstanding(false).Count == 0,
                what + "Undo restores both stores"
            );
            map.MapEditor.Redo();
            world.Stands(x, false, false, what + "Redo");
            Assert(map.MapEditor.Save() == null, what + "Save");
            world.Box.Active = true;
            map.Repeat();
            Opened(map, world.Tools);
            world.Stands(x, false, false, what + "reopening");
            Assert(map.Session.Edit(Target, null, true).Applied, what + "Enable");
            world.Stands(x, true, false, what + "Enable");
            map.MapEditor.Undo();
            Assert(map.Session.Remove(Target).Applied, what + "Remove modification");
            var back = movedBy == LayeredMap.Underlying;
            world.Stands(back ? 10 : 1, true, false, what + "Remove modification", managed: back);
            Assert(String.Join(", ", world.Tools.RemovedBelow) == underlying, what + "the other mod stays as it is");
            world.Tools.RemoveOrRestore(world.Id);
            world.Stands(back ? 10 : 1, false, true, what + "removed again");
        }
        var direct = new RemovedObject();
        Assert(
            direct.Map.Session.TakeOver(Target).Applied && direct.Map.Session.Remove(Target).Applied,
            "Remove modification right after taking over"
        );
        direct.Stands(1, true, false, "Remove modification right after taking over");
        var active = new RemovedObject(hidesOnlyRenderers: true);
        active.Stands(1, true, true, "A removed object that stays active");
        Assert(active.Map.Session.TakeOver(Target).Applied, "A removed object that stays active is taken over");
        active.Stands(1, false, false, "after taking over an object that stayed active");
        Assert(active.Map.Session.Remove(Target).Applied, "Its modification can be removed");
        active.Stands(1, true, false, "Remove modification of an object that stayed active");
    }

    static void ARestoreInRREditorToolsShowsTheObjectAsTheModsHaveIt()
    {
        foreach (
            var (file, active) in new (string?, bool)[] { (null, true), (Fixed(30), true), ("\"active\":false", false) }
        )
        {
            var world = new RemovedObject(file == null ? null : Patch(file));
            Assert(world.Map.Session.TakeOver(Target).Applied, file + ": taken over");
            world.Map.MapEditor.Undo();
            world.Tools.HideRemoved();
            world.Tools.RemoveOrRestore(world.Id);
            world.Stands(file == Fixed(30) ? 30 : 1, active, false, file + ": restored after Undo");
        }
    }

    static void AFailedTakeOverKeepsTheRemoval()
    {
        foreach (var ended in new[] { false, true })
        foreach (var movedBy in new[] { null, LayeredMap.Edited })
        foreach (var file in new[] { null, Patch(Fixed(30) + ",\"active\":true") })
        {
            var world = new RemovedObject(file, movedBy: movedBy);
            var (session, x) = (world.Map.Session, world.Box.X);
            var (before, history) = (session.ScenePatchFileText, session.HistoryState);
            (world.Tools.FailsToEndRemoval, world.Tools.LosesTheObject) = (!ended, ended);
            var outcome = session.TakeOver(Target);
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored, "Failure: " + outcome.Failure);
            world.Stands(x, false, true, "A failed take-over of an object moved by " + movedBy);
            Assert(
                movedBy == null || NotNull(world.Tools.Files[movedBy].Entries).Count == 1,
                "The moved place is still in RR Editor Tools"
            );
            Assert(
                session.ScenePatchFileText == before && session.HistoryState == history && !world.Map.MapEditor.IsDirty,
                "The file, the history and the unsaved status"
            );
        }
    }

    static void ARemovalThatCannotBePutBackLeavesTheObjectDisabledInTheFile()
    {
        var world = new RemovedObject();
        (world.Tools.LosesTheObject, world.Tools.FailsToPutBack) = (true, true);
        var outcome = world.Map.Session.TakeOver(Target);
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, "Failure: " + outcome.Failure);
        Assert((bool?)world.Map.Entry(Target)?["active"] == false, "The file disables the object");
        Assert(world.Map.Session.Recheck(Target).Applied, "Recheck is available");
        world.Stands(1, false, false, "after Recheck");
    }

    static void TakingOverARemovedObjectIsRefusedWithItsReason()
    {
        foreach (
            var (what, below, prepare) in new (string, bool, Action<RemovedObject>)[]
            {
                ("open edit", false, world => world.Tools.Previewed = new object()),
                ("version", false, world => world.Tools.RemovalsUnknown = true),
                ("version", true, world => world.Tools.RemovalsUnknown = true),
                ("track markers", false, world =>
                    world.Scene.Refuses = state =>
                        state.Active == null
                            ? null
                            : new Refusal(RefusalCode.MarkerActivity, SceneObjectRules.MarkerActivityRefusal)
                ),
            }
        )
        {
            var world = new RemovedObject(below: below);
            prepare(world);
            var block = world.Map.Session.Managed(Observed(world.Box))?.TakeOverBlock;
            var outcome = world.Map.Session.TakeOver(Target);
            Assert(!outcome.Applied && outcome.Error == block && block?.Contains(what) == true, what + ": " + block);
            world.Stands(1, false, true, what);
        }
    }

    static void AnUnreadableListOfRemovedObjectsGivesOneWarning()
    {
        var world = new RemovedObject();
        world.Tools.RemovalsSupported = false;
        world.Map.Repeat();
        Opened(world.Map, world.Tools);
        world.Stands(1, false, true, "An unreadable list", managed: false);
        Assert(world.Map.Warnings.Count == 1, "One warning: " + String.Join(" | ", world.Map.Warnings));
    }

    static string Over(double place, double edit) =>
        Fixed(place).TrimEnd('}') + ",\"rrEditorToolsEdit\":{\"position\":[" + edit + ",0,0],\"rotation\":[0,0,0,1]}}";

    static EditorToolsEntry Turned(double x) =>
        new EditorToolsEntry("sign", new Placement(new[] { x, 0, 0 }, new[] { 0.0, 1, 0, 0 }));

    static void AnOldCopyStaysACopyBeforeTheMapEditorOpens()
    {
        var (scene, box) = UnderlyingModTests.BoxScene();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        tools.Finds("sign", box);
        tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 20));
        tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
        var runtime = new PatchRuntime(
            new PatchEngine(scene) { EditorTools = new EditorToolsEdits(tools, (_, _) => { }) },
            new TestDiagnostics(),
            "0.6.0",
            "game"
        );
        var info = LayeredMap.Info("Edited map", LayeredMap.Patcher);
        _ = runtime.ApplyLoaded(
            new[] { LoadedMod.Read(LayeredMap.Edited, info, Patch(Over(30, 10)), editTarget: true) },
            null
        );
        tools.LoadWorld();
        tools.PlaceAll();
        runtime.EditorToolsActed(tools.Kind);
        Assert(box.X == 30, "The object before the Map Editor opens: " + box.X);
    }

    static void AnOldCopyStaysACopy()
    {
        var copy = FakeEditorTools.At("sign", 10);
        var changed = FakeEditorTools.At("sign", 20);
        var other = FakeEditorTools.At("other", 5);
        foreach (
            var (what, under, own, value, place) in new (
                string,
                EditorToolsEntry[],
                EditorToolsEntry[]?,
                string,
                double
            )[]
            {
                ("the underlying edit changed", [changed], null, Over(30, 10), 30),
                ("the underlying edit is gone", [other], null, Over(30, 10), 30),
                ("an old copy, changed below", [changed], [copy, other], Over(30, 10), 30),
                ("an old copy, gone below", [other], [copy, other], Over(30, 10), 30),
                ("an old copy at the same place", [changed], [copy], Over(10, 10), 10),
                ("a new edit", [changed], [FakeEditorTools.At("sign", 12)], Over(30, 10), 12),
                ("a new edit that only turns it", [changed], [Turned(10)], Over(30, 10), 10),
                ("a new edit that only hides it", [changed], [FakeEditorTools.At("sign", 10, false)], Over(30, 10), 10),
            }
        )
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited);
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(under);
            if (own != null)
                tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(own);
            var map = new LayeredMap(scene, null, Patch(value), editorTools: tools);
            Opened(map, tools);
            Assert(box.X == place, "In the edited mod, " + what + ": " + box.X);
            var managed = place != 30 && what != "an old copy at the same place";
            Assert(map.Session.IsManaged(Target) == managed, "In the edited mod, " + what + " is managed: " + !managed);
            if (managed)
                continue;
            Assert(map.Session.Edit(Target, To(40), null).Applied && box.X == 40, what + ": an edit: " + box.X);
            map.MapEditor.Undo();
            Acts(map, tools, own ?? under);
            Assert(box.X == place, what + ": after an RR Editor Tools edit: " + box.X);

            (scene, box) = UnderlyingModTests.BoxScene();
            tools = new FakeEditorTools(null);
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(under);
            if (own != null)
                tools.Railroad = FakeEditorTools.Edits(own);
            _ = Played(scene, tools, (LayeredMap.Edited, Patch(value)));
            Assert(box.X == place, "In the railroad, " + what + ": " + box.X);
        }
        var (stacked, sign) = UnderlyingModTests.BoxScene();
        var above = new FakeEditorTools(LayeredMap.Edited);
        above.Finds("sign", sign);
        above.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(changed);
        above.Files[LayeredMap.Edited] = FakeEditorTools.Edits(copy);
        Opened(new LayeredMap(stacked, null, null, overriding: Patch(Over(30, 10)), editorTools: above), above);
        Assert(sign.X == 30, "An old copy in a map on top of the mod that took the object over: " + sign.X);
    }

    static void EnableOverAnUnderlyingEditStoresOnlyWhatTheEditDoesNotGive()
    {
        foreach (var (shown, stored) in new (bool, bool?)[] { (true, null), (false, true) })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(LayeredMap.Edited) { Kind = EditorToolsKind.LightPole };
            tools.Finds("sign", box);
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10, shown));
            var map = new LayeredMap(scene, null, Patch(Fixed(30) + ",\"active\":false"), editorTools: tools);
            Opened(map, tools);
            Assert(!box.Active && map.Session.Edit(Target, null, true).Applied, shown + ": Enable applies");
            Assert(
                box.Active && (bool?)map.Entry(Target)?["active"] == stored,
                shown + ": the file's activity: " + map.Entry(Target)
            );
            Acts(map, tools);
            Assert(box.Active, shown + ": RR Editor Tools keeps it on");
        }
    }

    static void EveryPlaceOverAnUnderlyingEditRemembersIt()
    {
        var (box, _, tools, map) = OpenedMap(LayeredMap.Underlying, Patch(Fixed(30)));
        double? Remembered() => (double?)map.Entry(Target)?["placement"]?["rrEditorToolsEdit"]?["position"]?[0];
        Assert(
            map.Session.Edit(Target, null, false).Applied && map.MapEditor.Save() == null && Remembered() == 10,
            "Save remembers the edit for an unchanged place"
        );
        (box, _, tools, map) = OpenedMap(LayeredMap.Underlying, Patch(Fixed(30)));
        Assert(map.Session.Edit(Target, To(40), null).Applied && Remembered() == 10, "A move remembers the edit");
        Assert(map.Session.Edit(Target, null, true).Applied && Remembered() == 10, "Another edit keeps it");
        Assert(map.Session.Follow(Target, FollowAnchor.Endpoint("N1")).Applied && Remembered() == 10, "So does Follow");
        Assert(map.Session.StopFollowing(Target).Applied && Remembered() == 10, "So does Stop following");
        Assert(
            map.Session.Edit(Target, To(10), null).Applied && Remembered() == 10 && !map.Session.IsManaged(Target),
            "A place equal to the underlying edit is stored: " + box.X
        );
        Assert(map.MapEditor.Save() == null, "Save");
        tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits();
        map.Repeat();
        Opened(map, tools);
        Assert(map.Session.Edit(Target, To(50), null).Applied && Remembered() == 10, "It stays when the edit is gone");
    }

    static void APlaceFromBeforeTheUnderlyingEditRemembersItOnSave()
    {
        foreach (var value in new[] { Fixed(30), Following, Over(30, 5) })
        {
            var (box, _, tools, map) = OpenedMap(LayeredMap.Underlying, Patch(value));
            var place = box.X;
            var before = map.Session.ScenePatchFileText;
            Acts(map, tools, FakeEditorTools.At("sign", 10), FakeEditorTools.At("other", 5));
            Assert(
                map.Session.ScenePatchFileText == before && map.Session.Outstanding(false).Count == 0,
                value + ": nothing is unsaved before Save"
            );
            Assert(map.MapEditor.Save() == null, value + ": Save");
            Assert(
                (double?)map.Entry(Target)?["placement"]?["rrEditorToolsEdit"]?["position"]?[0] == 10,
                value + ": the file remembers the edit: " + map.Entry(Target)
            );
            Assert(
                map.MapEditor.UndoGroups.Count == 0 && map.Session.Outstanding(false).Count == 0,
                value + ": Save adds no step and leaves nothing unsaved"
            );
            tools.Files[LayeredMap.Underlying] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 20));
            map.Repeat();
            Opened(map, tools);
            Assert(
                box.X == place && !map.Session.IsManaged(Target),
                value + ": the copy stays a copy after the underlying mod changes: " + box.X
            );
        }
        foreach (
            var (mod, value) in new[] { (LayeredMap.Edited, Fixed(30)), (LayeredMap.Underlying, "\"active\":false") }
        )
        {
            var (_, _, _, map) = OpenedMap(mod, Patch(value));
            Assert(
                map.MapEditor.Save() == null && map.Store.PatchWrites == 0,
                mod + ": Save writes nothing without a place that wins from an underlying edit"
            );
        }
    }

    static void AMalformedOverriddenEditIsRefused()
    {
        foreach (
            var edit in new[]
            {
                "true",
                "{}",
                "{\"position\":[1,2],\"rotation\":[0,0,0,1]}",
                "{\"position\":[1,2,3],\"rotation\":[0,0,0,0]}",
                "{\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"active\":1}",
                "{\"position\":[1,2,3],\"rotation\":[0,0,0,1],\"mod\":\"a/b\"}",
            }
        )
        foreach (var placement in new[] { Fixed(30), Following })
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var value = placement.TrimEnd('}') + ",\"rrEditorToolsEdit\":" + edit + "}";
            var map = new LayeredMap(scene, null, Patch(value));
            Assert(
                map.Loaded.Single().Result?.Outcomes["m"].Applied == false && box.X == 1,
                "Refused: " + value + " " + box.X
            );
        }
    }

    static void AMovedCrossingKeepsItsCrossbucks() => CrossingObjectMoveTests.BesideEditorTools();

    static void AnotherFileVersionUnderAnEditKeepsItsPlaceOnTheTrack()
    {
        var (box, scene, tools, map) = OpenedMap(LayeredMap.Edited, Patch(Following));
        map.Store.Patch = Patch(FollowingPlacementJson(TrackNodeAnchor("N1"), offset: "[5,0,0]"));
        map.Session.CheckFileVersion();
        var used = map.Session.UseFileVersion(map.Session.ObservedVersion);
        Assert(used.Applied && box.X == 10, "Use file version under an edit: " + used.Error + " " + box.X);
        _ = scene.Poses.Remove("node:N1");
        Acts(map, tools);
        Assert(box.X == 25, "The restored object without its track: " + box.X);
    }

    static void AnOverriddenPlaceGivesNoOverlapNotice()
    {
        ModValue[] Noticed(string? mod)
        {
            var (scene, box) = UnderlyingModTests.BoxScene();
            var tools = new FakeEditorTools(null);
            tools.Finds("sign", box);
            if (mod != null)
                tools.Files[mod] = FakeEditorTools.Edits(FakeEditorTools.At("sign", 10));
            var notices = new Notices();
            _ = Played(
                scene,
                tools,
                notices,
                (LayeredMap.Underlying, Patch(Fixed(20) + ",\"active\":false")),
                (LayeredMap.Edited, Patch(Fixed(30) + ",\"active\":true"))
            );
            return notices.Rows.SelectMany(row => row.Overlaps).Select(overlap => overlap.Value).ToArray();
        }
        Assert(Noticed(null).Contains(ModValue.Placement), "Two places without an edit give a notice");
        foreach (var mod in new[] { LayeredMap.Overriding, Last })
        {
            var values = Noticed(mod);
            Assert(values.SequenceEqual(new[] { ModValue.Activity }), mod + ": " + String.Join(", ", values));
        }
    }

    sealed class Notices : IOverlapNotices
    {
        internal readonly List<OverlapNotice> Rows = new List<OverlapNotice>();

        public void Notice(OverlapNotice notice) => Rows.Add(notice);
    }

    static PatchRuntime Played(
        SceneTargetHandler scene,
        FakeEditorTools tools,
        params (string Mod, string File)[] mods
    ) => Played(scene, tools, null, mods);

    static PatchRuntime Played(
        SceneTargetHandler scene,
        FakeEditorTools tools,
        Notices? notices,
        params (string Mod, string File)[] mods
    )
    {
        var runtime = new PatchRuntime(
            new PatchEngine(scene) { EditorTools = new EditorToolsEdits(tools, (_, _) => { }) },
            new TestDiagnostics(),
            "0.6.0",
            "game"
        );
        runtime.ApplyLoaded(
            mods.Select(mod => LoadedMod.Read(mod.Mod, LayeredMap.Info(mod.Mod, LayeredMap.Patcher), mod.File)),
            notices
        );
        tools.LoadWorld();
        tools.PlaceAll();
        runtime.EditorToolsActed(tools.Kind);
        return runtime;
    }
}
