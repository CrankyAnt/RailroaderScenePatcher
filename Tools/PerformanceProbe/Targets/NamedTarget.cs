// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace PerformanceProbe.Targets;

internal enum ProductAssembly { Mod, Core }

internal sealed class NamedTarget {
    NamedTarget(ProductAssembly assembly, string type, string method, bool required, IReadOnlyList<string> parameters) {
        Assembly = assembly;
        Type = type;
        Method = method;
        Required = required;
        Parameters = parameters;
    }

    internal ProductAssembly Assembly { get; }
    internal string Type { get; }
    internal string Method { get; }
    internal bool Required { get; }
    internal IReadOnlyList<string> Parameters { get; }
    internal string Label => $"{Type}.{Method}/{Parameters.Count}";

    internal static NamedTarget Mod(string type, string method, params string[] parameters) => new(ProductAssembly.Mod, type, method, false, parameters);

    internal static NamedTarget Core(string type, string method, params string[] parameters) => new(ProductAssembly.Core, type, method, false, parameters);

    internal NamedTarget AsRequired() => new(Assembly, Type, Method, true, Parameters);

    internal TimedMethod Resolve(Assembly declaring) {
        var type = declaring.GetType(Type, throwOnError: false)
            ?? throw new TypeLoadException($"{Label}: {declaring.GetName().Name} declares no type {Type}");
        var named = type.GetMethods(MethodSignature.Declared).Where(m => m.Name == Method).ToArray();
        var exact = named.Where(m => MethodSignature.Parameters(m).SequenceEqual(Parameters)).ToArray();
        if (exact.Length != 1) {
            var declared = named.Length == 0 ? "none" : string.Join("; ", named.Select(m => $"({string.Join(", ", MethodSignature.Parameters(m))})"));
            throw new MissingMethodException($"{Label}: {exact.Length} methods {Method}({string.Join(", ", Parameters)}) in {Type}; declared: {declared}");
        }
        return TimedMethod.Of(exact[0]);
    }
}

internal sealed class TimedMethod {
    TimedMethod(MethodInfo declared, MethodInfo method, bool iterator) {
        Declared = declared;
        Method = method;
        Iterator = iterator;
    }

    internal MethodInfo Declared { get; }
    internal MethodInfo Method { get; }
    internal bool Iterator { get; }

    internal static TimedMethod Of(MethodInfo declared) {
        if (declared.GetCustomAttribute<IteratorStateMachineAttribute>() is not { } iterator) return new(declared, declared, iterator: false);
        var step = iterator.StateMachineType.GetMethod(nameof(System.Collections.IEnumerator.MoveNext), MethodSignature.Declared)
            ?? throw new MissingMethodException($"{iterator.StateMachineType.FullName}.MoveNext");
        return new(declared, step, iterator: true);
    }
}

internal static class MethodSignature {
    internal const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal) {
        ["System.Boolean"] = "bool", ["System.Byte"] = "byte", ["System.SByte"] = "sbyte", ["System.Char"] = "char",
        ["System.Int16"] = "short", ["System.UInt16"] = "ushort", ["System.Int32"] = "int", ["System.UInt32"] = "uint",
        ["System.Int64"] = "long", ["System.UInt64"] = "ulong", ["System.Single"] = "float", ["System.Double"] = "double",
        ["System.Decimal"] = "decimal", ["System.String"] = "string", ["System.Object"] = "object",
    };

    internal static IEnumerable<string> Parameters(MethodBase method) => method.GetParameters().Select(p => Name(p.ParameterType));

    static string Name(Type type) {
        if (type.HasElementType && type.GetElementType() is { } element) {
            if (type.IsByRef) return $"ref {Name(element)}";
            return type.IsPointer ? $"{Name(element)}*" : $"{Name(element)}[{new string(',', type.GetArrayRank() - 1)}]";
        }
        if (type.IsGenericParameter) return type.Name;
        if (Nullable.GetUnderlyingType(type) is { } underlying) return $"{Name(underlying)}?";
        if (type.FullName is { } full && Keywords.TryGetValue(full, out var keyword)) return keyword;
        var name = type.Name.Split('`')[0];
        var qualified = type.IsNested && type.DeclaringType is { } outer ? $"{Name(outer)}.{name}"
            : string.IsNullOrEmpty(type.Namespace) ? name : $"{type.Namespace}.{name}";
        return type.IsGenericType ? $"{qualified}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>" : qualified;
    }
}
