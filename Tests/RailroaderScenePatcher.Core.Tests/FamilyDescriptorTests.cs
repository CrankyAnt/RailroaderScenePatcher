// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;

static class FamilyDescriptorTests
{
    public static void Run()
    {
        EachFamilyIsFoundByItsStructure();
        Console.WriteLine("PASS: family descriptors");
    }

    static void EachFamilyIsFoundByItsStructure()
    {
        foreach (var descriptor in FamilyDescriptors.All)
        {
            Check(
                descriptor.Structure == null
                    || FamilyDescriptors.ByStructure(descriptor.Structure)?.Id == descriptor.Id,
                descriptor.Id + " is found by its structure"
            );
        }
    }
}
