// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families;

/// <summary>The components of a track marker object that decide whether the patcher edits it as a generic track marker.</summary>
public sealed class MarkerShape {
    public MarkerShape(int markers, bool missingScript, bool milepost, bool padBuilder, bool generic, string? typeName) {
        Markers = markers; MissingScript = missingScript; Milepost = milepost; PadBuilder = padBuilder; Generic = generic; TypeName = typeName;
    }
    /// <summary>The number of track marker components on the object.</summary>
    public int Markers { get; }
    /// <summary>Whether a component of the object has a missing script.</summary>
    public bool MissingScript { get; }
    /// <summary>Whether the object is a milepost.</summary>
    public bool Milepost { get; }
    /// <summary>Whether the object builds a crossing pad.</summary>
    public bool PadBuilder { get; }
    /// <summary>Whether the object's single track marker has the game's Generic marker type.</summary>
    public bool Generic { get; }
    /// <summary>The game's name of the single track marker's type, for display only, or null without exactly one.</summary>
    public string? TypeName { get; }
}
internal static class MarkerPattern {
    internal static Refusal? RefusalDetail(MarkerShape shape) {
        if (shape.Markers != 1) return new Refusal(RefusalCode.Structure, shape.Markers == 0 ? "The object has no track marker" : "The object has several track markers");
        if (shape.MissingScript) return new Refusal(RefusalCode.Structure, "The marker object is missing a script");
        if (shape.Milepost) return new Refusal(RefusalCode.OnMilepost, "Edit this marker through its milepost");
        if (shape.PadBuilder) return new Refusal(RefusalCode.OnCrossingPad, "Edit this marker through its crossing pad");
        if (!shape.Generic) return new Refusal(RefusalCode.Structure, "Only Generic track markers are supported; this marker is " + shape.TypeName);
        return null;
    }
}
