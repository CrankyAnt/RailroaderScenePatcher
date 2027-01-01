// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal delegate RectTransform? TitleIconFactory(
    WindowManager manager,
    Transform parent,
    string problemLabel,
    string name,
    Sprite sprite,
    Action click,
    Func<TooltipInfo> tip,
    out Image? glyphImage
);

internal sealed class CompactWindowSession
{
    internal bool OutlinerShown;
}

internal sealed class CompactWindowController(
    CompactWindowSession gameSession,
    Func<bool> isDisposed,
    Func<bool> isOpen,
    Func<bool> repairMode,
    Func<string?> lockReason,
    Func<float> scale,
    Func<Rect> panelBounds,
    Func<Vector2> windowFrame,
    Func<RectTransform> mainWindowRect,
    Func<global::UI.Common.PanelResizer?> findResizer,
    Func<ScrollRect?> outlinerView,
    Action clearFocus,
    Action closeHelp,
    Action requestRefresh,
    Action invalidateBounds,
    Action resetDetailsPlaced,
    Action placeSecondaryWindowsBeside,
    TitleIconFactory tryAddTitleIcon
)
{
    internal bool Compact { get; private set; }
    internal bool OutlinerShown => gameSession.OutlinerShown;
    internal int OutlinerRows { get; private set; } = CompactWindowLayout.OutlinerRows;
    internal float OutlinerHeight => OutlinerRows * CompactWindowLayout.OutlinerRow;
    internal RectTransform? TitleIcon { get; private set; }
    internal Action<string>? Switched;

    internal const string SwitchTip =
        "Switch to a narrower, much shorter window with the same tabs and controls. Its outliner is hidden at first and after Reset layout, until you click Show outliner in the compact window.";
    const string PlacementKey = "window." + ScenePatchWindow.WindowIdentifier + ".compact";

    readonly CompactWindowPlacement compactPlacement = new CompactWindowPlacement();
    float compactScale;
    Sprite? compactSprite,
        fullSprite;
    Texture2D? compactTexture,
        fullTexture;
    Image? compactGlyph;
    PanelPlacement.Area fullCanvas;
    readonly FullWindowRecord fullRecord = new FullWindowRecord();
    Vector2 fullResizerMinimum;
    global::UI.Common.PanelResizer? resizer;
    Action? deferredMove;
    readonly AfterRelease afterRelease = new AfterRelease();
    readonly AfterRelease secondaryReset = new AfterRelease();
    ScrollRect? trimmedOutlinerView;
    Vector2 outlinerViewportBase;
    float outlinerSnappedOffset;

    internal bool HasDraggedPlacement => compactPlacement.Dragged;

    internal void AddIcon(WindowManager manager, Transform parent)
    {
        TitleIcon = tryAddTitleIcon(
            manager,
            parent,
            "Compact window",
            "CrankyAnt Scene Patcher compact window",
            ModeGlyph(true),
            Toggle,
            () =>
                new TooltipInfo(
                    Compact ? "Full window" : "Compact window",
                    EditReasons.Tooltip(Compact ? "Show the full window again." : SwitchTip, lockReason())
                ),
            out compactGlyph
        );
    }

    Sprite ModeGlyph(bool toCompact)
    {
        if (toCompact && compactSprite != null)
            return compactSprite;
        if (!toCompact && fullSprite != null)
            return fullSprite;
        const float size = 56,
            stroke = 8,
            outwardArm = 22,
            inwardElbow = 24;
        Func<Vector2, bool> covers = point =>
        {
            float u = Mathf.Min(point.x, size - point.x),
                v = Mathf.Min(point.y, size - point.y);
            if (!toCompact)
                return (u <= stroke && v <= outwardArm) || (v <= stroke && u <= outwardArm);
            return (u >= inwardElbow - stroke && u <= inwardElbow && v <= inwardElbow)
                || (v >= inwardElbow - stroke && v <= inwardElbow && u <= inwardElbow);
        };
        if (toCompact)
            return compactSprite = GlyphRenderer.DrawSquare(
                "CrankyAnt Scene Patcher compact glyph",
                56,
                3,
                covers,
                out compactTexture
            );
        return fullSprite = GlyphRenderer.DrawSquare(
            "CrankyAnt Scene Patcher full window glyph",
            56,
            3,
            covers,
            out fullTexture
        );
    }

    internal void Defer(Action move)
    {
        deferredMove = move;
        afterRelease.Request();
    }

    internal void Toggle()
    {
        if (isDisposed() || !isOpen() || repairMode() || afterRelease.Pending)
            return;
        Defer(() =>
        {
            if (isDisposed() || !isOpen() || repairMode())
                return;
            if (Compact)
                Exit();
            else
                Enter();
            Switched?.Invoke(State());
        });
    }

    internal void ToggleOutliner()
    {
        if (isDisposed() || !Compact || !isOpen())
            return;
        NoticeDrag();
        gameSession.OutlinerShown = !OutlinerShown;
        if (resizer != null)
        {
            try
            {
                resizer.minSize = MinimumSize();
            }
            catch { }
        }
        var current = panelBounds();
        PlaceRect(
            WindowGeometry.FromArea(
                current.width <= 0 || current.height <= 0
                    ? OpeningPlace()
                    : CompactWindowLayout.Resized(
                        WindowGeometry.ToArea(current),
                        compactPlacement.Height(OutlinerShown, windowFrame().y, scale(), Screen.height),
                        Screen.width,
                        Screen.height
                    )
            )
        );
        requestRefresh();
        Switched?.Invoke(State() + "; reason=" + (OutlinerShown ? "show outliner" : "hide outliner"));
    }

    void Enter()
    {
        clearFocus();
        fullCanvas = CompactWindowLayout.ToCanvas(WindowGeometry.ToArea(panelBounds()), scale());
        string? record;
        try
        {
            record = Game.GlobalPreferences.GetString("window." + ScenePatchWindow.WindowIdentifier);
        }
        catch
        {
            record = null;
        }
        fullRecord.Keep(record);
        try
        {
            resizer = findResizer();
            if (resizer != null)
            {
                fullResizerMinimum = resizer.minSize;
                resizer.minSize = MinimumSize();
            }
        }
        catch
        {
            resizer = null;
        }
        Compact = true;
        closeHelp();
        if (!HasDraggedPlacement)
            RestorePlacement();
        PlaceForOpening();
        if (compactGlyph != null)
            compactGlyph.sprite = ModeGlyph(false);
        requestRefresh();
    }

    void NoticeDrag()
    {
        var bounds = panelBounds();
        if (!compactPlacement.Observe(WindowGeometry.ToArea(bounds), scale(), Input.GetMouseButton(0), OutlinerShown))
            return;
        try
        {
            Game.GlobalPreferences.SetString(PlacementKey, compactPlacement.Stored());
        }
        catch { }
    }

    void RestorePlacement()
    {
        string? stored;
        try
        {
            stored = Game.GlobalPreferences.GetString(PlacementKey);
        }
        catch
        {
            return;
        }
        compactPlacement.Restore(stored);
    }

    internal void Exit()
    {
        NoticeDrag();
        clearFocus();
        Compact = false;
        if (resizer != null)
        {
            try
            {
                resizer.minSize = fullResizerMinimum;
            }
            catch { }
            resizer = null;
        }
        if (fullCanvas.Width > 0 && fullCanvas.Height > 0)
        {
            var place = CompactWindowLayout.FromCanvas(
                fullCanvas,
                scale(),
                NativePresentation.MinimumWidth,
                NativePresentation.MinimumHeight,
                Screen.width,
                Screen.height
            );
            WindowGeometry.Place(mainWindowRect(), WindowGeometry.FromArea(place));
        }
        RestoreFullRecord();
        ResetSecondaryWindows();
        if (compactGlyph != null)
            compactGlyph.sprite = ModeGlyph(true);
        invalidateBounds();
        requestRefresh();
    }

    internal void ForgetLayout()
    {
        compactPlacement.Forget();
        gameSession.OutlinerShown = false;
        try
        {
            Game.GlobalPreferences.DeleteKey(PlacementKey);
        }
        catch { }
    }

    internal void ClampLayout()
    {
        if (compactScale != scale())
        {
            PlaceForOpening();
            Switched?.Invoke(State() + "; reason=ui scale");
            return;
        }
        var current = panelBounds();
        if (current.width <= 0 || current.height <= 0)
            return;
        if (PanelPlacement.Within(WindowGeometry.ToArea(current), Screen.width, Screen.height) is not { } inside)
        {
            PlaceForOpening();
            return;
        }
        if (
            Mathf.Abs(inside.X - current.x) <= 0.5f
            && Mathf.Abs(inside.Y - current.y) <= 0.5f
            && Mathf.Abs(inside.Width - current.width) <= 0.5f
            && Mathf.Abs(inside.Height - current.height) <= 0.5f
        )
            return;
        PlaceRect(WindowGeometry.FromArea(inside));
    }

    void RestoreFullRecord()
    {
        try
        {
            var key = "window." + ScenePatchWindow.WindowIdentifier;
            var rewrite = fullRecord.Rewrite(Game.GlobalPreferences.GetString(key));
            if (rewrite != null)
                Game.GlobalPreferences.SetString(key, rewrite);
        }
        catch { }
    }

    internal void Tick()
    {
        var buttonDown = Input.GetMouseButton(0);
        if (afterRelease.Tick(buttonDown))
        {
            var move = deferredMove;
            deferredMove = null;
            move?.Invoke();
        }
        if (secondaryReset.Tick(buttonDown))
            placeSecondaryWindowsBeside();
        if (!Compact)
            return;
        if (!isOpen())
        {
            Exit();
            Switched?.Invoke(State() + "; reason=closed elsewhere");
            return;
        }
        RestoreFullRecord();
        if (compactScale == scale())
            NoticeDrag();
        FollowOutlinerRows();
        TrimOutlinerToWholeRows();
    }

    internal void ResetSecondaryWindows()
    {
        try
        {
            Game.GlobalPreferences.SetString("window." + SessionDetailsWindow.WindowIdentifier, "");
        }
        catch { }
        resetDetailsPlaced();
        secondaryReset.Request();
    }

    void FollowOutlinerRows()
    {
        var bounds = panelBounds();
        if (!OutlinerShown || bounds.height <= 0)
            return;
        var sixRowsHeight = compactPlacement.UnchosenHeight(true, windowFrame().y, scale(), Screen.height);
        var rows = CompactWindowLayout.OutlinerRowsFor(bounds.height, sixRowsHeight, scale());
        if (rows == OutlinerRows)
            return;
        OutlinerRows = rows;
        requestRefresh();
    }

    void TrimOutlinerToWholeRows()
    {
        var view = outlinerView();
        if (view == null || !OutlinerShown)
            return;
        var viewport = view.viewport;
        if (viewport == null || viewport == view.transform || viewport.anchorMin.y != 0f || viewport.anchorMax.y != 1f)
            return;
        if (trimmedOutlinerView != view)
        {
            trimmedOutlinerView = view;
            outlinerViewportBase = new Vector2(viewport.offsetMin.y, viewport.offsetMax.y);
            outlinerSnappedOffset = view.content == null ? 0 : view.content.anchoredPosition.y;
        }
        var available = ((RectTransform)view.transform).rect.height + outlinerViewportBase.y - outlinerViewportBase.x;
        var whole = CompactWindowLayout.WholeRows(available);
        var bottom = outlinerViewportBase.x + Mathf.Max(0, available - whole);
        if (Mathf.Abs(viewport.offsetMin.y - bottom) > 0.25f)
            viewport.offsetMin = new Vector2(viewport.offsetMin.x, bottom);
        var content = view.content;
        if (content == null)
            return;
        var y = content.anchoredPosition.y;
        if (Input.GetMouseButton(0) || view.velocity.sqrMagnitude > 1f)
        {
            outlinerSnappedOffset = y;
            return;
        }
        var offset = CompactWindowLayout.SnappedOffset(y, outlinerSnappedOffset, content.rect.height, whole);
        if (Mathf.Abs(offset - y) > 0.25f)
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, offset);
        outlinerSnappedOffset = offset;
    }

    Vector2 MinimumSize() =>
        new Vector2(CompactWindowLayout.Width, CompactWindowLayout.Content(OutlinerShown)) + windowFrame();

    PanelPlacement.Area OpeningPlace()
    {
        var frame = windowFrame();
        return compactPlacement.Place(OutlinerShown, frame.x, frame.y, scale(), Screen.width, Screen.height)
            ?? CompactWindowLayout.DefaultPlace(
                (CompactWindowLayout.Width + frame.x) * scale(),
                compactPlacement.Height(OutlinerShown, frame.y, scale(), Screen.height),
                Screen.width,
                Screen.height
            );
    }

    void PlaceForOpening()
    {
        compactScale = scale();
        PlaceRect(WindowGeometry.FromArea(OpeningPlace()));
    }

    void PlaceRect(Rect rect)
    {
        compactPlacement.Placed(WindowGeometry.ToArea(rect), scale());
        WindowGeometry.Place(mainWindowRect(), rect);
        invalidateBounds();
    }

    internal string State()
    {
        var bounds = panelBounds();
        return "mode="
            + (Compact ? "compact" : "full")
            + "; outliner="
            + (OutlinerShown ? "shown (" + OutlinerRows + " rows)" : "hidden")
            + "; rect=("
            + Mathf.RoundToInt(bounds.x)
            + ", "
            + Mathf.RoundToInt(bounds.y)
            + ", "
            + Mathf.RoundToInt(bounds.width)
            + " x "
            + Mathf.RoundToInt(bounds.height)
            + ") px; scale="
            + DisplayText.InvariantNumber(scale());
    }

    internal void Dispose()
    {
        foreach (var item in new UnityEngine.Object?[] { compactSprite, fullSprite, compactTexture, fullTexture })
            if (item != null)
                UnityEngine.Object.Destroy(item);
    }
}
