// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

public interface IHierarchyNode
{
    string Name { get; }
    IHierarchyNode? Parent { get; }
    IReadOnlyList<string> Components { get; }
    bool Physical { get; }
    bool Serialized { get; }
    bool HasFamily { get; }
    bool LodLevel { get; }
    bool Animated { get; }
    bool DirectionalLight { get; }
    bool Collider { get; }
    bool PatcherOwned { get; }
    IHierarchyNode? Source { get; }
    IReadOnlyList<IHierarchyNode> ConstructionTargets { get; }
    string? MarkerId { get; }
    string? MarkerType { get; }
    string? SynchronizedText { get; }
    string? ShownText { get; }
    int? Layer { get; }
    IReadOnlyList<IHierarchyNode> Children { get; }
}

public enum PartDisposition
{
    Part,
    ExistingFamily,
    NotListed,
}

public enum UnlistedRule
{
    Other,
    RuntimeObject,
}

public enum PartRule
{
    None,
    Scope,
    RuntimeObject,
    Animated,
    Ambiguous,
    LodLevel,
    CullerOnly,
    NoPresence,
    CrossbuckModel,
}

public sealed class PartVerdict
{
    readonly SceneObjectRules.ScopeRule scope;

    internal PartVerdict(
        IHierarchyNode node,
        string path,
        string? groupPath,
        PartDisposition disposition,
        PartRule rule = PartRule.None,
        SceneObjectRules.ScopeRule scope = SceneObjectRules.ScopeRule.None
    )
    {
        Node = node;
        Path = path;
        GroupPath = groupPath;
        Disposition = disposition;
        Rule = rule;
        this.scope = scope;
    }

    public IHierarchyNode Node { get; }
    public string Path { get; }
    public string? GroupPath { get; }
    public PartDisposition Disposition { get; }
    public PartRule Rule { get; }
    public string? Reason =>
        Rule switch
        {
            PartRule.Scope => SceneObjectRules.ScopeText(scope),
            PartRule.RuntimeObject => SceneObjectRules.RuntimeObject,
            PartRule.Animated => SceneObjectRules.AnimatedParts,
            PartRule.Ambiguous => SceneObjectRules.AmbiguousParts,
            PartRule.LodLevel => SceneObjectRules.LodLevels,
            PartRule.CullerOnly => SceneObjectRules.CullerOnlyChildren,
            PartRule.NoPresence => SceneObjectRules.NoPhysicalPresence,
            PartRule.CrossbuckModel => SceneObjectRules.CrossbuckModels,
            _ => null,
        };
    public UnlistedRule? Unlisted =>
        Disposition != PartDisposition.NotListed ? null
        : Rule == PartRule.RuntimeObject
        || (Rule == PartRule.Scope && scope == SceneObjectRules.ScopeRule.RuntimeObject)
            ? UnlistedRule.RuntimeObject
        : UnlistedRule.Other;
    public bool Separate => Disposition != PartDisposition.NotListed && GroupPath == null;

    internal PartVerdict WithoutGroup() => new PartVerdict(Node, Path, null, Disposition, Rule, scope);
}

public readonly struct StaticBatchedRenderer(string name, IEnumerable<string> components)
{
    public string Name { get; } = name;
    public bool LakeSurface { get; } = components.Contains(SceneObjectRules.LakeSurface);
}

public enum BridgeKind
{
    None,
    Rail,
    Road,
}

public enum GroupDisposition
{
    Group,
    InspectionOnly,
    ExistingFamily,
    NotListed,
    GroupHolder,
}

public sealed class SceneObjectVerdict
{
    readonly bool runtimeObject;

    internal SceneObjectVerdict(
        IHierarchyNode node,
        string path,
        GroupDisposition disposition,
        string? reason = null,
        RefusalCode refusalCode = RefusalCode.None,
        bool runtimeObject = false
    )
    {
        Node = node;
        Path = path;
        Disposition = disposition;
        Reason = reason;
        RefusalCode = refusalCode;
        this.runtimeObject = runtimeObject;
    }

    public UnlistedRule? Unlisted =>
        Disposition is GroupDisposition.Group or GroupDisposition.InspectionOnly or GroupDisposition.ExistingFamily
            ? null
        : runtimeObject ? UnlistedRule.RuntimeObject
        : UnlistedRule.Other;
    public bool ReasonIsSentence => Disposition == GroupDisposition.InspectionOnly;
    public RefusalCode RefusalCode { get; }
    public IHierarchyNode Node { get; }
    public string Path { get; }
    public GroupDisposition Disposition { get; }
    public string? Reason { get; }
    public SceneCategory? Category { get; internal set; }
    public SceneKind? Kind { get; internal set; }
    public BridgeKind Bridge { get; internal set; }
    public bool Crossbuck { get; internal set; }
    public string? PadMarkerId { get; internal set; }
    public bool HoldsTrackMarkers { get; internal set; }
}

public enum SceneCategory
{
    Stations,
    Platform,
    Lights,
    Signs,
    GradeCrossing,
    Bridge,
    StorageDisplay,
    Water,
    IndustryProps,
    LoadingDocks,
    TracksideProps,
    OtherProps,
    Unclassified,
    TrackMarker,
    TrackSpan,
    SpawnPoint,
    StarterPlacement,
    StationMapIcon,
}

public enum SceneKind
{
    Depots,
    FlagStops,
    LampPosts,
    Spotlights,
    Mileposts,
    LocationSigns,
    StationSigns,
    YardLimitSigns,
    CtcSigns,
    SpeedSigns,
    TextSigns,
    PaintedSigns,
    WhistleSigns,
    OtherSigns,
    CrossingsWithSignals,
    CrossingsWithoutSignals,
    RailBridges,
    RoadBridges,
    LakeSurfaces,
    StoragePiles,
    LogPonds,
}

public static class SceneObjectKinds
{
    public static string Name(SceneKind kind) =>
        kind switch
        {
            SceneKind.Depots => "Depots",
            SceneKind.FlagStops => "Flag stops",
            SceneKind.LampPosts => "Lamp posts",
            SceneKind.Spotlights => "Spotlights",
            SceneKind.Mileposts => "Mileposts",
            SceneKind.LocationSigns => "Location signs",
            SceneKind.StationSigns => "Station signs",
            SceneKind.YardLimitSigns => "Yard limit signs",
            SceneKind.CtcSigns => "CTC signs",
            SceneKind.SpeedSigns => "Speed signs",
            SceneKind.TextSigns => "Text signs",
            SceneKind.PaintedSigns => "Painted signs",
            SceneKind.WhistleSigns => "Whistle signs",
            SceneKind.OtherSigns => "Other signs",
            SceneKind.CrossingsWithSignals => "Crossings with signals",
            SceneKind.CrossingsWithoutSignals => "Crossings without signals",
            SceneKind.RailBridges => "Rail bridges",
            SceneKind.RoadBridges => "Road bridges",
            SceneKind.LakeSurfaces => "Lake surfaces",
            SceneKind.StoragePiles => "Storage piles",
            SceneKind.LogPonds => "Log ponds",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    internal static string Listed(SceneCategory category, SceneKind? kind) =>
        SceneObjectCategories.Name(category) + (kind is { } known ? " / " + Name(known) : "");
}

public static class SceneObjectCategories
{
    public static string Name(SceneCategory category) =>
        category switch
        {
            SceneCategory.Stations => "Stations",
            SceneCategory.Platform => "Platform",
            SceneCategory.Lights => "Lights",
            SceneCategory.Signs => "Signs",
            SceneCategory.GradeCrossing => "Grade crossing",
            SceneCategory.Bridge => "Bridge",
            SceneCategory.StorageDisplay => "Storage display",
            SceneCategory.Water => "Water",
            SceneCategory.IndustryProps => "Industry props",
            SceneCategory.LoadingDocks => "Loading docks",
            SceneCategory.TracksideProps => "Trackside props",
            SceneCategory.OtherProps => "Other props",
            SceneCategory.Unclassified => "Unclassified",
            SceneCategory.TrackMarker => "Track marker",
            SceneCategory.TrackSpan => SceneFamilies.TrackSpan,
            SceneCategory.SpawnPoint => SceneFamilies.SpawnPoint,
            SceneCategory.StarterPlacement => "Starter placement",
            SceneCategory.StationMapIcon => SceneFamilies.StationMapIcon,
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };

    internal static readonly IReadOnlyList<string> WithoutFunction = Array.AsReadOnly(
        new[] { "World/Large Scenery/Almond/Cube" }
    );
}

public static class SceneObjectRules
{
    public static bool InFamilies(FamilyId family) => family is FamilyId.SceneObject or FamilyId.ChildObject;

    public const string WorldRoot = "World";
    public const string MapLabels = "Map Labels",
        StationIcons = "Station Icons";
    public const string NoPhysicalPresence = "Objects without physical presence",
        RuntimeObject = "Objects the game creates while running",
        NativeMapData =
            "Native track spans, passenger stops, industries, native spawns, turntables, and other native map data",
        MapLabel = "Map labels",
        BuilderPhotoRig = "Builder photo rig",
        NoFunction = "Objects without a model or function in the game";
    public static readonly IReadOnlyList<string> EffectRenderers = Array.AsReadOnly(
        new[] { "UnityEngine.ParticleSystemRenderer", "UnityEngine.VFX.VFXRenderer" }
    );

    public static bool GivesPresence(string type, bool renderer, bool collider, bool light) =>
        collider || light || (renderer && !EffectRenderers.Contains(type));

    public const string MapObject = "Game.MapObjectActivation";
    public const string WorldTransformer = "Helpers.WorldTransformer";
    public const string SetupDescriptor = "Game.Progression.SetupDescriptor";
    public const string Milepost = "Helpers.MilePost";
    public const string PhotoController = "RollingStock.BuilderPhotoController";
    const string MapLabelComponent = "UI.Map.MapLabel";
    public const string AreaProgression = "Game.Progression.ProgressionEntityObjectController";
    public const string SystemObject = "Game systems, CTC and interlocking";
    public const string GroupContainsNativeData =
        "This group contains native map data. Edit the native objects in the Map Editor.";
    static readonly IReadOnlyList<string> RuntimeGenerators = Array.AsReadOnly(
        new[] { "Track.TrackObjectManager", "Game.MapLoader", "TelegraphPoles.TelegraphPoleManager" }
    );
    static readonly HashSet<string> NativeComponents = new HashSet<string>(StringComparer.Ordinal)
    {
        MapObject,
        "Track.TurntableController",
        "Track.TrackObjectManager",
        "Track.TrackRebuilder",
        "Track.TrackLodController",
        "Track.SwitchStand",
        "Track.SwitchPointRails",
        "Track.TrackSegment",
        "Track.TrackNode",
        "AutoTrestle.AutoTrestle",
        "Model.StationAgent",
        "Game.MapLoader",
    };
    static readonly HashSet<string> SystemComponents = new HashSet<string>(StringComparer.Ordinal)
    {
        SetupDescriptor,
        "Model.Ops.OpsController",
        "Game.Progression.MapFeature",
        "Game.Progression.MapFeatureManager",
        "Game.Progression.ProgressionManager",
        "Map.Runtime.MapManager",
        "Cameras.MapCameraUpdater",
        "Cameras.StationaryCameraController",
        "UI.Map.MapBuilder",
        "UnityEngine.LightProbeGroup",
        CullerTypes.CullingManager,
    };

    internal enum ScopeRule
    {
        None,
        NativeMapData,
        NoFunction,
        RuntimeObject,
        BuilderPhotoRig,
        MapLabel,
        SystemObject,
    }

    internal static string? ScopeText(ScopeRule rule) =>
        rule switch
        {
            ScopeRule.NativeMapData => NativeMapData,
            ScopeRule.NoFunction => NoFunction,
            ScopeRule.RuntimeObject => RuntimeObject,
            ScopeRule.BuilderPhotoRig => BuilderPhotoRig,
            ScopeRule.MapLabel => MapLabel,
            ScopeRule.SystemObject => SystemObject,
            _ => null,
        };

    static SceneObjectVerdict OutOfScope(IHierarchyNode node, string path, ScopeRule scope) =>
        new SceneObjectVerdict(
            node,
            path,
            GroupDisposition.NotListed,
            ScopeText(scope),
            runtimeObject: scope == ScopeRule.RuntimeObject
        );

    public static bool InScope(IHierarchyNode node, bool starterPlacement = false) =>
        ScopeOf(node, starterPlacement) == ScopeRule.None;

    internal static ScopeRule ScopeOf(IHierarchyNode node, bool starterPlacement = false)
    {
        var found = ScopeRule.None;
        for (var current = node; current != null; current = current.Parent)
        {
            if (current.Components.Any(NativeComponents.Contains))
                return ScopeRule.NativeMapData;
            if (found == ScopeRule.None)
                found = OwnScope(current, !Equals(current, node), starterPlacement);
        }
        return found;
    }

    static ScopeRule OwnScope(IHierarchyNode node, bool ancestor, bool starterPlacement)
    {
        var types = node.Components;
        if (
            node.Name == "Cube"
            && SceneObjectCategories.WithoutFunction.Any(path => MatchesPath(node, path.Split('/')))
        )
            return ScopeRule.NoFunction;
        if (types.Any(RuntimeGenerators.Contains))
            return ScopeRule.RuntimeObject;
        if (types.Contains(PhotoController))
            return ScopeRule.BuilderPhotoRig;
        if (types.Contains(MapLabelComponent))
            return ScopeRule.MapLabel;
        if (
            types.Any(type =>
                type != null
                && (
                    type.StartsWith("Track.Signals.", StringComparison.Ordinal)
                    || (SystemComponents.Contains(type) && (type != SetupDescriptor || !starterPlacement))
                )
            ) || node.DirectionalLight
        )
            return ScopeRule.SystemObject;
        return ancestor && types.Contains(Milepost) ? ScopeRule.SystemObject : ScopeRule.None;
    }

    static ScopeRule ListingScope(IHierarchyNode node) => node.Serialized ? ScopeOf(node) : ScopeRule.RuntimeObject;

    internal static ScopeRule CategoryScope(IHierarchyNode category) =>
        !category.Serialized || category.Components.Any(RuntimeGenerators.Contains)
            ? ScopeRule.RuntimeObject
            : ScopeOf(category);

    static bool MatchesPath(IHierarchyNode? node, string[] names)
    {
        for (var i = names.Length - 1; i >= 0; i--)
        {
            if (node == null || node.Name != names[i])
                return false;
            node = node.Parent;
        }
        return node == null;
    }

    public static bool StationIcon(IHierarchyNode node) =>
        node.Serialized
        && node.Components.Contains(StationMapIconRules.Component)
        && node.Components.Contains("UnityEngine.Canvas")
        && ScopeOf(node) == ScopeRule.None
        && Ancestors(node).Any(parent => parent.Components.Contains(WorldTransformer));

    static IEnumerable<IHierarchyNode> Ancestors(IHierarchyNode node)
    {
        for (var parent = node.Parent; parent != null; parent = parent.Parent)
            yield return parent;
    }

    static bool ContainsCollider(IHierarchyNode node) =>
        node.Serialized && (node.Collider || node.Children.Any(ContainsCollider));

    public static IHierarchyNode? ControlledBridge(IHierarchyNode controller)
    {
        if (!controller.Components.Contains(ConstructionController) || ScopeOf(controller) != ScopeRule.None)
            return null;
        var targets = controller.ConstructionTargets;
        if (targets.Count == 0)
            return null;
        foreach (var root in Ancestors(targets[0]))
        {
            if (
                Equals(root, controller)
                || !root.Components.Contains(RendererCuller)
                || ScopeOf(root) != ScopeRule.None
                || Ancestors(root).Any(parent => Equals(parent, controller))
                || Ancestors(controller).Any(parent => Equals(parent, root))
            )
                continue;
            if (targets.All(target => Ancestors(target).Any(parent => Equals(parent, root))) && ContainsCollider(root))
                return root;
        }
        return null;
    }

    public static IReadOnlyList<SceneObjectVerdict> Classify(IHierarchyNode world, ISceneEvidence? evidence = null)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));
        var verdicts = new List<SceneObjectVerdict>();
        foreach (var category in world.Children)
        {
            var categoryPath = world.Name + "/" + category.Name;
            var scope = CategoryScope(category);
            if (scope == ScopeRule.None && GroupItself(category))
            {
                Candidate(category, categoryPath, verdicts);
                continue;
            }
            foreach (var (root, path) in Roots(category, categoryPath))
            {
                if (scope != ScopeRule.None)
                    verdicts.Add(OutOfScope(root, path, scope));
                else
                    Candidate(root, path, verdicts);
            }
        }
        foreach (var verdict in verdicts)
        {
            if (
                verdict.Category != null
                || (
                    verdict.Disposition != GroupDisposition.Group
                    && verdict.Disposition != GroupDisposition.InspectionOnly
                )
            )
                continue;
            var found = ClassOf(verdict.Node, FamilyId.SceneObject, false, evidence);
            if (found.Recognised || verdict.Disposition == GroupDisposition.Group)
            {
                verdict.Category = found.Category;
                verdict.Kind = found.Kind;
            }
            if (verdict.Bridge == BridgeKind.None)
                verdict.Bridge = found.Bridge;
        }
        return verdicts;
    }

    public static SceneClass ClassOf(IHierarchyNode? node, ISceneEvidence? evidence = null) =>
        ClassOf(node, FamilyId.SceneObject, false, evidence);

    internal static SceneClass? BridgeClass(BridgeKind bridge) =>
        bridge switch
        {
            BridgeKind.Rail => new SceneClass(SceneCategory.Bridge, SceneKind.RailBridges, bridge: bridge),
            BridgeKind.Road => new SceneClass(SceneCategory.Bridge, SceneKind.RoadBridges, bridge: bridge),
            _ => null,
        };

    public static SceneClass ClassOf(SceneObservation row, IHierarchyNode? node, ISceneEvidence? evidence = null) =>
        row.Category is { } category
            ? SceneClassification.Class(category, row.Kind, row.Bridge)
            : BridgeClass(row.Bridge)
                ?? ClassOf(node, row.FamilyId, row.HolderPath != null || row.PatcherOwnedSpan, evidence);

    public const string TextSynchronizer = "Helpers.TextSynchronizer";
    public const string CircleMask = "Map.Runtime.MaskComponents.CircleMapMask";
    const string StorageSynchronizer = "Scenery.BulkIndustryStorageSynchronizer",
        Light = "UnityEngine.Light";
    const string TextRenderer = "TMPro.TextMeshPro";

    public static bool LocationSign(IHierarchyNode node) =>
        node.Components.Contains(RendererCuller)
        && node.Components.Contains(CircleMask)
        && !node.Components.Contains(Marker);

    static SceneClass? OwnSign(IHierarchyNode node)
    {
        if (LocationSign(node))
            return SceneClassification.Class(SceneCategory.Signs, SceneKind.LocationSigns);
        var own = node.Components;
        if (own.Contains(TextSynchronizer) && !String.IsNullOrWhiteSpace(node.SynchronizedText))
        {
            if (!own.Contains(Marker) && !HoldsGroundMask(own))
                return SceneClassification.Class(SceneCategory.Signs, SceneKind.StationSigns);
            if (
                own.Contains(Marker)
                && node.MarkerType == "Generic"
                && own.Contains(RendererCuller)
                && !HoldsGroundMask(own)
                && Int32.TryParse(node.SynchronizedText, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            )
                return SceneClassification.Class(SceneCategory.Signs, SceneKind.SpeedSigns);
        }
        return own.Contains(Marker) && node.MarkerType == "Generic" ? MarkerSign(node) : null;
    }

    internal static SceneClass? MarkerSign(IHierarchyNode node)
    {
        var types = SerializedTypes(node);
        if (
            !types.Any(t =>
                t == RendererCuller
                || (t.EndsWith("Renderer", StringComparison.Ordinal) && !EffectRenderers.Contains(t))
            )
        )
            return null;
        var painted = !types.Contains(TextRenderer);
        if (painted && node.Parent != null && Crossing(node.Parent))
            return SceneClassification.Class(SceneCategory.Signs, SceneKind.WhistleSigns);
        return SceneClassification.Class(
            SceneCategory.Signs,
            WordKind(node) ?? (painted ? SceneKind.PaintedSigns : SceneKind.TextSigns)
        );
    }

    static readonly (SceneKind Kind, string[] Words)[] SignWords =
    {
        (SceneKind.StationSigns, new[] { "station", "sign" }),
        (SceneKind.YardLimitSigns, new[] { "yard", "limit" }),
        (SceneKind.CtcSigns, new[] { "ctc" }),
    };
    static readonly Regex WordBreak = new Regex(
        "[^A-Za-z]+|(?<=[a-z])(?=[A-Z])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    internal static SceneKind? WordKind(IHierarchyNode node)
    {
        var texts = new List<string>();
        var names = new List<string>();
        CollectBoardStrings(node, texts, names);
        return WordKind(texts.Count != 0 ? texts : names);
    }

    static void CollectBoardStrings(IHierarchyNode node, List<string> texts, List<string> names)
    {
        if (!node.Serialized)
            return;
        var shown = node.ShownText;
        if (shown != null && !String.IsNullOrWhiteSpace(shown))
            texts.Add(shown);
        names.Add(node.Name);
        foreach (var child in node.Children)
            CollectBoardStrings(child, texts, names);
    }

    static SceneKind? WordKind(IEnumerable<string> strings)
    {
        foreach (var s in strings)
        {
            var words = WordBreak.Split(s).Select(word => word.ToLowerInvariant().TrimEnd('s')).ToArray();
            foreach (var (kind, kindWords) in SignWords)
                if (kindWords.All(words.Contains))
                    return kind;
        }
        return null;
    }

    static SceneClass? StationMarker(IHierarchyNode? node, FamilyId family, ISceneEvidence? evidence)
    {
        if (family != FamilyId.TrackMarker || node == null || evidence == null)
            return null;
        var traits = SceneTraits.Of(node, evidence, relations: false);
        return traits.StationProp ? TraitRules.Station(traits) : null;
    }

    static SceneClass? OwnClass(IHierarchyNode node)
    {
        var own = node.Components;
        if (own.Contains(CrossingController))
            return SceneClassification.Class(SceneCategory.GradeCrossing, null);
        if (own.Contains(LakeSurface))
            return SceneClassification.Class(SceneCategory.Water, SceneKind.LakeSurfaces);
        return BridgeClass(BridgeOf(node)) ?? OwnSign(node);
    }

    static SceneClass? FamilyClass(FamilyId family, bool crossingSpan)
    {
        var descriptor = FamilyDescriptors.ById(family);
        if (descriptor == null)
            return null;
        if (descriptor.Id == FamilyId.TrackSpan)
            return SceneClassification.Class(
                crossingSpan ? SceneCategory.GradeCrossing : SceneCategory.TrackSpan,
                null
            );
        return descriptor.SceneCategory == null
            ? null
            : SceneClassification.Class(descriptor.SceneCategory.Value, descriptor.SceneKind);
    }

    public static SceneClass? SeparatePartClass(SceneClass? complex, SceneClass? own) =>
        complex == null || own?.Category == complex.Category ? own : complex;

    public static SceneClass ClassOf(
        IHierarchyNode? node,
        FamilyId family,
        bool crossingSpan,
        ISceneEvidence? evidence = null
    )
    {
        var unpatched = node == null ? null : UnpatchedState.Of(node);
        var found = OwnOrFallbackClass(unpatched, family, crossingSpan, evidence);
        if (found.Category != SceneCategory.GradeCrossing || found.Kind != null || unpatched == null)
            return found;
        return SceneClassification.Class(
            SceneCategory.GradeCrossing,
            Signalled(unpatched) ? SceneKind.CrossingsWithSignals : SceneKind.CrossingsWithoutSignals
        );
    }

    static bool Signalled(IHierarchyNode node)
    {
        for (var at = node; at != null; at = at.Parent)
            if (at.Components.Contains(CrossingController))
                return true;
        var holder = node.Parent;
        if (holder == null)
            return false;
        var controllers = holder
            .Children.Where(child => child.Components.Contains(CrossingController))
            .Take(2)
            .ToArray();
        return controllers.Length == 1 && CrossingMayShareHolder(controllers[0]);
    }

    static SceneClass OwnOrFallbackClass(
        IHierarchyNode? node,
        FamilyId family,
        bool crossingSpan,
        ISceneEvidence? evidence
    )
    {
        var certain = FamilyClass(family, crossingSpan)
            ?? StationMarker(node, family, evidence)
            ?? (node == null ? null : OwnClass(node));
        if (certain != null)
            return certain;
        if (node == null)
            return SceneClassification.Fallback(null, family, null);
        var types = SerializedTypes(node);
        var scenery = InFamilies(family);
        if (scenery && types.Contains(LogPond))
            return SceneClassification.Class(SceneCategory.StorageDisplay, SceneKind.LogPonds);
        if (scenery && (types.Contains(StoragePile) || types.Contains(StorageSynchronizer)))
            return SceneClassification.Class(SceneCategory.StorageDisplay, SceneKind.StoragePiles);
        if (node.Components.Contains(Light) || scenery && HoldsOnlyLights(node))
            return TraitRules.Lights(SceneTraits.Of(node, evidence, relations: false));
        if (scenery)
        {
            var parent = node.Parent;
            if (parent != null && Unprotected(parent) && Crossbuck(node))
                return SceneClassification.Class(SceneCategory.GradeCrossing, null);
            var signs = node.Children.Where(child => child.Serialized).Select(OwnSign).ToArray();
            if (signs.Length != 0 && signs.All(sign => sign != null))
            {
                var kinds = signs.Select(sign => sign?.Kind).Distinct().ToArray();
                return SceneClassification.Class(
                    SceneCategory.Signs,
                    kinds.Length == 1 ? kinds[0] : SceneKind.OtherSigns
                );
            }
        }
        return SceneClassification.Fallback(node, family, scenery ? SceneTraits.Of(node, evidence) : null);
    }

    static bool HoldsOnlyLights(IHierarchyNode node) =>
        !node.Physical
        && node.Children.Any(child => child.Serialized && child.Components.Contains(Light))
        && node.Children.Where(Physical).All(child => child.Components.Contains(Light));

    public static bool IsCrossbuck(SceneObservation? row) => row?.Crossbuck == true;

    public static bool CrossingMayShareHolder(IHierarchyNode? controller)
    {
        var holder = controller?.Parent;
        return holder == null
            || (
                !holder.Components.Contains(WorldTransformer)
                && !holder.Components.Contains(AreaProgression)
                && holder.Parent?.Components.Contains(WorldTransformer) != true
            );
    }

    public static SceneKind CrossingKind(FamilyId family) =>
        family == FamilyId.CrossingController ? SceneKind.CrossingsWithSignals : SceneKind.CrossingsWithoutSignals;

    public static bool SpanListed(bool serialized, bool patcherOwned, bool crossingHeld) =>
        serialized || patcherOwned || crossingHeld;

    public const string CrossingCoverageRoot = "CrankyAnt Scene Patcher crossing coverage";

    public static bool SpanWithoutRow(SceneObservation? row) => row?.FamilyId == FamilyId.TrackSpan;

    static IEnumerable<(IHierarchyNode, string)> Roots(IHierarchyNode category, string categoryPath)
    {
        if (!category.Children.Any(child => child.Components.Contains(AreaProgression)))
        {
            foreach (var root in category.Children)
                yield return (root, categoryPath + "/" + root.Name);
            yield break;
        }
        foreach (var town in category.Children)
        {
            if (GroupItself(town) || town.PatcherOwned)
            {
                yield return (town, categoryPath + "/" + town.Name);
                continue;
            }
            foreach (var root in town.Children)
                yield return (root, categoryPath + "/" + town.Name + "/" + root.Name);
        }
    }

    static bool GroupItself(IHierarchyNode town) =>
        (Present(town) || town.Components.Any(type => Cullers.Contains(type) || type == ConstructionController))
        && !town.HasFamily;

    const string TransformType = "UnityEngine.Transform";

    public static bool GroupHolder(IHierarchyNode? node) =>
        node != null
        && !node.HasFamily
        && MapChildren(node).Count() > 1
        && node.Components.All(type => type == TransformType)
        && MapChildren(node).All(child => !child.HasFamily && child.Components.Contains(RendererCuller));

    static IEnumerable<IHierarchyNode> MapChildren(IHierarchyNode node) =>
        node.Children.Where(child => !child.PatcherOwned);

    public sealed class Exclusion
    {
        internal Exclusion(string component, string reason, RefusalCode refusalCode)
        {
            Component = component;
            Reason = reason;
            RefusalCode = refusalCode;
        }

        public string Reason { get; }
        public RefusalCode RefusalCode { get; }
        public string Component { get; }
    }

    public static readonly IReadOnlyList<Exclusion> Exclusions = Array.AsReadOnly(
        new[]
        {
            new Exclusion(PadBuilder, CrossingPadReason, RefusalCode.CrossingPad),
            new Exclusion("Model.StationAgent", StationAgentReason, RefusalCode.StationClickSpots),
            new Exclusion(ConstructionController, ConstructionOutsideBridge, RefusalCode.ConstructionController),
            new Exclusion(SpawnPoints.Component, SpawnPointReason, RefusalCode.SpawnPoints),
            new Exclusion("UI.Map.MapIcon", MapIconReason, RefusalCode.MapIcon),
        }
    );
    public const string MapIconReason = "The patcher can't move this group because it contains a map icon.";
    public const string StationAgentReason =
        "This group can't be moved as a whole because it contains a station click spot. Edit station click spots in the Map Editor.";
    public const string CrossingPadReason =
        "A track binding places this group's crossing pad, so the group can't move as a whole. Edit the crossing pad marker separately.";
    public const string SpawnPointReason =
        "This group contains spawn points and can't move as a whole. Edit its spawn points separately.";
    public const string MarkerActivityRefusal =
        "This object contains track markers, so you can't enable or disable it. Disabling it would take its markers off the track.";

    public static bool HoldsTrackMarker(IHierarchyNode? node) => node != null && SerializedTypes(node).Contains(Marker);

    public const string ConstructionController = "Game.Mow.TrackConstructionScenery";
    public const string ConstructionOutsideBridge =
        "This group can't be moved as a whole because it contains a construction controller and isn't a supported rail bridge.";
    static readonly string[] MarkerComponents = { "Track.TrackMarker", "Track.TrackRelativePosition" };

    public static string? TrackOwnedRefusal(IEnumerable<string>? types)
    {
        var owned = (types ?? Enumerable.Empty<string>()).FirstOrDefault(type =>
            type != null
            && !MarkerComponents.Contains(type)
            && (
                type.StartsWith("Track.", StringComparison.Ordinal)
                || type.StartsWith("AutoTrestle.", StringComparison.Ordinal)
            )
        );
        return owned == null
            ? null
            : "This rail bridge contains "
                + owned
                + ", which belongs to the track. The bridge can't be moved, enabled, or disabled.";
    }

    public const string CrossingController = "Track.Crossings.GradeCrossingController",
        PadBuilder = "Track.TrackCurveMeshBuilder",
        Marker = "Track.TrackMarker",
        RendererCuller = CullerTypes.RendererCuller;
    const string GroupHolderRule = "Objects that only hold other scene objects";
    public const string CrossbuckModels = "A crossbuck's models belong to its entry.";

    public static string CrossbuckName(
        string path,
        string? padMarkerId = null,
        ISet<string>? sharedCrossingNames = null
    )
    {
        var last = path.LastIndexOf('/');
        if (last <= 0)
            return path;
        var crossing = path.LastIndexOf('/', last - 1);
        var name = path.Substring(crossing + 1, last - crossing - 1);
        var place =
            sharedCrossingNames != null && sharedCrossingNames.Contains(name) && crossing > 0
                ? " in "
                    + ExistingEquipmentPattern.CrossingPlace(
                        null,
                        path.Substring(0, crossing).Split('/').Reverse().ToArray()
                    )
                : "";
        return path.Substring(last + 1)
            + " at "
            + name
            + place
            + (padMarkerId == null ? "" : " (pad marker " + padMarkerId + ")");
    }

    public static ISet<string> SharedCrossingNames(IEnumerable<string>? crossbuckPaths)
    {
        var crossings = (crossbuckPaths ?? Enumerable.Empty<string>())
            .Where(path => path != null && path.LastIndexOf('/') > 0)
            .Select(path => path.Substring(0, path.LastIndexOf('/')))
            .Distinct(StringComparer.Ordinal);
        return new HashSet<string>(
            crossings
                .GroupBy(crossing => crossing.Substring(crossing.LastIndexOf('/') + 1), StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key),
            StringComparer.Ordinal
        );
    }

    public const string PadMarkerUnshared =
        "This crossbuck's path identifies it uniquely, so its target doesn't accept padMarkerId. "
        + WindowGuidance.RemovePadMarkerId;

    public static string? PadMarkerRefusal(int crossbucksAtPath) =>
        crossbucksAtPath == 0 ? TargetIdentity.PadMarkerNotAccepted
        : crossbucksAtPath == 1 ? PadMarkerUnshared
        : null;

    static bool Protected(IHierarchyNode node) => node.Components.Contains(CrossingController);

    static bool Pad(IHierarchyNode node) => node.Components.Contains(PadBuilder);

    static bool MarkerObject(IHierarchyNode node) => node.Components.Contains(Marker);

    static bool Crossbuck(IHierarchyNode node) => !node.HasFamily && node.Components.Contains(RendererCuller);

    static bool Unprotected(IHierarchyNode node) =>
        MapChildren(node).Any(Pad)
        && MapChildren(node).All(child => Pad(child) || MarkerObject(child) || Crossbuck(child));

    static bool Crossing(IHierarchyNode node) => Protected(node) || Unprotected(node);

    static string? SinglePadMarkerId(IHierarchyNode crossing)
    {
        var ids = crossing
            .Children.Where(Pad)
            .Select(pad => pad.MarkerId)
            .Where(id => !String.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return ids.Length == 1 ? ids[0] : null;
    }

    const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask";

    static bool RoadStructure(IHierarchyNode node) =>
        node.Components.Contains(RendererCuller)
        && node.Components.Contains(RectangleMask)
        && !node.Components.Contains(ConstructionController);

    static bool ControllerEnclosesTargets(IHierarchyNode node) =>
        node.Components.Contains(ConstructionController)
        && node.Components.Any(Cullers.Contains)
        && node.ConstructionTargets.All(target => Ancestors(target).Any(parent => Equals(parent, node)));

    static BridgeKind BridgeOf(IHierarchyNode node) =>
        ControllerEnclosesTargets(node) ? BridgeKind.Rail
        : RoadStructure(node) ? BridgeKind.Road
        : BridgeKind.None;

    static bool CrossingGroupHolder(IHierarchyNode node) =>
        !node.HasFamily
        && MapChildren(node).Any(Crossing)
        && MapChildren(node).All(child => Crossing(child) || RoadStructure(child));

    static void Candidate(IHierarchyNode node, string path, List<SceneObjectVerdict> verdicts)
    {
        var scope = ListingScope(node);
        if (scope != ScopeRule.None)
        {
            verdicts.Add(OutOfScope(node, path, scope));
            return;
        }
        if (node.HasFamily)
        {
            verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.ExistingFamily));
            return;
        }
        if (node.Children.Count != 0 && node.Children.All(StationIcon))
        {
            foreach (var icon in node.Children)
                verdicts.Add(new SceneObjectVerdict(icon, path + "/" + icon.Name, GroupDisposition.ExistingFamily));
            return;
        }
        var holder = GroupHolder(node);
        if (holder)
            verdicts.Add(
                new SceneObjectVerdict(node, path, GroupDisposition.GroupHolder, GroupHolderRule, RefusalCode.Groups)
            );
        if (holder || CrossingGroupHolder(node))
        {
            foreach (var child in node.Children)
                Candidate(child, path + "/" + child.Name, verdicts);
            return;
        }
        if (Unprotected(node))
        {
            UnprotectedCrossing(node, path, verdicts);
            return;
        }
        if (!Physical(node))
        {
            verdicts.Add(new SceneObjectVerdict(node, path, GroupDisposition.NotListed, NoPhysicalPresence));
            return;
        }
        verdicts.Add(GroupVerdict(node, path));
    }

    static void UnprotectedCrossing(IHierarchyNode crossing, string path, List<SceneObjectVerdict> verdicts)
    {
        var pad = SinglePadMarkerId(crossing);
        foreach (var child in crossing.Children)
        {
            var at = path + "/" + child.Name;
            var scope = ListingScope(child);
            if (scope != ScopeRule.None)
                verdicts.Add(OutOfScope(child, at, scope));
            else if (child.HasFamily)
                verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.ExistingFamily));
            else if (MarkerObject(child))
                verdicts.Add(new SceneObjectVerdict(child, at, GroupDisposition.NotListed, GroupHolderRule));
            else
                verdicts.Add(
                    new SceneObjectVerdict(child, at, GroupDisposition.Group)
                    {
                        Category = SceneCategory.GradeCrossing,
                        Kind = SceneKind.CrossingsWithoutSignals,
                        Crossbuck = true,
                        PadMarkerId = pad,
                    }
                );
        }
    }

    static SceneObjectVerdict GroupVerdict(IHierarchyNode node, string path)
    {
        var bridge = BridgeOf(UnpatchedState.Of(node));
        var excluded = FirstExclusion(node, bridge == BridgeKind.Rail ? ConstructionController : null);
        var verdict =
            excluded != null
                ? new SceneObjectVerdict(
                    node,
                    path,
                    GroupDisposition.InspectionOnly,
                    excluded.Reason,
                    excluded.RefusalCode
                )
            : HasNativeDescendant(node)
                ? new SceneObjectVerdict(
                    node,
                    path,
                    GroupDisposition.InspectionOnly,
                    GroupContainsNativeData,
                    RefusalCode.Structure
                )
            : new SceneObjectVerdict(node, path, GroupDisposition.Group);
        verdict.HoldsTrackMarkers = HoldsTrackMarker(node);
        verdict.Bridge = bridge;
        return verdict;
    }

    static bool Physical(IHierarchyNode node) => node.Serialized && (Present(node) || node.Children.Any(Physical));

    static bool HasNativeDescendant(IHierarchyNode node) =>
        node.Children.Any(child => child.Components.Any(NativeComponents.Contains) || HasNativeDescendant(child));

    public const string StoragePile = "Scenery.Pile";

    public static string BulkKind(string type) => type == LogPond ? "log pond" : "storage pile";

    public static string BulkMembersRefusal(bool piles, bool ponds) =>
        piles && ponds
            ? "The patcher can't check storage piles and log ponds in this game build. You can't move, enable, or disable this group or those parts."
        : ponds
            ? "The patcher can't check log ponds in this game build. You can't move, enable, or disable this group or its log pond."
        : "The patcher can't check storage piles in this game build. You can't move, enable, or disable this group or its piles.";

    public static Tuple<double[], double[]> LogPondBox(double width, double length, double radius) =>
        Tuple.Create(new[] { 0.0, 0, 0 }, new[] { width / 2, radius, (Math.Max(length, 0) + width) / 2 });

    public static Refusal? StaticBatchRefusal(IEnumerable<StaticBatchedRenderer> batched)
    {
        var renderers = batched.ToArray();
        if (renderers.Length == 0)
            return null;
        var lake = renderers.FirstOrDefault(r => r.LakeSurface);
        return lake.LakeSurface
            ? new Refusal(
                RefusalCode.StaticBatch,
                "The lake surface "
                    + lake.Name
                    + " can't be moved or rotated because the game would still draw it at its old position. Edit the lake masks in the Map Editor."
            )
            : new Refusal(
                RefusalCode.StaticBatch,
                "This object can't be moved or rotated. The game draws "
                    + renderers[0].Name
                    + " together with other scenery and would still draw it at its old position."
            );
    }

    public const string LogPond = "Scenery.LogPond";
    public const string LakeSurface = "LakePolygon";

    public static bool Present(IHierarchyNode node) =>
        node.Physical || node.Components.Contains(StoragePile) || node.Components.Contains(LogPond);

    public const string AmbiguousParts = "Child objects with the same name and parent share a path",
        LodLevels = "LOD levels belong to the object with the LOD group";
    public const string AnimatedParts = "Child objects the game moves while running";
    public const string CullerOnlyChildren = "Child objects that only carry a simple culler";
    public const string SimpleCuller = CullerTypes.SimpleCuller,
        GameObjectCuller = CullerTypes.GameObjectCuller;
    public static readonly IReadOnlyList<string> Cullers = Array.AsReadOnly(
        new[] { SimpleCuller, RendererCuller, GameObjectCuller }
    );

    static bool CullerOnlyChild(IHierarchyNode node) =>
        !Present(node) && node.Children.Count != 0 && node.Components.Contains(SimpleCuller);

    public const string CullerOnlyRefusal =
        "This path names an object that only carries a simple culler, which isn't an editable part. Edit its parts directly.";

    public static Refusal? PartRefusalDetail(PartVerdict? verdict) =>
        verdict?.Rule == PartRule.CullerOnly ? new Refusal(RefusalCode.Parts, CullerOnlyRefusal) : null;

    public const string GroupHolderRefusal = "This object only holds other groups. Edit the groups inside it.";

    public static Refusal? GroupRefusalDetail(SceneObjectVerdict? verdict) =>
        verdict?.Disposition == GroupDisposition.GroupHolder
            ? new Refusal(RefusalCode.Groups, GroupHolderRefusal)
            : null;

    public static bool ResolvesGroup(SceneObjectVerdict? verdict) =>
        verdict?.Disposition == GroupDisposition.Group || GroupRefusalDetail(verdict) != null;

    public const string TopObjectRefusal = "This path names a group, not a part. Edit it as a group.";

    public static Refusal? PartRefusalDetail(PartVerdict? verdict, SceneObjectVerdict? group) =>
        group?.Disposition == GroupDisposition.Group
            ? new Refusal(RefusalCode.WholeGroup, TopObjectRefusal)
            : PartRefusalDetail(verdict);

    public static bool Resolves(PartVerdict? verdict, SceneObjectVerdict? group) =>
        verdict?.Disposition == PartDisposition.Part || PartRefusalDetail(verdict, group) != null;

    public static IReadOnlyList<PartVerdict> Parts(
        IEnumerable<SceneObjectVerdict> verdicts,
        Func<IHierarchyNode, IReadOnlyList<double>?>? mapPosition = null
    )
    {
        if (verdicts == null)
            throw new ArgumentNullException(nameof(verdicts));
        var found = new List<PartVerdict>();
        foreach (var group in verdicts.Where(v => v.Disposition == GroupDisposition.Group))
        {
            var parts = new List<PartVerdict>();
            Walk(group.Node, group.Path, group.Path, group.Crossbuck ? PartRule.CrossbuckModel : PartRule.None, parts);
            if (mapPosition == null)
            {
                found.AddRange(parts);
                continue;
            }
            var moving = parts
                .Where(part => part.Disposition != PartDisposition.NotListed && !StaysInPlace(part.Node))
                .ToArray();
            var members = GroupMembers(moving.Select(part => part.Node).ToArray(), mapPosition);
            foreach (var part in parts)
                found.Add(
                    part.Disposition == PartDisposition.NotListed || members.Contains(part.Node)
                        ? part
                        : part.WithoutGroup()
                );
        }
        return found;
    }

    public static bool StaysInPlace(IHierarchyNode node)
    {
        for (var at = node; at != null; at = at.Parent)
            if (at.Components.Contains(PadBuilder) || at.Components.Contains("Track.TrackSpan"))
                return true;
        return false;
    }

    public static bool WithinGroupRange(IReadOnlyList<double>? a, IReadOnlyList<double>? b)
    {
        if (a == null || b == null)
            return false;
        var x = a[0] - b[0];
        var y = a[1] - b[1];
        var z = a[2] - b[2];
        return x * x + y * y + z * z <= 373.0 * 373.0;
    }

    public static ISet<IHierarchyNode> GroupMembers(
        IReadOnlyList<IHierarchyNode> parts,
        Func<IHierarchyNode, IReadOnlyList<double>?> mapPosition
    )
    {
        var positions = parts.Select(mapPosition).ToArray();
        var located = Enumerable.Range(0, parts.Count).Where(i => positions[i] != null).ToArray();
        var near = new bool[parts.Count, parts.Count];
        var allNear = true;
        for (var i = 0; i < located.Length; i++)
        for (var j = 0; j < i; j++)
        {
            var a = located[i];
            var b = located[j];
            near[a, b] = near[b, a] = WithinGroupRange(positions[a], positions[b]);
            allNear &= near[a, b];
        }
        if (allNear)
            return new HashSet<IHierarchyNode>(located.Select(i => parts[i]));

        var chosen = new List<int>();
        var best = Array.Empty<int>();
        void Search(IReadOnlyList<int> candidates)
        {
            if (chosen.Count > best.Length)
                best = chosen.ToArray();
            if (chosen.Count + candidates.Count <= best.Length)
                return;
            var mutuallyApartBuckets = new List<List<int>>();
            foreach (var candidate in candidates)
            {
                var bucket = mutuallyApartBuckets.FirstOrDefault(b => b.All(other => !near[candidate, other]));
                if (bucket == null)
                {
                    bucket = new List<int>();
                    mutuallyApartBuckets.Add(bucket);
                }
                bucket.Add(candidate);
            }
            if (chosen.Count + mutuallyApartBuckets.Count <= best.Length)
                return;
            for (var i = 0; i < candidates.Count && chosen.Count + candidates.Count - i > best.Length; i++)
            {
                var candidate = candidates[i];
                chosen.Add(candidate);
                Search(candidates.Skip(i + 1).Where(other => near[candidate, other]).ToArray());
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Search(located);
        return new HashSet<IHierarchyNode>(best.Select(i => parts[i]));
    }

    static HashSet<string> SharedNames(IHierarchyNode parent) =>
        new HashSet<string>(
            parent.Children.GroupBy(c => c.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key),
            StringComparer.Ordinal
        );

    static void Walk(
        IHierarchyNode parent,
        string parentPath,
        string groupPath,
        PartRule inherited,
        List<PartVerdict> found
    )
    {
        var shared = SharedNames(parent);
        foreach (var child in parent.Children)
        {
            var path = parentPath + "/" + child.Name;
            var scope = inherited != PartRule.None ? ScopeRule.None : ScopeOf(child);
            var rule =
                inherited != PartRule.None ? inherited
                : scope != ScopeRule.None ? PartRule.Scope
                : OwnPartRule(child, shared);
            var disposition =
                rule != PartRule.None ? PartDisposition.NotListed
                : child.HasFamily ? PartDisposition.ExistingFamily
                : PartDisposition.Part;
            found.Add(new PartVerdict(child, path, groupPath, disposition, rule, scope));
            if (HoldsForSubtree(rule))
                Walk(child, path, groupPath, rule, found);
            else if (rule == PartRule.CullerOnly || disposition == PartDisposition.Part)
                Walk(child, path, groupPath, PartRule.None, found);
        }
    }

    static PartRule OwnPartRule(IHierarchyNode child, HashSet<string> sharedNames)
    {
        if (!child.Serialized)
            return PartRule.RuntimeObject;
        if (child.Animated || Animates(child.Components))
            return PartRule.Animated;
        if (sharedNames.Contains(child.Name))
            return PartRule.Ambiguous;
        if (child.LodLevel)
            return PartRule.LodLevel;
        if (child.HasFamily)
            return PartRule.None;
        if (CullerOnlyChild(child))
            return PartRule.CullerOnly;
        return !Physical(child) && !HoldsGroundMask(child.Components) ? PartRule.NoPresence : PartRule.None;
    }

    static bool HoldsForSubtree(PartRule rule) =>
        rule == PartRule.Animated || rule == PartRule.Ambiguous || rule == PartRule.CrossbuckModel;

    public static readonly IReadOnlyList<string> Animators = Array.AsReadOnly(
        new[] { "RollingStock.Controls.KeyValueBoolAnimator" }
    );

    public static bool Animates(IEnumerable<string>? components) =>
        components != null && components.Any(type => type != null && Animators.Contains(type));

    public sealed class DrivenField
    {
        internal DrivenField(string component, string field)
        {
            Component = component;
            Field = field;
        }

        public string Component { get; }
        public string Field { get; }
    }

    public static readonly IReadOnlyList<DrivenField> DrivenFields = Array.AsReadOnly(
        new[]
        {
            new DrivenField("RollingStock.GaugeNeedle", "needle"),
            new DrivenField("Effects.LanternController", "filamentRenderer"),
        }
    );

    public static string PartName(string? groupPath, string path)
    {
        if (groupPath == null || !path.StartsWith(groupPath + "/", StringComparison.Ordinal))
            return path.Substring(path.LastIndexOf('/') + 1);
        return groupPath.Substring(groupPath.LastIndexOf('/') + 1)
            + " / "
            + path.Substring(groupPath.Length + 1).Replace("/", " / ");
    }

    public const string CullingDependency =
        "The game hides this object when it's out of the camera's view or too far away. After a move, the game uses the new position.";
    public const string PartCullingDependency =
        "The part's colliders move with it. If you move the part away from its group, the game still shows it when the camera is near it. "
        + "The distance at which the game hides the rest of the group stays the same.";

    public static string CullingUpdateFailure(string? group) =>
        "The patcher couldn't update visibility for "
        + (String.IsNullOrEmpty(group) ? "moved parts" : "moved parts of " + group)
        + ". "
        + PatcherLog.ReportToAuthor;

    public static string LeftoverWrapper(string culler) =>
        "Released visibility rules for game culler "
        + culler
        + ". Another component had already replaced the game's visibility handler, so that handler stays in use.";

    public const string GroundMasks = "Map.Runtime.MaskComponents.";

    public static bool HoldsGroundMask(IEnumerable<string>? components) =>
        components != null
        && components.Any(type => type != null && type.StartsWith(GroundMasks, StringComparison.Ordinal));

    static Exclusion? FirstExclusion(IHierarchyNode node, string? allowedOnRoot)
    {
        var types = new HashSet<string>(
            node.Components.Where(type => type != null && type != allowedOnRoot),
            StringComparer.Ordinal
        );
        foreach (var child in node.Children)
            CollectSerializedTypes(child, types);
        return Exclusions.FirstOrDefault(e => types.Contains(e.Component));
    }

    static HashSet<string> SerializedTypes(IHierarchyNode node)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);
        CollectSerializedTypes(node, types);
        return types;
    }

    static void CollectSerializedTypes(IHierarchyNode node, HashSet<string> types)
    {
        if (!node.Serialized)
            return;
        foreach (var type in node.Components)
            if (type != null)
                types.Add(type);
        foreach (var child in node.Children)
            CollectSerializedTypes(child, types);
    }
}

public static class SceneObjectChecks
{
    const int ListLimit = 30;

    public static IEnumerable<string> Summary(
        IEnumerable<KeyValuePair<string, string>>? checks,
        int listLimit = ListLimit
    )
    {
        var all = (checks ?? Enumerable.Empty<KeyValuePair<string, string>>()).ToArray();
        yield return "Checked " + all.Length + " candidate scene objects. Counts by result:";
        foreach (
            var verdict in all.GroupBy(c => c.Value, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
        )
        {
            var count = verdict.Count();
            yield return count + (count == 1 ? " object: " : " objects: ") + verdict.Key;
            if (count > listLimit)
                continue;
            foreach (var path in verdict.Select(c => c.Key).OrderBy(p => p, StringComparer.Ordinal))
                yield return "  " + path;
        }
    }
}
