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
        TakeOverResult = "Scene Patcher took over this object. Check the object and the ground around it.",
        NotManaged = "RR Editor Tools doesn't place this object",
        OpenPreview = "Apply or cancel the open edit in RR Editor Tools first",
        UnknownStore = "Scene Patcher can't safely change edits from this version of RR Editor Tools";

    readonly bool active;
    readonly string? listedName;

    internal ManagedObject(EditorToolsEdit edit, bool active, string? listedName, string? takeOverBlock)
    {
        TakeOverBlock = takeOverBlock;
        Edit = edit;
        this.active = active;
        this.listedName = listedName;
    }

    public EditorToolsEdit Edit { get; }
    public string? TakeOverBlock { get; }

    internal string TakeOverExplanation =>
        "Scene Patcher rebuilds this edit at the same place"
        + (
            !Edit.Underlying ? " and removes it from RR Editor Tools."
            : String.IsNullOrEmpty(Edit.ModName) ? " in the edited mod."
            : " in the edited mod. The edit in the mod " + Edit.ModName + " stays as it is."
        )
        + " Check the result afterward, including the ground around the object.";

    internal string Explanation
    {
        get
        {
            var text = "RR Editor Tools edited this object.";
            return Edit.Underlying && !String.IsNullOrEmpty(Edit.ModName)
                ? text + " The edit is in the mod " + Edit.ModName + "."
                : text;
        }
    }

    internal string Instruction =>
        RestoreSteps.Count == 0
            ? "RR Editor Tools can't select this object while it's disabled. To edit it, let Scene Patcher take over."
            : "To edit this object with Scene Patcher, let Scene Patcher take over, or restore the object in RR Editor Tools:";

    internal IReadOnlyList<IReadOnlyList<StepText>> RestoreSteps
    {
        get
        {
            var hidden = Edit.Active == false && !active;
            return Edit.Kind switch
            {
                EditorToolsKind.Structure when active || listedName != null => new[]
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
                _ when !active => Array.Empty<StepText[]>(),
                EditorToolsKind.LightPole => new[] { LightPoles, SelectPole, RestorePole },
                _ => new[]
                {
                    Step("In RR Editor Tools, click ", Button("Signs"), "."),
                    Step("Click ", Button("Select a sign in the world"), ", and then click this sign."),
                    Step(
                        "Click ",
                        Button("Cancel"),
                        ", and then click ",
                        Button("Restore selected sign position"),
                        "."
                    ),
                },
            };
        }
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
