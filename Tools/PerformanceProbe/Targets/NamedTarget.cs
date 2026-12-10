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
    NamedTarget(ProductAssembly assembly, string type, string method, MethodShape shape, bool required) {
        Assembly = assembly;
        Type = type;
        Method = method;
        Shape = shape;
        Required = required;
    }

    internal ProductAssembly Assembly { get; }
    internal string Type { get; }
    internal string Method { get; }
    internal MethodShape Shape { get; }
    internal bool Required { get; }
    internal string Label => $"{Type}.{Method}/{Shape.Parameters.Count}";

    internal static NamedTarget Mod(string type, string method, MethodShape shape) =>
        new(ProductAssembly.Mod, type, method, shape, false);

    internal static NamedTarget Core(string type, string method, MethodShape shape) =>
        new(ProductAssembly.Core, type, method, shape, false);

    internal NamedTarget AsRequired() => new(Assembly, Type, Method, Shape, true);

    internal TimedMethod Resolve(Assembly declaring) {
        var type = declaring.GetType(Type, throwOnError: false)
            ?? throw new TypeLoadException($"{declaring.GetName().Name} declares no type {Type}");
        var named = type.GetMethods(MethodShape.Declared).Where(m => m.Name == Method).ToArray();
        var exact = named.Where(m => MethodShape.Of(m).Matches(Shape)).ToArray();
        if (exact.Length == 1) return TimedMethod.Of(exact[0]);
        var declared = named.Length == 0 ? "none" : string.Join("; ", named.Select(m => MethodShape.Of(m).Describe(m.Name)));
        throw new MissingMethodException($"{exact.Length} methods {Shape.Describe(Method)} in {Type}; declared: {declared}");
    }
}

internal sealed class MethodShape {
    internal const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    MethodShape(bool isStatic, int typeParameters, string returns, IReadOnlyList<string> parameters) {
        IsStatic = isStatic;
        TypeParameters = typeParameters;
        Returns = returns;
        Parameters = parameters;
    }

    internal bool IsStatic { get; }
    internal int TypeParameters { get; }
    internal string Returns { get; }
    internal IReadOnlyList<string> Parameters { get; }

    internal static MethodShape Static(string returns, params string[] parameters) => new(true, 0, returns, parameters);

    internal static MethodShape Instance(string returns, params string[] parameters) => new(false, 0, returns, parameters);

    internal MethodShape Generic(int typeParameters) => new(IsStatic, typeParameters, Returns, Parameters);

    internal static MethodShape Of(MethodInfo method) => new(method.IsStatic,
        method.IsGenericMethodDefinition ? method.GetGenericArguments().Length : 0,
        Passed(method.ReturnParameter), [.. method.GetParameters().Select(Passed)]);

    internal bool Matches(MethodShape other) => IsStatic == other.IsStatic && TypeParameters == other.TypeParameters
        && Returns == other.Returns && Parameters.SequenceEqual(other.Parameters);

    internal string Describe(string name) {
        var generic = TypeParameters == 0 ? "" : $"`{TypeParameters}";
        return $"{(IsStatic ? "static " : "")}{Returns} {name}{generic}({string.Join(", ", Parameters)})";
    }

    static string Passed(ParameterInfo parameter) {
        var type = parameter.ParameterType;
        if (!type.IsByRef || type.GetElementType() is not { } element) return TypeIdentity.Of(type);
        var mode = parameter.IsOut && !parameter.IsIn ? "out" : parameter.IsIn && !parameter.IsOut ? "in" : "ref";
        return $"{mode} {TypeIdentity.Of(element)}";
    }
}

internal static class TypeIdentity {
    internal static string Of(Type type) {
        if (type.IsGenericParameter) return $"{(type.DeclaringMethod == null ? "!" : "!!")}{type.GenericParameterPosition}";
        if (type.HasElementType && type.GetElementType() is { } element) {
            if (type.IsByRef) return $"{Of(element)}&";
            if (type.IsPointer) return $"{Of(element)}*";
            var rank = type.GetArrayRank();
            var bounds = rank > 1 ? new string(',', rank - 1) : type.Name.EndsWith("[*]", StringComparison.Ordinal) ? "*" : "";
            return $"{Of(element)}[{bounds}]";
        }
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
            return $"{Of(type.GetGenericTypeDefinition())}<{string.Join(", ", type.GetGenericArguments().Select(Of))}>";
        return type.FullName ?? type.Name;
    }

    internal static IEnumerable<Type> Named(MethodInfo method) =>
        new[] { method.ReturnType }.Concat(method.GetParameters().Select(p => p.ParameterType)).SelectMany(Named).Distinct();

    static IEnumerable<Type> Named(Type type) {
        if (type.IsGenericParameter) return [];
        if (type.HasElementType && type.GetElementType() is { } element) return Named(element);
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
            return Named(type.GetGenericTypeDefinition()).Concat(type.GetGenericArguments().SelectMany(Named));
        return [type];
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
        if (declared.GetCustomAttribute<IteratorStateMachineAttribute>() is not { } iterator)
            return new(declared, declared, iterator: false);
        var step = iterator.StateMachineType.GetMethod(nameof(System.Collections.IEnumerator.MoveNext), MethodShape.Declared)
            ?? throw new MissingMethodException($"{iterator.StateMachineType.FullName}.MoveNext");
        return new(declared, step, iterator: true);
    }
}
