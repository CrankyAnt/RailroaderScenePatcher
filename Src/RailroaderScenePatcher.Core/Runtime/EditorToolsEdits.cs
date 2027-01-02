// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime;

public enum EditorToolsKind
{
    Sign,
    Structure,
    LightPole,
    Removed,
}

public sealed class EditorToolsEntry(string id, Placement placement, bool? active = null)
{
    public string Id { get; } = id ?? throw new ArgumentNullException(nameof(id));
    public Placement Placement { get; } = placement ?? throw new ArgumentNullException(nameof(placement));
    public bool? Active { get; } = active;

    internal bool Same(EditorToolsEntry other) =>
        Active == other.Active
        && Placement.Position.SequenceEqual(other.Placement.Position)
        && Placement.Rotation.SequenceEqual(other.Placement.Rotation);
}

internal sealed class OverriddenEdit(Placement placement, bool? active)
{
    internal const string Member = "rrEditorToolsEdit";
    internal const string RequiredVersion = VersionRequirement.Delivery;

    internal static OverriddenEdit Parse(JToken token)
    {
        if (token is not JObject edit || !ScenePatchSchema.Only(edit, ScenePatchSchema.OverriddenEdit))
            throw PatchEngine.Unsupported("Unsupported placement");
        return new OverriddenEdit(
            PatchEngine.CheckPlacement(
                PatchEngine.Numbers(edit["position"], 3),
                PatchEngine.Numbers(edit["rotation"], 4)
            ),
            edit["active"] is JToken visible
                ? PatchEngine.RequireBool(visible, "active in " + Member + " must be true or false")
                : null
        );
    }

    internal static bool IsIn(JObject item, EditorToolsEdit edit)
    {
        try
        {
            return item["placement"] is JObject placement
                && placement[Member] is { } overridden
                && Parse(overridden).Is(edit);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static JObject Json(EditorToolsEdit edit)
    {
        var at = edit.Placement;
        var json = new JObject
        {
            ["position"] = new JArray(at.Position.Cast<object>().ToArray()),
            ["rotation"] = new JArray(at.Rotation.Cast<object>().ToArray()),
        };
        if (edit.Active is { } visible)
            json["active"] = visible;
        return json;
    }

    internal bool Is(EditorToolsEdit edit) =>
        active == edit.Active
        && PatchEditingSession.SamePosition(placement.Position, edit.Placement.Position)
        && PatchEditingSession.SameRotation(placement.Rotation, edit.Placement.Rotation);
}

internal sealed class EditedModifications(string mod, Func<ScenePatchFile?> file, Func<string, bool> applied)
{
    IEnumerable<JObject> InUse(Func<JObject, bool> wanted) =>
        file()?.Items.Where(item => wanted(item) && applied(ScenePatchFile.Key(item))) ?? Enumerable.Empty<JObject>();

    internal bool HoldRecordOf(EditorToolsEdit edit, Func<JObject, bool> isOfItsObject) =>
        edit.Overrides(mod) && InUse(item => OverriddenEdit.IsIn(item, edit)).Any(isOfItsObject);

    internal (ScenePatchFile? File, int Version, int Links) LinkRevision =>
        (file(), file()?.Version ?? 0, InUse(MilestoneLink.IsIn).Count());

    internal IEnumerable<PatchEngine.Modification> Linked()
    {
        foreach (var item in InUse(MilestoneLink.IsIn).OrderBy(ScenePatchFile.Key, StringComparer.Ordinal))
        {
            PatchEngine.Modification modification;
            try
            {
                modification = PatchEngine.Parse(item, mod, ScenePatchFile.Key(item));
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            yield return modification;
        }
    }

    internal IEnumerable<TargetIdentity> AtEveryPlace()
    {
        var objects = file()?.Objects ?? Array.Empty<ObjectVariants>();
        var wholes = objects
            .Where(held => held.NamesModFeatures)
            .Select(held => held.Target)
            .OfType<TargetIdentity>()
            .ToArray();
        return objects
            .Where(held =>
                held.NamesModFeatures
                || held.Values.Any(MilestoneLink.IsIn)
                    && held.Target is { } part
                    && wholes.Any(whole =>
                        ApplyingPatches.IsPart(part, whole) || ApplyingPatches.IsAddedTo(held, whole)
                    )
            )
            .Select(held => held.Target)
            .OfType<TargetIdentity>();
    }

    internal IReadOnlyList<SectionEntry> Entries => file()?.Entries ?? Array.Empty<SectionEntry>();
}

public sealed class EditorToolsRemovals(IReadOnlyDictionary<string, string?> names, bool replaces)
{
    public static readonly EditorToolsRemovals None = new(new Dictionary<string, string?>(), true);

    public IReadOnlyDictionary<string, string?> Names { get; } = names;
    public bool Replaces { get; } = replaces;
}

public sealed class EditorToolsSection(
    IReadOnlyList<EditorToolsEntry>? entries,
    bool? supported = null,
    EditorToolsRemovals? removals = null
)
{
    public IReadOnlyList<EditorToolsEntry>? Entries { get; } = entries;
    public bool? Supported { get; } = supported;
    public EditorToolsRemovals? Removals { get; } = removals;
}

public sealed class EditorToolsLayer(
    string mod,
    IReadOnlyDictionary<EditorToolsKind, EditorToolsSection> sections,
    string? modName = null
)
{
    public string Mod { get; } = mod ?? throw new ArgumentNullException(nameof(mod));
    public string? ModName { get; } = modName;
    public IReadOnlyDictionary<EditorToolsKind, EditorToolsSection> Sections { get; } =
        sections ?? throw new ArgumentNullException(nameof(sections));
}

public sealed class EditorToolsData(
    IReadOnlyList<string> loadOrder,
    IReadOnlyList<EditorToolsLayer> layersBottomFirst,
    string? editedMod = null,
    IReadOnlyDictionary<EditorToolsKind, EditorToolsSection>? railroad = null
)
{
    public IReadOnlyList<string> LoadOrder { get; } = loadOrder;
    public IReadOnlyList<EditorToolsLayer> LayersBottomFirst { get; } = layersBottomFirst;
    public string? EditedMod { get; } = editedMod;
    public IReadOnlyDictionary<EditorToolsKind, EditorToolsSection>? Railroad { get; } = railroad;
}

public interface IEditorTools
{
    EditorToolsData Read();
    string? IdOf(EditorToolsKind kind, object target);
    object? Previewed { get; }
    bool KnowsPreview { get; }
    IReadOnlyList<KeyValuePair<string, object>> Objects(EditorToolsKind kind);
    IEnumerable<object> Above(object target);
    EditorToolsEntry? Original(EditorToolsKind kind, object target);
    string? ListedName(EditorToolsKind kind, object target);
    void Place(object target, Placement placement);
    bool CanRemove(EditorToolsKind kind);
    Action Remove(EditorToolsKind kind, string id);
    bool? ActiveBeforeRemoval(object target);
}

public abstract class EditorToolsStored
{
    private protected EditorToolsStored(EditorToolsLayer? layer, EditorToolsData data)
    {
        Mod = layer?.Mod;
        ModName = String.IsNullOrWhiteSpace(layer?.ModName) ? Mod : layer?.ModName;
        Underlying = Mod != null && Mod != data.EditedMod;
    }

    public string? Mod { get; }
    public string? ModName { get; }
    public bool Underlying { get; }
}

public sealed class EditorToolsRemoval : EditorToolsStored
{
    internal EditorToolsRemoval(string id, string name, EditorToolsLayer layer, EditorToolsData data)
        : base(layer, data) => (Id, Name) = (id, name);

    internal string Id { get; }
    public string Name { get; }
}

public sealed class EditorToolsEdit : EditorToolsStored
{
    static readonly EditorToolsLayer UnknownMod = new("", new Dictionary<EditorToolsKind, EditorToolsSection>());

    readonly EditorToolsEntry entry;
    readonly EditorToolsLayer? layer;
    readonly EditorToolsData data;
    readonly EditorToolsEdit? replaced;

    internal EditorToolsEdit(
        EditorToolsKind kind,
        EditorToolsEntry entry,
        EditorToolsLayer? layer,
        EditorToolsData data,
        EditorToolsEdit? replaced
    )
        : base(layer, data)
    {
        Kind = kind;
        this.entry = entry;
        this.layer = layer;
        this.data = data;
        this.replaced = replaced;
    }

    public EditorToolsKind Kind { get; }
    internal string Id => entry.Id;
    public bool? Active => entry.Active;
    public Placement Placement =>
        new Placement((double[])entry.Placement.Position.Clone(), (double[])entry.Placement.Rotation.Clone());

    public bool Overrides(string mod) => Mod == null || Mod == mod || Rank(Mod) > Rank(mod);

    int Rank(string mod)
    {
        for (var i = 0; i < data.LoadOrder.Count; i++)
            if (data.LoadOrder[i] == mod)
                return i;
        return -1;
    }

    internal bool Repeats(EditorToolsEntry other) => entry.Same(other);

    internal EditorToolsEdit AsOldCopy() =>
        new(Kind, entry, replaced == null ? UnknownMod : replaced.layer, data, null);

    internal bool Same(EditorToolsEdit other) => Mod == other.Mod && entry.Same(other.entry);
}

public sealed class EditorToolsEdits
{
    static readonly EditorToolsKind[] PlacedKinds =
    {
        EditorToolsKind.Sign,
        EditorToolsKind.Structure,
        EditorToolsKind.LightPole,
    };

    readonly IEditorTools source;
    readonly Action<string, ReportableText> warn;
    readonly HashSet<string> warned = new(StringComparer.Ordinal);
    readonly HashSet<EditorToolsKind> placed = new();
    Dictionary<EditorToolsKind, Dictionary<string, EditorToolsEdit>> edits = new();
    Dictionary<string, EditorToolsRemoval> removals = new();

    public EditorToolsEdits(IEditorTools source, Action<string, ReportableText> warn)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.warn = warn ?? throw new ArgumentNullException(nameof(warn));
    }

    internal EditorToolsEdit? Of(object target)
    {
        foreach (var kind in edits)
            if (source.IdOf(kind.Key, target) is { } id && kind.Value.TryGetValue(id, out var edit))
                return edit;
        return null;
    }

    internal EditorToolsRemoval? RemovalOf(object target)
    {
        if (removals.Count != 0)
            foreach (var id in EditorToolsFormat.RemovalIds(kind => source.IdOf(kind, target)))
                if (removals.TryGetValue(id, out var removal))
                    return removal;
        return null;
    }

    internal bool? ActiveBeforeRemoval(object target) =>
        RemovalOf(target) == null ? null : source.ActiveBeforeRemoval(target);

    internal bool CanEndRemovals => source.CanRemove(EditorToolsKind.Removed);

    internal Action End(EditorToolsRemoval removal) => source.Remove(EditorToolsKind.Removed, removal.Id);

    internal bool CanRemove(EditorToolsEdit edit) => source.CanRemove(edit.Kind);

    internal Action Remove(EditorToolsEdit edit) => source.Remove(edit.Kind, edit.Id);

    internal IReadOnlyCollection<EditorToolsKind> KindsActedOn => placed;

    public IEnumerable<object> Placed(EditorToolsKind kind) => source.Objects(kind).Select(item => item.Value);

    internal string? ListedName(EditorToolsKind kind, object target) => source.ListedName(kind, target);

    public bool HasPreview => source.Previewed != null;

    internal bool KnowsPreview => source.KnowsPreview;

    internal bool Previews(object target) =>
        source.Previewed is { } previewed
        && (ReferenceEquals(previewed, target) || Above(target).Any(above => ReferenceEquals(above, previewed)));

    internal IEnumerable<object> Above(object target) => source.Above(target);

    internal IReadOnlyList<(object Target, EditorToolsEdit? Edit)> Objects(EditorToolsKind kind)
    {
        _ = edits.TryGetValue(kind, out var known);
        return source
            .Objects(kind)
            .Select(item => (item.Value, known != null && known.TryGetValue(item.Key, out var edit) ? edit : null))
            .ToArray();
    }

    internal IEnumerable<(object Target, EditorToolsEdit Edit)> Edited()
    {
        foreach (var kind in placed.Where(edits.ContainsKey).ToArray())
        foreach (var (target, edit) in Objects(kind))
            if (edit != null)
                yield return (target, edit);
    }

    internal EditorToolsEntry? OriginalWhileMoved(object target)
    {
        var previewed = ReferenceEquals(source.Previewed, target);
        return placed
            .Where(kind => previewed || Of(target)?.Kind == kind)
            .Select(kind => source.Original(kind, target))
            .FirstOrDefault(original => original != null);
    }

    internal EditorToolsEntry? Original(EditorToolsKind kind, object target) => source.Original(kind, target);

    internal void Place(object target, Placement placement) => source.Place(target, placement);

    internal void BeginLoad()
    {
        warned.Clear();
        placed.Clear();
        Refresh();
    }

    internal IReadOnlyList<object> Acted(EditorToolsKind kind)
    {
        var before = Known(kind);
        placed.Add(kind);
        Refresh();
        var after = Known(kind);
        return source
            .Objects(kind)
            .Where(item =>
            {
                var was = before.TryGetValue(item.Key, out var old) ? old : null;
                var now = after.TryGetValue(item.Key, out var current) ? current : null;
                return was == null ? now != null : now == null || !was.Same(now);
            })
            .Select(item => item.Value)
            .ToArray();
    }

    internal IReadOnlyList<object> ActedOnRemovals()
    {
        var before = removals;
        Refresh();
        return source
            .Objects(EditorToolsKind.Removed)
            .Where(item => before.ContainsKey(item.Key) != removals.ContainsKey(item.Key))
            .Select(item => item.Value)
            .ToArray();
    }

    Dictionary<string, EditorToolsEdit> Known(EditorToolsKind kind) =>
        edits.TryGetValue(kind, out var known) ? known : new();

    void Refresh()
    {
        edits = new();
        removals = new();
        try
        {
            var data = source.Read();
            foreach (var kind in PlacedKinds)
                if (Compose(kind, data) is { Count: not 0 } composed)
                    edits.Add(kind, composed);
            removals = ComposeRemovals(data);
        }
        catch (Exception e)
        {
            edits.Clear();
            WarnOnce(
                "editor-tools",
                "The patcher couldn't read which objects RR Editor Tools places, so it leaves them out of account: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ".",
                ReportTo.PatcherAuthor
            );
        }
    }

    Dictionary<string, EditorToolsEdit> Compose(EditorToolsKind kind, EditorToolsData data)
    {
        var composed = new Dictionary<string, EditorToolsEdit>(StringComparer.Ordinal);
        bool? supported = null;
        foreach (var layer in data.LayersBottomFirst)
        {
            if (!layer.Sections.TryGetValue(kind, out var section))
                continue;
            supported = section.Supported ?? supported;
            if (section.Entries == null)
                continue;
            var below = composed;
            composed = new Dictionary<string, EditorToolsEdit>(StringComparer.Ordinal);
            foreach (var entry in section.Entries)
                Add(entry, layer, below);
        }
        var railroad = data.Railroad != null && data.Railroad.TryGetValue(kind, out var stored) ? stored : null;
        if (supported == false || railroad?.Supported == false)
        {
            WarnOnce(
                "editor-tools/" + kind,
                "RR Editor Tools stores its edits of "
                    + Plural(kind)
                    + " in a format that this version of the patcher can't read. The patcher treats "
                    + Plural(kind)
                    + " as if RR Editor Tools didn't move them. Check for an update of Scene Patcher."
            );
            return new Dictionary<string, EditorToolsEdit>();
        }
        foreach (var entry in railroad?.Entries ?? Array.Empty<EditorToolsEntry>())
            Add(entry, null, composed);
        return composed;

        void Add(EditorToolsEntry entry, EditorToolsLayer? layer, Dictionary<string, EditorToolsEdit> below) =>
            composed[entry.Id] =
                below.TryGetValue(entry.Id, out var known) && known.Repeats(entry)
                    ? known
                    : new EditorToolsEdit(kind, entry, layer, data, known);
    }

    Dictionary<string, EditorToolsRemoval> ComposeRemovals(EditorToolsData data)
    {
        var composed = new Dictionary<string, EditorToolsRemoval>(StringComparer.Ordinal);
        bool? supported = null;
        foreach (var layer in data.LayersBottomFirst)
        {
            if (!layer.Sections.TryGetValue(EditorToolsKind.Removed, out var section))
                continue;
            supported = section.Supported ?? supported;
            if (section.Removals is not { } removed)
                continue;
            var below = composed;
            if (removed.Replaces)
                composed = new Dictionary<string, EditorToolsRemoval>(StringComparer.Ordinal);
            foreach (var item in removed.Names)
                if (item.Value is not { } name)
                    _ = composed.Remove(item.Key);
                else
                    composed[item.Key] = below.TryGetValue(item.Key, out var known)
                        ? known
                        : new EditorToolsRemoval(item.Key, name, layer, data);
        }
        if (supported != false)
            return composed;
        WarnOnce(
            "editor-tools/" + EditorToolsKind.Removed,
            "RR Editor Tools stores its list of removed objects in a format that this version of the patcher can't read. "
                + "The patcher treats those objects as if RR Editor Tools didn't remove them. Check for an update of Scene Patcher."
        );
        return new Dictionary<string, EditorToolsRemoval>();
    }

    void WarnOnce(string key, string message, ReportTo reportTo = ReportTo.Nobody)
    {
        if (warned.Add(key))
            warn(key, new(message, reportTo));
    }

    static string Plural(EditorToolsKind kind) =>
        kind switch
        {
            EditorToolsKind.Sign => "signs",
            EditorToolsKind.Structure => "buildings",
            EditorToolsKind.LightPole => "light poles",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
}
