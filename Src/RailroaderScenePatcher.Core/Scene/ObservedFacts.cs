// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

internal sealed class StorageLink {
    internal StorageLink(string? industryComponentId, string? loadId) { IndustryComponentId = industryComponentId; LoadId = loadId; }
    internal string? IndustryComponentId { get; }
    internal string? LoadId { get; }
    internal string Line => "Industry storage=" + IndustryComponentId + ", load " + LoadId;
    internal static bool Same(StorageLink? a, StorageLink? b) =>
        a == null ? b == null : b != null && a.IndustryComponentId == b.IndustryComponentId && a.LoadId == b.LoadId;
}

internal sealed class IndustryStorage {
    internal static readonly IndustryStorage None = new(null, false, 0, 0);

    internal IndustryStorage(StorageLink? link, bool logPond, int logPondsBelow, int piles) {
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
    internal bool Same(IndustryStorage other) =>
        StorageLink.Same(Link, other.Link) && LogPond == other.LogPond && LogPondsBelow == other.LogPondsBelow && Piles == other.Piles;
    internal IReadOnlyList<string> Facts => new[] {
        "industry " + (Link == null ? "none" : Link.IndustryComponentId + ", load " + Link.LoadId), "log pond " + LogPond,
        "log ponds below " + Count(LogPondsBelow), "piles " + Count(Piles) };

    internal IReadOnlyList<string> Lines {
        get {
            var lines = new List<string>();
            if (LogPond) lines.Add("Log pond=this object");
            if (Link != null) lines.Add(Link.Line);
            if (LogPondsBelow > 0) lines.Add("Log ponds below=" + Count(LogPondsBelow));
            if (Piles > 0) lines.Add("Storage piles=" + Count(Piles));
            return lines;
        }
    }

    static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}

internal sealed class GroundMaskHolders {
    internal GroundMaskHolders(bool self, IEnumerable<string>? names, bool flattens, bool parts = true, bool group = false) {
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
    internal static bool Same(GroundMaskHolders? a, GroundMaskHolders? b) =>
        a == null ? b == null : b != null && a.Self == b.Self && a.Flattens == b.Flattens && a.Parts == b.Parts && a.Group == b.Group
            && a.Names.SequenceEqual(b.Names, StringComparer.Ordinal);
    internal static IReadOnlyList<string> FactsOf(GroundMaskHolders? mask) => mask == null ? new[] { "none" } : new[] {
        "holders " + String.Join(" | ", mask.Names), "self " + mask.Self, "flattens " + mask.Flattens, "parts " + mask.Parts, "group " + mask.Group };

    internal string Dependency {
        get {
            var who = Self ? (Group ? "group root" : "this " + (Parts ? "part" : "object")) : String.Join(", ", Names);
            return "Ground mask: " + who + (Flattens ? " (flattens ground)" : "") + "; moving rebuilds terrain and vegetation at both positions.";
        }
    }
}
