// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static PerformanceProbe.SceneReads;

namespace PerformanceProbe;

internal static class EventHandlers {
    const int TargetLimit = 32, SourceLimit = 200;
    const string PatcherAssembly = "RailroaderScenePatcher";

    static readonly Dictionary<string, string[]> TargetFields = new() {
        ["static"] = ["field", "kind", "label", "member", "path", "type"],
        ["objects"] = ["field", "kind", "label", "member", "path", "pathContains", "type"],
        ["scene"] = ["component", "field", "kind", "label", "member", "path", "scene"],
        ["eventBus"] = ["kind", "label", "type"],
    };

    static readonly Dictionary<string, string[]> TargetRequired = new() {
        ["static"] = ["kind", "member", "path", "type"],
        ["objects"] = ["kind", "member", "type"],
        ["scene"] = ["component", "kind", "member", "path", "scene"],
        ["eventBus"] = ["kind", "type"],
    };

    internal static IReadOnlyList<JObject> Targets(JObject q) {
        if (q["targets"] is not JArray targets || targets.Count < 1 || targets.Count > TargetLimit || targets.Any(t => t is not JObject))
            throw new InvalidDataException("targets must be an array of 1 to " + TargetLimit + " objects");
        var list = targets.OfType<JObject>().ToList();
        foreach (var t in list) Validate(t);
        return list;
    }

    static void Validate(JObject t) {
        var kind = t["kind"]?.Type == JTokenType.String ? (string?)t["kind"] : null;
        if (kind == null || !TargetFields.TryGetValue(kind, out var allowed))
            throw new InvalidDataException("target kind must be static, objects, scene or eventBus: " + t.ToString(Formatting.None));
        foreach (var p in t.Properties()) {
            if (!allowed.Contains(p.Name))
                throw new InvalidDataException("field '" + p.Name + "' is not allowed for a " + kind + " target");
            if (p.Value.Type != JTokenType.String || (string?)p.Value is not { Length: > 0 and <= 300 })
                throw new InvalidDataException("target field '" + p.Name + "' must be a non-empty string of at most 300 characters");
        }
        foreach (var r in TargetRequired[kind]) if (t[r] == null) throw new InvalidDataException("a " + kind + " target needs '" + r + "'");
        if (kind != "scene" && (string?)t["path"] is { } path && path.Split('.').Any(string.IsNullOrEmpty))
            throw new InvalidDataException("path must be member names separated by '.': '" + path + "'");
    }

    static string Text(JObject t, string name) =>
        (string?)t[name] ?? throw new InvalidDataException("target field " + name + " is missing");

    internal static JObject Read(JObject t) {
        var kind = (string?)t["kind"];
        var row = new JObject { ["label"] = (string?)t["label"] ?? Describe(t), ["kind"] = kind, ["target"] = t.DeepClone() };
        try {
            if (kind == "eventBus") {
                row["eventBus"] = EventBusSubscribers(Text(t, "type"));
                return row;
            }
            var sources = new List<object>();
            var located = new List<string?>();
            if (kind == "static") {
                var type = TypeNamed(Text(t, "type"));
                sources.Add(Chain(type, null, Text(t, "path")));
                located.Add(Text(t, "type") + "." + Text(t, "path"));
            } else if (kind == "objects") {
                var type = TypeNamed(Text(t, "type"));
                if (!typeof(UnityEngine.Object).IsAssignableFrom(type))
                    throw new InvalidDataException(type.FullName + " is not a UnityEngine.Object type");
                var filter = (string?)t["pathContains"];
                var path = (string?)t["path"];
                foreach (var o in Resources.FindObjectsOfTypeAll(type)) {
                    if (o == null) continue;
                    GameObject? go = o is Component component ? component.gameObject : o as GameObject;
                    if (go != null && !go.scene.IsValid()) continue;
                    var p = go != null ? FullPath(go.transform) : o.name;
                    if (filter != null && (p == null || p.IndexOf(filter, StringComparison.Ordinal) < 0)) continue;
                    if (sources.Count >= SourceLimit) {
                        row["truncated"] = true;
                        break;
                    }
                    sources.Add(path == null ? o : Chain(o.GetType(), o, path));
                    located.Add(p);
                }
            } else {
                var scene = Text(t, "scene");
                var path = Text(t, "path");
                var componentName = Text(t, "component");
                var go = ResolveScenePath(scene, path);
                var matches = go.GetComponents<Component>().Where(c => c != null && Derives(c.GetType(), componentName)).ToArray();
                if (matches.Length != 1) {
                    throw new InvalidOperationException("component " + componentName + " on " + scene + ":" + path + ": " + matches.Length
                        + " found (exactly one required)");
                }
                sources.Add(matches[0]);
                located.Add(FullPath(go.transform));
            }
            var list = new JArray();
            for (int i = 0; i < sources.Count; i++)
                list.Add(SourceHandlers(sources[i], located[i], Text(t, "member"), (string?)t["field"]));
            row["sourceCount"] = list.Count;
            row["sources"] = list;
        } catch (Exception e) {
            row["error"] = e.GetType().Name + ": " + e.Message;
        }
        return row;
    }

    internal static int PatcherCount(JToken row) {
        if (row["eventBus"] is JObject bus) return (int)(bus["patcherHandlerCount"] ?? 0);
        return row["sources"] is JArray sources ? sources.Sum(s => (int)(s["patcherHandlerCount"] ?? 0)) : 0;
    }

    static string Describe(JObject t) {
        var kind = (string?)t["kind"];
        return kind + " " + ((string?)t["type"] ?? (string?)t["scene"] + ":" + (string?)t["path"] + " " + (string?)t["component"])
            + (kind == "static" ? "." + (string?)t["path"] : "") + (t["member"] != null ? " " + (string?)t["member"] : "");
    }

    static bool IsPatcherAssembly(string? name) =>
        name != null && (name == PatcherAssembly || name.StartsWith(PatcherAssembly + ".", StringComparison.Ordinal));

    static JObject SourceHandlers(object source, string? located, string member, string? field) {
        var type = source.GetType();
        var row = new JObject {
            ["sourceType"] = type.FullName, ["sourceInstanceId"] = InstanceId(source), ["location"] = located, ["member"] = member,
        };
        if (source is UnityEngine.Object u) row["sourceAlive"] = u != null;
        var name = field ?? member;
        FieldInfo? backing = null;
        for (var x = type; x != null && backing == null; x = x.BaseType) backing = x.GetField(name, AnyMember);
        if (backing == null) {
            EventInfo? ev = null;
            for (var x = type; x != null && ev == null; x = x.BaseType) ev = x.GetEvent(member, AnyMember);
            if (ev != null && field == null) {
                throw new MissingFieldException(type.FullName + " event " + member + " has no backing field named " + member
                    + " (custom add/remove); give field");
            }
            throw new MissingFieldException(type.FullName + " has no field " + name + (ev == null ? " and no event " + member : ""));
        }
        if (!typeof(Delegate).IsAssignableFrom(backing.FieldType)) {
            throw new InvalidDataException(backing.DeclaringType.FullName + "." + backing.Name + " is " + backing.FieldType.FullName
                + ", not a delegate");
        }
        row["field"] = backing.DeclaringType.FullName + "." + backing.Name;
        var d = (Delegate?)backing.GetValue(backing.IsStatic ? null : source);
        var handlers = new JArray();
        int patcher = 0;
        foreach (var h in d == null ? Array.Empty<Delegate>() : d.GetInvocationList()) {
            var j = DescribeHandler(h, 0);
            if (IsPatcherAssembly((string?)j["effectiveAssembly"])) patcher++;
            handlers.Add(j);
        }
        row["handlerCount"] = handlers.Count;
        row["patcherHandlerCount"] = patcher;
        row["handlers"] = handlers;
        return row;
    }

    static JObject DescribeHandler(Delegate h, int depth) {
        var m = h.Method;
        var asm = m.DeclaringType?.Assembly.GetName().Name;
        var target = h.Target;
        var j = new JObject {
            ["declaringType"] = m.DeclaringType?.FullName, ["assembly"] = asm, ["method"] = m.Name,
            ["targetType"] = target?.GetType().FullName,
            ["targetInstanceId"] = target == null ? null : (JToken)InstanceId(target),
        };
        if (target is UnityEngine.Object u) j["targetAlive"] = u != null;
        string? effective = asm;
        if (target != null && !IsPatcherAssembly(asm) && depth < 3) {
            var inner = new JArray();
            var fields = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType));
            foreach (var f in fields) {
                if (f.GetValue(target) is not Delegate d) continue;
                foreach (var x in d.GetInvocationList()) inner.Add(DescribeHandler(x, depth + 1));
            }
            if (inner.Count == 1) effective = (string?)inner[0]["effectiveAssembly"];
            if (inner.Count > 0) j["wraps"] = inner;
        }
        j["effectiveAssembly"] = effective;
        return j;
    }

    static JObject EventBusSubscribers(string messageTypeName) {
        var messageType = TypeNamed(messageTypeName);
        var bus = TypeNamed("EventBetter");
        var entriesField = bus.GetField("s_entries", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException("EventBetter", "s_entries");
        var entries = entriesField.GetValue(null) as IDictionary;
        var result = new JObject { ["store"] = "EventBetter.s_entries", ["messageType"] = messageType.FullName };
        if (entries == null || !entries.Contains(messageType)) {
            result["entry"] = false;
            result["subscriberCount"] = 0;
            result["patcherHandlerCount"] = 0;
            result["listenerTypes"] = new JObject();
            result["subscribers"] = new JArray();
            return result;
        }
        var entry = entries[messageType]
            ?? throw new InvalidOperationException("EventBetter entry for " + messageType.FullName + " is null");
        IList Field(string n) {
            var fi = entry.GetType().GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(entry.GetType().FullName, n);
            return (IList?)fi.GetValue(entry) ?? throw new InvalidOperationException(entry.GetType().FullName + "." + n + " is null");
        }
        var listeners = Field("listeners");
        var handlers = Field("handlers");
        var flags = Field("flags");
        var subs = new JArray();
        var types = new JObject();
        int patcher = 0, nulled = 0;
        for (int i = 0; i < listeners.Count; i++) {
            var l = listeners[i];
            var h = i < handlers.Count ? handlers[i] as Delegate : null;
            if (l == null && h == null) {
                nulled++;
                continue;
            }
            var s = new JObject { ["index"] = i, ["flags"] = i < flags.Count ? flags[i]?.ToString() : null };
            if (ReferenceEquals(l, entries)) {
                s["listener"] = "manual";
            } else if (l != null) {
                s["listenerType"] = l.GetType().FullName;
                s["listenerInstanceId"] = InstanceId(l);
                if (l is UnityEngine.Object u) s["listenerAlive"] = u != null;
                var key = l.GetType().FullName;
                types[key] = (int)(types[key] ?? 0) + 1;
            }
            if (h != null) {
                var j = DescribeHandler(h, 0);
                s["handler"] = j;
                if (IsPatcherAssembly((string?)j["effectiveAssembly"])) patcher++;
            }
            subs.Add(s);
        }
        result["entry"] = true;
        result["subscriberCount"] = subs.Count;
        result["nulledSlots"] = nulled;
        result["patcherHandlerCount"] = patcher;
        result["listenerTypes"] = types;
        result["subscribers"] = subs;
        return result;
    }
}
