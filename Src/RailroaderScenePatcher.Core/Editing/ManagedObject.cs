// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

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

    internal IReadOnlyList<IReadOnlyList<(string Text, bool Bold)>> RestoreSteps
    {
        get
        {
            var hidden = Edit.Active == false && !active;
            return Edit.Kind switch
            {
                EditorToolsKind.Structure when active || listedName != null => new[]
                {
                    Step("In RR Editor Tools, click ", "Structures", "."),
                    listedName is { Length: > 0 } building
                        ? Step("In the list of structures, select ", building, ".")
                        : Step("In the list of structures, select this building."),
                    Step("Click ", "Restore original position", "."),
                },
                EditorToolsKind.LightPole when hidden => new[]
                {
                    LightPoles,
                    Step("Click ", "Restore hidden poles", ". This shows every light pole that RR Editor Tools hides."),
                    SelectPole,
                    RestorePole,
                },
                _ when !active => Array.Empty<(string Text, bool Bold)[]>(),
                EditorToolsKind.LightPole => new[] { LightPoles, SelectPole, RestorePole },
                _ => new[]
                {
                    Step("In RR Editor Tools, click ", "Signs", "."),
                    Step("Click ", "Select a sign in the world", ", and then click this sign."),
                    Step("Click ", "Cancel", ", and then click ", "Restore selected sign position", "."),
                },
            };
        }
    }

    static readonly (string Text, bool Bold)[] LightPoles = Step("In RR Editor Tools, click ", "Light poles", "."),
        SelectPole = Step("Click ", "Select a pole in the world", ", and then click this light pole."),
        RestorePole = Step("Click ", "Cancel", ", and then click ", "Restore selected pole", ".");

    static (string Text, bool Bold)[] Step(params string[] textAndButtons) =>
        textAndButtons.Select((text, index) => (text, index % 2 == 1)).ToArray();

    internal static string? KeptNotice(IReadOnlyCollection<string> names) =>
        names.Count == 0
            ? null
            : "RR Editor Tools edited "
                + DisplayText.List(names)
                + ", so Scene Patcher didn't remove "
                + (names.Count == 1 ? "that object's modification." : "those objects' modifications.");
}
