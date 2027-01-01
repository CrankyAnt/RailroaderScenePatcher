// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing;

internal enum NativeClick
{
    Reaches,
    HeldBack,
    HeldBackWithMessage,
}

internal enum PatcherGizmo
{
    None,
    Placement,
    Pad,
}

internal enum ClickTarget
{
    Nothing,
    TrackNode,
    Other,
}

internal readonly struct WorldClick(
    PatcherGizmo gizmo,
    float handleDistance,
    float markerDistance,
    bool markersClickable,
    bool nativeToolActive,
    ClickTarget target
)
{
    internal PatcherGizmo Gizmo { get; } = gizmo;
    internal float HandleDistance { get; } = handleDistance;
    internal float MarkerDistance { get; } = markerDistance;
    internal bool MarkersClickable { get; } = markersClickable;
    internal bool NativeToolActive { get; } = nativeToolActive;
    internal ClickTarget Target { get; } = target;
    internal bool OnHandle => Gizmo != PatcherGizmo.None && HandleDistance <= 0;
}

internal sealed class NativeClickRule
{
    internal const float Near = 24;

    bool pressedInEdit,
        held,
        releaseHandled;

    internal bool Editing { get; set; }
    internal bool HoldsAll => Editing || pressedInEdit;

    internal void Buttons(bool pressed, bool down)
    {
        if (down && Editing)
            pressedInEdit = true;
        else if (pressed && !held || !down && releaseHandled)
            pressedInEdit = false;
        held = down;
        releaseHandled = false;
    }

    internal void PhysicsStep() => releaseHandled = !held;

    internal NativeClick Answer(in WorldClick click)
    {
        if (HoldsAll)
            return NativeClick.HeldBack;
        var showsMessage = click.Gizmo == PatcherGizmo.Placement && click.Target != ClickTarget.Nothing;
        var answer = showsMessage ? NativeClick.HeldBackWithMessage : NativeClick.HeldBack;
        if (click.MarkersClickable && click.MarkerDistance <= 0)
            return answer;
        if (click.NativeToolActive)
            return NativeClick.Reaches;
        if (click.OnHandle)
            return NativeClick.HeldBack;
        var close =
            click.Gizmo == PatcherGizmo.Placement && Math.Min(click.HandleDistance, click.MarkerDistance) <= Near;
        return close && click.Target != ClickTarget.TrackNode ? answer : NativeClick.Reaches;
    }
}
