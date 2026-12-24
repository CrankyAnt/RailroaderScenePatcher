// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Game;
using Game.MapEditor;
using Game.Mow;
using Game.State;
using HarmonyLib;
using Helpers.Culling;
using Model.Database;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using Track.Data;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class EditorToolsAccess : IEditorTools
{
    const string Id = "crankyant.scene-patcher.editor-tools";
    const string AssemblyName = "RREditorTools";
    const string SectionPrefix = "seado.rr-world-setup/";
    const string KnownVersion = "1";
    const double RotationTolerance = 0.005;
    const string ManagedSignName = "Sign ";

    static readonly (EditorToolsKind Kind, string Section, string Tool, string Store)[] Kinds =
    {
        (EditorToolsKind.Sign, "signs-v", ".SignTools", ".EditorSignStore"),
        (EditorToolsKind.Structure, "structures-v", ".StructureTools", ".EditorStructureStore"),
        (EditorToolsKind.LightPole, "lights-v", ".LightingTools", ".EditorLightingStore"),
    };
    static readonly Dictionary<EditorToolsKind, Records> recorded = new();
    static readonly Dictionary<EditorToolsKind, Store> stores = new();
    static readonly bool hasExtraSections = MemberCheck.Field<MapDTO>(
        "_extraSections",
        typeof(IDictionary<string, JToken>)
    );
    static HarmonyScope? harmony;
    static FieldInfo? preview,
        previewTarget;
    static MethodInfo? refreshStructure;
    static Action<EditorToolsKind>? acted;

    readonly Dictionary<
        string,
        (DateTime Written, long Length, Dictionary<EditorToolsKind, EditorToolsSection> Sections)
    > files = new(StringComparer.OrdinalIgnoreCase);
    readonly ConditionalWeakTable<GameObject, Dictionary<EditorToolsKind, string>> ids = new();
    readonly ConditionalWeakTable<object, PlaceInParent> originals = new();

    sealed class Records(
        FieldInfo all,
        FieldInfo target,
        FieldInfo position,
        FieldInfo rotation,
        FieldInfo? active,
        FieldInfo? listedName
    )
    {
        internal static Records? Of(Assembly assembly, EditorToolsKind kind)
        {
            var (owner, all, record, target, position) = kind switch
            {
                EditorToolsKind.Sign => ("SignTools", "Originals", "OriginalSign", "Object", "Position"),
                EditorToolsKind.Structure => ("StructureCatalog", "Registered", "Entry", "Root", "Position"),
                _ => ("LightingTools", "Originals", "OriginalPole", "Object", "GamePosition"),
            };
            var type = assembly.GetType(AssemblyName + "." + owner);
            var entry = type?.GetNestedType(record, HarmonyHost.AllFlags);
            var active = kind == EditorToolsKind.LightPole ? Field(entry, "Active", typeof(bool)) : null;
            var listedName = kind == EditorToolsKind.Structure ? Field(entry, "Description", typeof(string)) : null;
            return
                Field(type, all, typeof(IDictionary)) is { IsStatic: true } known
                && Field(entry, target, typeof(GameObject)) is { } itsTarget
                && Field(entry, position, typeof(Vector3)) is { } itsPosition
                && Field(entry, "Rotation", typeof(Quaternion)) is { } itsRotation
                && (kind != EditorToolsKind.LightPole || active != null)
                ? new Records(known, itsTarget, itsPosition, itsRotation, active, listedName)
                : null;
        }

        internal IEnumerable<(string Id, GameObject Target, object Record)> All()
        {
            if (all.GetValue(null) is not IDictionary known)
                yield break;
            foreach (DictionaryEntry item in known)
                if (item.Key is string id && item.Value is { } record && target.GetValue(record) is GameObject found)
                    if (found != null)
                        yield return (id, found, record);
        }

        internal Vector3 Position(object record) => (Vector3)position.GetValue(record);

        internal Quaternion Rotation(object record) => (Quaternion)rotation.GetValue(record);

        internal bool? Active(object record) => (bool?)active?.GetValue(record);

        internal bool HasListedNames => listedName != null;

        internal string? ListedName(object record) => (string?)listedName?.GetValue(record);
    }

    sealed class Store(FieldInfo applies, Action<MapEditor, JToken, JToken> replaceAndRegister)
    {
        internal static Store? Of(Type? type) =>
            Field(type, "_applyMapState", typeof(Action<string>)) is { IsStatic: true } applies
            && HarmonyHost.FindMethod(type, "ReplaceAndRegister", typeof(MapEditor), typeof(JToken), typeof(JToken))
                is { IsStatic: true } method
            && method.ReturnType == typeof(void)
                ? new Store(
                    applies,
                    (Action<MapEditor, JToken, JToken>)method.CreateDelegate(typeof(Action<MapEditor, JToken, JToken>))
                )
                : null;

        internal bool Ready => applies.GetValue(null) != null;

        internal void Replace(MapEditor editor, JToken before, JToken after) =>
            replaceAndRegister(editor, before, after);
    }

    sealed class PlaceInParent(string id, Vector3 position, Quaternion rotation, bool? active)
    {
        internal readonly string Id = id;
        internal readonly Vector3 Position = position;
        internal readonly Quaternion Rotation = rotation;
        internal readonly bool? Active = active;
    }

    EditorToolsAccess() { }

    internal static EditorToolsAccess? Connect(Action<EditorToolsKind> whenActed)
    {
        Remove();
        try
        {
            if (LoadedAssembly() is not { } assembly)
                return null;
            harmony = HarmonyHost.Install(
                Id,
                patcher =>
                {
                    foreach (var (kind, _, tool, store) in Kinds)
                    {
                        if (
                            HarmonyHost.FindMethod(
                                assembly.GetType(AssemblyName + tool),
                                "ApplySerialized",
                                typeof(string)
                            )
                            is not { } method
                        )
                            continue;
                        if (Records.Of(assembly, kind) is not { } records)
                            continue;
                        patcher.Patch(method, postfix: new HarmonyMethod(typeof(EditorToolsAccess), nameof(Acted)));
                        recorded.Add(kind, records);
                        if (Store.Of(assembly.GetType(AssemblyName + store)) is { } found)
                            stores.Add(kind, found);
                    }
                },
                Forget
            );
            var gizmo = assembly.GetType(AssemblyName + ".PoleGizmoEditor");
            preview = Field(gizmo, "_current", typeof(UnityEngine.Object)) is { IsStatic: true } current
                ? current
                : null;
            previewTarget = Field(gizmo, "_target", typeof(GameObject));
            refreshStructure = HarmonyHost.FindMethod(
                assembly.GetType(AssemblyName + ".StructureRendering"),
                "Refresh",
                typeof(GameObject)
            );
            acted = whenActed;
        }
        catch (Exception e)
        {
            Forget();
            PatcherLog.Debug(
                "The patcher couldn't follow the edits of RR Editor Tools: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        return new EditorToolsAccess();
    }

    internal static void Remove()
    {
        acted = null;
        harmony?.Dispose();
        harmony = null;
    }

    static void Forget()
    {
        recorded.Clear();
        stores.Clear();
    }

    static FieldInfo? Field(Type? type, string name, Type expected) =>
        type?.GetField(name, HarmonyHost.AllFlags) is { } field && expected.IsAssignableFrom(field.FieldType)
            ? field
            : null;

    static Assembly? LoadedAssembly() =>
        AppDomain
            .CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly =>
                assembly.GetName().Name == AssemblyName
                && HarmonyHost.FindPropertyGetter(assembly.GetType(AssemblyName + ".ModEntry"), "IsLoaded")
                    is { IsStatic: true } loaded
                && loaded.Invoke(null, null) is true
            );

    static void Acted(MethodBase __originalMethod)
    {
        try
        {
            foreach (var (kind, _, tool, _) in Kinds)
                if (__originalMethod.DeclaringType?.FullName == AssemblyName + tool)
                    acted?.Invoke(kind);
        }
        catch (Exception e)
        {
            PatcherLog.Error(
                "The patcher couldn't check the objects that RR Editor Tools placed. " + PatcherLog.ReportToAuthor,
                e
            );
        }
    }

    public EditorToolsData Read()
    {
        var packs = AssetPackManager.Shared?.OrderedPacks
            ?? throw new InvalidOperationException("Load order unavailable");
        var roots = packs
            .Select(pack =>
                (pack.Store.Identifier, pack.Info?.Name, Root: WithSeparator(Path.GetFullPath(pack.Store.BasePath)))
            )
            .ToArray();
        var editing = ActiveMapDefinition.IsEditTarget;
        var live = editing ? LiveSections() : null;
        var map = ActiveMapDefinition.MapDataAbsolutePath;
        var layers = new List<EditorToolsLayer>();
        foreach (var path in ActiveMapDefinition.MapLayerDataPaths?.Reverse() ?? Enumerable.Empty<string>())
            AddFile(path);
        if (live == null)
            AddFile(map);
        foreach (var path in ActiveMapDefinition.AppliedPatchDataPaths ?? Array.Empty<string>())
            AddFile(path);
        var editedMod = editing ? ModScenePatchFiles.EditedModId() : null;
        if (live != null)
            layers.Add(new EditorToolsLayer(editedMod ?? "", live));
        return new EditorToolsData(
            roots.Select(root => root.Identifier).ToArray(),
            layers,
            editedMod,
            editing ? null : RailroadSections()
        );

        void AddFile(string? path)
        {
            if (String.IsNullOrEmpty(path) || !File.Exists(path))
                return;
            var full = Path.GetFullPath(path);
            var owner = roots
                .Where(root => full.StartsWith(root.Root, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(root => root.Root.Length)
                .FirstOrDefault();
            layers.Add(new EditorToolsLayer(owner.Identifier ?? "", FileSections(full), owner.Name));
        }
    }

    static string WithSeparator(string root) =>
        root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

    Dictionary<EditorToolsKind, EditorToolsSection> FileSections(string path)
    {
        var file = new FileInfo(path);
        if (
            files.TryGetValue(path, out var known)
            && known.Written == file.LastWriteTimeUtc
            && known.Length == file.Length
        )
            return known.Sections;
        var sections = new Dictionary<EditorToolsKind, EditorToolsSection>();
        using (var reader = new JsonTextReader(new StreamReader(path)))
        {
            reader.Read();
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var key = (string?)reader.Value ?? "";
                reader.Read();
                if (KindOf(key) == null)
                    reader.Skip();
                else
                    Add(sections, key, JToken.Load(reader));
            }
        }
        files[path] = (file.LastWriteTimeUtc, file.Length, sections);
        return sections;
    }

    static Dictionary<EditorToolsKind, EditorToolsSection>? LiveSections()
    {
        if (EditedMap() is not { BaseMapData: { } map })
            return null;
        MemberCheck.Require(hasExtraSections, typeof(MapDTO), "_extraSections");
        var sections = new Dictionary<EditorToolsKind, EditorToolsSection>();
        foreach (var section in ExtraSections(map) ?? Enumerable.Empty<KeyValuePair<string, JToken>>())
            Add(sections, section.Key, section.Value);
        foreach (var (kind, _, _, _) in Kinds)
            if (!sections.ContainsKey(kind))
                sections.Add(kind, new EditorToolsSection(Array.Empty<EditorToolsEntry>(), recorded.ContainsKey(kind)));
        return sections;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IDictionary<string, JToken>? ExtraSections(MapDTO map) => map._extraSections;

    static Dictionary<EditorToolsKind, EditorToolsSection> RailroadSections()
    {
        var sections = new Dictionary<EditorToolsKind, EditorToolsSection>();
        var state = StateManager.Shared;
        if (state == null || state.Storage?.GameKeyValueObject is not { } stored)
            return sections;
        foreach (var key in stored.Keys.Where(key => KindOf(key) != null).ToArray())
            if (stored.Get(key) is { IsNull: false } value && value.StringValue is { Length: > 0 } text)
                Add(sections, key, JToken.Parse(text));
        return sections;
    }

    static (EditorToolsKind Kind, string Version)? KindOf(string key)
    {
        foreach (var (kind, section, _, _) in Kinds)
            if (key.StartsWith(SectionPrefix + section, StringComparison.Ordinal))
                return (kind, key.Substring(SectionPrefix.Length + section.Length));
        return null;
    }

    static void Add(Dictionary<EditorToolsKind, EditorToolsSection> sections, string key, JToken content)
    {
        if (KindOf(key) is not { } found)
            return;
        if (found.Version != KnownVersion || !recorded.ContainsKey(found.Kind))
            sections[found.Kind] = new EditorToolsSection(null, false);
        else if (!sections.ContainsKey(found.Kind))
            sections.Add(found.Kind, SectionOf(found.Kind, content));
    }

    static EditorToolsSection SectionOf(EditorToolsKind kind, JToken content)
    {
        if (content.Type == JTokenType.Null)
            return new EditorToolsSection(Array.Empty<EditorToolsEntry>(), true);
        if (content is not JObject section)
            return new EditorToolsSection(null, false);
        bool? supported = section["Version"] is { } version
            ? version.Type == JTokenType.Integer && (long)version == 1
            : null;
        if (section["Edits"] is not { } edits)
            return new EditorToolsSection(null, supported);
        try
        {
            var entries = edits
                .Children<JObject>()
                .Where(edit => kind != EditorToolsKind.LightPole || (bool?)edit["Added"] != true)
                .Select(edit => EntryOf(kind, edit))
                .ToArray();
            if (entries.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
                supported = false;
            return new EditorToolsSection(entries, supported);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        {
            return new EditorToolsSection(null, false);
        }
    }

    static EditorToolsEntry EntryOf(EditorToolsKind kind, JObject edit)
    {
        double Number(string name) => edit[name] is { } value ? (float)value : 0;
        var position = new[] { Number("X"), Number("Y"), Number("Z") };
        var half = Number("Yaw") * Math.PI / 360;
        var rotation =
            kind == EditorToolsKind.LightPole
                ? new[] { 0, Math.Sin(half), 0, Math.Cos(half) }
                : new[] { Number("Qx"), Number("Qy"), Number("Qz"), Number("Qw") };
        PatchEngine.CheckPlacement(position, rotation);
        if (Math.Abs(QuaternionMath.Length(rotation) - 1) > RotationTolerance)
            throw new InvalidOperationException("An edit's rotation isn't a unit quaternion");
        return new EditorToolsEntry(
            (string?)edit["Id"] ?? throw new InvalidOperationException("An edit has no ID"),
            new Placement(position, QuaternionMath.Normalize(rotation)),
            kind == EditorToolsKind.LightPole ? (bool?)edit["Hidden"] != true : null
        );
    }

    public string? IdOf(EditorToolsKind kind, object target)
    {
        var go = target as GameObject;
        if (go == null)
            return null;
        var known = ids.GetOrCreateValue(go);
        if (!known.TryGetValue(kind, out var id))
            known.Add(
                kind,
                id = kind switch
                {
                    EditorToolsKind.Sign => SignId(go.transform),
                    EditorToolsKind.Structure => StructureId(go.transform),
                    _ => String.Join("/", Upward(go.transform).Select(part => part.name).Reverse()),
                }
            );
        return id;
    }

    public object? Previewed
    {
        get
        {
            var session = preview?.GetValue(null) as UnityEngine.Object;
            var target = session == null ? null : previewTarget?.GetValue(session) as GameObject;
            return target == null ? null : target;
        }
    }

    public bool KnowsPreview => preview != null && previewTarget != null;

    public IReadOnlyList<KeyValuePair<string, object>> Objects(EditorToolsKind kind)
    {
        var found = new List<KeyValuePair<string, object>>();
        if (!recorded.TryGetValue(kind, out var records))
            return found;
        foreach (var (id, target, record) in records.All())
        {
            found.Add(new KeyValuePair<string, object>(id, target));
            if (originals.TryGetValue(record, out _))
                continue;
            var parent = target.transform.parent;
            var position = SceneCoordinates.ToScene(records.Position(record), movesWithOrigin: true);
            var rotation = records.Rotation(record);
            originals.Add(
                record,
                parent == null
                    ? new PlaceInParent(id, records.Position(record), rotation, records.Active(record))
                    : new PlaceInParent(
                        id,
                        parent.InverseTransformPoint(position),
                        Quaternion.Inverse(parent.rotation) * rotation,
                        records.Active(record)
                    )
            );
        }
        return found;
    }

    public IEnumerable<object> Above(object target)
    {
        var go = target as GameObject;
        return go == null ? Enumerable.Empty<object>() : Upward(go.transform.parent).Select(part => part.gameObject);
    }

    public EditorToolsEntry? Original(EditorToolsKind kind, object target)
    {
        if (!recorded.TryGetValue(kind, out var records))
            return null;
        foreach (var (_, found, record) in records.All())
            if (ReferenceEquals(found, target) && originals.TryGetValue(record, out var original))
            {
                var parent = found.transform.parent;
                var at =
                    parent == null
                        ? original.Position
                        : SceneCoordinates.ToMap(parent.TransformPoint(original.Position));
                var turn = parent == null ? original.Rotation : parent.rotation * original.Rotation;
                return new EditorToolsEntry(
                    original.Id,
                    new Placement(
                        new double[] { at.x, at.y, at.z },
                        QuaternionMath.Normalize(new double[] { turn.x, turn.y, turn.z, turn.w })
                    ),
                    original.Active
                );
            }
        return null;
    }

    public string? ListedName(EditorToolsKind kind, object target) =>
        recorded.TryGetValue(kind, out var records) && records.HasListedNames
            ? records
                .All()
                .Where(item => ReferenceEquals(item.Target, target))
                .Select(item => records.ListedName(item.Record))
                .FirstOrDefault()
            : null;

    public void Place(object target, Placement placement)
    {
        var go = target as GameObject;
        if (go == null)
            throw new InvalidOperationException("The object no longer exists");
        var (at, turn) = (placement.Position, placement.Rotation);
        go.transform.SetPositionAndRotation(
            SceneCoordinates.ToScene(new Vector3((float)at[0], (float)at[1], (float)at[2]), movesWithOrigin: true),
            new Quaternion((float)turn[0], (float)turn[1], (float)turn[2], (float)turn[3])
        );
        Physics.SyncTransforms();
        foreach (var culler in go.GetComponentsInChildren<RendererCuller>(true))
            if (culler.isActiveAndEnabled)
                culler.RequestUpdateCullingPosition();
        refreshStructure?.Invoke(null, new object[] { go });
    }

    public bool CanRemove(EditorToolsKind kind) =>
        stores.TryGetValue(kind, out var store)
        && store.Ready
        && EditedMap() is { } editor
        && Section(editor, kind) != null;

    public Action Remove(EditorToolsKind kind, string id)
    {
        if (!CanRemove(kind) || EditedMap() is not { } editor || Section(editor, kind) is not { } section)
            throw new InvalidOperationException("The edits of RR Editor Tools aren't available");
        var store = stores[kind];
        var before = section.DeepClone();
        var after = section.DeepClone();
        var removed = (after["Edits"]?.Children<JObject>() ?? Enumerable.Empty<JObject>())
            .Where(edit => (string?)edit["Id"] == id)
            .ToArray();
        if (removed.Length != 1)
            throw new InvalidOperationException("The edit isn't in the edited mod");
        removed[0].Remove();
        store.Replace(editor, before, after);
        return () => store.Replace(editor, after, before);
    }

    static MapEditor? EditedMap()
    {
        var controller = MapEditorController.Shared;
        return controller == null || controller.MapEditor is not { BaseMapData: not null } editor ? null : editor;
    }

    static JToken? Section(MapEditor editor, EditorToolsKind kind)
    {
        if (!hasExtraSections)
            return null;
        var name = Kinds.First(known => known.Kind == kind).Section;
        return
            ExtraSections(editor.BaseMapData) is { } sections
            && sections.TryGetValue(SectionPrefix + name + KnownVersion, out var section)
            ? section
            : null;
    }

    static IEnumerable<Transform> Upward(Transform transform)
    {
        for (var part = transform; part != null; part = part.parent)
            yield return part;
    }

    static string SignId(Transform sign)
    {
        var parent = sign.parent;
        return
            parent != null
            && parent.GetComponent<SignController>() != null
            && sign.name.StartsWith(ManagedSignName, StringComparison.Ordinal)
            ? "managed:" + sign.name.Substring(ManagedSignName.Length)
            : "scene:" + StablePath(sign, _ => 0);
    }

    static string StructureId(Transform structure)
    {
        var roots = structure.gameObject.scene.GetRootGameObjects();
        return "scene:"
            + Uri.EscapeDataString(structure.gameObject.scene.name)
            + "/"
            + StablePath(structure, part => roots.Count(root => root.name == part.name));
    }

    static string StablePath(Transform transform, Func<Transform, int> perOtherSibling) =>
        String.Join(
            "/",
            Upward(transform)
                .Select(part => Uri.EscapeDataString(part.name) + "[" + IndexOf(part, perOtherSibling) + "]")
                .Reverse()
        );

    static int IndexOf(Transform part, Func<Transform, int> perOtherSibling)
    {
        var parent = part.parent;
        if (parent == null)
            return 0;
        int same = 0,
            other = 0;
        var name = part.name;
        for (var i = 0; i < part.GetSiblingIndex(); i++)
            if (parent.GetChild(i).name == name)
                same++;
            else
                other++;
        return other == 0 ? same : same + other * perOtherSibling(part);
    }
}
