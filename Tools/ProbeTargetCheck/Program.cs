// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using PerformanceProbe.Targets;

namespace ProbeTargetCheck;

internal static class Program {
    static int Main(string[] args) {
        if (args.Length != 3) {
            Console.Error.WriteLine("Usage: ProbeTargetCheck <RailroaderScenePatcher.dll> <RailroaderScenePatcher.Core.dll> <Railroader_Data/Managed>");
            return 2;
        }
        string mod = Path.GetFullPath(args[0]), core = Path.GetFullPath(args[1]), managed = Path.GetFullPath(args[2]);
        var context = new AssemblyLoadContext("probe-target-check", isCollectible: true);
        string[] directories = [Path.GetDirectoryName(mod) ?? managed, Path.GetDirectoryName(core) ?? managed, managed];
        context.Resolving += (loader, name) => directories.Select(directory => Path.Combine(directory, $"{name.Name}.dll"))
            .Where(File.Exists).Select(loader.LoadFromAssemblyPath).FirstOrDefault();
        var assemblies = new Dictionary<ProductAssembly, Assembly> {
            [ProductAssembly.Mod] = context.LoadFromAssemblyPath(mod),
            [ProductAssembly.Core] = context.LoadFromAssemblyPath(core),
        };
        var failures = Check(assemblies);
        foreach (var failure in failures) Console.Error.WriteLine($"ProbeTargetCheck : error PPT001 : {failure}");
        Console.WriteLine($"{NamedTargets.All.Length - failures.Count} of {NamedTargets.All.Length} named probe targets resolve by exact signature");
        context.Unload();
        return failures.Count == 0 ? 0 : 1;
    }

    static List<string> Check(Dictionary<ProductAssembly, Assembly> assemblies) {
        var failures = new List<string>();
        var timed = new Dictionary<MethodInfo, string>();
        foreach (var target in NamedTargets.All) {
            MethodInfo method;
            try {
                method = target.Resolve(assemblies[target.Assembly]).Method;
            } catch (Exception e) when (e is TypeLoadException or MissingMethodException or FileNotFoundException or FileLoadException or BadImageFormatException) {
                failures.Add(e.Message);
                continue;
            }
            if (!timed.TryAdd(method, target.Label)) failures.Add($"{target.Label} times the same method as {timed[method]}");
        }
        return failures;
    }
}
