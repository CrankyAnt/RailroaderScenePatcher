// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families;

public sealed class MarkerShape
{
    public MarkerShape(int markers, bool missingScript, bool milepost, bool padBuilder, bool generic, string? typeName)
    {
        Markers = markers;
        MissingScript = missingScript;
        Milepost = milepost;
        PadBuilder = padBuilder;
        Generic = generic;
        TypeName = typeName;
    }

    public int Markers { get; }
    public bool MissingScript { get; }
    public bool Milepost { get; }
    public bool PadBuilder { get; }
    public bool Generic { get; }
    public string? TypeName { get; }
}

internal static class MarkerPattern
{
    internal static Refusal? RefusalDetail(MarkerShape shape)
    {
        if (shape.Markers != 1)
            return new Refusal(
                RefusalCode.Structure,
                shape.Markers == 0 ? "The object has no track marker" : "The object has several track markers"
            );
        if (shape.MissingScript)
            return new Refusal(RefusalCode.Structure, "The marker object is missing a script");
        if (shape.Milepost)
            return new Refusal(RefusalCode.OnMilepost, "Edit this marker through its milepost");
        if (shape.PadBuilder)
            return new Refusal(RefusalCode.OnCrossingPad, "Edit this marker through its crossing pad");
        if (!shape.Generic)
            return new Refusal(
                RefusalCode.Structure,
                "Only Generic track markers are supported. This marker is " + shape.TypeName
            );
        return null;
    }
}
