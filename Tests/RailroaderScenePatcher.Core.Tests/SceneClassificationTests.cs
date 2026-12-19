// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneClassificationTests
{
    public static void Run()
    {
        TopObjectsAreTheInventorys(new BaseMapFixture());
        Console.WriteLine("PASS: scene classification");
    }

    static void TopObjectsAreTheInventorys(BaseMapFixture map)
    {
        var expected = map
            .Objects.Where(o => o.TopSceneObject)
            .Select(o => o.Path)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var found = map
            .Verdicts.Where(v =>
                v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly
            )
            .Select(v => v.Path)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var missing = expected.Except(found).ToArray();
        var added = found.Except(expected).ToArray();
        Check(
            missing.Length == 0 && added.Length == 0 && expected.Length == found.Length,
            "Top objects mismatch ("
                + expected.Length
                + " vs "
                + found.Length
                + "); missing: "
                + String.Join(", ", missing)
                + "; added: "
                + String.Join(", ", added)
        );
        var roots = new HashSet<string>(found);
        foreach (var part in map.Objects.Where(o => o.ChildObject))
        {
            var above = part.Path;
            var held = false;
            while (!held && above.LastIndexOf('/') > 0)
            {
                above = above.Substring(0, above.LastIndexOf('/'));
                held = roots.Contains(above);
            }
            Check(held && !roots.Contains(part.Path), part.Path + " must sit below a top scene object");
        }
        var containers = map
            .Verdicts.Where(v => v.Disposition == GroupDisposition.GroupHolder)
            .Select(v => v.Path)
            .ToArray();
        Check(
            containers.SequenceEqual(new[] { "World/Large Scenery/Bryson/Bryson Yard" }),
            "Only Bryson Yard is GroupHolder: " + String.Join(", ", containers)
        );
    }
}
