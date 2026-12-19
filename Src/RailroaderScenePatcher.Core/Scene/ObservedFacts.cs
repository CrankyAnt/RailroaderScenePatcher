// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

internal sealed class StorageLink
{
    internal StorageLink(string? industryComponentId, string? loadId)
    {
        IndustryComponentId = industryComponentId;
        LoadId = loadId;
    }

    internal string? IndustryComponentId { get; }
    internal string? LoadId { get; }
    internal ObservedBinding Binding =>
        ObservedBinding.Of("", ("Industry storage", IndustryComponentId + ", load " + LoadId));

    internal static bool Same(StorageLink? a, StorageLink? b) =>
        a == null ? b == null : b != null && a.IndustryComponentId == b.IndustryComponentId && a.LoadId == b.LoadId;
}

internal sealed class IndustryStorage
{
    internal static readonly IndustryStorage None = new(null, false, 0, 0);

    internal IndustryStorage(StorageLink? link, bool logPond, int logPondsBelow, int piles)
    {
        Link = link;
        LogPond = logPond;
        LogPondsBelow = logPondsBelow;
        Piles = piles;
    }

    internal StorageLink? Link { get; }
    internal bool LogPond { get; }
    internal int LogPondsBelow { get; }
    internal int Piles { get; }
    internal bool ShowsLogPond => LogPond || LogPondsBelow > 0;

    internal bool Same(IndustryStorage other) => ChangedField(other) == null;

    internal string? ChangedField(IndustryStorage other) =>
        !StorageLink.Same(Link, other.Link) ? "industry storage"
        : LogPond != other.LogPond ? "log pond"
        : LogPondsBelow != other.LogPondsBelow ? "log ponds below"
        : Piles != other.Piles ? "storage piles"
        : null;

    internal IReadOnlyList<ObservedBinding> Bindings
    {
        get
        {
            var bindings = new List<ObservedBinding>();
            if (LogPond)
                bindings.Add(ObservedBinding.Of("", ("Log pond", "this object")));
            if (Link != null)
                bindings.Add(Link.Binding);
            if (LogPondsBelow > 0)
                bindings.Add(ObservedBinding.Of("", ("Log ponds below", Count(LogPondsBelow))));
            if (Piles > 0)
                bindings.Add(ObservedBinding.Of("", ("Storage piles", Count(Piles))));
            return bindings;
        }
    }

    static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}

internal sealed class GroundMaskHolders
{
    internal GroundMaskHolders(
        bool self,
        IEnumerable<string>? names,
        bool flattens,
        bool parts = true,
        bool group = false
    )
    {
        Self = self;
        Names = Array.AsReadOnly((names ?? Enumerable.Empty<string>()).ToArray());
        Flattens = flattens;
        Parts = parts;
        Group = group;
    }

    internal bool Self { get; }
    internal IReadOnlyList<string> Names { get; }
    internal bool Flattens { get; }
    internal bool Parts { get; }
    internal bool Group { get; }

    internal static bool Same(GroundMaskHolders? a, GroundMaskHolders? b) => ChangedField(a, b) == null;

    internal static string? ChangedField(GroundMaskHolders? a, GroundMaskHolders? b) =>
        a == null || b == null ? (a == null && b == null ? null : "ground mask")
        : !a.Names.SequenceEqual(b.Names, StringComparer.Ordinal) ? "ground mask holders"
        : a.Self != b.Self ? "ground mask on this object"
        : a.Flattens != b.Flattens ? "ground mask flattening"
        : a.Parts != b.Parts ? "ground mask on a part"
        : a.Group != b.Group ? "ground mask on the group root"
        : null;

    internal string Dependency
    {
        get
        {
            var moved =
                "this "
                + (
                    Group ? "group"
                    : Parts ? "part"
                    : "object"
                );
            var who =
                !Self ? String.Join(", ", Names)
                : Group ? "the group's top object"
                : moved;
            return "Ground mask: "
                + who
                + (Flattens ? " (flattens ground)" : "")
                + ". Moving "
                + moved
                + " rebuilds the terrain and vegetation at its old and new positions.";
        }
    }
}
