// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Editing;

internal static class WindowInput {
    internal enum EscapeStep { None, CloseList, CancelDrag, CancelChoice, CancelGizmo, CancelSnap }

    internal const int FocusFrames = 2;
    internal const int WheelRows = 3;

    internal sealed class ClickedTooltip {
        bool held;
        float left, bottom, right, top;
        internal bool Hides { get; private set; }
        internal void Press(float x, float y, float width, float height) {
            held = true; left = x; bottom = y; right = x + width; top = y + height;
        }
        internal void Frame(float x, float y) {
            if (held && (x < left || x > right || y < bottom || y > top)) held = false;
            Hides = held;
        }
    }

    internal static bool HidesTooltip(bool paused, bool panelOpen, bool hidden) => paused && (panelOpen || hidden);

    internal static bool FieldHasFocus(int frame, int lastFocused) => lastFocused >= 0 && frame - lastFocused <= FocusFrames;

    internal static EscapeStep Escape(bool fieldFocused, bool listOpen, bool pending, bool dragging, bool gizmo, bool snap) =>
        fieldFocused ? EscapeStep.None
        : listOpen ? EscapeStep.CloseList
        : dragging ? EscapeStep.CancelDrag
        : pending ? EscapeStep.CancelChoice
        : gizmo ? EscapeStep.CancelGizmo
        : snap ? EscapeStep.CancelSnap
        : EscapeStep.None;

    internal static bool HandleEscapeChoice(EscapeStep step, Action closeList, Action cancelChoice) {
        switch (step) {
            case EscapeStep.CloseList: closeList(); return true;
            case EscapeStep.CancelChoice: cancelChoice(); return true;
            default: return false;
        }
    }

    internal static float WheelStep(bool windows, bool mac) => windows ? 20 : mac ? 2 : 1;

    internal static float WheelOffset(float offset, float notches, float step, float contentHeight, float viewHeight) =>
        Math.Min(Math.Max(0, offset - notches * step), Math.Max(0, contentHeight - viewHeight));

    internal static bool GizmoBlocksWorld(bool gizmoShown, bool padBlocks, bool nativeToolOwnsPointer) =>
        padBlocks || gizmoShown && !nativeToolOwnsPointer;

    internal static bool BlocksPickable(bool gizmoBlocks, bool activation, bool editOpen, bool overlayShielded) =>
        gizmoBlocks || activation && (editOpen || overlayShielded);

    internal static bool BlocksBoxSelect(bool editOpen, bool gizmoDragging, bool padBlocks) =>
        editOpen || gizmoDragging || padBlocks;

    internal static void SetBoxEditLock(ref bool editOpen, bool open, Action cancelDrag) {
        if (editOpen == open) return;
        editOpen = open;
        if (open) cancelDrag();
    }

    internal static bool NumericEditBlocksWorld(bool focused, IReadOnlyList<string> entered, IReadOnlyList<string> current) =>
        focused || !EnteredEditValues.SameFields(entered, current);

    internal static bool BuildsPresentation(bool presentationStands, bool inputAvailable, bool buildFailed) =>
        !presentationStands && inputAvailable && !buildFailed;

    internal static bool ClosesHelp(string? openRegion, string tab, IEnumerable<string> tabs) {
        if (openRegion == null || openRegion == tab) return false;
        foreach (var name in tabs) if (name == openRegion) return true;
        return false;
    }

    internal static bool ClearsInspection(object? inspected, object? clicked) => inspected != null && ReferenceEquals(inspected, clicked);
}
