// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace PerformanceProbe.Targets;

internal enum ProductAssembly
{
    Mod,
    Core,
}

internal sealed class NamedTarget
{
    NamedTarget(ProductAssembly assembly, string type, string method, MethodShape shape, bool required)
    {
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

    internal TimedMethod Resolve(Assembly declaring)
    {
        var type = declaring.GetType(Type, throwOnError: false)
            ?? throw new TypeLoadException($"{declaring.GetName().Name} declares no type {Type}");
        var named = type.GetMethods(MethodShape.Declared).Where(m => m.Name == Method).ToArray();
        var exact = named.Where(m => MethodShape.Of(m).Matches(Shape)).ToArray();
        if (exact.Length == 1)
            return TimedMethod.Of(exact[0]);
        var declared =
            named.Length == 0 ? "none" : string.Join("; ", named.Select(m => MethodShape.Of(m).Describe(m.Name)));
        throw new MissingMethodException(
            $"{exact.Length} methods {Shape.Describe(Method)} in {Type}; declared: {declared}"
        );
    }
}

internal sealed class MethodShape
{
    internal const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    MethodShape(bool isStatic, int typeParameters, string returns, IReadOnlyList<string> parameters)
    {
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

    internal static MethodShape Instance(string returns, params string[] parameters) =>
        new(false, 0, returns, parameters);

    internal static MethodShape Of(MethodInfo method) =>
        new(
            method.IsStatic,
            method.IsGenericMethodDefinition ? method.GetGenericArguments().Length : 0,
            Passed(method.ReturnParameter),
            [.. method.GetParameters().Select(Passed)]
        );

    internal bool Matches(MethodShape other) =>
        IsStatic == other.IsStatic
        && TypeParameters == other.TypeParameters
        && Returns == other.Returns
        && Parameters.SequenceEqual(other.Parameters);

    internal string Describe(string name)
    {
        var generic = TypeParameters == 0 ? "" : $"`{TypeParameters}";
        return $"{(IsStatic ? "static " : "")}{Returns} {name}{generic}({string.Join(", ", Parameters)})";
    }

    const string RequiresLocation = "System.Runtime.CompilerServices.RequiresLocationAttribute";

    static string Passed(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (!type.IsByRef || type.GetElementType() is not { } element)
            return TypeIdentity.Of(type);
        return $"{Mode(parameter)} {TypeIdentity.Of(element)}";
    }

    static string Mode(ParameterInfo parameter)
    {
        if (parameter.CustomAttributes.Any(a => a.AttributeType.FullName == RequiresLocation))
            return "ref readonly";
        return parameter.IsOut && !parameter.IsIn ? "out"
            : parameter.IsIn && !parameter.IsOut ? "in"
            : "ref";
    }
}

internal static class TypeIdentity
{
    internal static string Of(Type type)
    {
        if (type.IsGenericParameter)
            return $"{(type.DeclaringMethod == null ? "!" : "!!")}{type.GenericParameterPosition}";
        if (type.HasElementType && type.GetElementType() is { } element)
        {
            if (type.IsByRef)
                return $"{Of(element)}&";
            if (type.IsPointer)
                return $"{Of(element)}*";
            var rank = type.GetArrayRank();
            var bounds =
                rank > 1 ? new string(',', rank - 1)
                : type.Name.EndsWith("[*]", StringComparison.Ordinal) ? "*"
                : "";
            return $"{Of(element)}[{bounds}]";
        }
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
            return $"{Of(type.GetGenericTypeDefinition())}<{string.Join(", ", type.GetGenericArguments().Select(Of))}>";
        var name = type.FullName ?? type.Name;
        var assembly = type.Assembly.GetName();
        return Framework(assembly) ? name : $"[{assembly.Name}]{name}";
    }

    const string EcmaSigner = "b77a5c561934e089";
    const string MicrosoftSigner = "b03f5f7f11d50a3a";
    const string MicrosoftSharedSigner = "31bf3856ad364e35";
    const string OpenSigner = "cc7b13ffcd2ddd51";
    const string PlatformSigner = "7cec85d7bea7798e";

    static readonly string[] FrameworkSigners =
    [
        EcmaSigner,
        MicrosoftSigner,
        MicrosoftSharedSigner,
        OpenSigner,
        PlatformSigner,
    ];

    static bool Framework(AssemblyName assembly) =>
        FrameworkName(assembly.Name ?? "") && FrameworkSigners.Contains(KeyToken(assembly));

    static bool FrameworkName(string name) =>
        name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.", StringComparison.Ordinal);

    static string KeyToken(AssemblyName assembly) =>
        string.Concat((assembly.GetPublicKeyToken() ?? []).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
}

internal sealed class TimedMethod
{
    TimedMethod(MethodInfo declared, MethodInfo method, bool iterator)
    {
        Declared = declared;
        Method = method;
        Iterator = iterator;
    }

    internal MethodInfo Declared { get; }
    internal MethodInfo Method { get; }
    internal bool Iterator { get; }

    internal static TimedMethod Of(MethodInfo declared)
    {
        if (declared.GetCustomAttribute<IteratorStateMachineAttribute>() is not { } iterator)
            return new(declared, declared, iterator: false);
        var step = iterator.StateMachineType.GetMethod(
            nameof(System.Collections.IEnumerator.MoveNext),
            MethodShape.Declared
        ) ?? throw new MissingMethodException($"{iterator.StateMachineType.FullName}.MoveNext");
        return new(declared, step, iterator: true);
    }
}
