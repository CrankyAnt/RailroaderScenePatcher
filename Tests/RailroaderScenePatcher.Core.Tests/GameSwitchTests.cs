// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class GameSwitchTests
{
    const string SceneName = "level5",
        Large = "World/Large Scenery/";
    const string Cochran = Large + "Cochran/Cochran flagstopstation",
        Alarka = Large + "Alarka/Alarka Depot",
        Almond = Large + "Almond/Almond Depot";
    const string Icons = "World/Map Labels/Station Icons/",
        CochranIcon = Icons + "Cochran Station",
        AlarkaIcon = Icons + "Alarka Station";
    const string Sylva = "World/Signs/Sign Begin CTC Sylva",
        Andrews = "World/Signs/Sign Begin CTC Andrews";

    public static void Run()
    {
        DisableHoldsThroughProgression();
        WithoutDisableTheGroupFollowsProgression();
        RemovingTheDisableReturnsToTheCurrentSwitch();
        UndoRedoSaveAndReloadOfAStationGroup();
        StationMapIconHoldsThroughProgression();
        TrackMarkerHoldsThroughTheMapFeature();
        FollowerHoldsAgainstGroupAndMapFeature();
        DisableThatCannotHoldIsRefused();
        FailedDiversionLeavesNothingBehind();
        FailureRestoresTheDiversion();
        Console.WriteLine("PASS: game switches");
    }

    sealed class Stations : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Cochran = Station(new[] { 4200.0, 600, 1500 }, true),
            Alarka = Station(new[] { 4800.0, 610, 1700 }, true),
            Almond = Station(new[] { -7000.0, 530, 600 }, false);
        public readonly PatchEngine Engine;

        static FakeGroup Station(double[] position, bool switched) =>
            new FakeGroup
            {
                Position = position,
                Parts = new List<FakePart>(),
                Cullers = new List<FakeCuller>(),
                RootCulling = null,
                Constructed = switched,
                Switch = GameSwitch.Progression,
            };

        public Stations()
        {
            World.Objects[GameSwitchTests.Cochran] = new List<object> { Cochran };
            World.Objects[GameSwitchTests.Alarka] = new List<object> { Alarka };
            World.Objects[GameSwitchTests.Almond] = new List<object> { Almond };
            var roof = Cochran.Add(new FakePart { Id = "Roof#1", Offset = new[] { 0.0, 4, 0 } });
            World.PartsAt[GameSwitchTests.Cochran + "/Roof"] = new List<object> { roof };
            World.Mutations = 0;
            var holds = new PartHolds();
            var scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds));
            scene.Add(new ChildObjects(World, holds));
            Engine = new PatchEngine(scene);
        }

        public void Dispose() => World.Dispose();

        public void Progression(FakeGroup station, bool enabled) => World.Controller(station, enabled);

        public GameSwitch Warned(FakeGroup station) => World.Constructions.HeldAgainst(station);

        public bool Reads(FakeGroup station) => World.Observe(station).Root.Active == true;
    }

    static string Mod(
        string id,
        string path,
        bool? active,
        string component = SceneObjects.ComponentType,
        string structure = SceneObjects.Structure
    ) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\""
        + SceneName
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + component
        + "\",\"structure\":\""
        + structure
        + "\"}"
        + (active == null ? "" : ",\"active\":" + (active.Value ? "true" : "false"))
        + ",\"dependsOn\":[]}";

    static TargetIdentity GroupId(string path) =>
        new TargetIdentity(SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure);

    static void DisableHoldsThroughProgression()
    {
        var f = new Stations();
        var doc = Doc(Mod("hide-cochran", Cochran, false), Mod("hide-almond", Almond, false));
        Assert(
            f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied)
                && !f.Cochran.Active
                && !f.Reads(f.Cochran)
                && f.Warned(f.Cochran) == GameSwitch.Progression,
            "station disable holds"
        );
        f.Progression(f.Cochran, true);
        Assert(!f.Cochran.Active, "progression on does not enable");
        f.Progression(f.Cochran, false);
        f.Progression(f.Cochran, true);
        Assert(!f.Cochran.Active, "repeated progression keeps off");
        Assert(
            f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied)
                && !f.Cochran.Active
                && f.Warned(f.Cochran) == GameSwitch.Progression,
            "repeat keeps hold"
        );
        f.Progression(f.Cochran, true);
        Assert(
            !f.Cochran.Active
                && !f.Almond.Active
                && f.Warned(f.Almond) == GameSwitch.None
                && f.Warned(f.Alarka) == GameSwitch.None,
            "unswitched and unedited have no warning"
        );
    }

    static void WithoutDisableTheGroupFollowsProgression()
    {
        var f = new Stations();
        Assert(
            f.Engine.Apply(Doc(Mod("hide-cochran", Cochran, false))).Outcomes["hide-cochran"].Applied,
            "other disable applies"
        );
        f.Progression(f.Alarka, false);
        Assert(!f.Alarka.Active && !f.World.Diverted(f.Alarka), "unedited follows off");
        f.Progression(f.Alarka, true);
        Assert(f.Alarka.Active && f.Warned(f.Alarka) == GameSwitch.None, "unedited follows on");
        var moved = f.Engine.Apply(
            Doc(
                Mod("hide-cochran", Cochran, false),
                "\"move-alarka\":{\"target\":{\"scene\":\""
                    + SceneName
                    + "\",\"path\":\""
                    + Alarka
                    + "\",\"component\":\""
                    + SceneObjects.ComponentType
                    + "\",\"structure\":\""
                    + SceneObjects.Structure
                    + "\"},\"placement\":{\"mode\":\"fixed\",\"position\":[5800,610,1700],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}"
            )
        );
        Assert(moved.Outcomes.Values.All(o => o.Applied), "moved station applies");
        f.Progression(f.Alarka, false);
        Assert(!f.Alarka.Active && !f.World.Diverted(f.Alarka), "moved follows off");
        f.Progression(f.Alarka, true);
        Assert(f.Alarka.Active, "moved follows on");
    }

    static void RemovingTheDisableReturnsToTheCurrentSwitch()
    {
        foreach (var shows in new[] { true, false })
        {
            foreach (var way in new[] { "enable", "clear", "remove" })
            {
                var f = new Stations();
                var editor = new NativeMapEditor();
                var session = new PatchEditingSession(f.Engine, editor, new Store());
                editor.Session = session;
                Assert(session.Edit(GroupId(Cochran), null, false).Applied && !f.Cochran.Active, way + " disable");
                f.Progression(f.Cochran, shows);
                var outcome =
                    way == "enable" ? session.Edit(GroupId(Cochran), null, true)
                    : way == "clear" ? session.ClearActivity(GroupId(Cochran))
                    : session.Remove(GroupId(Cochran));
                Assert(
                    outcome.Applied
                        && f.Cochran.Active == shows
                        && f.Reads(f.Cochran)
                        && !f.World.Diverted(f.Cochran)
                        && f.Warned(f.Cochran) == GameSwitch.None,
                    way + " returns to switch"
                );
                f.Progression(f.Cochran, !shows);
                Assert(f.Cochran.Active == !shows, way + " switch drives again");
            }
        }
    }

    static void UndoRedoSaveAndReloadOfAStationGroup()
    {
        var f = new Stations();
        var store = new Store();
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, editor, store);
        editor.Session = session;
        Assert(
            session.Edit(GroupId(Cochran), null, false).Applied
                && !f.Cochran.Active
                && f.Warned(f.Cochran) == GameSwitch.Progression,
            "disable applies"
        );
        f.Progression(f.Cochran, false);
        editor.Undo();
        Assert(
            !f.Cochran.Active
                && f.Reads(f.Cochran)
                && f.Warned(f.Cochran) == GameSwitch.None
                && !f.World.Diverted(f.Cochran),
            "Undo while off leaves off without warning"
        );
        f.Progression(f.Cochran, true);
        Assert(f.Cochran.Active, "Undo returns to progression");
        editor.Redo();
        Assert(!f.Cochran.Active && f.Warned(f.Cochran) == GameSwitch.Progression, "Redo holds off");
        f.Progression(f.Cochran, false);
        f.Progression(f.Cochran, true);
        Assert(!f.Cochran.Active, "Redo blocks progression");
        editor.Undo();
        Assert(f.Cochran.Active && f.Warned(f.Cochran) == GameSwitch.None, "Undo while on switches on");
        editor.Redo();
        Assert(
            editor.Save() == null
                && (bool?)
                    NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value[
                        "active"
                    ] == false,
            "Save writes disable"
        );
        var fresh = new Stations();
        fresh.Progression(fresh.Cochran, false);
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && !fresh.Cochran.Active
                && fresh.Warned(fresh.Cochran) == GameSwitch.Progression,
            "reload holds disable"
        );
        fresh.Progression(fresh.Cochran, true);
        Assert(!fresh.Cochran.Active, "reload blocks progression");
        fresh.Progression(fresh.Alarka, false);
        fresh.Progression(fresh.Alarka, true);
        Assert(fresh.Alarka.Active, "control follows progression");
    }

    sealed class StandIn
    {
        public bool Active;
        public Action<bool>? Changed;
    }

    sealed class SwitchHost : IGameSwitchHost
    {
        public readonly List<KeyValuePair<IList, GameSwitch>> Lists = new List<KeyValuePair<IList, GameSwitch>>();

        sealed class Diversion
        {
            internal required StandIn StandIn;
            internal required IReadOnlyList<KeyValuePair<IList, int>> Slots;
            internal GameSwitch Kinds;
        }

        readonly Dictionary<object, Diversion> diversions = new Dictionary<object, Diversion>();
        readonly Func<object, bool> active;
        readonly Action<object, bool> set;
        public readonly GameSwitchActivity Activity;

        public SwitchHost(Func<object, bool> active, Action<object, bool> set)
        {
            this.active = active;
            this.set = set;
            Activity = new GameSwitchActivity(this, new FakeGroupWorld().Culling);
        }

        public IList Name(GameSwitch kind, params object[] nodes)
        {
            IList list = kind == GameSwitch.MapFeature ? (IList)nodes.ToArray() : new List<object>(nodes);
            Lists.Add(new KeyValuePair<IList, GameSwitch>(list, kind));
            return list;
        }

        public void Name(object node, GameSwitch kind) => Name(kind, node);

        public GameSwitch Switches(object node)
        {
            var kinds = diversions.TryGetValue(node, out var diversion) ? diversion.Kinds : GameSwitch.None;
            foreach (var list in Lists)
                if (list.Key.Cast<object>().Any(item => ReferenceEquals(item, node)))
                    kinds |= list.Value;
            return kinds;
        }

        public bool Active(object node) => active(node);

        public void Divert(object node, bool choice, Action<bool> report)
        {
            var standIn = new StandIn { Active = choice };
            var slots = SwitchSlots.Divert(Lists, node, standIn, out var kinds);
            standIn.Changed = report;
            diversions[node] = new Diversion
            {
                StandIn = standIn,
                Slots = slots,
                Kinds = kinds,
            };
        }

        public void Restore(object node)
        {
            if (!diversions.TryGetValue(node, out var diversion))
                return;
            diversions.Remove(node);
            SwitchSlots.Restore(diversion.Slots, node, diversion.StandIn);
        }

        public void SetActive(object node, bool value) => set(node, value);

        public bool Alive(object node) => node != null;

        public bool Diverted(object node) => diversions.ContainsKey(node);

        public bool Listed(object node) =>
            Lists.Any(list => list.Key.Cast<object>().Any(item => ReferenceEquals(item, node)));

        public void Write(IList list, bool value)
        {
            foreach (var item in list.Cast<object>().ToArray())
            {
                if (item is StandIn standIn)
                {
                    if (standIn.Active != value)
                    {
                        standIn.Active = value;
                        NotNull(standIn.Changed)(value);
                    }
                }
                else
                    set(item, value);
            }
        }

        public void Write(object node, bool value)
        {
            var standIn = diversions.TryGetValue(node, out var diversion) ? diversion.StandIn : null;
            foreach (
                var list in Lists
                    .Where(l =>
                        l.Key.Cast<object>()
                            .Any(item =>
                                ReferenceEquals(item, node) || (standIn != null && ReferenceEquals(item, standIn))
                            )
                    )
                    .ToArray()
            )
                Write(list.Key, value);
        }
    }

    sealed class SwitchedIcon
    {
        public double[] Position = { 0, 0, 0 };
        public bool Active = true;
    }

    sealed class IconWorld : FakeTargetWorld<MapIconObservation>
    {
        public readonly HashSet<object> Registered = new HashSet<object>();
        public readonly SwitchHost Switches;

        public IconWorld()
        {
            Switches = new SwitchHost(node => ((SwitchedIcon)node).Active, Own);
        }

        void Own(object node, bool active)
        {
            var icon = (SwitchedIcon)node;
            icon.Active = active;
            if (active)
                Registered.Add(icon);
            else
                Registered.Remove(icon);
        }

        public override MapIconObservation Observe(object target)
        {
            var icon = (SwitchedIcon)target;
            return new MapIconObservation(
                new ObjectState(
                    new Placement((double[])icon.Position.Clone(), new double[] { 0, 0, 0, 1 }),
                    Switches.Activity.ReadActivity(icon, icon.Active, false)
                ),
                icon.Active,
                "Station Icons",
                Registered.Contains(icon)
            );
        }

        protected override void ApplyPlacement(object target, Placement placement) =>
            ((SwitchedIcon)target).Position = (double[])placement.Position.Clone();

        protected override void ApplyActive(object target, bool active)
        {
            if (!Switches.Activity.SetActivity(target, active, false))
                Own(target, active);
        }
    }

    static TargetIdentity IconId(string path) =>
        new TargetIdentity(SceneName, path, StationMapIconRules.Component, StationMapIconRules.Structure);

    static IconWorld IconFixture(out SwitchedIcon cochran, out SwitchedIcon alarka, out PatchEngine engine)
    {
        var world = new IconWorld();
        cochran = new SwitchedIcon { Position = new[] { 4200.0, 0, 1500 } };
        alarka = new SwitchedIcon { Position = new[] { 4800.0, 0, 1700 } };
        world.Objects[CochranIcon] = new List<object> { cochran };
        world.Objects[AlarkaIcon] = new List<object> { alarka };
        world.Registered.Add(cochran);
        world.Registered.Add(alarka);
        world.Switches.Name(GameSwitch.Progression, cochran);
        world.Switches.Name(GameSwitch.Progression, alarka);
        var scene = new SceneCapabilities(() => world.MapIds, null);
        scene.Add(new StationMapIconScene(world));
        engine = new PatchEngine(scene);
        return world;
    }

    static void StationMapIconHoldsThroughProgression()
    {
        var w = IconFixture(out var icon, out var control, out var e);
        var store = new Store();
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(e, editor, store);
        editor.Session = session;
        var outcome = session.Edit(IconId(CochranIcon), null, false);
        Assert(
            outcome.Applied
                && !icon.Active
                && !w.Registered.Contains(icon)
                && w.Switches.Activity.HeldAgainst(icon) == GameSwitch.Progression,
            "The icon's disable applies with its warning: " + outcome.Error
        );
        Assert(
            !w.Switches.Listed(icon) && w.Switches.Diverted(icon),
            "While the disable holds, the controller's list names the stand-in instead of the icon"
        );
        w.Switches.Write(icon, true);
        Assert(
            !icon.Active && !w.Registered.Contains(icon),
            "Progression does not put the disabled icon back on the map"
        );
        w.Switches.Write(control, false);
        Assert(!control.Active && !w.Registered.Contains(control), "The unedited icon follows progression off the map");
        w.Switches.Write(control, true);
        Assert(
            control.Active
                && w.Registered.Contains(control)
                && w.Switches.Activity.HeldAgainst(control) == GameSwitch.None,
            "The unedited icon follows progression onto the map, without a warning"
        );
        w.Switches.Write(icon, false);
        editor.Undo();
        Assert(
            !icon.Active
                && w.Switches.Activity.HeldAgainst(icon) == GameSwitch.None
                && !w.Switches.Diverted(icon)
                && w.Switches.Listed(icon),
            "Undo while progression hides the icon leaves it off, without a warning, and the list names the icon again"
        );
        w.Switches.Write(icon, true);
        Assert(icon.Active && w.Registered.Contains(icon), "After Undo progression puts the icon on the map");
        editor.Redo();
        Assert(
            !icon.Active
                && !w.Registered.Contains(icon)
                && w.Switches.Activity.HeldAgainst(icon) == GameSwitch.Progression,
            "Redo holds the icon off the map with the warning"
        );
        Assert(editor.Save() == null, "Save succeeds");
        var fresh = IconFixture(out var reloaded, out var freshControl, out var freshEngine);
        Assert(
            freshEngine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied) && !reloaded.Active,
            "The reloaded world applies the icon's disable"
        );
        fresh.Switches.Write(reloaded, false);
        fresh.Switches.Write(reloaded, true);
        Assert(
            !reloaded.Active && !fresh.Registered.Contains(reloaded),
            "Progression after the reload does not put the disabled icon on the map"
        );
        outcome = new PatchEditingSession(
            freshEngine,
            new NativeMapEditor(),
            new Store { Patch = store.Patch, Info = store.Info }
        ).Remove(IconId(CochranIcon));
        Assert(
            outcome.Applied
                && reloaded.Active
                && fresh.Registered.Contains(reloaded)
                && !fresh.Switches.Diverted(reloaded)
                && fresh.Switches.Listed(reloaded),
            "Remove modification returns the icon to progression's current choice: " + outcome.Error
        );
    }

    sealed class SwitchedMarkerWorld : FakeMarkerWorld
    {
        public readonly SwitchHost Switches;

        public SwitchedMarkerWorld()
        {
            Switches = new SwitchHost(node => base.Active(node), (node, value) => base.SetActive(node, value));
        }

        bool Follower(object target) => GroupActivity(target) != null;

        public override bool Active(object target) =>
            Switches.Activity.ReadActivity(target, base.Active(target), Follower(target));

        public override void SetActive(object target, bool active)
        {
            if (!Switches.Activity.SetActivity(target, active, Follower(target)))
                base.SetActive(target, active);
        }

        public override void HoldDisabled(object target, bool hold)
        {
            base.HoldDisabled(target, hold);
            Switches.Activity.HoldFollower(target, hold);
        }
    }

    static TargetIdentity MarkerId(string path) =>
        new TargetIdentity(SceneName, path, "Track.TrackMarker", TrackMarkerScene.Structure);

    static SwitchedMarkerWorld MarkerFixture(
        out FakeMarker sylva,
        out FakeMarker andrews,
        out IList signals,
        out PatchEngine engine,
        bool followers = false
    )
    {
        var world = new SwitchedMarkerWorld();
        sylva = new FakeMarker
        {
            Id = "Mctcs",
            Segment = "S9sc",
            End = "a",
            Distance = 40,
            Active = false,
        };
        andrews = new FakeMarker
        {
            Id = "Mctca",
            Segment = "Sjdl",
            End = "b",
            Distance = 20,
            Active = false,
        };
        world.Objects[Sylva] = new List<object> { sylva };
        world.Objects[Andrews] = new List<object> { andrews };
        world.Relative(sylva);
        world.Relative(andrews);
        if (followers)
        {
            world.LoadFollower(sylva);
            world.LoadFollower(andrews);
            world.SetActive(sylva, false);
            world.SetActive(andrews, false);
            world.Mutations = 0;
        }
        else
        {
            world.Load(sylva);
            world.Load(andrews);
        }
        signals = world.Switches.Name(GameSwitch.MapFeature, sylva, andrews);
        var scene = new SceneCapabilities(() => world.MapIds, null);
        scene.Add(new TrackMarkerScene(world, Capability.Unchecked));
        engine = new PatchEngine(scene);
        return world;
    }

    static void TrackMarkerHoldsThroughTheMapFeature()
    {
        var w = MarkerFixture(out var sign, out var control, out var signals, out var e);
        var store = new Store();
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(e, editor, store);
        editor.Session = session;
        Assert(
            session.Edit(MarkerId(Sylva), null, false).Applied
                && !sign.Active
                && w.Switches.Activity.HeldAgainst(sign) == GameSwitch.MapFeature
                && ReferenceEquals(signals[1], control)
                && signals[0] is StandIn,
            "sign disable diverts stand-in"
        );
        w.Switches.Write(signals, true);
        Assert(
            !sign.Active
                && w.Registrations(sign).Count == 0
                && control.Active
                && w.Registrations(control).Count == 1
                && w.Switches.Activity.HeldAgainst(control) == GameSwitch.None,
            "unlock activates control only"
        );
        editor.Undo();
        Assert(
            sign.Active
                && w.Registrations(sign).Count == 1
                && w.Switches.Activity.HeldAgainst(sign) == GameSwitch.None
                && ReferenceEquals(signals[0], sign),
            "Undo restores unlocked state"
        );
        editor.Redo();
        Assert(
            !sign.Active
                && w.Registrations(sign).Count == 0
                && w.Switches.Activity.HeldAgainst(sign) == GameSwitch.MapFeature,
            "Redo holds sign off"
        );
        w.Switches.Write(signals, false);
        w.Switches.Write(signals, true);
        Assert(!sign.Active && editor.Save() == null, "later unlock keeps off and saves");
        var fresh = MarkerFixture(out var reloaded, out var freshControl, out var freshSignals, out var freshEngine);
        Assert(
            freshEngine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied) && !reloaded.Active,
            "reload disables sign"
        );
        fresh.Switches.Write(freshSignals, true);
        Assert(
            !reloaded.Active && fresh.Registrations(reloaded).Count == 0 && freshControl.Active,
            "reload unlock skips disabled sign"
        );
        var cleared = new PatchEditingSession(
            freshEngine,
            new NativeMapEditor(),
            new Store { Patch = store.Patch, Info = store.Info }
        ).ClearActivity(MarkerId(Sylva));
        Assert(
            cleared.Applied
                && reloaded.Active
                && fresh.Registrations(reloaded).Count == 1
                && !fresh.Switches.Diverted(reloaded),
            "ClearActivity returns sign to unlocked feature"
        );
    }

    static void FollowerHoldsAgainstGroupAndMapFeature()
    {
        var w = MarkerFixture(out var sign, out var control, out var signals, out var e, followers: true);
        w.Switches.Write(signals, true);
        Assert(sign.Active && control.Active, "both followers start active");
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(e, editor, new Store());
        editor.Session = session;
        Assert(
            session.Edit(MarkerId(Sylva), null, false).Applied
                && !sign.Active
                && sign.Held
                && w.Switches.Activity.HeldAgainst(sign) == GameSwitch.MapFeature,
            "follower disable holds both"
        );
        w.Switches.Write(signals, false);
        w.Switches.Write(signals, true);
        w.SetGroupEnabled("ela", false);
        w.SetGroupEnabled("ela", true);
        var enabled = session.Edit(MarkerId(Sylva), null, true);
        Assert(
            !sign.Active
                && w.Registrations(sign).Count == 0
                && !enabled.Applied
                && enabled.Failure == FailureKind.Refused,
            "switches keep off and enable refused: " + enabled.Failure + " / " + enabled.Error
        );
        Assert(
            session.ClearActivity(MarkerId(Sylva)).Applied
                && !sign.Held
                && !w.Switches.Diverted(sign)
                && sign.Active
                && w.Registrations(sign).Count == 1
                && ReferenceEquals(signals[0], sign),
            "ClearActivity releases both holds"
        );
        w.Switches.Write(signals, false);
        Assert(!sign.Active, "feature drives released follower");
        editor.Undo();
        Assert(!sign.Active && sign.Held && w.Switches.Diverted(sign), "Undo holds again");
        editor.Redo();
        Assert(!sign.Held && !w.Switches.Diverted(sign), "Redo releases again");
    }

    static void DisableThatCannotHoldIsRefused()
    {
        void Refuses(PatchEngine engine, string doc, string id, Func<bool> unchanged, string what, RefusalCode code)
        {
            var outcome = engine.Apply(doc).Outcomes[id];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && unchanged(),
                what + " refuses disable before mutation"
            );
            Assert(outcome.RefusalCode == code, what + " keeps the refusal code " + code + ": " + outcome.RefusalCode);
        }

        var plain = new FakeMarkerWorld { DisableRefused = GameSwitchActivity.UnsharedRefusalDetail };
        var plainSign = new FakeMarker
        {
            Id = "Mctcs",
            Segment = "S9sc",
            End = "a",
            Distance = 40,
        };
        plain.Objects[Sylva] = new List<object> { plainSign };
        plain.Load(plainSign);
        plain.Relative(plainSign);
        var plainScene = new SceneCapabilities(() => plain.MapIds, null);
        plainScene.Add(new TrackMarkerScene(plain, Capability.Unchecked));
        Refuses(
            new PatchEngine(plainScene),
            Doc(Mod("hide", Sylva, false, "Track.TrackMarker", TrackMarkerScene.Structure)),
            "hide",
            () => plain.Mutations == 0 && plainSign.Active && plain.Registrations(plainSign).Count == 1,
            "plain marker",
            RefusalCode.SharedActivity
        );

        var icons = IconFixture(out var icon, out _, out var iconEngine);
        icons.DisableRefused = GameSwitchActivity.UnsharedRefusalDetail;
        Refuses(
            iconEngine,
            Doc(Mod("hide", CochranIcon, false, StationMapIconRules.Component, StationMapIconRules.Structure)),
            "hide",
            () => icons.Mutations == 0 && icon.Active && !icons.Switches.Diverted(icon),
            "icon",
            RefusalCode.SharedActivity
        );
        Assert(
            iconEngine
                .Apply(
                    Doc(Mod("show", CochranIcon, true, StationMapIconRules.Component, StationMapIconRules.Structure))
                )
                .Outcomes["show"]
                .Applied,
            "icon enable applies"
        );

        var markers = MarkerFixture(out var sign, out _, out _, out var markerEngine);
        markers.DisableRefused = new Refusal(RefusalCode.MapFeatureUnread, "The map feature members can't be read");
        Refuses(
            markerEngine,
            Doc(Mod("hide", Sylva, false, "Track.TrackMarker", TrackMarkerScene.Structure)),
            "hide",
            () => markers.Mutations == 0 && !markers.Switches.Diverted(sign),
            "map-feature marker",
            RefusalCode.MapFeatureUnread
        );

        var f = new Stations();
        f.World.DisableRefused = GameSwitchActivity.ProgressionMembersRefusalDetail;
        Refuses(
            f.Engine,
            Doc(Mod("hide", Cochran, false)),
            "hide",
            () => f.World.Mutations == 0 && f.Cochran.Active && !f.World.Diverted(f.Cochran),
            "station group",
            RefusalCode.ProgressionUnread
        );
        var editor = new NativeMapEditor();
        var store = new Store();
        var session = new PatchEditingSession(f.Engine, editor, store);
        editor.Session = session;
        var editOut = session.Edit(GroupId(Cochran), null, false);
        Assert(
            !editOut.Applied && editOut.Failure == FailureKind.Refused && store.Patch == null && !editor.IsDirty,
            "editing refused disable writes nothing"
        );
    }

    sealed class FailingList : ArrayList
    {
        public int FailAt = -1;

        public FailingList(params object[] items)
            : base(items) { }

        public override object? this[int index]
        {
            get => base[index];
            set
            {
                if (index == FailAt)
                    throw new InvalidOperationException("list write injected");
                base[index] = value;
            }
        }
    }

    static void FailedDiversionLeavesNothingBehind()
    {
        var node = new object();
        var standIn = new object();
        var list = new List<object> { node, "other" };
        var array = new object[] { "x", node };
        var failing = new FailingList(node) { FailAt = 0 };
        var lists = new[]
        {
            new KeyValuePair<IList, GameSwitch>(list, GameSwitch.Progression),
            new KeyValuePair<IList, GameSwitch>(array, GameSwitch.MapFeature),
            new KeyValuePair<IList, GameSwitch>(failing, GameSwitch.MapFeature),
        };
        var thrown = false;
        try
        {
            SwitchSlots.Divert(lists, node, standIn, out _);
        }
        catch (InvalidOperationException)
        {
            thrown = true;
        }
        Assert(
            thrown
                && ReferenceEquals(list[0], node)
                && ReferenceEquals(array[1], node)
                && ReferenceEquals(failing[0], node),
            "failed diversion rolls back slots"
        );
        failing.FailAt = -1;
        var slots = SwitchSlots.Divert(lists, node, standIn, out var kinds);
        Assert(
            slots.Count == 3
                && kinds == (GameSwitch.Progression | GameSwitch.MapFeature)
                && ReferenceEquals(list[0], standIn)
                && ReferenceEquals(array[1], standIn),
            "diversion updates slots"
        );
        Assert(
            SwitchSlots.Restore(slots, node, standIn)
                && ReferenceEquals(list[0], node)
                && ReferenceEquals(array[1], node)
                && ReferenceEquals(failing[0], node),
            "Restore returns slots"
        );

        var w = IconFixture(out var icon, out _, out var e);
        var broken = new FailingList(icon) { FailAt = 0 };
        w.Switches.Lists.Add(new KeyValuePair<IList, GameSwitch>(broken, GameSwitch.MapFeature));
        var outcome = e.Apply(
            Doc(Mod("hide-icon", CochranIcon, false, StationMapIconRules.Component, StationMapIconRules.Structure))
        ).Outcomes["hide-icon"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && !w.Switches.Diverted(icon)
                && !w.Switches.Activity.Held(icon)
                && w.Switches.Activity.Effective(icon) == null
                && w.Switches.Listed(icon)
                && icon.Active,
            "failed diversion leaves no hold or slot: " + outcome.Failure + " / " + outcome.Error
        );
        w.Switches.Write(icon, false);
        Assert(!icon.Active, "switch still sets icon");
        broken.FailAt = -1;
        var next = new SceneCapabilities(() => w.MapIds, null);
        next.Add(new StationMapIconScene(w));
        Assert(
            new PatchEngine(next)
                .Apply(
                    Doc(
                        Mod(
                            "hide-icon",
                            CochranIcon,
                            false,
                            StationMapIconRules.Component,
                            StationMapIconRules.Structure
                        )
                    )
                )
                .Outcomes["hide-icon"]
                .Applied
                && w.Switches.Diverted(icon)
                && !w.Switches.Listed(icon),
            "later load diverts"
        );
    }

    static void FailureRestoresTheDiversion()
    {
        var f = new Stations();
        f.World.ThrowAfterPlacement = true;
        var outcome = f.Engine.Apply(Doc(MoveAndHide("hide-move", Cochran))).Outcomes["hide-move"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && f.Cochran.Active
                && !f.World.Diverted(f.Cochran)
                && f.Warned(f.Cochran) == GameSwitch.None,
            "failed disable restores diversion"
        );
        f.Progression(f.Cochran, false);
        Assert(!f.Cochran.Active, "progression drives restored group");

        var held = new Stations();
        held.Engine.Apply(Doc(Mod("hide-cochran", Cochran, false)));
        held.World.ThrowAfterPlacement = true;
        outcome = held.Engine.Apply(Doc(MoveAndShow("show-move", Cochran))).Outcomes["show-move"];
        held.Progression(held.Cochran, true);
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && !held.Cochran.Active
                && held.World.Diverted(held.Cochran)
                && held.Warned(held.Cochran) == GameSwitch.Progression,
            "failed enable restores hold"
        );

        var stuck = new Stations();
        stuck.World.LeavePartBehind = stuck.World.KeepPartBehind = true;
        outcome = stuck.Engine.Apply(Doc(MoveAndHide("hide-move", Cochran))).Outcomes["hide-move"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.IncompleteCleanup
                && stuck.Cochran.Active == stuck.Reads(stuck.Cochran)
                && stuck.Warned(stuck.Cochran) == GameSwitch.None,
            "incomplete cleanup reported without hold"
        );
        stuck.World.LeavePartBehind = stuck.World.KeepPartBehind = false;
        var mutations = stuck.World.Mutations;
        var retry = stuck.Engine.Apply(Doc(Mod("again", Cochran, false))).Outcomes["again"];
        Assert(
            !retry.Applied
                && retry.Failure == FailureKind.Blocked
                && stuck.World.Mutations == mutations
                && !stuck.World.Diverted(stuck.Cochran),
            "retry blocked without mutation"
        );
    }

    static string MoveAndHide(string id, string path) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\""
        + SceneName
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + SceneObjects.ComponentType
        + "\",\"structure\":\""
        + SceneObjects.Structure
        + "\"},\"placement\":{\"mode\":\"fixed\",\"position\":[4300,600,1500],\"rotation\":[0,0,0,1]},\"active\":false,\"dependsOn\":[]}";

    static string MoveAndShow(string id, string path) =>
        MoveAndHide(id, path).Replace("\"active\":false", "\"active\":true");
}
