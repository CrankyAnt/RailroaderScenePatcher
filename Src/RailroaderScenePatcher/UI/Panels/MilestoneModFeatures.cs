// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal delegate void SubmitMilestoneEdit(
    string action,
    Func<MilestoneEditing, Outcome> change,
    string result,
    Action? completed = null
);

internal sealed class MilestoneModFeatures(
    ScenePatcherUi ui,
    Func<EditedModSettings?> settingsOf,
    Func<string?> changeStamp,
    SubmitMilestoneEdit submit
)
{
    static readonly ModFeatureWords MarkWords = new(
        "Choose which mod features to tie this mark to. The mark applies while the player has at least one of them on. If you choose none, it always applies.",
        "This mark is tied to mod features and doesn't apply by default",
        "The mark applies while any entry in this row is on",
        "Untie this mark from all mod features shown here. To untie the mark from just one, select it first. Once you remove the last mod feature, the mark always applies.",
        "This mark isn't tied to any mod feature."
    );
    static readonly ModFeatureWords LinkWords = new(
        "Select a mod feature or Default (base mod) to view and edit its milestone link. Players get the link tied to the active mod feature, or the base mod link if none are on.",
        "No milestone link of its own",
        ModFeatureRow.EditsTogether,
        "Untie this object from the selected mod features and remove any link tied only to them. If you remove the last mod feature, its link always applies unless the base mod has its own link.",
        "This object isn't tied to any mod feature."
    );
    static readonly ModFeatureWords SeveralLinksWords = new(
        "Select a mod feature or Default (base mod) to view and edit milestone links. Objects not tied to your choice show their base mod link. Active mod features determine which links players get.",
        LinkWords.DefaultNote,
        ModFeatureRow.EditsTogether,
        "Untie all selected objects from the mod features shown and remove links tied only to them. If you remove an object's last mod feature, its link always applies unless the base mod has its own link.",
        "None of these objects is tied to a mod feature."
    );

    readonly ModFeatureRow row = new(ui);
    (string? Change, MilestoneMark Mark, string Name, ModFeature Feature)? markFeature;

    internal void ForgetChoice() => markFeature = null;

    internal void DrawMark(
        UIPanelBuilder builder,
        MilestoneMark mark,
        string name,
        IReadOnlyList<ModFeature> named,
        string? block
    )
    {
        if (settingsOf() is not { } settings || !settings.Any && named.Count == 0)
            return;
        var catalogue = settings.Catalogue;
        var change = changeStamp();
        var chosen =
            markFeature is { } one && one.Equals((change, mark, name, one.Feature)) && named.Contains(one.Feature)
                ? new[] { one.Feature }
                : catalogue.InOrder(named).ToArray();
        row.Draw(
            builder,
            new MarkModFeatureSubject(
                catalogue,
                new SelectedModFeatures(new[] { ObjectModFeatures.OfMark(named, chosen) }),
                MarkWords,
                new ModFeatureEdits(
                    Add: feature =>
                        submit(
                            PatchEditingSession.AddFeatureStep,
                            editing => editing.AddModFeature(mark, name, feature),
                            "This mark is now tied to " + catalogue.NameOf(feature)
                        ),
                    Remove: features =>
                        submit(
                            PatchEditingSession.RemoveFeatureStep,
                            editing => editing.RemoveModFeatures(mark, name, features),
                            "This mark is no longer tied to " + catalogue.NameOf(features)
                        ),
                    Choose: features => markFeature = features.Count == 1 ? (change, mark, name, features[0]) : null,
                    Repair: (missing, by) =>
                        SubmitRepair(
                            (Now: "This mark is now tied to ", NoLonger: "This mark is no longer tied to "),
                            catalogue,
                            missing,
                            by,
                            editing => editing.RepairModFeature(mark, name, missing, by)
                        )
                )
            ),
            block
        );
        builder.Spacer(6f);
    }

    internal void DrawLinks(
        UIPanelBuilder builder,
        IReadOnlyList<string> natives,
        SelectedModFeatures held,
        string? block,
        Action? revealMoved = null
    )
    {
        if (settingsOf() is not { } settings || !settings.Any && held.All.Count == 0)
            return;
        var catalogue = settings.Catalogue;
        var several = natives.Count > 1;
        var name = several ? natives.Count + " objects" : natives[0];
        var (isNow, isNoLonger) = several
            ? (" are now tied to ", " are no longer tied to ")
            : (" is now tied to ", " is no longer tied to ");
        row.Draw(
            builder,
            new ModFeatureSubject(
                catalogue,
                held,
                several ? SeveralLinksWords : LinkWords,
                new ModFeatureEdits(
                    Add: feature =>
                        submit(
                            PatchEditingSession.AddFeatureStep,
                            editing => editing.AddModFeature(natives, feature),
                            name + isNow + catalogue.NameOf(feature)
                        ),
                    Remove: features =>
                        submit(
                            PatchEditingSession.RemoveFeatureStep,
                            editing => editing.RemoveModFeatures(natives, features),
                            name + isNoLonger + catalogue.NameOf(features),
                            revealMoved
                        ),
                    Choose: features =>
                        submit(
                            PatchEditingSession.ChooseFeatureStep,
                            editing => editing.ChooseModFeatures(natives, features),
                            ModFeatureRow.NowShowing(catalogue, features),
                            revealMoved
                        ),
                    Repair: (missing, by) =>
                        SubmitRepair(
                            (Now: name + isNow, NoLonger: name + isNoLonger),
                            catalogue,
                            missing,
                            by,
                            editing => editing.RepairModFeature(natives, missing, by),
                            revealMoved
                        )
                )
            ),
            block
        );
    }

    void SubmitRepair(
        (string Now, string NoLonger) subject,
        ModFeatureCatalogue catalogue,
        ModFeature missing,
        ModFeature? by,
        Func<MilestoneEditing, Outcome> repair,
        Action? completed = null
    ) =>
        submit(
            PatchEditingSession.RepairStep(by),
            repair,
            by == null ? subject.NoLonger + missing : subject.Now + catalogue.NameOf(by) + " in place of " + missing,
            completed
        );
}
