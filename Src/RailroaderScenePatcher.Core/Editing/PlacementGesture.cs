// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class PlacementGesture
{
    readonly PatchEngine engine;
    readonly IPlacementEditor editor;
    readonly SceneTargetHandler scene;
    readonly string[] maps;
    readonly Dragged[] topDown;
    bool active = true,
        writing;

    public bool Active => active;
    public string? CleanupFailure { get; private set; }
    public IReadOnlyList<Placement> Starts { get; }

    public PlacementGesture(
        PatchEngine engine,
        IPlacementEditor editor,
        IReadOnlyList<(TargetIdentity Target, InspectedTarget Inspected)> objects
    )
    {
        this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        scene = engine.Scene;
        if (scene.Capability == Capability.Incompatible)
            throw new InvalidOperationException("Placement isn't supported on this game build");
        if (editor.Blocked != null)
            throw new InvalidOperationException(editor.Blocked);
        maps = scene.MapIds.ToArray();
        var dragged = objects.Select(item => new Dragged(this, item.Target, item.Inspected, objects)).ToArray();
        Starts = dragged.Select(item => Copy(item.Start)).ToArray();
        topDown = dragged.OrderBy(item => item.Identity.Depth).ToArray();
    }

    public Outcome Preview(Func<Placement, Placement> change)
    {
        var result = new Outcome();
        try
        {
            if (!active)
                throw new InvalidOperationException("The gizmo gesture has ended");
            foreach (var item in topDown)
            {
                result.Target = item.Identity;
                item.Guard();
            }
            writing = true;
            foreach (var item in topDown)
            {
                result.Target = item.Identity;
                item.Show(change(Copy(item.Start)));
            }
            foreach (var item in topDown)
            {
                result.Target = item.Identity;
                item.Observe();
            }
            writing = false;
            result.Target = null;
            result.Applied = true;
        }
        catch (Exception e)
        {
            Refuse(result, e);
        }
        return result;
    }

    public Outcome Complete()
    {
        if (!active)
            return new Outcome { Error = "The gizmo gesture has ended" };
        var result = new Outcome();
        try
        {
            foreach (var item in topDown)
            {
                result.Target = item.Identity;
                item.Guard();
            }
            writing = true;
            var previewed = topDown.Where(item => item.Mutated).ToArray();
            foreach (var item in Together(previewed))
            {
                result.Target = item.Identity;
                item.StandAtStart();
            }
            foreach (var item in topDown)
            {
                result.Target = item.Identity;
                item.Restore();
            }
            active = false;
            if (topDown.All(item => item.Unmoved))
            {
                foreach (var item in previewed)
                    item.AwaitOutput();
                return new Outcome { Applied = true, Unchanged = true };
            }
            if (previewed.Length != 0)
                foreach (var item in topDown)
                    item.Observe();
            var edited = editor.EditPlacements(
                topDown.Select(item => (item.Identity, item.Desired, item.Expected)).ToArray()
            );
            if (!edited.Applied)
                foreach (var item in topDown)
                    item.AwaitOutput();
            return edited;
        }
        catch (Exception e)
        {
            Refuse(result, e);
            return result;
        }
    }

    public Outcome Cancel()
    {
        if (!active)
            return new Outcome { Applied = true };
        active = false;
        var changed = topDown.Select(item => item.Changed()).ToArray();
        writing = true;
        foreach (var item in Together(topDown.Where((item, i) => item.Mutated && changed[i] == null).ToArray()))
            try
            {
                item.StandAtStart();
            }
            catch (Exception e)
            {
                PatcherLog.Unexpected("moving the previewed objects back", e);
            }
        for (var i = 0; i < topDown.Length; i++)
            if (topDown[i].PutBack(changed[i]) is { } failure)
                CleanupFailure ??= failure;
        return CleanupFailure == null ? new Outcome { Applied = true } : new Outcome { Error = CleanupFailure };
    }

    static IReadOnlyList<Dragged> Together(IReadOnlyList<Dragged> previewed) =>
        previewed.Count < 2 ? Array.Empty<Dragged>() : previewed;

    void Refuse(Outcome result, Exception e)
    {
        var restored = Cancel();
        result.Error = PatcherLog.Reason(e) + (restored.Error == null ? "" : "; " + restored.Error);
    }

    sealed class Dragged
    {
        readonly PlacementGesture gesture;
        readonly object target;
        readonly ObjectState before;
        readonly object snapshot;
        Exception? returnFailure;

        internal Dragged(
            PlacementGesture gesture,
            TargetIdentity identity,
            InspectedTarget inspected,
            IReadOnlyList<(TargetIdentity Target, InspectedTarget Inspected)> objects
        )
        {
            this.gesture = gesture;
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Expected = inspected ?? throw new ArgumentNullException(nameof(inspected));
            BelowAnother = objects.Any(other => identity.IsBelow(other.Target));
            target = Engine.ResolveUnique(identity);
            if (Engine.IsUnsafe(target))
                throw new InvalidOperationException(
                    "Cleanup for this object couldn't be verified. " + WindowGuidance.RecheckBeforeEditing
                );
            Guard();
            gesture.editor.PreflightPlacement(target);
            before = Scene.Read(target);
            Start = Desired = Scene.InMap(
                target,
                before.Placement ?? throw new InvalidOperationException("The object's map coordinates are unavailable")
            );
            Engine.CheckRelationships(target, new ObjectState(before.Placement, null));
            snapshot = Scene.Capture(target);
            Engine.Underlying(target);
            Guard();
        }

        PatchEngine Engine => gesture.engine;
        SceneTargetHandler Scene => gesture.scene;
        internal TargetIdentity Identity { get; }
        internal bool BelowAnother { get; }
        internal Placement Start { get; }
        internal Placement Desired { get; private set; }
        internal InspectedTarget Expected { get; private set; }
        internal bool Mutated { get; private set; }
        internal bool Unmoved => PlacementMath.SamePlacement(Start, Desired);

        internal void Guard() =>
            Engine.GuardMutation(Identity, target, gesture.maps, gesture.writing ? null : Expected);

        internal void Show(Placement? placement)
        {
            Desired = Copy(PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation));
            Put(Desired);
        }

        internal void Put(Placement placement)
        {
            var state = new ObjectState(Scene.Recorded(target, placement), null).LeavingActivity();
            Engine.CheckRelationships(target, state);
            if (BelowAnother ? StandsAt(placement) : !Mutated && PlacementMath.SamePlacement(Start, placement))
                return;
            Mutated = true;
            Scene.Apply(target, state);
            if (!SamePlacement(Scene.Read(target).Placement, state.Placement))
                throw new InvalidOperationException("Scene Patcher couldn't verify the gizmo preview");
        }

        internal void StandAtStart()
        {
            var start = new Placement(Start.Position, Start.Rotation)
            {
                Frame = Scene.FramePlacement(target),
                SeparatePart = before.Placement?.SeparatePart,
                SerializedPart = before.Placement?.SerializedPart == true,
            };
            Return(() => Scene.Apply(target, new ObjectState(start, null).LeavingActivity()));
        }

        void Return(Action step)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                returnFailure ??= e;
                throw;
            }
        }

        bool StandsAt(Placement placement) =>
            Scene.Read(target).Placement is { } now && PlacementMath.SamePlacement(Scene.InMap(target, now), placement);

        internal void Observe()
        {
            var observed = ((IInspectionScene)Scene).Observe(target, Identity);
            if (
                observed == null
                || !ReferenceEquals(observed.Handle, target)
                || observed.Identity.Scene != Identity.Scene
                || observed.Identity.Path != Identity.Path
                || observed.Identity.Component != Identity.Component
            )
                throw new InvalidOperationException("Scene Patcher can no longer find the object you were moving");
            Expected = new InspectedTarget(gesture.maps, observed);
        }

        internal Exception? Changed()
        {
            if (!Mutated)
                return null;
            try
            {
                Guard();
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        internal string? PutBack(Exception? changed)
        {
            try
            {
                if (changed == null)
                {
                    Restore();
                    AwaitOutput();
                    if (returnFailure == null)
                        return null;
                    changed = returnFailure;
                }
            }
            catch (Exception e)
            {
                changed = e;
            }
            Engine.SetUnsafe(target, true);
            return "Scene Patcher couldn't verify that it reverted the gizmo preview: "
                + (PatcherLog.Reason(changed) ?? "").TrimEnd('.')
                + ". "
                + WindowGuidance.RecheckBeforeEditing;
        }

        internal void Restore()
        {
            if (!Mutated)
                return;
            Return(() =>
            {
                if (!Scene.Restore(target, snapshot))
                    throw new InvalidOperationException("Scene Patcher couldn't restore the captured dependent state");
                var state = Scene.Read(target);
                if (state.Active != before.Active || !SamePlacement(state.Placement, before.Placement))
                    throw new InvalidOperationException("The restored state doesn't match the original state");
            });
            Mutated = false;
        }

        internal void AwaitOutput() => Engine.AwaitOutput(target);
    }

    static Placement Copy(Placement placement) =>
        new Placement((double[])placement.Position.Clone(), (double[])placement.Rotation.Clone());

    static readonly double PreviewAngleToleranceDegrees = 2 * Math.Acos(0.99999) * 180 / Math.PI;

    static bool SamePlacement(Placement? a, Placement? b) =>
        PlacementMath.SamePlacement(a, b, PlacementMath.PositionTolerance, PreviewAngleToleranceDegrees);
}

public static class GizmoDrag
{
    public static Placement Moved(Placement start, double[] translation) =>
        new Placement(
            new[]
            {
                start.Position[0] + translation[0],
                start.Position[1] + translation[1],
                start.Position[2] + translation[2],
            },
            (double[])start.Rotation.Clone()
        );

    public static Placement Turned(Placement start, double[] rotation, WorldPoint? middle = null)
    {
        var turn = QuaternionMath.Normalize(rotation);
        var position = (double[])start.Position.Clone();
        if (middle is WorldPoint c)
        {
            var offset = QuaternionMath.Rotate(turn, new[] { position[0] - c.X, position[1] - c.Y, position[2] - c.Z });
            position = new[] { c.X + offset[0], c.Y + offset[1], c.Z + offset[2] };
        }
        return new Placement(position, QuaternionMath.Normalize(QuaternionMath.Multiply(turn, start.Rotation)));
    }

    public static WorldPoint Middle(IReadOnlyList<Placement> placements) =>
        new(
            placements.Average(placement => placement.Position[0]),
            placements.Average(placement => placement.Position[1]),
            placements.Average(placement => placement.Position[2])
        );

    public static Placement AtMiddle(Placement root, WorldPoint middle) => Offset(root, middle, 1);

    public static Placement AtRoot(Placement placement, WorldPoint middle) => Offset(placement, middle, -1);

    public static double HeightAboveGround(Placement placement, ObjectMarkingGroupPiece piece)
    {
        double Height(WorldPoint point) =>
            QuaternionMath.Rotate(QuaternionMath.Normalize(placement.Rotation), new[] { point.X, point.Y, point.Z })[1];
        if (piece.Box is not { Length: > 0 } box)
            return 0;
        var heights = box.Select(Height).ToArray();
        var lowest = heights.Min();
        var pivotWithinParts = lowest <= 0 && heights.Max() >= 0;
        return Height(piece.Center) - (pivotWithinParts ? 0 : lowest);
    }

    static Placement Offset(Placement placement, WorldPoint middle, int direction)
    {
        var offset = QuaternionMath.Rotate(
            QuaternionMath.Normalize(placement.Rotation),
            new[] { middle.X, middle.Y, middle.Z }
        );
        return new Placement(
            new[]
            {
                placement.Position[0] + direction * offset[0],
                placement.Position[1] + direction * offset[1],
                placement.Position[2] + direction * offset[2],
            },
            placement.Rotation
        );
    }
}

[Flags]
public enum GizmoPair
{
    None = 0,
    Native = 1,
    Placement = 2,
    Both = Native | Placement,
}

public sealed class GizmoVisibility
{
    GizmoPair lastAction = GizmoPair.Placement;

    public void PlacementAction() => lastAction = GizmoPair.Placement;

    public void NativeAction(bool cleared = false) => lastAction = cleared ? GizmoPair.Placement : GizmoPair.Native;

    public GizmoPair Shown(GizmoPair available, bool editing, double distance, double handleLength)
    {
        if (editing)
            return available & GizmoPair.Placement;
        return available == GizmoPair.Both && distance <= 3 * handleLength ? lastAction : available;
    }
}
