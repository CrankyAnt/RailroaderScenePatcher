// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace ProbeTargetCheck;

internal static class Program
{
    const string ProductTargets = "PerformanceProbe.Targets.ProductTargets";

    static int Main(string[] args)
    {
        if (args.Length != 4)
        {
            Console.Error.WriteLine(
                "Usage: ProbeTargetCheck <PerformanceProbe.dll> <RailroaderScenePatcher.dll> "
                    + "<RailroaderScenePatcher.Core.dll> <Railroader_Data/Managed>"
            );
            return 2;
        }
        string[] paths = [.. args.Select(Path.GetFullPath)];
        var context = new AssemblyLoadContext("probe-target-check", isCollectible: true);
        string[] directories = [.. paths.Take(3).Select(path => Path.GetDirectoryName(path) ?? paths[3]), paths[3]];
        context.Resolving += (loader, name) =>
            directories
                .Select(directory => Path.Combine(directory, $"{name.Name}.dll"))
                .Where(File.Exists)
                .Select(loader.LoadFromAssemblyPath)
                .FirstOrDefault();
        context.LoadFromAssemblyPath(paths[1]);
        context.LoadFromAssemblyPath(paths[2]);
        var probe = context.LoadFromAssemblyPath(paths[0]);
        var check = probe
            .GetType(ProductTargets, throwOnError: true)
            ?.GetMethod("Check", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(ProductTargets, "Check");
        if (
            check.Invoke(null, null)
            is not ValueTuple<int, int, IReadOnlyList<string>>
            (var count, var resolved, var problems)
        )
            throw new InvalidDataException($"{ProductTargets}.Check returned no result");
        foreach (var problem in problems)
            Console.Error.WriteLine($"ProbeTargetCheck : error PPT001 : {problem}");
        Console.WriteLine($"{resolved} of {count} product probe targets resolve");
        context.Unload();
        return problems.Count == 0 ? 0 : 1;
    }
}
