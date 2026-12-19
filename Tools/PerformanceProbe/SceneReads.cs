// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PerformanceProbe;

internal static class SceneReads
{
    internal const BindingFlags AnyMember =
        BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

    internal static GameObject ResolveScenePath(string? sceneName, string? path)
    {
        if (sceneName == null || sceneName.Length == 0)
            throw new InvalidDataException("scene name required");
        var parts = (path ?? "").Split('/');
        if (parts.Any(string.IsNullOrEmpty))
            throw new InvalidDataException("hierarchy path must be non-empty names separated by '/': '" + path + "'");
        var scenes = new List<Scene>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.name == sceneName)
                scenes.Add(scene);
        }
        if (scenes.Count != 1)
            throw new InvalidOperationException(
                "loaded scenes named '" + sceneName + "': " + scenes.Count + " (exactly one required)"
            );
        var level = scenes[0].GetRootGameObjects().Where(g => g.name == parts[0]).Select(g => g.transform).ToList();
        for (int i = 1; i < parts.Length; i++)
        {
            var next = new List<Transform>();
            foreach (var t in level)
            {
                for (int c = 0; c < t.childCount; c++)
                {
                    var child = t.GetChild(c);
                    if (child.name == parts[i])
                        next.Add(child);
                }
            }
            level = next;
        }
        if (level.Count != 1)
        {
            throw new InvalidOperationException(
                "path '"
                    + path
                    + "' in scene '"
                    + sceneName
                    + "' resolves to "
                    + level.Count
                    + " objects (exactly one required)"
            );
        }
        return level[0].gameObject;
    }

    internal static string FullPath(Transform t)
    {
        var parts = new List<string>();
        for (var x = t; x != null; x = x.parent)
            parts.Add(x.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    internal static bool IsUnder(Transform t, Transform root)
    {
        for (var x = t; x != null; x = x.parent)
            if (x == root)
                return true;
        return false;
    }

    internal static Newtonsoft.Json.Linq.JArray V(Vector3 v) => new(v.x, v.y, v.z);

    internal static Type TypeNamed(string name)
    {
        var found = AppDomain
            .CurrentDomain.GetAssemblies()
            .Select(a =>
            {
                try
                {
                    return a.GetType(name, false);
                }
                catch
                {
                    return null;
                }
            })
            .OfType<Type>()
            .Distinct()
            .ToArray();
        if (found.Length != 1)
        {
            throw new InvalidOperationException(
                "type " + name + ": " + found.Length + " loaded types with that full name (exactly one required)"
            );
        }
        return found[0];
    }

    internal static Type? BaseNamed(Type? type, string fullName)
    {
        var t = type;
        while (t != null && t.FullName != fullName)
            t = t.BaseType;
        return t;
    }

    internal static FieldInfo GetField(Type type, string name)
    {
        for (var x = type; x != null; x = x.BaseType)
        {
            var field = x.GetField(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
            );
            if (field != null)
                return field;
        }
        throw new MissingFieldException(type.FullName, name);
    }

    internal static object Chain(Type type, object? instance, string path)
    {
        object? value = instance;
        var t = type;
        var walked = new List<string>();
        foreach (var step in path.Split('.'))
        {
            bool wantStatic = value == null && walked.Count == 0;
            if (!wantStatic)
            {
                if (value == null)
                    throw new InvalidOperationException(type.FullName + "." + string.Join(".", walked) + " is null");
                t = value.GetType();
            }
            MemberInfo? member = null;
            for (var x = t; x != null && member == null; x = x.BaseType)
            {
                member = (MemberInfo?)x.GetField(step, AnyMember) ?? x.GetProperty(step, AnyMember);
                if (member is FieldInfo fi && fi.IsStatic != wantStatic)
                    member = null;
                if (
                    member is PropertyInfo pi
                    && (
                        pi.GetGetMethod(true) is not { } getter
                        || pi.GetIndexParameters().Length != 0
                        || getter.IsStatic != wantStatic
                    )
                )
                    member = null;
            }
            if (member == null)
                throw new MissingMemberException(t.FullName, (wantStatic ? "static " : "") + step);
            var owner = wantStatic ? null : value;
            value = member is FieldInfo f ? f.GetValue(owner) : ((PropertyInfo)member).GetValue(owner, null);
            walked.Add(step);
        }
        if (value == null || (value is UnityEngine.Object u && u == null))
            throw new InvalidOperationException(
                type.FullName + "." + path + " is " + (value == null ? "null" : "a destroyed object")
            );
        return value;
    }

    internal static object? MemberValue(object? o, string name)
    {
        if (o == null)
            throw new InvalidOperationException("cannot read " + name + " of null");
        for (var t = o.GetType(); t != null; t = t.BaseType)
        {
            var field = t.GetField(name, AnyMember);
            if (field != null)
                return field.GetValue(field.IsStatic ? null : o);
            var property = t.GetProperty(name, AnyMember);
            if (property != null)
            {
                var getter = property.GetGetMethod(true) ?? throw new MissingMemberException(t.FullName, name);
                return property.GetValue(getter.IsStatic ? null : o, null);
            }
        }
        throw new MissingMemberException(o.GetType().FullName, name);
    }

    internal static object Value(object? o, string name) =>
        MemberValue(o, name) ?? throw new InvalidOperationException(name + " is null");

    internal static int InstanceId(object o) =>
        o is UnityEngine.Object u ? u.GetInstanceID() : RuntimeHelpers.GetHashCode(o);
}
