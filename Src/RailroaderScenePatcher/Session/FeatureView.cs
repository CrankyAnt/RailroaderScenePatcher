// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Session;

internal sealed class FeatureView : IDisposable
{
    readonly DividedMap map;

    internal FeatureView(ModFeatureCatalogue catalogue, DividedMap map)
    {
        Catalogue = catalogue;
        this.map = map;
        On = ModFeaturesOn.Of(catalogue.Features);
        HiddenTrack.Install();
        if (HiddenTrack.Installation.HasFailed)
            PatcherLog.Warning(
                HiddenTrack.Installation.Reason + ". The feature view is unavailable.",
                ReportTo.PatcherAuthor
            );
    }

    internal ModFeatureCatalogue Catalogue { get; }
    internal ModFeaturesOn On { get; private set; }
    internal bool Hides => !Catalogue.Features.All(On.Contains);
    internal string? TrackProblem => map.Problem;
    internal string? Unavailable =>
        HiddenTrack.Installation.HasFailed ? HiddenTrack.Installation.Reason + "."
        : Catalogue.Features.Count == 0 ? "Scene Patcher can't read the settings of this mod."
        : null;

    internal bool CanToggle(ModFeature feature) => Catalogue.Toggled(feature, On) != null;

    internal void Toggle(ModFeature feature)
    {
        if (Catalogue.Toggled(feature, On) is { } on)
            Show(on);
    }

    internal void ShowEverything() => Show(ModFeaturesOn.Of(Catalogue.Features));

    void Show(ModFeaturesOn on)
    {
        On = on;
        HiddenTrack.Hide(
            map.Hidden(DividedMap.Segments, on, HiddenTrack.IsOnMap),
            map.Hidden(DividedMap.Turntables, on, HiddenTrack.IsOnMap)
        );
    }

    public void Dispose() => HiddenTrack.Remove();
}
