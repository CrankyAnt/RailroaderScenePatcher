// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace SceneFactsDump;

internal sealed class FieldReader
{
    const BindingFlags InstanceFields =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    const int MaxItems = 128;
    static readonly string[] SensitiveNames =
    {
        "password",
        "secret",
        "credential",
        "apikey",
        "authtoken",
        "accesstoken",
        "refreshtoken",
        "sessiontoken",
        "privatekey",
        "connectionstring",
        "authorization",
        "clipboard",
    };
    static readonly ConditionalWeakTable<object, ManagedId> managedIds = new ConditionalWeakTable<object, ManagedId>();
    static long nextManagedId;
    readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();
    readonly Dictionary<Type, Dictionary<string, string?>> enumTexts =
        new Dictionary<Type, Dictionary<string, string?>>();
    readonly IDictionary<string, int> omissions;
    JArray edges = new JArray();
    int remaining;
    int extraReferences;
    internal bool ReferencesTruncated { get; private set; }
    internal int FieldReadErrors { get; private set; }
    internal int ReferenceReadErrors { get; private set; }

    internal FieldReader(IDictionary<string, int> omissions)
    {
        this.omissions = omissions;
    }

    internal void Begin(JArray edges)
    {
        this.edges = edges;
        remaining = 1800;
        extraReferences = 1024;
        ReferencesTruncated = false;
    }

    internal JObject Fields(object value, string path, int depth = 0)
    {
        var type = value.GetType();
        if (!fields.TryGetValue(type, out var members))
        {
            var list = new List<FieldInfo>();
            for (var t = type; t != null && t != typeof(UObject); t = t.BaseType)
                list.AddRange(t.GetFields(InstanceFields).OrderBy(f => f.Name, StringComparer.Ordinal));
            fields[type] = members = list.ToArray();
        }
        var result = new JObject();
        foreach (var field in members)
        {
            var key = field.DeclaringType.FullName + "." + field.Name;
            try
            {
                if (Sensitive(field.Name))
                    result[key] = Omit("sensitive field");
                else
                    result[key] = Value(field.GetValue(value), path + "/" + key, depth);
            }
            catch (Exception error)
            {
                FieldReadErrors++;
                ReferencesTruncated = true;
                result[key] = Omit("field error: " + error.GetBaseException().GetType().Name);
            }
        }
        return result;
    }

    internal JToken Value(object? value, string path, int depth = 0)
    {
        if (value == null)
            return JValue.CreateNull();
        var type = value.GetType();
        if (value is UObject native)
        {
            if (native == null)
                return Omit("destroyed Unity reference");
            return Reference(native, path);
        }
        if (--remaining < 0)
        {
            if (IsBuiltInCollection(type))
                ExtraReferences((IEnumerable)value, path, 0);
            return Omit("per-record value limit");
        }
        if (value is string str)
        {
            if (str.Length <= 2048)
                return new JValue(str);
            var cut = Omit("string length limit");
            cut["prefix"] = str.Substring(0, 2048);
            return cut;
        }
        if (
            value is IntPtr
            || value is UIntPtr
            || value is Delegate
            || value is MemberInfo
            || value is IEnumerator
            || value is System.Threading.Tasks.Task
            || value is Stream
        )
            return Omit("opaque handle, delegate, metadata, iterator, task or stream");
        if (type.IsEnum)
            return EnumValue(type, value);
        if (type.IsPrimitive && !type.IsPointer || value is decimal)
            return value is char character ? new JValue(character.ToString()) : new JValue(value);
        if (value is Vector2 v2)
            return new JArray(v2.x, v2.y);
        if (value is Vector3 v3)
            return Vec(v3);
        if (value is Vector4 v4)
            return new JArray(v4.x, v4.y, v4.z, v4.w);
        if (value is Quaternion q)
            return Quat(q);
        if (value is Color c)
            return new JArray(c.r, c.g, c.b, c.a);
        if (value is Bounds bounds)
            return Box(bounds);
        if (value is BoundingSphere sphere)
            return new JObject { ["worldPosition"] = Vec(sphere.position), ["radius"] = sphere.radius };
        if (depth >= 3)
        {
            var omitted = Omit("nested value depth limit");
            if (!type.IsValueType)
                omitted["managedId"] = Id(value);
            return omitted;
        }

        if (IsBuiltInCollection(type))
        {
            var items = new JArray();
            if (value is IDictionary dictionary)
            {
                foreach (DictionaryEntry pair in dictionary)
                {
                    if (items.Count >= MaxItems)
                    {
                        items.Add(Omit("collection item limit"));
                        ExtraReferences(dictionary, path, MaxItems);
                        break;
                    }
                    var entry = path + "/" + items.Count;
                    items.Add(DictionaryValue(pair, entry, depth + 1));
                }
                return items;
            }

            foreach (var item in (IEnumerable)value)
            {
                if (items.Count >= MaxItems)
                {
                    items.Add(Omit("collection item limit"));
                    ExtraReferences((IEnumerable)value, path, MaxItems);
                    break;
                }
                var member = path + "/" + items.Count;
                items.Add(Value(item, member, depth + 1));
            }
            return items;
        }

        if (
            type.Namespace != null
            && (
                type.Namespace.StartsWith("System", StringComparison.Ordinal)
                || type.Namespace.StartsWith("Microsoft", StringComparison.Ordinal)
            )
        )
            return Omit("framework-managed object");
        if (type.Namespace != null && type.Namespace.StartsWith("Network.", StringComparison.Ordinal))
            return Omit("network state");
        return new JObject
        {
            ["type"] = type.FullName,
            ["managedId"] = type.IsValueType ? (long?)null : Id(value),
            ["fields"] = Fields(value, path, depth + 1),
        };
    }

    JToken EnumValue(Type type, object value)
    {
        if (!enumTexts.TryGetValue(type, out var texts))
        {
            texts = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var member in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var number = Enum.Format(type, member.GetValue(null), "D");
                var text = member.GetCustomAttribute<EnumMemberAttribute>()?.Value;
                texts[number] = texts.TryGetValue(number, out var alias) && alias != text ? null : text;
            }
            enumTexts[type] = texts;
        }
        if (texts.TryGetValue(Enum.Format(type, value, "D"), out var memberText) && memberText != null)
            return new JValue(memberText);
        return new JObject { ["name"] = Enum.Format(type, value, "G"), ["value"] = Enum.Format(type, value, "D") };
    }

    JObject Reference(UObject value, string path)
    {
        if (edges.Count >= 4096)
            return Omit("reference edge limit");
        JObject reference;
        try
        {
            reference = UnityReference(value);
        }
        catch (Exception error)
        {
            ReferenceReadErrors++;
            ReferencesTruncated = true;
            return Omit("reference error: " + error.GetBaseException().GetType().Name);
        }
        var edge = (JObject)reference.DeepClone();
        edge["path"] = path;
        edges.Add(edge);
        return reference;
    }

    void ExtraReferences(IEnumerable values, string path, int skip)
    {
        var items = values is IDictionary dictionary ? dictionary.GetEnumerator() : values.GetEnumerator();
        try
        {
            var index = 0;
            while (extraReferences > 0 && items.MoveNext())
            {
                var at = index++;
                if (at < skip)
                    continue;
                extraReferences--;
                var entry = path + "/" + at;
                if (items.Current is DictionaryEntry pair)
                {
                    if (pair.Key is string key && Sensitive(key))
                        continue;
                    if (pair.Key is UObject keyObject && keyObject != null)
                        Reference(keyObject, entry + "/key");
                    if (pair.Value is UObject valueObject && valueObject != null)
                        Reference(valueObject, entry + "/value");
                }
                else if (items.Current is UObject item && item != null)
                    Reference(item, entry);
            }
        }
        finally
        {
            (items as IDisposable)?.Dispose();
        }
    }

    JObject DictionaryValue(DictionaryEntry pair, string path, int depth)
    {
        if (pair.Key is string key && Sensitive(key))
            return Omit("sensitive dictionary entry");
        return new JObject
        {
            ["key"] = Value(pair.Key, path + "/key", depth),
            ["value"] = Value(pair.Value, path + "/value", depth),
        };
    }

    internal static bool IsBuiltInCollection(Type type)
    {
        if (type.IsArray)
            return true;
        if (!type.IsGenericType)
            return false;
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>)
            || definition == typeof(Dictionary<,>)
            || definition == typeof(HashSet<>)
            || definition == typeof(Queue<>)
            || definition == typeof(Stack<>)
            || definition == typeof(SortedDictionary<,>)
            || definition.FullName == "Core.OrdinalSortedDictionary`1" && definition.Assembly.GetName().Name == "Core";
    }

    static long Id(object value) => managedIds.GetValue(value, _ => new ManagedId(++nextManagedId)).Value;

    sealed class ManagedId
    {
        internal readonly long Value;

        internal ManagedId(long value)
        {
            Value = value;
        }
    }

    internal JObject Omit(string why)
    {
        if (
            why == "per-record value limit"
            || why == "nested value depth limit"
            || why == "collection item limit"
            || why == "reference edge limit"
            || why == "shared material list limit"
        )
            ReferencesTruncated = true;
        omissions.TryGetValue(why, out var count);
        omissions[why] = count + 1;
        return new JObject { ["unread"] = why };
    }

    static bool Sensitive(string name)
    {
        var normalized = name.Replace("_", "");
        return SensitiveNames.Any(word => normalized.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    internal static JObject UnityReference(UObject obj)
    {
        var result = new JObject { ["instanceId"] = obj.GetInstanceID(), ["type"] = obj.GetType().FullName };
        var go = obj as GameObject;
        if (go == null && obj is Component component)
            go = component.gameObject;
        if (go != null)
        {
            result["gameObjectId"] = go.GetInstanceID();
            result["sceneHandle"] = (int)go.scene.handle;
        }
        else
            result["assetName"] = obj.name;
        return result;
    }

    internal static JArray Vec(Vector3 v) => new JArray(v.x, v.y, v.z);

    internal static JArray Quat(Quaternion q) => new JArray(q.x, q.y, q.z, q.w);

    internal static JObject Box(Bounds bounds) =>
        new JObject { ["center"] = Vec(bounds.center), ["size"] = Vec(bounds.size) };
}
