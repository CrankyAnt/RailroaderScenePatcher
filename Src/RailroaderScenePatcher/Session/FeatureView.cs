// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session;

internal sealed class ShownFeatures(
    ModFeatureCatalogue catalogue,
    ModFeaturesOn on,
    string? trackProblem,
    string? unavailable
)
{
    internal ModFeatureCatalogue Catalogue => catalogue;
    internal string? TrackProblem => trackProblem;
    internal string? Unavailable => unavailable;
    internal bool Hides => !catalogue.Features.All(on.Contains);

    internal bool Shows(ModFeature feature) => on.Contains(feature);

    internal bool CanToggle(ModFeature feature) => catalogue.Toggled(feature, on) != null;
}

internal sealed class FeatureView : IDisposable
{
    readonly EditedModSettings settings;
    readonly DividedMap map;
    ModFeaturesOn on;

    internal FeatureView(EditedModSettings settings, DividedMap map)
    {
        this.settings = settings;
        this.map = map;
        on = Everything;
        HiddenTrack.Install();
        if (HiddenTrack.Installation.HasFailed)
            PatcherLog.Warning(
                HiddenTrack.Installation.Reason + ". The feature view is unavailable.",
                ReportTo.PatcherAuthor
            );
        Shown = Read();
    }

    internal ShownFeatures Shown { get; private set; }

    ModFeaturesOn Everything => ModFeaturesOn.Of(settings.Catalogue.Features);

    ShownFeatures Read() =>
        new(
            settings.Catalogue,
            on,
            map.Problem,
            HiddenTrack.Installation.HasFailed ? HiddenTrack.Installation.Reason + "."
                : settings.State == ModSettingsState.Unreadable ? "Scene Patcher can't read the settings of this mod."
                : null
        );

    internal void Toggle(ModFeature feature)
    {
        if (settings.Catalogue.Toggled(feature, on) is { } next)
            Show(next);
    }

    internal void ShowEverything() => Show(Everything);

    void Show(ModFeaturesOn next)
    {
        on = next;
        Shown = Read();
        var hidden = map.Hidden(on, HiddenTrack.IsOnMap);
        HiddenTrack.Hide(hidden.Segments, hidden.Turntables);
    }

    public void Dispose() => HiddenTrack.Remove();
}
