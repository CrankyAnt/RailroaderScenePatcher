// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime;

internal sealed class FeatureInstances(
    PatchEngine engine,
    string owner,
    IEnumerable<string> fileMarkerIds,
    Func<string, bool> applies
)
{
    internal sealed class Original(
        string key,
        PatchEngine.Modification modification,
        object template,
        TargetIdentity? mastController
    )
    {
        internal string Key => key;
        internal TargetIdentity Identity => modification.Identity;
        internal bool IsModObject => modification.Source != null;
        internal object Template => template;
        internal TargetIdentity? MastController => mastController;
    }

    readonly HashSet<string> markerIds = new(fileMarkerIds, StringComparer.Ordinal);

    SceneTargetHandler Scene => engine.Scene;

    internal Original? OriginalOf(string key, JObject item)
    {
        try
        {
            return OriginalIn(engine, owner, key, item);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal static bool? InOnePlaceOnly(PatchEngine engine, string owner, string key, JObject item)
    {
        if (!ApplyingPatches.CanStandInSeveralPlaces(item))
            return true;
        try
        {
            return OriginalIn(engine, owner, key, item) == null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    static Original? OriginalIn(PatchEngine engine, string owner, string key, JObject item)
    {
        var scene = engine.Scene;
        if (ModObjects.Scene(scene) == null)
            return null;
        var modification = PatchEngine.Parse(item, owner, key);
        var template = modification.Source is { } source
            ? engine.TemplateOf(modification, source)
            : engine.ResolveUnique(modification.Identity);
        var structure = modification.Identity.Structure;
        var mast = structure == ExistingEquipmentScene.MastStructure;
        var controller = mast
            ? modification.DestinationController ?? ControllerAbove(scene, modification.Identity)
            : null;
        return
            FamilyDescriptors.ByStructure(structure) is { } family
            && DuplicateState.FamilyRefusal(family.Id, (scene as IInspectionScene)?.FamiliesBelow(template)) == null
            && (!mast || controller != null)
            && (structure != CrossingPadScene.Structure || ModObjects.PadScene(scene) != null)
            ? new Original(key, modification, template, controller)
            : null;
    }

    static TargetIdentity? ControllerAbove(SceneTargetHandler scene, TargetIdentity mast) =>
        ModObjects
            .MastScene(scene)
            ?.MastControllers()
            .Select(controller => controller.Identity)
            .Where(mast.IsBelow)
            .OrderByDescending(controller => controller.Depth)
            .FirstOrDefault();

    internal JObject ItemOf(Original original, PlacedVariant variant)
    {
        var item = Copied(variant.Item, null, null);
        var from = original.Identity;
        var parent = ParentFor(original);
        var name = ModObjects.Path(ModObjects.NameOf(from.Path), owner, variant.Key);
        item["target"] = new TargetIdentity(
            from.Scene,
            parent == null ? name : parent + "/" + name,
            from.Component,
            ModObjects.StructureOf(from.Structure)
        ).ToJson();
        if (!original.IsModObject)
        {
            item[ModObjects.SourceMember] = from.ToJson();
            if (original.MastController is { } controller)
                item[ModObjects.DestinationControllerMember] = controller.ToJson();
            if (FixedPlaceOf(original, PatchEngine.Parse(variant.Item).State) is { } place)
                item["placement"] = PatchEditingSession.FixedJson(place);
            if (item["active"] == null && Scene.Read(original.Template).Active == false)
                item["active"] = false;
        }
        item.Remove(ReplacementMarkerIds.Member);
        if (ModObjects.IsSceneMarker(from.Structure))
            item[ReplacementMarkerIds.Member] = NewMarkerId(original, variant.Key);
        return item;
    }

    JObject Copied(JObject item, string? without, string? with)
    {
        var copy = PreservingJson.Copy(item);
        ModFeature.Write(copy, Array.Empty<ModFeature>());
        var needed = (copy["dependsOn"] as JArray ?? new JArray())
            .Select(id => (string?)id)
            .OfType<string>()
            .Where(id => id != without && applies(id));
        copy["dependsOn"] = new JArray((with == null ? needed : needed.Append(with)).Cast<object>().ToArray());
        return copy;
    }

    string? ParentFor(Original original)
    {
        var path = original.Identity.Path;
        var parent = ModObjects.ParentOf(path);
        if (original.MastController is { } controller)
            return controller.Path;
        if (original.IsModObject)
            return parent;
        var group = ModObjects.StandsBesideHolder(original.Identity.Structure) ? parent : GroupOf(original);
        return group == null ? parent : ModObjects.ParentOf(group);
    }

    string? GroupOf(Original original)
    {
        var path = original.Identity.Path;
        return
            Scene.HomeGroup(original.Template) is { } group
            && !ReferenceEquals(group, original.Template)
            && ModObjects.Host(Scene)?.PartPath(group, original.Template) is { } relative
            && path.EndsWith("/" + relative, StringComparison.Ordinal)
            ? path.Substring(0, path.Length - relative.Length - 1)
            : null;
    }

    Placement? FixedPlaceOf(Original original, ObjectState state)
    {
        if (original.Identity.Structure == CrossingPadScene.Structure)
            return
                state.Marker?.Location is { } location
                && engine.SceneTracks is { } tracks
                && FollowAnchor.At(location) is var anchor
                && TrackLocationRule.Problem(tracks, anchor) == null
                && engine.TrackPose(anchor) is var pose
                ? new Placement(pose.Position, pose.Rotation)
                : PlaceInMap(original.Template);
        if (state.Placement is not { } recorded)
            return null;
        var place = Plain(Scene.InMap(original.Template, recorded));
        return original.MastController is { } controller && (Scene as SceneCapabilities)?.MastCapability is { } masts
            ? Plain(masts.RecordForController(engine.ResolveUnique(controller), place))
            : place;
    }

    static Placement Plain(Placement placement) => new(placement.Position, placement.Rotation);

    Placement PlaceInMap(object target) =>
        Scene.Read(target).Placement is { } placement
            ? Plain(Scene.InMap(target, placement))
            : throw new InvalidOperationException("Map coordinates are unavailable");

    string NewMarkerId(Original original, string key)
    {
        var seed = (owner + "\n" + key).Aggregate(17, (hash, letter) => unchecked(hash * 31 + letter));
        return ModObjectOperations.NewMarkerId(
            Scene,
            original.Template,
            new Random(seed).Next,
            markerIds,
            markerIds,
            engine.OtherMarkerIdClaims(owner)
        );
    }

    internal JObject PartOf(Original original, JObject part, string instanceKey, TargetIdentity instance, object built)
    {
        var item = Copied(part, original.Key, instanceKey);
        var from = PatchEngine.ParseTarget(item["target"] as JObject);
        var target = from.At(
            instance.Path
                + ModObjects.Canonical(from.Path).Substring(ModObjects.Canonical(original.Identity.Path).Length)
        );
        if (!original.IsModObject)
        {
            var source = engine.ResolveUnique(from);
            Placement before = PlaceInMap(original.Template),
                now = PlaceInMap(built);
            if (target.MapPosition != null)
            {
                var at = GroupChecks.Carried(before, now, PlaceInMap(source)).Position;
                target.MapPosition = new[] { at[0], at[2] };
            }
            if (
                PatchEngine.Parse(item).State.Placement is { } recorded
                && !(recorded.SeparatePart ?? Scene.Read(source).Placement?.SeparatePart ?? false)
            )
                item["placement"] = PatchEditingSession.FixedJson(
                    Scene.Recorded(
                        engine.ResolveUnique(target),
                        GroupChecks.Carried(before, now, Plain(Scene.InMap(source, recorded)))
                    )
                );
        }
        item["target"] = target.ToJson();
        return item;
    }
}
