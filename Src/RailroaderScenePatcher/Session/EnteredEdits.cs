// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal delegate bool LandEdit(
    SceneObservation target,
    FeedbackPlace place,
    FeedbackText action,
    SessionEdit change,
    string[] submitted,
    PlacementEffect effect = PlacementEffect.None
);

internal delegate bool LandEditTogether(
    ObjectSelection targets,
    FeedbackPlace place,
    FeedbackText action,
    SelectionEdit change
);

internal sealed class EnteredEdits
{
    internal static readonly FeedbackPlace PadLengthPlace = new("Pad length"),
        TeleportNamePlace = new("Teleport name");
    const string TeleportNameAction = "Set teleport name";

    readonly EditFeedback feedback;
    readonly Func<SceneObservation?, WorldPoint?> groupCenter;
    readonly Func<SceneObservation?, IReadOnlyList<string>> segmentsOf;
    readonly Func<SceneObservation, TrackLocation, TrackLocation> storedBinding;
    readonly LandEdit land;
    readonly LandEditTogether landTogether;

    internal EnteredEdits(
        EditFeedback feedback,
        Func<SceneObservation?, WorldPoint?> groupCenter,
        Func<SceneObservation?, IReadOnlyList<string>> segmentsOf,
        Func<SceneObservation, TrackLocation, TrackLocation> storedBinding,
        LandEdit land,
        LandEditTogether landTogether
    )
    {
        this.feedback = feedback;
        this.groupCenter = groupCenter;
        this.segmentsOf = segmentsOf;
        this.storedBinding = storedBinding;
        this.land = land;
        this.landTogether = landTogether;
        EnteredGroup One(
            EnteredKind kind,
            string label,
            string[] texts,
            Func<SceneObservation?, string[]> own,
            Func<SceneObservation, string[], bool> apply
        ) =>
            new(
                kind,
                label,
                texts,
                targets => own(targets.Single),
                (targets, entered) => targets.Single is { } target && apply(target, entered)
            );
        Groups = new EnteredGroup[]
        {
            new(EnteredKind.Placement, "Placement", Placement, CurrentPlacement, Place),
            One(EnteredKind.TrackLocation, "Track location", Binding, CurrentBinding, Bind),
            One(EnteredKind.Segments, "Segments", Segments, CurrentSegments, SetSegments),
            One(EnteredKind.PadLength, "Pad length", PadLength, CurrentPadLength, SetPadLength),
            One(EnteredKind.TeleportName, TeleportNameField.Label, TeleportName, CurrentTeleportName, SetTeleportName),
        };
    }

    static readonly double[] Unmoved = new double[6],
        Level =  { 0, 0, 0, 1 };

    static string[] Blank => new[] { "", "", "", "", "", "" };
    internal string[] Placement { get; } = Blank;
    internal string[] Binding { get; } = { "", "a", "" };
    internal string[] Segments { get; } = { "" };
    internal string[] PadLength { get; } = { "" };
    internal string[] TeleportName { get; } = { "" };
    internal IReadOnlyList<EnteredGroup> Groups { get; }

    string[] CurrentPlacement(ObjectSelection targets) =>
        targets.Several ? Unmoved.Select(DisplayText.Number).ToArray() : CurrentPlacement(targets.Single) ?? Blank;

    internal string[]? CurrentPlacement(SceneObservation? target) =>
        PlacementValues(target)?.Select(DisplayText.Number).ToArray();

    double[]? PlacementValues(SceneObservation? target)
    {
        if (target == null || target.Position.Count != 3 || target.Rotation.Count != 4)
            return null;
        var angles = Angles(target);
        var position = Shown(target).Position;
        return new[] { position[0], position[1], position[2], angles.x, angles.y, angles.z };
    }

    static Vector3 Angles(SceneObservation target) =>
        new Quaternion(
            (float)target.Rotation[0],
            (float)target.Rotation[1],
            (float)target.Rotation[2],
            (float)target.Rotation[3]
        ).eulerAngles;

    internal static string[] PivotValues(SceneObservation target)
    {
        if (target.Position.Count != 3 || target.Rotation.Count != 4)
            return Blank;
        var angles = Angles(target);
        return target
            .Position.Concat(new double[] { angles.x, angles.y, angles.z })
            .Select(DisplayText.Number)
            .ToArray();
    }

    static double[] EnteredRotation(double x, double y, double z)
    {
        var rotation = Quaternion.Euler((float)x, (float)y, (float)z);
        return new double[] { rotation.x, rotation.y, rotation.z, rotation.w };
    }

    bool Place(ObjectSelection targets, string[] texts)
    {
        if (targets.Several)
            return PlaceTogether(targets, texts);
        if (targets.Single is not { } target)
            return false;
        var entered = EnteredEditValues.Placement(texts, PlacementValues(target), target.Rotation, EnteredRotation);
        if (entered == null)
        {
            feedback.Refuse(PatcherBehaviour.PlacementPlace, FeedbackText.PlaceName, WindowGuidance.EnterPlacement);
            return false;
        }
        var placement = groupCenter(target) is { } middle ? GizmoDrag.AtRoot(entered, middle) : entered;
        return land(
            target,
            PatcherBehaviour.PlacementPlace,
            FeedbackText.PlaceName,
            SessionEdits.Edit(target.Identity, placement, null),
            Placement,
            PlacementEffect.Fixes
        );
    }

    bool PlaceTogether(ObjectSelection targets, string[] texts)
    {
        if (EnteredEditValues.Placement(texts, Unmoved, Level, EnteredRotation) is not { } entered)
        {
            feedback.Refuse(PatcherBehaviour.PlacementPlace, FeedbackText.PlaceName, WindowGuidance.EnterPlacement);
            return false;
        }
        return landTogether(targets, PatcherBehaviour.PlacementPlace, FeedbackText.PlaceName, (session, objects) =>
        {
            var around = GizmoDrag.Middle(objects.Select(item => Shown(item.Entry)).ToArray());
            return session.EditPlacements(
                objects
                    .Select(item =>
                        (
                            item.Entry.Identity,
                            GizmoDrag.Moved(
                                GizmoDrag.Turned(Root(item.Entry), entered.Rotation, around),
                                entered.Position
                            ),
                            item.Inspected
                        )
                    )
                    .ToArray()
            );
        });
    }

    static Placement Root(SceneObservation target) => new(target.Position.ToArray(), target.Rotation.ToArray());

    Placement Shown(SceneObservation target) =>
        groupCenter(target) is { } middle ? GizmoDrag.AtMiddle(Root(target), middle) : Root(target);

    internal static string[] CurrentBinding(SceneObservation? target) =>
        target?.MarkerLocation is { } at
            ? new[] { at.Segment ?? "", at.End, DisplayText.Number(at.Distance) }
            : new[] { "", "a", "" };

    internal (FeedbackText Action, SessionEdit Change) AtTrackLocation(SceneObservation target, TrackLocation location)
    {
        if (target.Identity.Structure == StarterPlacementScene.Structure)
            return (
                EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance),
                SessionEdits.PlaceStarter(target.Identity, location)
            );
        var stored = storedBinding(target, location);
        return (
            EnteredEditValues.BindingAction(stored.Segment, stored.End, stored.Distance),
            SessionEdits.Bind(target.Identity, MarkerBinding.At(stored))
        );
    }

    bool Bind(SceneObservation target, string[] texts)
    {
        if (EnteredEditValues.TrackLocation(texts) is not { } location)
        {
            feedback.Refuse(
                PatcherBehaviour.BindingPlace,
                target.Identity.Structure == StarterPlacementScene.Structure
                    ? "Track location"
                    : FeedbackText.PlaceName,
                "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
            );
            return false;
        }
        var (action, change) = AtTrackLocation(target, location);
        return land(target, PatcherBehaviour.BindingPlace, action, change, Binding);
    }

    string[] CurrentSegments(SceneObservation? target) =>
        new[] { ConstructionSegmentEditing.SegmentText(segmentsOf(target)) };

    bool SetSegments(SceneObservation target, string[] texts) =>
        land(
            target,
            PatcherBehaviour.SegmentsPlace,
            FeedbackText.PlaceName,
            SessionEdits.SetConstructionSegments(target.Identity, ConstructionSegmentEditing.SegmentIds(texts[0])),
            Segments
        );

    static string[] CurrentPadLength(SceneObservation? target) =>
        new[] { target?.PadLength is double length ? CrossingPadScene.DisplayLength(length) : "" };

    bool SetPadLength(SceneObservation target, string[] texts)
    {
        EnteredEditValues.Entered(texts[0], target.PadLength ?? Double.NaN, out var length);
        return land(
            target,
            PadLengthPlace,
            "Set pad length",
            SessionEdits.SetPadLength(target.Identity, length),
            PadLength
        );
    }

    static string[] CurrentTeleportName(SceneObservation? target) =>
        new[] { target == null ? "" : TeleportNameField.Value(target) };

    bool SetTeleportName(SceneObservation target, string[] texts)
    {
        if (TeleportNameField.Refusal(texts[0]) is { } refusal)
        {
            feedback.Refuse(TeleportNamePlace, TeleportNameAction, refusal);
            return false;
        }
        return land(
            target,
            TeleportNamePlace,
            TeleportNameAction,
            SessionEdits.SetTeleportName(target.Identity, texts[0]),
            TeleportName
        );
    }
}
