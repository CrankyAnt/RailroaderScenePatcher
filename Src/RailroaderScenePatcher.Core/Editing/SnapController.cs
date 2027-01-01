// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public interface IPlacementEditor
{
    string? Blocked { get; }
    void PreflightPlacement(object target);
    Outcome EditPlacement(
        TargetIdentity target,
        Placement placement,
        InspectedTarget inspected,
        Action? validateBeforeMutation = null
    );
    Outcome EditPlacements(
        IReadOnlyList<(TargetIdentity Target, Placement Placement, InspectedTarget Inspected)> objects
    );
}

public interface ISnapScene : ISelectionScene
{
    IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind);
}

public sealed class SnapGeometry(SelectionCandidate candidate, IEnumerable<IEnumerable<double>> points)
{
    public SelectionCandidate Candidate { get; } = candidate ?? throw new ArgumentNullException(nameof(candidate));
    public IReadOnlyList<IReadOnlyList<double>> Points { get; } =
        Array.AsReadOnly(points.Select(p => (IReadOnlyList<double>)Array.AsReadOnly(p.ToArray())).ToArray());
}

public sealed class SnapController(IPlacementEditor editor, SceneTargetHandler scene, ISnapScene tracks)
{
    readonly IPlacementEditor editor = editor ?? throw new ArgumentNullException(nameof(editor));
    readonly SceneTargetHandler scene = scene ?? throw new ArgumentNullException(nameof(scene));
    readonly ISnapScene tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));

    public Outcome Snap(TargetIdentity target, InspectedTarget inspected, PickedTrack picked)
    {
        try
        {
            var geometry = Resolve(picked);
            var resolved = scene.Matching(target);
            if (PatchEngine.InspectedUnresolvedRefusal(target, resolved) is { } unresolved)
                throw unresolved;
            inspected.Validate(scene, target, resolved[0]);
            var recorded = scene.Read(resolved[0]).Placement
                ?? throw new InvalidOperationException("The object's map coordinates are unavailable");
            var prior = scene.InMap(resolved[0], recorded);
            PatchEngine.CheckPlacement(prior.Position, prior.Rotation);
            var position = TrackSnapGeometry.Position(geometry, prior.Position);
            return editor.EditPlacement(
                target,
                new Placement(position, (double[])prior.Rotation.Clone()),
                inspected,
                () => Resolve(picked)
            );
        }
        catch (Exception e)
        {
            return new Outcome { Error = PatcherLog.Reason(e) ?? "", RefusalKind = RefusalKindException.Of(e) };
        }
    }

    SnapGeometry Resolve(PickedTrack picked)
    {
        CheckMaps(picked.MapIds);
        var matches = tracks
            .DiscoverSnapTargets(picked.Identity.Kind)
            .Where(g => g.Candidate.Identity.Equals(picked.Identity))
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                matches.Length == 0
                    ? "The snap target is missing. " + WindowGuidance.SelectAgain
                    : "More than one track or endpoint matches this snap target. Select a different one."
            );
        if (!picked.Candidate.Matches(matches[0].Candidate))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The snap target changed. " + WindowGuidance.SelectAgain
            );
        return matches[0];
    }

    void CheckMaps(IReadOnlyList<string> maps)
    {
        if (!maps.SequenceEqual(scene.MapIds) || !maps.SequenceEqual(tracks.MapIds))
            throw new InvalidOperationException("The map changed. Select the snap target again.");
    }
}
