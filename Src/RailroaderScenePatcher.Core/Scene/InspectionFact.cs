// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public enum InspectionFactKind
{
    UnreadSceneFields,
    TrackGraphUnavailable,
    CheckUnavailable,
    MarkerSegment,
    SpanEnd,
    Circuit,
}

public sealed class InspectionFact
{
    public InspectionFact(InspectionFactKind kind, params string?[] values)
    {
        Kind = kind;
        Values = Array.AsReadOnly((values ?? Array.Empty<string?>()).ToArray());
    }

    public InspectionFactKind Kind { get; }
    public IReadOnlyList<string?> Values { get; }

    internal static bool Same(InspectionFact a, InspectionFact b) =>
        a.Kind == b.Kind && a.Values.SequenceEqual(b.Values, StringComparer.Ordinal);
}
