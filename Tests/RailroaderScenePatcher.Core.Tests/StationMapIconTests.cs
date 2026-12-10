// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Station map icons: the map icons below World/Map Labels/Station Icons form the Station map icon family, each with
// physical placement and Enabled. Controlled hierarchies follow the Railroader 0.6.3 scene: the Station Icons holder
// holds one object per station with a UI.Map.MapIcon, an image and a box collider; map labels stand beside it.
static class StationMapIconTests {
    const string SceneName = "level4", IconsPath = StationMapIconRules.IconsPath, Bryson = IconsPath + "/Bryson", Cochran = IconsPath + "/Cochran", Whittier = IconsPath + "/Whittier";
    static Node Icon(string name) => new Node(name, new Node("Text").With("TMPro.TextMeshProUGUI")).With(StationMapIconRules.Component, "UnityEngine.Canvas", "UnityEngine.UI.Image", "UnityEngine.BoxCollider").Solid().Family();
    internal static Node World() => new Node("World",
        new Node("Map Labels", new Node("Bryson").With("UI.Map.MapLabel").Solid(), new Node("Station Icons", Icon("Bryson"), Icon("Cochran"), Icon("Whittier"))),
        Node.Scenery(new Node("Bryson", new Node("Bryson House Track", new Node("Platform").Solid())))).With(SceneObjectRules.WorldTransformer);

    public static void Run() {
        GroundMaskTests.HeldMaskFollowsItsHolder("Station map icon", masks => { var icons = new Icons(); return (icons.BrysonIcon, new StationMapIconScene(icons.World, Capability.Unchecked, masks)); }, Doc(Mod("move-icon", Bryson, BrysonTarget)));
        InventoryListsEveryStationMapIconOnce();
        OnlyStationIconsAreListed();
        IconEditsApplyRepeatAndRestore();
        AStationMapIconCanBeDuplicated();
        TheMapIconShowsAtItsPlaceWhileSelected();
        TheMapIconIsTheGhostWhilePlacing();
        Console.WriteLine("PASS: station map icons");
    }

    // The Station Icons holder is no group: its icons keep their own family, each once. The map label
    // beside it stays out, and nothing in the holder is inspection only.
    static void InventoryListsEveryStationMapIconOnce() {
        var verdicts = SceneObjectRules.Classify(World());
        Assert(!verdicts.Any(v => v.Path == IconsPath), "The Station Icons scene object that only holds other groups has no verdict of its own: " + String.Join(", ", verdicts.Where(v => v.Path == IconsPath).Select(v => v.Disposition + " " + v.Reason)));
        foreach (var path in new[] { Bryson, Cochran, Whittier }) {
            var found = verdicts.Where(v => v.Path == path).ToArray();
            Assert(found.Length == 1 && found[0].Disposition == GroupDisposition.ExistingFamily, path + " keeps its family once: " + String.Join(", ", found.Select(v => v.Disposition + " " + v.Reason)));
        }
        Assert(verdicts.Single(v => v.Path == "World/Map Labels/Bryson").Disposition == GroupDisposition.NotListed, "A map label stays out");
        Assert(!verdicts.Any(v => v.Disposition == GroupDisposition.InspectionOnly), "Nothing is inspection only: " + String.Join(", ", verdicts.Where(v => v.Disposition == GroupDisposition.InspectionOnly).Select(v => v.Path)));

    }

    // Only map icons below the Station Icons holder are station map icons; the capability resolves no other target.
    static void OnlyStationIconsAreListed() {
        var cases = new[] {
            (Icon: Icon("Renamed station"), World: true, Signal: false, Runtime: false, Listed: true),
            (Icon: Icon("Deep icon"), World: true, Signal: false, Runtime: true, Listed: false),
            (Icon: Icon("Runtime icon"), World: false, Signal: false, Runtime: false, Listed: false),
            (Icon: Icon("Renamed indicator"), World: true, Signal: true, Runtime: false, Listed: false),
            (Icon: new Node("No canvas").With(StationMapIconRules.Component), World: true, Signal: false, Runtime: false, Listed: false),
        };
        foreach (var item in cases) {
            item.Icon.Serialized = !item.Runtime;
            var holder = new Node("Renamed holder", item.Icon);
            if (item.Signal) holder.With("Track.Signals.CTCSwitchMonitor");
            var root = new Node("Renamed root", holder);
            if (item.World) root.With(SceneObjectRules.WorldTransformer);
            _ = root.Children;
            _ = holder.Children;
            Assert(SceneObjectRules.StationIcon(item.Icon) == item.Listed, item.Icon.Name);
        }
        var f = new Icons();
        Assert(f.Scene.Resolve(Id(Bryson)).Count == 1, "A station map icon resolves");
        Assert(f.Scene.Resolve(new TargetIdentity(SceneName, Bryson, SceneObjects.ComponentType, SceneObjects.Structure)).Count == 0
            && f.Scene.Resolve(new TargetIdentity(SceneName, Bryson, StationMapIconRules.Component, ChildObjects.Structure)).Count == 0, "Another component or structure does not resolve");
        // A group elsewhere that holds a map icon is not moved as a whole, without a ticket.
        var held = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Depot", new Node("Icon").With(StationMapIconRules.Component), new Node("Shell").Solid())))))
            .Single(v => v.Path == "World/Large Scenery/Town/Depot");
        Assert(held.Disposition == GroupDisposition.InspectionOnly && ObjectOperations.GroupInspectionOnlyRefusal(held, SceneObjectRules.Family)?.Code == RefusalCode.MapIcon, "A group with a map icon elsewhere is inspection only with MapIcon");
        var spot = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Depot", new Node("Click").With("Model.StationAgent"), new Node("Shell").Solid())))))
            .Single(v => v.Path == "World/Large Scenery/Town/Depot");
        Assert(spot.Disposition == GroupDisposition.InspectionOnly && ObjectOperations.GroupInspectionOnlyRefusal(spot, SceneObjectRules.Family)?.Code == RefusalCode.StationClickSpots,
            "A group with a station click spot is inspection only with StationClickSpots");
        Assert(ObjectOperations.InspectionOnlyRefusal(StationMapIconRules.Family, true) == null, "A station map icon is a supported kind");
    }

    // One station map icon in the controlled world: its placement in scene coordinates, its activity, the object it
    // stands in and whether that object is active.
    internal sealed class FakeIcon { public double[] Position = { 0, 0, 0 }, Rotation = { 0, 0, 0, 1 }; public bool Active = true, ParentActive = true; public object Parent = "Station Icons"; }
    // The game's side: the origin offset between scene and map coordinates, the map's icon registry, and injected faults.
    internal sealed class IconWorld : FakeTargetWorld<MapIconObservation> {
        public readonly HashSet<object> Registered = new HashSet<object>();
        public bool MapPresent = true, DropRegistration;
        public IconWorld() { RequiredScene = SceneName; }
        public override MapIconObservation Observe(object target) {
            var icon = (FakeIcon)target;
            return new MapIconObservation(new ObjectState(new Placement(ToMap(icon.Position), (double[])icon.Rotation.Clone()), icon.Active),
                icon.Active && icon.ParentActive, icon.Parent, MapPresent ? Registered.Contains(icon) : (bool?)null);
        }
        protected override void ApplyPlacement(object target, Placement placement) {
            var icon = (FakeIcon)target;
            icon.Position = ToScene(placement.Position); icon.Rotation = (double[])placement.Rotation.Clone();
        }
        // The icon registers with the map when it becomes active with its parents and leaves it when it is disabled.
        protected override void ApplyActive(object target, bool active) {
            var icon = (FakeIcon)target; icon.Active = active;
            if (!MapPresent) return;
            if (active && icon.ParentActive && !DropRegistration) Registered.Add(icon); else Registered.Remove(icon);
        }
    }
    // What builds a mod object in the controlled icon world: a new icon in the same holder, which registers with the
    // map as an icon does when it becomes active. No station names it and no switch of the game holds it.
    sealed class IconBuilder : IModObjectScene {
        readonly IconWorld world;
        public IconBuilder(IconWorld world) { this.world = world; }
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            if (world.Objects.ContainsKey(identity.Path)) throw new InvalidOperationException(ModObjects.Taken);
            var made = new FakeIcon { Position = world.ToScene(placement.Position), Rotation = (double[])placement.Rotation.Clone(), Parent = ((FakeIcon)source).Parent };
            world.Add(identity.Path, made); world.Registered.Add(made);
            return made;
        }
        public void Remove(object modObject) { foreach (var pair in world.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) world.Objects.Remove(pair.Key); world.Registered.Remove(modObject); }
    }
    static void AStationMapIconCanBeDuplicated() {
        var f = new Icons(); f.Capabilities.ModObjectWorld = new IconBuilder(f.World);
        var made = ModObjects.Path(Bryson, "author/pack", "mod-object-bryson");
        var sourceJson = "\"source\":{\"scene\":\"" + SceneName + "\",\"path\":\"" + Bryson + "\",\"component\":\"" + StationMapIconRules.Component + "\",\"structure\":\"" + StationMapIconRules.Structure + "\"}";
        var doc = Doc(Mod("mod-object-bryson", made, CochranTarget, extra: sourceJson));
        Assert(f.Engine.Apply(doc, "author/pack").Outcomes["mod-object-bryson"].Applied, "The duplicated icon applies");
        var icon = (FakeIcon)f.World.Objects[made].Single();
        Assert(Near(f.At(icon), CochranTarget) && f.World.Registered.Contains(icon), "The duplicated icon stands at its placement and the map shows it");
        Assert(Near(f.At(f.BrysonIcon), BrysonSerialized) && f.World.Registered.Contains(f.BrysonIcon), "The source icon stays as it is");
        Assert(f.Scene.Resolve(Id(made)).Count == 1 && !ScenePlaces.SourcesOf(made, new[] { CochranTarget[0], CochranTarget[2] }).Any(), "It is a station map icon that names no place and no station");
        var session = new PatchEditingSession(f.Engine, new NativeMapEditor(), new Store { Patch = doc }, LoadedMod.PatcherId, "author/pack");
        Assert(session.Edit(Id(made), null, false).Applied && !icon.Active && !f.World.Registered.Contains(icon), "A duplicated icon is disabled like any station map icon");
        Assert(session.Remove(Id(made)).Applied && !f.World.Objects.ContainsKey(made) && f.World.Registered.Contains(f.BrysonIcon), "Remove modification removes the duplicated icon and leaves the source");
    }
    static readonly ScreenRect View = new ScreenRect(0, 0, 2560, 1440);
    static Func<IReadOnlyList<double>, ClipPoint> CameraAt(double x, double y, double z) =>
        p => new ClipPoint((p[0] - x) * View.Height / View.Width, p[1] - y, p[2] - z - 0.6, p[2] - z);
    static bool At(ScreenRect? rect, double left, double top, double right, double bottom) =>
        rect.HasValue && Math.Abs(rect.Value.X - left) < .01 && Math.Abs(rect.Value.Y - top) < .01 && Math.Abs(rect.Value.Right - right) < .01 && Math.Abs(rect.Value.Bottom - bottom) < .01;
    static string Show(ScreenRect? rect) => rect.HasValue ? rect.Value.X + "," + rect.Value.Y + "-" + rect.Value.Right + "," + rect.Value.Bottom : "none";
    static SceneObservation Observed(Icons f, FakeIcon icon, string path) {
        var state = f.World.Observe(icon).Root;
        var placement = state.Placement ?? throw new InvalidOperationException("The fake has no placement");
        return new SceneObservation(icon, Id(path), StationMapIconRules.Family, state.Active != false, placement.Position, placement.Rotation, Array.Empty<ObservedBinding>(), new string[0], new string[0], StationMapIconRules.Operations);
    }

    static void TheMapIconShowsAtItsPlaceWhileSelected() {
        var f = new Icons();
        Assert(StationMapIconRules.ShowsMapIcon(Observed(f, f.BrysonIcon, Bryson)), "A selected station map icon shows the map's icon in the world");
        var group = new SceneObservation(new object(), new TargetIdentity(SceneName, "World/Large Scenery/Bryson", "UnityEngine.Transform", SceneObjects.Structure), SceneFamilies.SceneObject, true,
            new[] { 1000.0, 80, 400 }, Upright, Array.Empty<ObservedBinding>(), new string[0], new string[0], "Placement");
        Assert(!StationMapIconRules.ShowsMapIcon(group) && !StationMapIconRules.ShowsMapIcon(null), "A scene object shows no map icon");
        var eye = CameraAt(1000, 80, 300);
        Assert(At(StationMapIconRules.WorldIcon(eye(f.At(f.BrysonIcon)), View, 1), 1260, 700, 1300, 740), "Square icon centred on Bryson");
        Assert(At(StationMapIconRules.WorldIcon(eye(f.At(f.BrysonIcon)), View, 2), 1240, 700, 1320, 740), "Wide icon drawn 80x40");
        var session = new PatchEditingSession(f.Engine, new NativeMapEditor(), new Store(), LoadedMod.PatcherId, "author/pack");
        Assert(session.Edit(Id(Bryson), new Placement(BrysonTarget, Upright), null).Applied, "The Bryson icon moves");
        Assert(At(StationMapIconRules.WorldIcon(eye(f.At(f.BrysonIcon)), View, 1), 2385, 700, 2425, 740), "Icon follows move");
        Assert(session.Edit(Id(Bryson), null, false).Applied, "The Bryson icon is switched off");
        var off = Observed(f, f.BrysonIcon, Bryson);
        Assert(StationMapIconRules.ShowsMapIcon(off) && At(StationMapIconRules.WorldIcon(eye(off.Position), View, 1), 2385, 700, 2425, 740), "Switched-off icon still shows while selected");
        Assert(!f.BrysonIcon.Active && !f.World.Registered.Contains(f.BrysonIcon) && f.CochranIcon.Active && f.World.Registered.Contains(f.CochranIcon), "Showing icon leaves activity and registration untouched");
        Assert(StationMapIconRules.WorldIcon(CameraAt(1000, 80, 600)(f.At(f.BrysonIcon)), View, 1) == null, "An icon behind the camera is not drawn");
    }

    static void TheMapIconIsTheGhostWhilePlacing() {
        var f = new Icons();
        var duplicate = new DuplicateState();
        duplicate.Begin(Observed(f, f.BrysonIcon, Bryson));
        Assert(DuplicateState.Reason(duplicate.Source, new string[0]) == null, "A station map icon can be duplicated");
        duplicate.Place();
        Assert(duplicate.Tick(new FakePlacingPointer(new[] { 1600.0, 75, 900 }, pointer: new[] { 1280.0, 900 }), (from, placement) => throw new InvalidOperationException("nothing is clicked")) == null, "Moving the pointer places nothing");
        Assert(StationMapIconRules.ShowsMapIcon(duplicate.Source) && duplicate.Ghost != null, "The ghost of a duplicated station map icon is the map's icon");
        var ghost = StationMapIconRules.WorldIcon(CameraAt(1600, 75, 800)(duplicate.Ghost), View, 1);
        Assert(At(ghost, 1260, 700, 1300, 740), "The map's icon stands centred on the ground under the pointer: " + Show(ghost));
        Assert(f.World.Objects.Values.Sum(list => list.Count) == 2 && f.BrysonIcon.Active && f.World.Registered.Count == 2, "Nothing is built while the ghost is on the pointer");
        duplicate.Release();
        Assert(duplicate.Ghost == null, "Release takes the map's icon off the pointer");
    }
    internal sealed class Icons {
        public readonly IconWorld World = new IconWorld();
        public readonly FakeIcon BrysonIcon = new FakeIcon { Position = new[] { 900.0, 80, 400 } }, CochranIcon = new FakeIcon { Position = new[] { -300.0, 80, 1200 } };
        public readonly StationMapIconScene Scene;
        public readonly SceneCapabilities Capabilities;
        public readonly PatchEngine Engine;
        public Icons() {
            World.Add(Bryson, BrysonIcon); World.Add(Cochran, CochranIcon);
            World.Registered.Add(BrysonIcon); World.Registered.Add(CochranIcon);
            var scene = Capabilities = new SceneCapabilities(() => World.MapIds, null);
            scene.Add(Scene = new StationMapIconScene(World));
            Engine = new PatchEngine(scene);
        }
        public double[] At(FakeIcon icon) => (World.Observe(icon).Root.Placement ?? throw new InvalidOperationException("The fake has no placement")).Position.ToArray();
        public string Where() => "bryson=" + N(At(BrysonIcon)) + " active=" + BrysonIcon.Active + " registered=" + World.Registered.Contains(BrysonIcon) + "; cochran=" + N(At(CochranIcon)) + " active=" + CochranIcon.Active;
    }
    static string N(IEnumerable<double> values) => String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));
    static string Mod(string id, string path, double[] position = null, bool? active = null, string structure = StationMapIconRules.Structure, string extra = "") =>
        structure == null
            ? "\"" + id + "\":{\"target\":{\"scene\":\"" + SceneName + "\",\"path\":\"" + path + "\",\"component\":\"" + StationMapIconRules.Component + "\"}" +
              (position == null ? "" : "," + FixedPlacement(position)) + (active == null ? "" : ",\"active\":" + (active.Value ? "true" : "false")) + (String.IsNullOrEmpty(extra) ? "" : "," + extra) + ",\"dependsOn\":[]}"
            : SceneMod(id, SceneName, path, StationMapIconRules.Component, structure, position, active: active, extra: extra);
    static TargetIdentity Id(string path) => new TargetIdentity(SceneName, path, StationMapIconRules.Component, StationMapIconRules.Structure);
    static readonly double[] Upright = { 0, 0, 0, 1 }, BrysonSerialized = { 1000, 80, 400 }, CochranSerialized = { -200, 80, 1200 }, BrysonTarget = { 1250, 80, 460 }, CochranTarget = { -150, 80, 1320 };

    static void IconEditsApplyRepeatAndRestore() {
        var f = new Icons();
        var doc = Doc(Mod("move-bryson", Bryson, BrysonTarget), Mod("hide-cochran", Cochran, active: false));
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied), "The icon modifications apply");
        Assert(Near(f.At(f.BrysonIcon), BrysonTarget) && f.World.Registered.Contains(f.BrysonIcon), "Moved icon stands at its new place and stays registered");
        Assert(!f.CochranIcon.Active && !f.World.Registered.Contains(f.CochranIcon) && Near(f.At(f.CochranIcon), CochranSerialized), "Disabled icon leaves the map where it stands");
        var first = f.Where();
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && f.Where() == first, "Repeated application accumulates no offset");
        var shifted = new Icons(); shifted.World.Origin = 1010;
        Assert(shifted.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && N(shifted.At(shifted.BrysonIcon)) == N(BrysonTarget), "A load at another origin reaches the same map placement");
        var early = new Icons(); early.World.MapPresent = false;
        Assert(early.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && Near(early.At(early.BrysonIcon), BrysonTarget) && !early.CochranIcon.Active, "Icons apply before the map exists");
        var enabled = new Icons(); enabled.CochranIcon.Active = false; enabled.World.Registered.Remove(enabled.CochranIcon);
        Assert(enabled.Engine.Apply(Doc(Mod("show-cochran", Cochran, CochranTarget, true))).Outcomes.Values.All(o => o.Applied)
            && enabled.CochranIcon.Active && enabled.World.Registered.Contains(enabled.CochranIcon) && Near(enabled.At(enabled.CochranIcon), CochranTarget),
            "An enabled icon registers with the map at its new place");

        var dropped = new Icons(); dropped.CochranIcon.Active = false; dropped.World.Registered.Remove(dropped.CochranIcon); dropped.World.DropRegistration = true;
        var outcome = dropped.Engine.Apply(Doc(Mod("show-cochran", Cochran, CochranTarget, true))).Outcomes["show-cochran"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && !dropped.CochranIcon.Active && Near(dropped.At(dropped.CochranIcon), CochranSerialized),
            "Unregistered enabled icon fails verification and is restored");
    }
}
