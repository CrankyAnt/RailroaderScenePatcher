// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace RailroaderScenePatcher.Railroader;

internal static class MemberCheck
{
    const BindingFlags Flags = HarmonyHost.AllFlags;

    internal static bool Field<T>(string name, Type? expectedType = null) => Field(typeof(T), name, expectedType);

    internal static bool Field(Type? type, string name, Type? expectedType = null)
    {
        var field = type?.GetField(name, Flags);
        return field != null && (expectedType == null || expectedType.IsAssignableFrom(field.FieldType));
    }

    internal static Type? FieldType<T>(string name) => typeof(T).GetField(name, Flags)?.FieldType;

    internal static bool Property<T>(string name, Type? expectedType = null) => Property(typeof(T), name, expectedType);

    internal static bool Property(Type? type, string name, Type? expectedType = null)
    {
        var property = type?.GetProperty(name, Flags);
        return property != null && (expectedType == null || expectedType.IsAssignableFrom(property.PropertyType));
    }

    internal static bool Method<T>(string name, Type? returnType = null, params Type[] parameters) =>
        Method(typeof(T), name, returnType, parameters);

    internal static bool Method(Type? type, string name, Type? returnType = null, params Type[] parameters)
    {
        var method = HarmonyHost.FindMethod(type, name, parameters);
        return method != null && (returnType == null || method.ReturnType == returnType);
    }

    internal static bool AnyMethod<T>(string name) => typeof(T).GetMethod(name, Flags) != null;

    internal static FieldInfo? EventField<T>(string name)
    {
        var field = typeof(T).GetField(name, Flags);
        return field != null && typeof(Delegate).IsAssignableFrom(field.FieldType) ? field : null;
    }

    internal static string? StringLiteral<T>(string name)
    {
        var field = typeof(T).GetField(name, Flags);
        return field != null && field.IsLiteral && field.GetRawConstantValue() is string value && value.Length != 0
            ? value
            : null;
    }

    internal static string? MissingField<T>(string name, Type expectedType) =>
        Field<T>(name, expectedType) ? null : FullName<T>(name);

    internal static string? MissingMethod<T>(string name, Type returnType) =>
        Method<T>(name, returnType) ? null : FullName<T>(name);

    static string FullName<T>(string name) => typeof(T).FullName + "." + name;

    internal static IReadOnlyList<string> Missing(params string?[] members) => members.OfType<string>().ToArray();

    internal static void Require(bool available, Type type, string member)
    {
        if (!available)
            throw new MissingMemberException(type.FullName, member);
    }

    internal static void Require(bool available, string message)
    {
        if (!available)
            throw new MissingMemberException(message);
    }
}
