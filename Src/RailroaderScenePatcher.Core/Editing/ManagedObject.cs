// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal readonly struct StepText(string text, bool bold)
{
    internal string Text { get; } = text;
    internal bool Bold { get; } = bold;

    public static implicit operator StepText(string text) => new(text, bold: false);
}

internal sealed class EditorToolsHold
{
    EditorToolsHold(EditorToolsEdit? edit, EditorToolsRemoval? removal) => (Edit, Removal) = (edit, removal);

    internal static EditorToolsHold? Of(EditorToolsEdit? edit, EditorToolsRemoval? removal) =>
        edit == null && removal == null ? null : new EditorToolsHold(edit, removal);

    internal EditorToolsEdit? Edit { get; }
    internal EditorToolsRemoval? Removal { get; }
}

public sealed class ManagedObject
{
    internal const string Title = "Edited with RR Editor Tools";
    internal const string Refusal =
        "RR Editor Tools edited this object. Let Scene Patcher take over, or restore the object in RR Editor Tools first";
    internal const string TakeOverButton = "Let Scene Patcher take over",
        TakeOverStep = "Take over from RR Editor Tools",
        TakeOverTip =
            "Replace the RR Editor Tools edit with a modification in the edited mod so you can edit the object here.",
        TakeOverQuestion = TakeOverButton + "?",
        NotManaged = "RR Editor Tools doesn't place this object",
        OpenPreview = "Apply or cancel the open edit in RR Editor Tools first",
        UnknownStore = "Scene Patcher can't safely change edits from this version of RR Editor Tools";

    readonly bool activeOnceRestored;
    readonly string? listedName;
    readonly bool canDisable;
    readonly EditorToolsEdit? edit;
    readonly EditorToolsRemoval? removal;

    internal ManagedObject(
        EditorToolsHold hold,
        bool active,
        string? listedName,
        string? takeOverBlock,
        bool canDisable
    )
    {
        TakeOverBlock = takeOverBlock;
        (edit, removal) = (hold.Edit, hold.Removal);
        activeOnceRestored = active || removal != null && edit?.Active != false;
        this.listedName = listedName;
        this.canDisable = canDisable;
    }

    public string? TakeOverBlock { get; }

    internal string TakeOverResult =>
        removal == null
            ? "Scene Patcher took over this object. Check the object and the ground around it."
            : "Scene Patcher took over this object. It's still disabled. You can now enable it in Scene Patcher.";

    internal string TakeOverExplanation =>
        removal == null ? PlaceExplanation(edit)
        : edit == null
            ? "RR Editor Tools will no longer hide this object. Scene Patcher will disable it in the edited mod, so it stays hidden. You can then enable and edit it in Scene Patcher."
                + OtherMod(removal)
        : "RR Editor Tools will no longer hide this object. Scene Patcher will keep it where RR Editor Tools moved it and disable it in the edited mod, so it stays hidden. You can then enable and edit it in Scene Patcher."
            + OtherMod(removal);

    static string OtherMod(EditorToolsRemoval removal) =>
        removal.Underlying && !String.IsNullOrEmpty(removal.ModName)
            ? " The files of the mod " + removal.ModName + " won't change."
            : "";

    static string PlaceExplanation(EditorToolsEdit? edit) =>
        "Scene Patcher rebuilds this edit at the same place"
        + (
            edit is not { Underlying: true } ? " and removes it from RR Editor Tools."
            : String.IsNullOrEmpty(edit.ModName) ? " in the edited mod."
            : " in the edited mod. The edit in the mod " + edit.ModName + " stays as it is."
        )
        + " Check the result afterward, including the ground around the object.";

    internal string Explanation
    {
        get
        {
            var text =
                removal == null
                    ? "RR Editor Tools edited this object."
                    : "RR Editor Tools removed this object from the map. It's now hidden.";
            EditorToolsStored? stored = removal == null ? edit : removal;
            return stored is { Underlying: true } && !String.IsNullOrEmpty(stored.ModName)
                ? text
                    + (
                        removal == null
                            ? " The edit is in the mod "
                            : " The removal comes from a mod that the edited mod builds on, "
                    )
                    + stored.ModName
                    + "."
                : text;
        }
    }

    internal string Instruction =>
        RestoreSteps.Count == 0
            ? "RR Editor Tools can't select this object while it's disabled. To edit it, let Scene Patcher take over."
        : !canDisable ? "To edit this object with Scene Patcher, you must first restore it in RR Editor Tools."
        : "To edit this object with Scene Patcher, let Scene Patcher take over, or restore the object in RR Editor Tools:";

    internal IReadOnlyList<IReadOnlyList<StepText>> RestoreSteps =>
        (removal == null ? Enumerable.Empty<StepText[]>() : RestoreRemoved(removal))
            .Concat(edit == null ? Enumerable.Empty<StepText[]>() : RestorePlace(edit))
            .ToArray();

    static StepText[][] RestoreRemoved(EditorToolsRemoval removal) =>
        new[]
        {
            Step("In RR Editor Tools, click ", Button("Base scenery"), "."),
            Step(
                "Click ",
                Button("Removed / disabled"),
                ", and then select ",
                ListItem(removal.Name),
                " in the list. Each name starts after a number and \"Off ·\"."
            ),
            Step("Click ", Button("Restore selected"), "."),
        };

    StepText[][] RestorePlace(EditorToolsEdit place)
    {
        var hidden = place.Active == false && !activeOnceRestored;
        return place.Kind switch
        {
            EditorToolsKind.Structure when activeOnceRestored || listedName != null => new[]
            {
                Step("In RR Editor Tools, click ", Button("Structures"), "."),
                listedName is { Length: > 0 } building
                    ? Step("In the list of structures, select ", ListItem(building), ".")
                    : Step("In the list of structures, select this building."),
                Step("Click ", Button("Restore original position"), "."),
            },
            EditorToolsKind.LightPole when hidden => new[]
            {
                LightPoles,
                Step(
                    "Click ",
                    Button("Restore hidden poles"),
                    ". This shows every light pole that RR Editor Tools hides."
                ),
                SelectPole,
                RestorePole,
            },
            _ when !activeOnceRestored => Array.Empty<StepText[]>(),
            EditorToolsKind.LightPole => new[] { LightPoles, SelectPole, RestorePole },
            _ => new[]
            {
                Step("In RR Editor Tools, click ", Button("Signs"), "."),
                Step("Click ", Button("Select a sign in the world"), ", and then click this sign."),
                Step("Click ", Button("Cancel"), ", and then click ", Button("Restore selected sign position"), "."),
            },
        };
    }

    static readonly StepText[] LightPoles = Step("In RR Editor Tools, click ", Button("Light poles"), "."),
        SelectPole = Step("Click ", Button("Select a pole in the world"), ", and then click this light pole."),
        RestorePole = Step("Click ", Button("Cancel"), ", and then click ", Button("Restore selected pole"), ".");

    static StepText[] Step(params StepText[] parts) => parts;

    static StepText Button(string name) => new(name, bold: true);

    static StepText ListItem(string name) => new(name, bold: true);

    internal static string? KeptNotice(IReadOnlyCollection<string> names) =>
        names.Count == 0
            ? null
            : "RR Editor Tools edited "
                + DisplayText.List(names)
                + ", so Scene Patcher didn't remove "
                + (names.Count == 1 ? "that object's modification." : "those objects' modifications.");
}
