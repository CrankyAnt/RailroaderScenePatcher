// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene;

internal static class ObjectUse {
    internal const string Decorative = "Decorative. Moving or disabling this group has no effect on gameplay.";
    internal const string CrossbuckUse = "Decorative. Moving or disabling this crossbuck has no effect on gameplay.";
    internal const string PartDecorative = "Decorative. Moving or disabling this part has no effect on gameplay.";
    internal const string ObjectDecorative = "Decorative. Moving or disabling this object has no effect on gameplay.";
    internal const string RoadBridgeDecorative = "This bridge is decorative. Edit its road in the Map Editor.";
    internal const string GroundMaskHolderUse =
        "This object's ground mask shapes terrain and vegetation. Moving or disabling the object changes the terrain.";
    internal const string ConstructionDependency =
        "Construction: the game shows or hides parts of this bridge by the construction state of its track segments.";
    const string MarkerGroupUse = "Moving the group keeps its track marker bindings. Disabling it unregisters its markers.";
    const string GroundMaskPrefix = "Ground mask: ";

    internal const string PickableToggle = "RollingStock.Controls.KeyValuePickableToggle", LanternControl = "Effects.LanternController",
        KeyValueObject = "KeyValue.Runtime.KeyValueObject";
    internal const string LanternSwitch = "Lantern switch", DoorToggle = "Door toggle", PlainToggle = "Toggle";
    const string TogglePrefix = "Toggle=", KeySeparator = ", key ";
    const string SavedStatesPrefix = "Saved states=", SavedIdPrefix = "id ", NoSavedId = "no id";
    const string SavedStatesBelowPrefix = "Saved states below=";
    const string TogglesBelowPrefix = "Toggles below=";
    const string NameTextPrefix = "Name text=";
    const string StoragePrefix = "Industry storage=";
    const string PilesPrefix = "Storage piles=";
    const string LogPondSelf = "Log pond=this object", LogPondsBelowPrefix = "Log ponds below=";

    internal static string UseInGame(SceneObservation selected, SceneObservation? group, bool stale = false, bool standsAlone = false,
        string? listedCategory = null) {
        var isPart = selected.GroupPath != null && !standsAlone;
        var namedPart = !standsAlone && (isPart || selected.SeparatePart);
        var segments = selected.ConnectionReferences.Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment).ToArray();
        var use = segments.Length != 0 ? ConstructionUse(segments, stale)
            : UseInGame(namedPart, isPart ? group?.Category : listedCategory ?? selected.Category, selected.Storage, selected.Bindings, standsAlone);
        if (selected.HoldsTrackMarkers) use = use == Decorative ? MarkerGroupUse : use + " " + MarkerGroupUse;
        return GroundMaskUse(use, isPart, selected.Dependencies, (isPart ? group?.Bridge : selected.Bridge) == BridgeKind.Road);
    }

    internal static string UseInGame(bool part, string? category, string? storage, IEnumerable<string>? bindings, bool standsAlone = false) {
        var lines = (bindings ?? Enumerable.Empty<string>()).Where(line => line != null).ToArray();
        var shown = storage ?? "industry storage";
        var interactive = Interactive(lines);
        if (interactive != null) return interactive;
        if (lines.Contains(LogPondSelf) || lines.Any(line => line.StartsWith(LogPondsBelowPrefix, StringComparison.Ordinal)))
            return "Log pond displays " + shown + ". Moving or disabling does not change industry storage.";
        return UseInGame(part, category, lines.Any(line => line.StartsWith(StoragePrefix, StringComparison.Ordinal)) ? storage : null, HoldsPiles(lines), standsAlone);
    }

    internal static string UseInGame(bool part, string? category, string? storage, bool holdsPiles, bool standsAlone = false) {
        if (storage != null) return "Displays " + storage + ". Moving or disabling it does not change industry storage.";
        if (!part && !standsAlone && category == SceneObjectCategories.GradeCrossing) return CrossbuckUse;
        if (category != SceneObjectCategories.IndustryProps && category != SceneObjectCategories.LoadingDocks && category != SceneObjectCategories.StorageDisplay)
            return standsAlone ? ObjectDecorative : part ? PartDecorative : Decorative;
        return "Decorative industry object. Moving or disabling it does not affect loading or unloading." + (holdsPiles ? " Storage piles still display." : "");
    }

    internal static string ConstructionUse(IEnumerable<ObservedReference> segments, bool stale) =>
        "The game shows or hides parts of this bridge, such as its steel and abutments, by the construction state of "
        + Prose.Join(segments.Select(s => ReferenceReadout.Id(ReferenceKind.Segment, s.Id, ReferenceReadout.Current(s.Status, stale)))) + ".";

    internal static string GroundMaskUse(string use, bool part, IEnumerable<string>? dependencies, bool roadBridge = false) {
        var hasMask = HoldsGroundMask(dependencies);
        if (roadBridge && !part && use == Decorative)
            return hasMask ? RoadBridgeDecorative + " " + GroundMaskHolderUse : RoadBridgeDecorative;
        if (!hasMask) return use;
        return use == Decorative || use == PartDecorative || use == ObjectDecorative ? GroundMaskHolderUse : use + " " + GroundMaskHolderUse;
    }

    internal static string GroundMaskDependency(bool self, IEnumerable<string>? holders, bool flattens, bool parts = true, bool group = false) {
        var names = (holders ?? Enumerable.Empty<string>()).ToArray();
        var who = self ? (group ? "group root" : "this " + (parts ? "part" : "object")) : String.Join(", ", names);
        return GroundMaskPrefix + who + (flattens ? " (flattens ground)" : "") + "; moving rebuilds terrain and vegetation at both positions.";
    }

    internal static bool HoldsGroundMask(IEnumerable<string>? dependencies) =>
        dependencies?.Any(line => line != null && line.StartsWith(GroundMaskPrefix, StringComparison.Ordinal)) == true;

    internal static string LakeSurfaceDependency(bool batched) => batched
        ? "This lake surface is fixed in the scene. Edit its lake masks in the Map Editor."
        : "Lake surface moves with this object. Edit native lake masks in the Map Editor.";

    internal static string StorageName(string? industry, string? load, string? industryComponentId, string? loadId) =>
        industry != null && load != null && !String.IsNullOrWhiteSpace(industry) && !String.IsNullOrWhiteSpace(load)
            ? Lower(load) + " storage of " + industry : "storage of load " + loadId + " at industry component " + industryComponentId;

    static string Lower(string word) => word.Length > 1 && Char.IsUpper(word[1]) ? word : Char.ToLowerInvariant(word[0]) + word.Substring(1);

    internal static string StorageBinding(string? industryComponentId, string? loadId) => StoragePrefix + industryComponentId + ", load " + loadId;
    internal static string PilesBinding(int count) => PilesPrefix + count.ToString(CultureInfo.InvariantCulture);
    static bool HoldsPiles(IEnumerable<string> bindings) => bindings.Any(line => line != null && line.StartsWith(PilesPrefix, StringComparison.Ordinal));

    internal static IReadOnlyList<string> LogPondBindings(bool self, int below, string? storage) {
        var lines = new List<string>();
        if (self) { lines.Add(LogPondSelf); if (storage != null) lines.Add(storage); }
        else if (below > 0) lines.Add(LogPondsBelowPrefix + below.ToString(CultureInfo.InvariantCulture));
        return lines;
    }

    internal static string ToggleKind(IEnumerable<string>? components) {
        var types = (components ?? Enumerable.Empty<string>()).ToArray();
        return types.Contains(LanternControl) ? LanternSwitch : SceneObjectRules.Animates(types) ? DoorToggle : PlainToggle;
    }
    internal static string ToggleBinding(string kind, string? key) => TogglePrefix + kind + (String.IsNullOrWhiteSpace(key) ? ", no key" : KeySeparator + key);
    internal static string KeyObjectBinding(string? id) => SavedStatesPrefix + (String.IsNullOrWhiteSpace(id) ? NoSavedId : SavedIdPrefix + id);
    internal static string KeyObjectsBelowBinding(int count) => SavedStatesBelowPrefix + count.ToString(CultureInfo.InvariantCulture);
    internal static string TogglesBelowBinding(int count) => TogglesBelowPrefix + count.ToString(CultureInfo.InvariantCulture);
    internal static string NameTextBinding(string text) => NameTextPrefix + text;

    static string? Interactive(IReadOnlyList<string> lines) {
        var said = new List<string>();
        foreach (var line in lines.Where(l => l.StartsWith(TogglePrefix, StringComparison.Ordinal))) {
            var body = line.Substring(TogglePrefix.Length);
            var at = body.IndexOf(KeySeparator, StringComparison.Ordinal);
            var kind = at < 0 ? body.Split(',')[0] : body.Substring(0, at);
            var key = at < 0 ? null : body.Substring(at + KeySeparator.Length);
            said.Add(kind + (key == null ? " (state not saved)." : " (saved under key " + key + ").") + " Disabled objects cannot be clicked.");
        }
        foreach (var line in lines.Where(l => l.StartsWith(SavedStatesPrefix, StringComparison.Ordinal))) {
            var value = line.Substring(SavedStatesPrefix.Length);
            said.Add(value.StartsWith(SavedIdPrefix, StringComparison.Ordinal)
                ? "Stores toggle states under saved ID " + value.Substring(SavedIdPrefix.Length) + ". Saving while disabled may erase those states."
                : "Holds toggle states with no saved ID (not saved).");
        }
        if (lines.Any(l => l.StartsWith(SavedStatesBelowPrefix, StringComparison.Ordinal)))
            said.Add("Disabling this object stops its parts from storing toggle states. Saving while disabled may erase those states.");
        foreach (var line in lines.Where(l => l.StartsWith(NameTextPrefix, StringComparison.Ordinal)))
            said.Add("Stores name text \"" + line.Substring(NameTextPrefix.Length) + "\", which moves with this object.");
        var below = lines.Where(l => l.StartsWith(TogglesBelowPrefix, StringComparison.Ordinal)).Select(l => l.Substring(TogglesBelowPrefix.Length)).FirstOrDefault();
        if (below != null) said.Add("Contains " + below + " interactive toggle(s) that work at the new location.");
        return said.Count == 0 ? null : String.Join(" ", said);
    }
}
