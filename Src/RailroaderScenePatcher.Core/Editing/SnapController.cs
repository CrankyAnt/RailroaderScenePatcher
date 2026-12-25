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

    internal bool Matches(SnapGeometry? other) =>
        other != null
        && Candidate.Matches(other.Candidate)
        && Points.Count == other.Points.Count
        && Points.Select((p, i) => p.SequenceEqual(other.Points[i])).All(x => x);
}

public sealed class SnapRequest
{
    internal SnapRequest(
        SnapController owner,
        TargetIdentity target,
        InspectedTarget inspected,
        SnapGeometry geometry,
        string[] maps,
        Placement desired
    )
    {
        Owner = owner;
        Target = target;
        Inspected = inspected;
        Geometry = geometry;
        Maps = maps;
        Desired = desired;
    }

    internal SnapController Owner { get; }
    internal TargetIdentity Target { get; }
    internal InspectedTarget Inspected { get; }
    internal SnapGeometry Geometry { get; }
    internal string[] Maps { get; }
    internal Placement Desired { get; }
    public SelectionIdentity Identity => Geometry.Candidate.Identity;
    public Placement Placement => new Placement((double[])Desired.Position.Clone(), (double[])Desired.Rotation.Clone());
}

public sealed class SnapController(IPlacementEditor editor, SceneTargetHandler scene, ISnapScene tracks)
{
    readonly IPlacementEditor editor = editor ?? throw new ArgumentNullException(nameof(editor));
    readonly SceneTargetHandler scene = scene ?? throw new ArgumentNullException(nameof(scene));
    readonly ISnapScene tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));

    public SnapRequest Prepare(
        TargetIdentity target,
        InspectedTarget? inspected,
        ConfirmedSelection? selected,
        SelectionCandidate? confirmedCandidate
    )
    {
        if (selected == null || selected.Identity.Kind == SelectionKind.SceneObject)
            throw new InvalidOperationException("Select a track segment or endpoint to snap to.");
        if (inspected == null)
            throw new RefusalKindException(RefusalKind.OutdatedTarget, "Inspect an object before snapping.");
        var maps = selected.MapIds.ToArray();
        CheckMaps(maps);
        if (selected.Source != null && !selected.Source.Equals(SelectionIdentity.SceneObject(target)))
            throw new InvalidOperationException(
                "You selected this snap target for a different object. Select a new target."
            );
        var geometry = Resolve(selected.Identity);
        if (confirmedCandidate == null || !confirmedCandidate.Matches(geometry.Candidate))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The snap target changed after you confirmed it. " + WindowGuidance.SelectAgain
            );
        var resolved = scene.Matching(target);
        if (PatchEngine.InspectedUnresolvedRefusal(target, resolved) is { } unresolved)
            throw unresolved;
        inspected.Validate(scene, target, resolved[0]);
        var recorded = scene.Read(resolved[0]).Placement
            ?? throw new InvalidOperationException("The object's map coordinates are unavailable");
        var prior = scene.InMap(resolved[0], recorded);
        PatchEngine.CheckPlacement(prior.Position, prior.Rotation);
        var position = TrackSnapGeometry.Position(geometry, prior.Position);
        PatchEngine.CheckPlacement(position, prior.Rotation);
        CheckMaps(maps);
        return new SnapRequest(
            this,
            target,
            inspected,
            geometry,
            maps,
            new Placement(position, (double[])prior.Rotation.Clone())
        );
    }

    public Outcome Apply(SnapRequest? request)
    {
        try
        {
            if (request == null || !ReferenceEquals(request.Owner, this))
                throw new InvalidOperationException("Select a new snap target for this Map Editor session.");
            Validate(request);
            return editor.EditPlacement(request.Target, request.Desired, request.Inspected, () => Validate(request));
        }
        catch (Exception e)
        {
            return new Outcome { Error = PatcherLog.Reason(e) ?? "", RefusalKind = RefusalKindException.Of(e) };
        }
    }

    void Validate(SnapRequest request)
    {
        CheckMaps(request.Maps);
        if (!request.Geometry.Matches(Resolve(request.Identity)))
            throw new RefusalKindException(
                RefusalKind.OutdatedTarget,
                "The snap target changed. " + WindowGuidance.SelectAgain
            );
        CheckMaps(request.Maps);
    }

    SnapGeometry Resolve(SelectionIdentity identity)
    {
        var matches = tracks
            .DiscoverSnapTargets(identity.Kind)
            .Where(g => g.Candidate.Identity.Equals(identity))
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException(
                matches.Length == 0
                    ? "The snap target is missing. " + WindowGuidance.SelectAgain
                    : "More than one track or endpoint matches this snap target. Select a different one."
            );
        return matches[0];
    }

    void CheckMaps(string[] maps)
    {
        if (maps.Length == 0 || !maps.SequenceEqual(scene.MapIds) || !maps.SequenceEqual(tracks.MapIds))
            throw new InvalidOperationException("The map changed. Select the snap target again.");
    }
}
