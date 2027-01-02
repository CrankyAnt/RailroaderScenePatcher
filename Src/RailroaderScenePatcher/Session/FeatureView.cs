// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class ShownFeatures(
    ModFeatureCatalogue catalogue,
    ModFeaturesOn on,
    bool isActive,
    string? mapProblem,
    string? unavailable
)
{
    internal ModFeatureCatalogue Catalogue => catalogue;
    internal string? MapProblem => mapProblem;
    internal string? Unavailable => unavailable;
    internal bool IsActive => isActive;
    internal bool Hides => !catalogue.Features.All(on.Contains);

    internal bool Shows(ModFeature feature) => on.Contains(feature);

    internal bool CanToggle(ModFeature feature) => catalogue.Toggled(feature, on) != null;
}

internal sealed class FeatureView : IDisposable
{
    readonly EditedModSettings settings;
    readonly DividedMap map;
    ModFeaturesOn on;
    string? unreportedProblem;

    internal FeatureView(EditedModSettings settings, DividedMap map)
    {
        this.settings = settings;
        this.map = map;
        unreportedProblem = map.ShortProblem;
        on = Everything;
        HiddenTrack.Install();
        HiddenMapObjects.Install(new HiddenMembers(searchesAgain: true));
        if (HidingFailure is { } failure)
            PatcherLog.Warning(failure + ". The feature view is unavailable.", ReportTo.PatcherAuthor);
        Shown = Read();
    }

    internal ShownFeatures Shown { get; private set; }
    internal ViewedFeatures? Viewed { get; private set; }

    static string? HidingFailure =>
        new[] { HiddenTrack.Installation, HiddenMapObjects.Installation }
            .FirstOrDefault(installation => installation.HasFailed)
            ?.Reason;

    ModFeaturesOn Everything => ModFeaturesOn.Of(settings.Catalogue.Features, PackSettings.IsTrackOnMap);

    ShownFeatures Read() =>
        new(
            settings.Catalogue,
            on,
            Viewed != null,
            map.Problem,
            HidingFailure is { } failure ? failure + "."
                : settings.State == ModSettingsState.Unreadable ? "Scene Patcher can't read this mod's settings."
                : null
        );

    internal string? TakeUnreportedProblem()
    {
        var problem = Shown.Unavailable == null ? unreportedProblem : null;
        unreportedProblem = null;
        return problem;
    }

    internal void Toggle(ModFeature feature)
    {
        if (settings.Catalogue.Toggled(feature, on) is { } next)
            Show(
                next,
                new ViewedFeatures(next, target => target is GameObject go && LiveSceneReads.IsKeptOffByGame(go))
            );
    }

    internal void ShowEverything() => Show(Everything, null);

    void Show(ModFeaturesOn next, ViewedFeatures? viewed)
    {
        on = next;
        Viewed = viewed;
        Shown = Read();
        var hidden = viewed == null ? HiddenParts.None : map.Hidden(on);
        HiddenTrack.Hide(hidden.Segments, hidden.Turntables);
        HiddenMapObjects.Hide(hidden.Objects);
    }

    public void Dispose()
    {
        try
        {
            HiddenTrack.Remove();
        }
        finally
        {
            HiddenMapObjects.Remove();
        }
    }
}
