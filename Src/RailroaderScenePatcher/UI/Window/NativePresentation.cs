// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.MapEditor;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

public abstract class PatcherWindowBase : BuilderWindowBase
{
    internal Action<UIPanelBuilder>? Build;
    internal global::UI.Windows.Window NativeWindow => Window;

    protected override void BuildContent(UIPanelBuilder builder)
    {
        Build?.Invoke(builder);
    }

    internal void Refresh()
    {
        RebuildPanel();
    }
}

public sealed class ScenePatchWindow : PatcherWindowBase
{
    internal const string WindowIdentifier = "crankyant/scene-patcher/inspector";
    public override string Identifier => WindowIdentifier;
    public override WindowConfig Config =>
        WindowConfig.Resizable(
            new Vector2Int(NativePresentation.DefaultWidth, NativePresentation.DefaultHeight),
            new Vector2Int(NativePresentation.MinimumWidth, NativePresentation.MinimumHeight),
            global::UI.Windows.Window.Position.UpperLeft
        );
    protected override string Title { get; set; } = "Scene Patcher";
}

public sealed class SessionDetailsWindow : PatcherWindowBase
{
    internal const string WindowIdentifier = "crankyant/scene-patcher/session-details";
    internal const int DefaultWidth = 420,
        DefaultHeight = 420,
        MinimumWidth = 360,
        MinimumHeight = 320;
    public override string Identifier => WindowIdentifier;
    public override WindowConfig Config =>
        WindowConfig.Resizable(
            new Vector2Int(DefaultWidth, DefaultHeight),
            new Vector2Int(MinimumWidth, MinimumHeight),
            global::UI.Windows.Window.Position.UpperLeft
        );
    protected override string Title { get; set; } = "Session details";
}

public sealed class HelpWindow : PatcherWindowBase
{
    internal const string WindowIdentifier = "crankyant/scene-patcher/help";
    internal const int Width = (int)PanelPlacement.HelpWidth,
        DefaultHeight = 300,
        MinimumHeight = 120;
    public override string Identifier => WindowIdentifier;
    public override WindowConfig Config =>
        WindowConfig.Resizable(
            new Vector2Int(Width, DefaultHeight),
            new Vector2Int(260, MinimumHeight),
            global::UI.Windows.Window.Position.UpperLeft
        );
    protected override string Title { get; set; } = "Scene Patcher help";
}

internal sealed class NativeUiAccess(
    Func<Texture2D, byte[], bool, bool> loadImage,
    Func<global::UI.Tooltips.UITooltipController, CanvasGroup?> tooltipCallout,
    Func<global::UI.Tooltips.UITooltipController, bool> tooltipVisible,
    Action<global::UI.Windows.Window> positioned,
    Action<Func<GameObject, bool>> ownClicks,
    Action<Func<GameObject, bool>> releaseClicks
)
{
    internal readonly Func<Texture2D, byte[], bool, bool> LoadImage = loadImage;
    internal readonly Func<global::UI.Tooltips.UITooltipController, CanvasGroup?> TooltipCallout = tooltipCallout;
    internal readonly Func<global::UI.Tooltips.UITooltipController, bool> TooltipVisible = tooltipVisible;
    internal readonly Action<global::UI.Windows.Window> Positioned = positioned;
    internal readonly Action<Func<GameObject, bool>> OwnClicks = ownClicks,
        ReleaseClicks = releaseClicks;
}

internal sealed class ValueFieldOpening : MonoBehaviour, ICanvasRaycastFilter
{
    internal EnteredFields? Fields;

    public bool IsRaycastLocationValid(Vector2 point, Camera? camera) => Fields?.OpenAt(point, camera) != true;
}

internal sealed class NativePresentation : IDisposable
{
    static float RestoredContent(float saved, float minimumWindow, float frame) =>
        Math.Max(saved, minimumWindow - frame);

    internal const int DefaultWidth = 734,
        DefaultHeight = 660,
        MinimumWidth = 704,
        MinimumHeight = 470;
    const float NativeIconFill = 118f / 128f,
        IconBottom = 1.4f / 32f;
    internal const float DividerWidth = 6,
        DisclosureHitSize = 24;
    const float TitleGlyphSize = 13,
        TitleGlyphFont = 18;
    static readonly Color TitleGlyph = new Color32(0xC0, 0xAE, 0x89, 0xFF),
        TitleGlyphOpen = new Color32(0xFF, 0xF2, 0xD6, 0xFF);
    static readonly CompactWindowSession compactSession = new CompactWindowSession();

    readonly ScenePatchWindow window;
    readonly CompactWindowController compact;
    readonly NativeUiAccess access;
    GameObject entry;
    UIPanel? entryPanel;
    bool stripEntry,
        hadSavedBounds,
        openOnTick,
        dirty = true,
        dirtyAroundField,
        disposed,
        panelPlaced,
        detailsPlaced,
        helpClosed,
        editBusy,
        keepsFields,
        editCanCancel,
        tooltipHidden;
    Sprite? entrySprite,
        resetSprite,
        detailsSprite;
    Texture2D? entryTexture,
        resetTexture,
        detailsTexture;
    RectTransform? titleHelp,
        titleReset,
        titleDetails,
        titleClose,
        busyOverlay;
    Image? detailsGlyph;
    FilePanelState.Kind fileLock;
    string entryCaption = "Scene Patcher",
        entryReason = "";
    HelpWindow? help;
    SessionDetailsWindow? details;
    int helpSizing,
        restoreDetailsFrame,
        pointerFrame = -10,
        fieldFocusFrame = -1,
        fieldEditFrame = -1,
        scrollStepFrame = -1,
        boundsFrame = -1;
    readonly Action<UIPanelBuilder> content;
    readonly Action closed;
    readonly List<Rect> chrome = new List<Rect>(),
        worldUiBounds = new List<Rect>();
    ScrollRect? scroll;
    Vector2 screen;
    float scale,
        nextLayout,
        boundsUntil;
    float? restoreScroll,
        restoreDetailsScroll;
    TMP_Text? busyText;
    IConfigurableElement? busyCancel;
    global::UI.Common.PanelResizer? busyResizer;
    ColumnDivider? divider;
    Func<float>? dividerWidth;

    internal Action? ResetRequested,
        CancelEdit,
        FieldEntered;
    TMP_InputField? enteredField;
    readonly List<TMP_Dropdown> dropdowns = new List<TMP_Dropdown>();
    internal EnteredFields? ValueFields;
    internal Func<bool>? PartialRefresh;
    internal Action? RefreshAroundField;
    internal Action<UIPanelBuilder, HelpRegion>? Help;
    internal Action<UIPanelBuilder>? Details;
    internal Func<bool>? AutoOpenReady;
    internal Action<string>? Logged;
    internal ScrollRect? OutlinerView;
    internal string? EntryProblem { get; private set; }
    internal string? TitleHelpProblem { get; private set; }
    internal string? TitleIconProblem { get; private set; }
    internal HelpRegion? HelpRegion { get; private set; }

    internal bool TitleHelp => titleHelp != null;
    internal bool TitleReset => titleReset != null;
    internal bool TitleDetails => titleDetails != null;
    internal bool TitleCompact => compact.TitleIcon != null;
    internal bool Compact => compact.Compact;
    internal bool CompactOutlinerShown => compact.OutlinerShown;
    internal float CompactOutlinerHeight => compact.OutlinerHeight;
    internal Action<string>? CompactSwitched
    {
        get => compact.Switched;
        set => compact.Switched = value;
    }
    internal bool FirstOpen => !hadSavedBounds;
    internal float ContentWidth =>
        window == null ? DefaultWidth : Mathf.Max(0, ((RectTransform)window.transform).rect.width - 24);
    internal bool IsOpen => !disposed && window != null && window.NativeWindow.IsShown;
    internal bool DetailsOpen => ShownDetails != null;
    SessionDetailsWindow? ShownDetails => !disposed && details != null && details.NativeWindow.IsShown ? details : null;
    internal Rect PanelBounds => IsOpen ? WindowGeometry.Bounds((RectTransform)window.transform) : Rect.zero;
    internal bool FieldFocused => IsOpen && WindowInput.FieldHasFocus(Time.frameCount, fieldFocusFrame);

    internal bool DropdownOpen => OpenDropdown != null;
    TMP_Dropdown? OpenDropdown => IsOpen ? dropdowns.Find(dropdown => dropdown != null && dropdown.IsExpanded) : null;

    readonly List<Func<bool>> menus = new();
    internal bool ListOpen => DropdownOpen || menus.Exists(isOpen => isOpen());

    internal bool FieldEdited => IsOpen && WindowInput.FieldHasFocus(Time.frameCount, fieldEditFrame);

    internal ScenePatchWindow MainWindow => window;
    internal float Scale => scale;
    internal bool Disposed => disposed;
    internal string? LockReason => RepairMode ? FilePanelState.Reason(fileLock) : null;
    internal bool RepairMode => fileLock != FilePanelState.Kind.None;

    internal void InvalidateBounds()
    {
        boundsFrame = -1;
    }

    internal void ResetDetailsPlaced()
    {
        detailsPlaced = false;
    }

    internal void ToggleCompact() => compact.Toggle();

    internal void ToggleCompactOutliner() => compact.ToggleOutliner();

    internal void SetFileLock(FilePanelState.Kind kind)
    {
        fileLock = kind;
        if (RepairMode && Compact)
        {
            compact.Exit();
            CompactSwitched?.Invoke(compact.State() + "; reason=file lock");
        }
        if (RepairMode && HelpRegion != UI.Window.HelpRegion.Window)
            CloseHelp();
        if (divider != null)
            divider.enabled = !RepairMode;
        SetTitleControls();
    }

    void SetTitleControls()
    {
        foreach (var rect in new[] { titleReset, titleClose, compact.TitleIcon })
        {
            var button = rect == null ? null : rect.GetComponent<Button>();
            if (button != null)
                button.interactable = !RepairMode && !editBusy;
        }
        foreach (var rect in new[] { titleHelp, titleDetails })
        {
            var button = rect == null ? null : rect.GetComponent<Button>();
            if (button != null)
                button.interactable = !editBusy;
        }
        if (titleClose != null)
        {
            var tooltip = titleClose.Ensure<global::UI.Tooltips.UITooltipProvider>();
            tooltip.DynamicTooltipInfo = () => new TooltipInfo("Close", EditReasons.Tooltip(null, LockReason));
            tooltip.enabled = RepairMode;
        }
    }

    RectTransform BareTitleButton(WindowManager manager, Transform parent, string name, Action click, out TMP_Text text)
    {
        var created = manager.builderAssets.CreateButton(UIBuilderAssets.ButtonStyle.Compact, parent, () =>
        {
            if (!disposed)
            {
                click?.Invoke();
                RequestRefresh();
            }
        });
        var rect = created.Item1;
        text = created.Item2;
        rect.name = name;
        rect.Ensure<LayoutElement>().ignoreLayout = true;
        var fitter = rect.GetComponent<ContentSizeFitter>();
        if (fitter != null)
            fitter.enabled = false;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(1, 0.5f);
        foreach (var face in rect.GetComponentsInChildren<Image>(true))
        {
            face.enabled = false;
            face.raycastTarget = false;
        }
        var hit = rect.Ensure<Image>();
        hit.sprite = null;
        hit.color = Color.clear;
        hit.raycastTarget = true;
        hit.enabled = true;
        var button = rect.GetComponent<Button>();
        if (button != null)
        {
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hit;
        }
        return rect;
    }

    internal RectTransform DisclosureTriangle(
        Transform parent,
        bool expanded,
        Color color,
        Action click,
        RectTransform label,
        TooltipInfo tooltip
    )
    {
        var layer = label != null ? label.gameObject.layer : LayerMask.NameToLayer("UI");
        if (layer < 0)
            layer = parent.gameObject.layer;
        var hit = new GameObject("Disclosure", typeof(RectTransform)) { hideFlags = HideFlags.DontSave, layer = layer };
        var rect = (RectTransform)hit.transform;
        rect.SetParent(parent, false);
        var layout = hit.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = DisclosureHitSize;
        layout.minHeight = layout.preferredHeight = DisclosureHitSize;
        layout.flexibleWidth = 0;
        var area = hit.AddComponent<Image>();
        area.color = Color.clear;
        var icon = new GameObject("Triangle", typeof(RectTransform)) { hideFlags = HideFlags.DontSave, layer = layer };
        var iconRect = (RectTransform)icon.transform;
        iconRect.SetParent(rect, false);
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(.5f, .5f);
        iconRect.sizeDelta = new Vector2(10, 10);
        iconRect.anchoredPosition = Vector2.zero;
        var image = icon.AddComponent<Image>();
        var assets = UIBuilderAssets.Shared;
        image.sprite =
            assets == null ? null
            : expanded ? assets.disclosureExpanded
            : assets.disclosureCollapsed;
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.color = color;
        var button = hit.AddComponent<Button>();
        button.targetGraphic = area;
        button.transition = Selectable.Transition.None;
        var run = Action(click);
        button.onClick.AddListener(() => run());
        rect.Tooltip(tooltip.Title, tooltip.Text);
        if (label != null)
        {
            var text = label.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
                text.raycastTarget = true;
            var labelButton = label.Ensure<Button>();
            labelButton.targetGraphic = text;
            labelButton.transition = Selectable.Transition.None;
            labelButton.onClick.AddListener(() => run());
            label.Tooltip(tooltip.Title, tooltip.Text);
        }
        return rect;
    }

    RectTransform TitleIcon(
        WindowManager manager,
        Transform parent,
        string name,
        Sprite sprite,
        Action click,
        Func<TooltipInfo> tip,
        out Image glyphImage
    )
    {
        var rect = BareTitleButton(manager, parent, name, click, out var unused);
        if (unused != null)
            unused.text = "";
        var glyph = new GameObject("Glyph", typeof(RectTransform), typeof(Image)) { layer = rect.gameObject.layer };
        var glyphRect = (RectTransform)glyph.transform;
        glyphRect.SetParent(rect, false);
        glyphRect.anchorMin = glyphRect.anchorMax = glyphRect.pivot = new Vector2(0.5f, 0.5f);
        glyphRect.sizeDelta = new Vector2(TitleGlyphSize, TitleGlyphSize);
        glyphImage = glyph.GetComponent<Image>();
        glyphImage.sprite = sprite;
        glyphImage.color = TitleGlyph;
        glyphImage.raycastTarget = false;
        glyphImage.preserveAspect = true;
        glyph.Ensure<LayoutElement>().ignoreLayout = true;
        rect.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo = tip;
        rect.SetAsLastSibling();
        return rect;
    }

    internal RectTransform? TryAddTitleIcon(
        WindowManager manager,
        Transform parent,
        string problemLabel,
        string name,
        Sprite sprite,
        Action click,
        Func<TooltipInfo> tip,
        out Image? glyphImage
    )
    {
        try
        {
            return TitleIcon(manager, parent, name, sprite, click, tip, out glyphImage);
        }
        catch (Exception e)
        {
            glyphImage = null;
            TitleIconProblem =
                (TitleIconProblem == null ? "" : TitleIconProblem + "; ")
                + problemLabel
                + ": "
                + PatcherLog.Reason(e, useBaseException: true);
            return null;
        }
    }

    void AddTitleHelp(WindowManager manager)
    {
        Button close;
        try
        {
            var native = window.NativeWindow;
            var content = native.contentRectTransform;
            close = native
                .GetComponentsInChildren<Button>(true)
                .FirstOrDefault(b => content == null || !b.transform.IsChildOf(content));
            if (close == null)
            {
                TitleHelpProblem = "the patcher couldn't find the window's Close button";
                return;
            }
            titleClose = (RectTransform)close.transform;
            titleHelp = BareTitleButton(
                manager,
                close.transform.parent,
                "CrankyAnt Scene Patcher window help",
                () => ToggleHelp(UI.Window.HelpRegion.Window),
                out var label
            );
            if (label != null)
            {
                label.richText = false;
                label.text = "?";
                label.color = TitleGlyph;
                label.fontStyle = FontStyles.Normal;
                label.enableAutoSizing = false;
                label.fontSize = TitleGlyphFont;
                label.alignment = TextAlignmentOptions.CenterGeoAligned;
                label.margin = Vector4.zero;
                if (label.rectTransform.parent == titleHelp)
                {
                    label.rectTransform.anchorMin = Vector2.zero;
                    label.rectTransform.anchorMax = Vector2.one;
                    label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
                }
            }
            titleHelp.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo = () =>
                new TooltipInfo(
                    "Window help",
                    EditReasons.Tooltip(
                        HelpRegion == UI.Window.HelpRegion.Window
                            ? "Close Scene Patcher help."
                            : "Open Scene Patcher help.",
                        null
                    )
                );
            titleHelp.SetAsLastSibling();
        }
        catch (Exception e)
        {
            if (titleHelp != null)
                UnityEngine.Object.Destroy(titleHelp.gameObject);
            titleHelp = null;
            TitleHelpProblem = PatcherLog.Reason(e, useBaseException: true);
            return;
        }
        var parent = close.transform.parent;
        titleReset = TryAddTitleIcon(
            manager,
            parent,
            "Reset layout",
            "CrankyAnt Scene Patcher reset layout",
            ResetGlyph(),
            () => ResetRequested?.Invoke(),
            () =>
                new TooltipInfo(
                    "Reset layout",
                    EditReasons.Tooltip(
                        "Restore the default window position and outliner width, and move the help and session details windows back beside it. Return to the full window, reset the compact window's position and height, and hide its outliner.",
                        LockReason
                    )
                ),
            out _
        );
        titleDetails = TryAddTitleIcon(
            manager,
            parent,
            "Session details",
            "CrankyAnt Scene Patcher session details",
            DetailsGlyph(),
            ToggleDetails,
            () =>
                new TooltipInfo(
                    "Session details",
                    DetailsOpen
                        ? "Close the session details."
                        : "Open Session details to see the edited mod's scene patch file, the check of its modifications, diagnostics, and world choice candidates."
                ),
            out detailsGlyph
        );
        compact.AddIcon(manager, parent);
        PlaceTitleHelp();
        SetTitleControls();
    }

    Sprite ResetGlyph()
    {
        if (resetSprite != null)
            return resetSprite;
        const float radius = 22f,
            half = 4f,
            from = 70f,
            to = 330f;
        var centre = new Vector2(27, 28);
        var end = to * Mathf.Deg2Rad;
        Vector2 normal = new Vector2(Mathf.Cos(end), Mathf.Sin(end)),
            tangent = new Vector2(-normal.y, normal.x),
            at = centre + normal * radius;
        Vector2 tip = at + tangent * 15f,
            left = at + normal * 10f,
            right = at - normal * 12f;
        Func<Vector2, Vector2, Vector2, float> side = (p, q, r) =>
            (p.x - r.x) * (q.y - r.y) - (q.x - r.x) * (p.y - r.y);
        return resetSprite = GlyphRenderer.DrawSquare(
            "CrankyAnt Scene Patcher reset glyph",
            56,
            3,
            point =>
            {
                var offset = point - centre;
                var angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                if (angle < 0)
                    angle += 360f;
                if (Mathf.Abs(offset.magnitude - radius) <= half && angle >= from && angle <= to)
                    return true;
                float d1 = side(point, tip, left),
                    d2 = side(point, left, right),
                    d3 = side(point, right, tip);
                return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
            },
            out resetTexture
        );
    }

    Sprite DetailsGlyph()
    {
        if (detailsSprite != null)
            return detailsSprite;
        return detailsSprite = GlyphRenderer.DrawSquare(
            "CrankyAnt Scene Patcher details glyph",
            56,
            3,
            point =>
            {
                float x = point.x,
                    y = point.y;
                var inside = x >= 1 && x <= 55 && y >= 0 && y <= 56;
                var hollow = x >= 9 && x <= 47 && y >= 8 && y <= 48;
                if (inside && !hollow)
                    return true;
                return x >= 16 && x <= 40 && ((y >= 16 && y <= 23) || (y >= 33 && y <= 40));
            },
            out detailsTexture
        );
    }

    void PlaceTitleHelp()
    {
        if (titleHelp == null || titleClose == null)
            return;
        var parent = titleHelp.parent as RectTransform;
        if (parent == null)
            return;
        var corners = new Vector3[4];
        titleClose.GetWorldCorners(corners);
        Vector3 lowerLeft = parent.InverseTransformPoint(corners[0]),
            upperLeft = parent.InverseTransformPoint(corners[1]);
        var upperRight = parent.InverseTransformPoint(corners[2]);
        var height = upperLeft.y - lowerLeft.y;
        var width = upperRight.x - upperLeft.x;
        if (height <= 0 || width <= 0)
            return;
        var middle = (lowerLeft.y + upperLeft.y) * 0.5f;
        var right = lowerLeft.x - 2;
        foreach (var icon in new[] { titleHelp, titleReset, titleDetails, compact.TitleIcon })
        {
            if (icon == null)
                continue;
            icon.sizeDelta = new Vector2(width, height);
            icon.localPosition = new Vector3(right, middle, 0);
            right -= width + 2;
        }
        if (detailsGlyph != null)
        {
            var colour = DetailsOpen ? TitleGlyphOpen : TitleGlyph;
            if (detailsGlyph.color != colour)
                detailsGlyph.color = colour;
        }
    }

    internal void ToggleHelp(HelpRegion region)
    {
        if (disposed)
            return;
        try
        {
            if (HelpRegion == region && help != null && help.NativeWindow.IsShown)
            {
                help.NativeWindow.CloseWindow();
                HelpRegion = null;
                RequestRefresh();
                return;
            }
            if (help == null)
            {
                help = WindowManager.Shared.CreateWindowWithComponent<HelpWindow>();
                help.Build = builder =>
                {
                    if (HelpRegion is { } shown)
                        Help?.Invoke(builder, shown);
                };
                help.NativeWindow.OnShownDidChange += HelpShown;
            }
            HelpRegion = region;
            if (help.NativeWindow.IsShown)
                help.Refresh();
            else
                help.Show();
            helpSizing = 2;
            boundsFrame = -1;
            RequestRefresh();
        }
        catch
        {
            HelpRegion = null;
        }
    }

    void HelpShown(bool shown)
    {
        boundsFrame = -1;
        if (shown || disposed)
            return;
        HelpRegion = null;
        RequestRefresh();
        helpClosed = true;
    }

    void RemoveClosedHelp()
    {
        if (!helpClosed)
            return;
        helpClosed = false;
        if (help == null || help.NativeWindow.IsShown)
            return;
        try
        {
            DestroyHelp(help);
        }
        catch { }
        help = null;
    }

    void DestroyHelp(HelpWindow shown)
    {
        shown.Build = null;
        shown.NativeWindow.OnShownDidChange -= HelpShown;
        shown.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(shown.gameObject);
    }

    internal void CloseHelp()
    {
        if (disposed || help == null)
            return;
        try
        {
            if (help.NativeWindow.IsShown)
                help.NativeWindow.CloseWindow();
        }
        catch { }
        HelpRegion = null;
        RequestRefresh();
    }

    void SizeHelp()
    {
        if (help == null || !help.NativeWindow.IsShown)
            return;
        try
        {
            Canvas.ForceUpdateCanvases();
            var native = help.NativeWindow;
            var frame = WindowGeometry.WindowFrame(native);
            var view = help.GetComponentInChildren<ScrollRect>(true);
            var screenHeight = Screen.height / Mathf.Max(0.01f, scale);
            float HeightAt(float width)
            {
                if (view == null || view.content == null)
                    return native.GetContentSize().y;
                native.SetContentSize(new Vector2(width, screenHeight));
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(view.content);
                return LayoutUtility.GetPreferredHeight(view.content) + 12;
            }
            var fit = PanelPlacement.HelpSize(HeightAt, screenHeight, frame.y, HelpWindow.MinimumHeight);
            native.SetContentSize(new Vector2(fit.Width, fit.Height));
            Canvas.ForceUpdateCanvases();
            if (view != null)
                view.verticalNormalizedPosition = 1;
            var size = WindowGeometry.Bounds((RectTransform)native.transform).size;
            var panel = PanelBounds;
            var area = PanelPlacement.HelpPlace(
                panel.xMin,
                panel.xMax,
                size.x,
                size.y,
                Screen.width,
                Screen.height,
                PanelPlacement.HelpMargin * scale,
                MapEditorTitleBar()
            );
            if (area.Height < size.y - 0.5f)
            {
                var unit = size.y / Mathf.Max(1, ((RectTransform)native.transform).rect.size.y);
                native.SetContentSize(
                    new Vector2(fit.Width, Mathf.Max(HelpWindow.MinimumHeight, area.Height / unit - frame.y))
                );
                Canvas.ForceUpdateCanvases();
                area.Height = WindowGeometry.Bounds((RectTransform)native.transform).height;
            }
            WindowGeometry.Place((RectTransform)native.transform, WindowGeometry.FromArea(area));
            boundsFrame = -1;
        }
        catch { }
    }

    internal void ToggleDetails()
    {
        if (disposed)
            return;
        try
        {
            if (ShownDetails is { } shown)
            {
                shown.NativeWindow.CloseWindow();
                return;
            }
            if (details == null)
            {
                detailsPlaced = !String.IsNullOrEmpty(
                    Game.GlobalPreferences.GetString("window." + SessionDetailsWindow.WindowIdentifier)
                );
                details = WindowManager.Shared.CreateWindowWithComponent<SessionDetailsWindow>();
                details.Build = builder => Details?.Invoke(builder);
            }
            details.Show();
            if (!detailsPlaced)
                PlaceDetailsBeside(details);
            else
            {
                var bounds = (RectTransform)details.transform;
                if (
                    bounds.rect.width < SessionDetailsWindow.MinimumWidth
                    || bounds.rect.height < SessionDetailsWindow.MinimumHeight
                )
                {
                    if (bounds.rect.width < SessionDetailsWindow.MinimumWidth)
                        bounds.SetSizeWithCurrentAnchors(
                            RectTransform.Axis.Horizontal,
                            SessionDetailsWindow.DefaultWidth
                        );
                    if (bounds.rect.height < SessionDetailsWindow.MinimumHeight)
                        bounds.SetSizeWithCurrentAnchors(
                            RectTransform.Axis.Vertical,
                            SessionDetailsWindow.DefaultHeight
                        );
                    SaveBounds(details.NativeWindow);
                }
            }
            boundsFrame = -1;
            RequestRefresh();
        }
        catch { }
    }

    void PlaceDetailsBeside(SessionDetailsWindow shown)
    {
        var panel = PanelBounds;
        float width = SessionDetailsWindow.DefaultWidth * scale,
            height = SessionDetailsWindow.DefaultHeight * scale,
            gap = 8 * scale;
        var x =
            panel.xMax + gap + width <= Screen.width ? panel.xMax + gap
            : panel.xMin - gap - width >= 0 ? panel.xMin - gap - width
            : Mathf.Max(0, Screen.width - width);
        WindowGeometry.Place(
            (RectTransform)shown.transform,
            new Rect(x, Mathf.Clamp(panel.yMin, 0, Mathf.Max(0, Screen.height - height)), width, height)
        );
        detailsPlaced = true;
        SaveBounds(shown.NativeWindow);
    }

    internal void PlaceSecondaryWindowsBeside()
    {
        if (disposed || !IsOpen)
            return;
        try
        {
            if (ShownDetails is { } shown)
                PlaceDetailsBeside(shown);
        }
        catch { }
        if (help != null && help.NativeWindow.IsShown)
            helpSizing = 1;
        boundsFrame = -1;
    }

    Rect EntryLayoutBounds =>
        !disposed && entry != null && entry.activeInHierarchy
            ? WindowGeometry.Bounds((RectTransform)entry.transform)
            : Rect.zero;
    internal Rect EntryBounds
    {
        get
        {
            if (disposed || entry == null || !entry.activeInHierarchy)
                return Rect.zero;
            var result = Rect.zero;
            foreach (var graphic in entry.GetComponentsInChildren<Graphic>())
            {
                var rect = WindowGeometry.PaintBounds(graphic);
                if (rect.width <= 0 || rect.height <= 0)
                    continue;
                result =
                    result.width == 0
                        ? rect
                        : Rect.MinMaxRect(
                            Mathf.Min(result.xMin, rect.xMin),
                            Mathf.Min(result.yMin, rect.yMin),
                            Mathf.Max(result.xMax, rect.xMax),
                            Mathf.Max(result.yMax, rect.yMax)
                        );
            }
            return result;
        }
    }

    internal NativePresentation(Action<UIPanelBuilder> build, Action onClosed, NativeUiAccess nativeUi)
    {
        content = build;
        closed = onClosed;
        access = nativeUi;
        compact = new CompactWindowController(
            compactSession,
            isDisposed: () => disposed,
            isOpen: () => IsOpen,
            repairMode: () => RepairMode,
            lockReason: () => LockReason,
            scale: () => scale,
            panelBounds: () => PanelBounds,
            windowFrame: () => WindowGeometry.WindowFrame(MainWindow.NativeWindow),
            mainWindowRect: () => (RectTransform)MainWindow.transform,
            findResizer: () => MainWindow.GetComponentInChildren<global::UI.Common.PanelResizer>(true),
            outlinerView: () => OutlinerView,
            clearFocus: ClearFocus,
            closeHelp: CloseHelp,
            requestRefresh: RequestRefresh,
            invalidateBounds: InvalidateBounds,
            resetDetailsPlaced: ResetDetailsPlaced,
            placeSecondaryWindowsBeside: PlaceSecondaryWindowsBeside,
            tryAddTitleIcon: TryAddTitleIcon
        );
        var manager = WindowManager.Shared;
        if (
            manager == null
            || manager.windowPrefab == null
            || manager.builderAssets == null
            || manager.builderAssets.buttonCompact == null
            || manager.builderAssets.buttonSelected == null
            || manager.builderAssets.inputField == null
            || manager.builderAssets.filterField == null
            || manager.builderAssets.labelControl == null
            || manager.builderAssets.labelEmpty == null
            || manager.builderAssets.sectionHeader == null
            || manager.builderAssets.fieldRow == null
            || manager.builderAssets.tabView == null
            || manager.builderAssets.segment.left == null
            || manager.builderAssets.segmentSelected.left == null
            || manager.builderAssets.scrollRectVertical == null
        )
            throw new InvalidOperationException("The Map Editor window or controls are unavailable.");
        try
        {
            var saved = Game.GlobalPreferences.GetString("window." + ScenePatchWindow.WindowIdentifier);
            hadSavedBounds = !String.IsNullOrEmpty(saved);
            var savedShown = false;
            try
            {
                savedShown = hadSavedBounds && (bool?)Newtonsoft.Json.Linq.JObject.Parse(saved)["Shown"] == true;
            }
            catch { }
            window = manager.CreateWindowWithComponent<ScenePatchWindow>();
            RestoreSavedSize(saved);
            window.Build = BuildContent;
            window.NativeWindow.DelegateRequestClose = Close;
            window.NativeWindow.OnShownDidChange += ShownChanged;
            try
            {
                entry = StripEntry(manager);
                stripEntry = true;
            }
            catch (Exception e)
            {
                EntryProblem =
                    "Scene Patcher couldn't add its icon to the Map Editor's top-right button bar ("
                    + PatcherLog.Reason(e, useBaseException: true)
                    + "). Use the floating Scene Patcher button.";
                if (entrySprite != null)
                    UnityEngine.Object.Destroy(entrySprite);
                if (entryTexture != null)
                    UnityEngine.Object.Destroy(entryTexture);
                entrySprite = null;
                entryTexture = null;
                entry = new GameObject("CrankyAnt Scene Patcher entry", typeof(RectTransform));
                entry.layer = manager.windowPrefab.gameObject.layer;
                entry.transform.SetParent(manager.transform, false);
                entryPanel = UIPanel.Create((RectTransform)entry.transform, manager.builderAssets, b =>
                    b.AddButtonCompact(() => entryCaption, EntryClicked)
                        .Tooltip(() => new TooltipInfo(entryCaption, entryReason))
                );
            }
            AddTitleHelp(manager);
            Layout(true);
            openOnTick = savedShown;
            access.OwnClicks(Owns);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void RestoreSavedSize(string saved)
    {
        if (String.IsNullOrEmpty(saved))
            return;
        try
        {
            var size = Newtonsoft.Json.Linq.JObject.Parse(saved)["Size"] as Newtonsoft.Json.Linq.JObject;
            if (size?["x"] is not { } savedWidth || size["y"] is not { } savedHeight)
                return;
            float width = (float)savedWidth,
                height = (float)savedHeight;
            if (!(width > 0) || !(height > 0))
                return;
            var native = window.NativeWindow;
            var frame = WindowGeometry.WindowFrame(native);
            native.SetContentSize(
                new Vector2(
                    RestoredContent(width, MinimumWidth, frame.x),
                    RestoredContent(height, MinimumHeight, frame.y)
                )
            );
        }
        catch { }
    }

    static readonly HashSet<string> EntryComponents = new HashSet<string>(StringComparer.Ordinal)
    {
        "UnityEngine.Transform",
        "UnityEngine.RectTransform",
        "UnityEngine.CanvasRenderer",
        "UnityEngine.UI.Button",
        "UnityEngine.UI.Image",
        "UnityEngine.UI.LayoutElement",
        "UnityEngine.UI.Outline",
        "UnityEngine.UI.Shadow",
        "UI.Tooltips.UITooltipProvider",
    };
    static string IconPath =>
        System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(NativePresentation).Assembly.Location) ?? "",
            "Icons",
            "SceneWrench.png"
        );

    static Rect IconFrame(Texture2D texture)
    {
        int width = texture.width,
            height = texture.height,
            minX = width,
            minY = height,
            maxX = -1,
            maxY = -1;
        var pixels = texture.GetPixels32();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (pixels[y * width + x].a <= 8)
                continue;
            if (x < minX)
                minX = x;
            if (x > maxX)
                maxX = x;
            if (y < minY)
                minY = y;
            if (y > maxY)
                maxY = y;
        }
        if (maxX < 0)
            return new Rect(0, 0, width, height);
        float drawing = Mathf.Max(maxX - minX + 1, maxY - minY + 1);
        float centerX = (minX + maxX + 1) * 0.5f,
            centerY = (minY + maxY + 1) * 0.5f;
        var side = Mathf.Max(
            drawing,
            Mathf.Min(
                drawing / NativeIconFill,
                2 * Mathf.Min(Mathf.Min(centerX, width - centerX), Mathf.Min(centerY, height - centerY))
            )
        );
        var bottom = Mathf.Max(0, minY - IconBottom * side);
        side = Mathf.Max(drawing, Mathf.Min(side, height - bottom));
        return new Rect(
            Mathf.Clamp(centerX - side * 0.5f, 0, Mathf.Max(0, width - side)),
            bottom,
            Mathf.Min(side, width),
            Mathf.Min(side, height - bottom)
        );
    }

    GameObject StripEntry(WindowManager manager)
    {
        var area = UnityEngine.Object.FindAnyObjectByType<global::UI.TopRightArea>();
        if (area == null)
            throw new InvalidOperationException("the patcher couldn't find the button bar");
        var strip = area.GetComponentsInChildren<Button>(true)
            .Where(b => b.transform.parent != null)
            .GroupBy(b => b.transform.parent)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault();
        if (strip == null || strip.GetComponent<LayoutGroup>() == null)
            throw new InvalidOperationException("the button bar has no buttons to use for placement");
        var children = Enumerable.Range(0, strip.childCount).Select(i => strip.GetChild(i)).ToArray();
        bool IsIcon(Transform child) =>
            child.GetComponent<Button>() != null && child.GetComponentsInChildren<TMP_Text>(true).Length == 0;
        var template = children.FirstOrDefault(child => IsIcon(child) && child.gameObject.activeInHierarchy);
        if (template == null)
            template = children.FirstOrDefault(IsIcon);
        if (template == null)
            throw new InvalidOperationException("the button bar has no icon button to copy");
        var bytes = System.IO.File.ReadAllBytes(IconPath);
        entryTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = "CrankyAnt Scene Patcher icon",
            hideFlags = HideFlags.DontSave,
        };
        if (!access.LoadImage(entryTexture, bytes, false))
            throw new InvalidOperationException("the patcher couldn't read the icon");
        entrySprite = Sprite.Create(entryTexture, IconFrame(entryTexture), new Vector2(0.5f, 0.5f), 100f);
        entrySprite.name = entryTexture.name;
        entrySprite.hideFlags = HideFlags.DontSave;
        var holder = new GameObject("CrankyAnt Scene Patcher entry holder");
        holder.SetActive(false);
        holder.transform.SetParent(manager.transform, false);
        GameObject? clone = null;
        try
        {
            clone = UnityEngine.Object.Instantiate(template.gameObject, holder.transform, false);
            clone.name = "CrankyAnt Scene Patcher entry";
            for (var pass = 0; pass < 4; pass++)
            {
                var extra = clone
                    .GetComponentsInChildren<Component>(true)
                    .Where(c => c != null && !EntryComponents.Contains(c.GetType().FullName))
                    .ToArray();
                if (extra.Length == 0)
                    break;
                foreach (var component in extra)
                    try
                    {
                        UnityEngine.Object.DestroyImmediate(component);
                    }
                    catch { }
            }
            var left = clone
                .GetComponentsInChildren<Component>(true)
                .Where(c => c != null && !EntryComponents.Contains(c.GetType().FullName))
                .Select(c => c.GetType().Name)
                .ToArray();
            if (left.Length != 0)
                throw new InvalidOperationException(
                    "native components could not be removed: " + String.Join(", ", left)
                );
            var button = clone.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(EntryClicked);
            button.interactable = true;
            var tooltip = clone.GetComponentInChildren<global::UI.Tooltips.UITooltipProvider>(true);
            if (tooltip == null)
                tooltip = clone.AddComponent<global::UI.Tooltips.UITooltipProvider>();
            tooltip.DynamicTooltipInfo = () => new TooltipInfo(entryCaption, entryReason);
            var images = clone.GetComponentsInChildren<Image>(true);
            var icons = images.Where(image => image != button.targetGraphic).ToArray();
            foreach (var image in icons.Length == 0 ? images : icons)
            {
                image.sprite = entrySprite;
                image.color = Color.white;
            }
            var index = strip.childCount;
            var firstText = Array.FindIndex(children, child => child.GetComponent<Button>() != null && !IsIcon(child));
            var lastIcon = Array.FindLastIndex(children, firstText < 0 ? children.Length - 1 : firstText, child =>
                IsIcon(child)
            );
            if (lastIcon >= 0)
                index = lastIcon + 1;
            else if (firstText >= 0)
                index = firstText;
            clone.transform.SetParent(strip, false);
            clone.transform.SetSiblingIndex(Mathf.Min(index, strip.childCount - 1));
            clone.SetActive(true);
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)strip);
            return clone;
        }
        catch
        {
            if (clone != null)
                UnityEngine.Object.Destroy(clone);
            throw;
        }
        finally
        {
            UnityEngine.Object.Destroy(holder);
        }
    }

    void BuildContent(UIPanelBuilder builder)
    {
        scroll = null;
        content(builder);
        busyOverlay = builder.VStack(column =>
        {
            column.AddExpandingVerticalSpacer();
            column
                .HStack(row =>
                {
                    row.Spacer();
                    busyText = row.AddLabel("").GetComponent<TMP_Text>();
                    busyCancel = row.AddButtonCompact("Cancel", () => CancelEdit?.Invoke())
                        .Inactive(!editCanCancel)
                        .Tooltip(() =>
                            new TooltipInfo(
                                "Cancel",
                                EditReasons.Tooltip(
                                    "Cancel the pending action.",
                                    editCanCancel ? null : "The action has started. Wait for it to finish."
                                )
                            )
                        );
                    row.Spacer();
                })
                .Height(32);
            column.AddExpandingVerticalSpacer();
        });
        busyOverlay.Ensure<LayoutElement>().ignoreLayout = true;
        busyOverlay.anchorMin = Vector2.zero;
        busyOverlay.anchorMax = Vector2.one;
        busyOverlay.offsetMin = busyOverlay.offsetMax = Vector2.zero;
        busyOverlay.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.6f);
        busyOverlay.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;
        busyOverlay.gameObject.AddComponent<ValueFieldOpening>().Fields = ValueFields;
        busyOverlay.gameObject.SetActive(editBusy);
    }

    bool ValueFieldFocused
    {
        get
        {
            var events = EventSystem.current;
            return events != null && ValueFields?.Has(events.currentSelectedGameObject) == true;
        }
    }

    internal void SetEditBusy(bool busy, bool terrain, bool canCancel)
    {
        if (editCanCancel != canCancel)
        {
            editCanCancel = canCancel;
            if (busyCancel?.RectTransform != null)
                busyCancel.Inactive(!canCancel);
        }
        keepsFields = busy && terrain && !canCancel;
        ValueFields?.KeepOpen(keepsFields);
        if (editBusy != busy)
        {
            editBusy = busy;
            SetTitleControls();
            window.NativeWindow.contentRectTransform.Ensure<CanvasGroup>().interactable = !busy;
            if (busy)
            {
                if (!keepsFields || !ValueFieldFocused)
                    ClearFocus();
                var grip = window.GetComponentInChildren<global::UI.Common.PanelResizer>(true);
                if (grip != null && grip.enabled)
                {
                    busyResizer = grip;
                    grip.enabled = false;
                }
            }
            else if (busyResizer != null)
            {
                busyResizer.enabled = true;
                busyResizer = null;
            }
        }
        if (busyOverlay == null || busyText == null)
            return;
        var text = terrain ? "Updating terrain..." : "In progress...";
        if (busyText.text != text)
            busyText.text = text;
        if (busyOverlay.gameObject.activeSelf != busy)
            busyOverlay.gameObject.SetActive(busy);
    }

    internal void Divider(
        UIPanelBuilder builder,
        LayoutElement column,
        float minimum,
        Func<float> maximum,
        Func<float> desired,
        Action<float> changed
    )
    {
        var rule = builder.AddVRule().Width(DividerWidth);
        var ui = LayerMask.NameToLayer("UI");
        if (ui >= 0)
            rule.gameObject.layer = ui;
        var image = rule.GetComponent<Image>();
        if (image != null)
            image.raycastTarget = true;
        var drag = rule.gameObject.AddComponent<ColumnDivider>();
        drag.enabled = !RepairMode;
        drag.Column = column;
        drag.Minimum = minimum;
        drag.Maximum = maximum;
        drag.Changed = changed;
        divider = drag;
        dividerWidth = desired;
        rule.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo = () =>
            new TooltipInfo("Outliner width", EditReasons.Tooltip("Drag to resize the outliner.", LockReason));
    }

    internal void ResetLayout() =>
        compact.Defer(() =>
        {
            if (disposed)
                return;
            if (Compact)
                compact.Exit();
            compact.ForgetLayout();
            compact.ResetSecondaryWindows();
            try
            {
                Game.GlobalPreferences.SetString("window." + ScenePatchWindow.WindowIdentifier, "");
            }
            catch { }
            hadSavedBounds = false;
            panelPlaced = false;
            nextLayout = 0;
            CompactSwitched?.Invoke(
                compact.State()
                    + "; reason=reset layout; dragged rail="
                    + (compact.HasDraggedPlacement ? "kept" : "forgotten")
            );
        });

    internal RectTransform Scroll(
        UIPanelBuilder builder,
        float minimumHeight,
        Action<UIPanelBuilder> body,
        bool keepPosition = true
    )
    {
        var view = NativeScroll(builder, body);
        if (keepPosition)
            scroll = view.GetComponent<ScrollRect>();
        view.GetComponent<LayoutElement>().minHeight = minimumHeight;
        return view;
    }

    internal void ClearInspectorScroll()
    {
        scroll = null;
    }

    internal void ResetTabScroll()
    {
        if (scroll != null)
            scroll.verticalNormalizedPosition = 1;
        restoreScroll = null;
    }

    internal static void BlockBackground(RectTransform viewport)
    {
        var image = viewport.GetComponent<Image>();
        if (image == null)
        {
            image = viewport.gameObject.AddComponent<Image>();
            image.color = Color.clear;
        }
        image.raycastTarget = true;
        image.canvasRenderer.cullTransparentMesh = false;
    }

    static RectTransform NativeScroll(UIPanelBuilder builder, Action<UIPanelBuilder> body)
    {
        var view = builder.VScrollView(body);
        view.Ensure<Game.Settings.ScrollRectSettingsApplicator>();
        var scrollRect = view.GetComponent<ScrollRect>();
        if (scrollRect != null)
        {
            scrollRect.scrollSensitivity = WheelStep;
            view.Ensure<WheelFallback>();
            ReserveScrollbarWidth(scrollRect);
        }
        return view;
    }

    static void ReserveScrollbarWidth(ScrollRect scroll)
    {
        if (scroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport)
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        if (scroll.horizontalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport)
            scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        var viewport = scroll.viewport;
        var scrollbar = scroll.verticalScrollbar == null ? null : scroll.verticalScrollbar.transform as RectTransform;
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = Vector2.zero;
        viewport.offsetMax = new Vector2(
            scrollbar == null ? 0 : -Mathf.Max(0, scrollbar.rect.width + scroll.verticalScrollbarSpacing),
            0
        );
    }

    internal Action Action(Action action) =>
        () =>
        {
            if (disposed || !IsOpen || editBusy)
                return;
            action();
            RequestRefresh();
        };

    internal void RequestRefresh()
    {
        dirty = dirtyAroundField = true;
    }

    internal void PauseTooltip()
    {
        if (!IsOpen && !tooltipHidden)
            return;
        try
        {
            var paused = PauseMenu.IsPaused;
            var controller = global::UI.Tooltips.UITooltipController.Shared;
            var group = access.TooltipCallout(controller);
            if (group == null)
            {
                tooltipHidden = false;
                return;
            }
            var callout = group.transform;
            if (IsOpen && group.alpha > 0f && callout.GetSiblingIndex() != callout.parent.childCount - 1)
                callout.SetAsLastSibling();
            if (!WindowInput.HidesTooltip(paused, IsOpen, tooltipHidden) && !tooltipHidden)
                return;
            if (WindowInput.HidesTooltip(paused, IsOpen, tooltipHidden))
            {
                if (group.alpha != 0f)
                    group.alpha = 0f;
                tooltipHidden = true;
                return;
            }
            tooltipHidden = false;
            if (access.TooltipVisible(controller))
                group.alpha = 1f;
        }
        catch
        {
            tooltipHidden = false;
        }
    }

    void NoteFieldFocus()
    {
        TMP_InputField? focused = null;
        try
        {
            var selected = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            var field = selected == null || window == null ? null : selected.GetComponent<TMP_InputField>();
            if (
                selected != null
                && window != null
                && field != null
                && field.isFocused
                && (
                    selected.transform.IsChildOf(window.transform)
                    || (details != null && selected.transform.IsChildOf(details.transform))
                )
            )
            {
                fieldFocusFrame = Time.frameCount;
                focused = field;
            }
        }
        catch { }
        if (focused != null && focused.GetComponentInParent<global::UI.Builder.FilterField>() == null)
        {
            fieldEditFrame = Time.frameCount;
            if (focused != enteredField)
                FieldEntered?.Invoke();
        }
        enteredField = focused;
    }

    const float NativeOutlineViewRowHeight = 26,
        WheelStep = NativeOutlineViewRowHeight * WindowInput.WheelRows;

    void ApplyScrollStep()
    {
        foreach (var root in new Component?[] { window, details, help })
        {
            if (root == null)
                continue;
            foreach (var rect in root.GetComponentsInChildren<ScrollRect>(true))
                if (rect != null && rect.scrollSensitivity != WheelStep)
                    rect.scrollSensitivity = WheelStep;
        }
    }

    internal void SetEntryStatus(string caption, string reason)
    {
        entryCaption = caption;
        entryReason = reason;
    }

    string WindowState(string reason)
    {
        var bounds = window == null ? Rect.zero : WindowGeometry.Bounds((RectTransform)window.transform);
        return "Scene Patcher window "
            + reason
            + ": "
            + (IsOpen ? "open" : "closed")
            + ", object "
            + (window != null && window.gameObject.activeInHierarchy ? "active" : "inactive")
            + ", at "
            + DisplayText.InvariantNumber(bounds.x)
            + ", "
            + DisplayText.InvariantNumber(bounds.y)
            + " size "
            + DisplayText.InvariantNumber(bounds.width)
            + " x "
            + DisplayText.InvariantNumber(bounds.height)
            + " on a screen of "
            + DisplayText.InvariantNumber(Screen.width)
            + " x "
            + DisplayText.InvariantNumber(Screen.height)
            + ".";
    }

    void EntryClicked()
    {
        if (disposed || editBusy)
            return;
        try
        {
            Logged?.Invoke(WindowState("icon clicked"));
        }
        catch { }
        Toggle();
    }

    void Toggle()
    {
        if (IsOpen)
        {
            Close();
            return;
        }
        dirty = false;
        window.Show();
        Layout(true);
    }

    void Close()
    {
        if (disposed || editBusy)
            return;
        if (Compact)
        {
            compact.Exit();
            CompactSwitched?.Invoke(compact.State() + "; reason=close");
        }
        ClearFocus();
        window.NativeWindow.CloseWindow();
    }

    void ShownChanged(bool shown)
    {
        boundsFrame = -1;
        if (shown || disposed)
            return;
        ClearFocus();
        try
        {
            if (ShownDetails is { } open)
                open.NativeWindow.CloseWindow();
        }
        catch { }
        try
        {
            if (help != null && help.NativeWindow.IsShown)
                help.NativeWindow.CloseWindow();
        }
        catch { }
        HelpRegion = null;
        closed();
    }

    internal void Tick()
    {
        if (disposed)
            return;
        if (openOnTick && (AutoOpenReady == null || AutoOpenReady()))
        {
            openOnTick = false;
            if (!IsOpen)
            {
                Toggle();
                try
                {
                    Logged?.Invoke(WindowState("reopened because it was open when you left the Map Editor"));
                }
                catch { }
            }
        }
        Layout(false);
        compact.Tick();
        if (IsOpen)
            PlaceTitleHelp();
        RemoveClosedHelp();
        if (helpSizing > 0 && --helpSizing == 0)
            SizeHelp();
        if (IsOpen && divider != null && divider.Column != null && dividerWidth != null && !Input.GetMouseButton(0))
        {
            var width = Mathf.Clamp(
                dividerWidth(),
                divider.Minimum,
                Mathf.Max(divider.Minimum, divider.Maximum == null ? divider.Minimum : divider.Maximum())
            );
            if (Mathf.Abs(divider.Column.preferredWidth - width) > 0.5f)
            {
                divider.Column.minWidth = width;
                divider.Column.preferredWidth = width;
            }
        }
        if (restoreScroll.HasValue && scroll != null)
        {
            WindowGeometry.RestoreScrollOffset(scroll, restoreScroll.Value);
            restoreScroll = null;
        }
        NoteFieldFocus();
        if ((scrollStepFrame >= 0 && Time.frameCount >= scrollStepFrame) || (IsOpen && Time.frameCount % 30 == 0))
        {
            scrollStepFrame = -1;
            ApplyScrollStep();
        }
        if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) || Input.GetMouseButtonDown(0))
            pointerFrame = Time.frameCount;
        if (
            dirty
            && IsOpen
            && (!editBusy || keepsFields)
            && !Input.GetMouseButton(0)
            && !ListOpen
            && Time.frameCount > pointerFrame + 1
        )
            Redraw(window.GetComponentsInChildren<TMP_InputField>().Any(f => f.isFocused));
        if (restoreDetailsScroll.HasValue && ShownDetails is { } restored && Time.frameCount > restoreDetailsFrame)
        {
            WindowGeometry.RestoreScrollOffset(
                restored.GetComponentInChildren<ScrollRect>(),
                restoreDetailsScroll.Value
            );
            restoreDetailsScroll = null;
        }
    }

    void Redraw(bool aroundField)
    {
        if (aroundField)
        {
            if (!dirtyAroundField)
                return;
            RefreshAroundField?.Invoke();
        }
        else
        {
            restoreScroll = scroll == null ? (float?)null : scroll.content.anchoredPosition.y;
            dirty = false;
            if (PartialRefresh == null || !PartialRefresh())
                window.Refresh();
        }
        dirtyAroundField = false;
        ApplyScrollStep();
        scrollStepFrame = Time.frameCount + 3;
        if (ShownDetails is not { } shown)
            return;
        var detailsScroll = shown.GetComponentInChildren<ScrollRect>();
        restoreDetailsScroll = detailsScroll == null ? (float?)null : detailsScroll.content.anchoredPosition.y;
        restoreDetailsFrame = Time.frameCount;
        shown.Refresh();
    }

    internal void ClearFocus()
    {
        var events = EventSystem.current;
        if (events != null && !events.alreadySelecting && Owns(events.currentSelectedGameObject))
            events.SetSelectedGameObject(null);
    }

    internal void TrackDropdown(TMP_Dropdown dropdown)
    {
        dropdowns.RemoveAll(drawn => drawn == null);
        dropdowns.Add(dropdown);
    }

    sealed class TrackedMenu(List<Func<bool>> menus, Func<bool> isOpen, Action detach) : IDisposable
    {
        public void Dispose()
        {
            menus.Remove(isOpen);
            detach();
        }
    }

    internal IDisposable TrackMenu(Func<bool> isOpen, Action detach)
    {
        menus.Add(isOpen);
        return new TrackedMenu(menus, isOpen, detach);
    }

    internal bool CloseDropdown()
    {
        var open = OpenDropdown;
        if (open == null)
            return false;
        open.Hide();
        return true;
    }

    internal void LeaveField()
    {
        var field = enteredField;
        if (field != null && field.isFocused)
            field.OnCancel(new BaseEventData(EventSystem.current));
        ClearFocus();
    }

    internal bool Owns(GameObject target) =>
        target != null
        && (
            (entry != null && target.transform.IsChildOf(entry.transform))
            || (window != null && target.transform.IsChildOf(window.transform))
            || (details != null && target.transform.IsChildOf(details.transform))
            || (help != null && target.transform.IsChildOf(help.transform))
        );

    internal IReadOnlyList<Rect> WorldUiBounds()
    {
        var frame = Time.frameCount;
        if (frame == boundsFrame)
            return worldUiBounds;
        var clickEdge = Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0);
        if (boundsFrame >= 0 && !clickEdge && Time.unscaledTime < boundsUntil)
            return worldUiBounds;
        worldUiBounds.Clear();
        CollectVisibleUi(worldUiBounds, true);
        boundsFrame = frame;
        boundsUntil = Time.unscaledTime + 0.15f;
        return worldUiBounds;
    }

    void CollectVisibleUi(List<Rect> bounds, bool includeOwned)
    {
        if (includeOwned)
        {
            if (window != null && WindowGeometry.ScreenCanvas(window.GetComponentInParent<Canvas>()))
                WindowGeometry.AddBounds(bounds, PanelBounds);
            if (entry != null && WindowGeometry.ScreenCanvas(entry.GetComponentInParent<Canvas>()))
                WindowGeometry.AddBounds(bounds, EntryBounds);
        }
        var manager = WindowManager.Shared;
        if (manager != null)
            foreach (var native in manager.GetComponentsInChildren<global::UI.Windows.Window>())
            {
                if (
                    !native.IsShown
                    || !native.gameObject.activeInHierarchy
                    || (!includeOwned && Owns(native.gameObject))
                    || !WindowGeometry.ScreenCanvas(native.GetComponentInParent<Canvas>())
                    || native.GetComponentsInParent<CanvasGroup>().Any(group => group.alpha == 0)
                )
                    continue;
                WindowGeometry.AddBounds(bounds, WindowGeometry.Bounds((RectTransform)native.transform));
            }
        try
        {
            var callout = access.TooltipCallout(global::UI.Tooltips.UITooltipController.Shared);
            pointerTooltip = callout == null ? null : callout.transform;
        }
        catch
        {
            pointerTooltip = null;
        }
        foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (canvas == null || !canvas.isActiveAndEnabled || !canvas.isRootCanvas)
                continue;
            CollectNonWindowGraphics(canvas.transform, canvas, bounds, includeOwned);
        }
    }

    Transform? pointerTooltip;

    void CollectNonWindowGraphics(Transform node, Canvas rootCanvas, List<Rect> bounds, bool includeOwned)
    {
        if (!node.gameObject.activeSelf || node == pointerTooltip)
            return;
        if (node.GetComponent<global::UI.Windows.Window>() != null || node.GetComponent<PointerInputRouter>() != null)
            return;
        if (!includeOwned && Owns(node.gameObject))
            return;
        var graphic = node.GetComponent<Graphic>();
        if (graphic != null && graphic.enabled && graphic.raycastTarget)
        {
            var rect = WindowGeometry.PaintBounds(graphic);
            if (rect.width > 0 && rect.height > 0 && rect.width * rect.height < Screen.width * Screen.height * 0.5f)
            {
                var ok = true;
                if (!includeOwned)
                {
                    var camera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
                    var point = new Vector2(rect.center.x, Screen.height - rect.center.y);
                    ok = graphic.Raycast(point, camera);
                }
                if (ok)
                    WindowGeometry.AddBounds(bounds, rect);
            }
        }
        for (var i = 0; i < node.childCount; i++)
            CollectNonWindowGraphics(node.GetChild(i), rootCanvas, bounds, includeOwned);
    }

    void Layout(bool force)
    {
        var canvas = window.GetComponentInParent<Canvas>();
        var currentScale = canvas == null ? 1 : canvas.scaleFactor;
        var size = new Vector2(Screen.width, Screen.height);
        if (!force && size == screen && currentScale == scale && Time.unscaledTime < nextLayout)
            return;
        if (Input.GetMouseButton(0) || Input.GetMouseButtonUp(0))
            return;
        nextLayout = Time.unscaledTime + 0.5f;
        if (currentScale != scale && help != null && help.NativeWindow.IsShown)
            helpSizing = 1;
        screen = size;
        scale = currentScale;
        boundsFrame = -1;
        float margin = 12 * scale,
            gap = 8 * scale;
        if (!stripEntry)
        {
            chrome.Clear();
            CollectVisibleUi(chrome, false);
            float entryWidth = 180 * scale,
                entryHeight = 30 * scale;
            var previousEntry = EntryLayoutBounds;
            var entryRect = new Rect(
                Screen.width - entryWidth - margin,
                previousEntry.height > 0 ? previousEntry.y : margin,
                entryWidth,
                entryHeight
            );
            if (!Safe(entryRect, margin))
            {
                entryRect.y = margin;
                while (entryRect.yMax < Screen.height - margin && chrome.Any(r => r.Overlaps(entryRect)))
                    entryRect.y += entryHeight + gap;
            }
            bool entryFits = Safe(entryRect, margin);
            entry.SetActive(entryFits);
            if (!entryFits)
            {
                if (IsOpen)
                    Close();
                return;
            }
            WindowGeometry.Place((RectTransform)entry.transform, entryRect);
        }
        if (!IsOpen)
            return;
        if (Compact)
        {
            compact.ClampLayout();
            return;
        }
        var current = PanelBounds;
        var within = PanelPlacement.Within(WindowGeometry.ToArea(current), Screen.width, Screen.height);
        if (within != null && (panelPlaced || hadSavedBounds))
        {
            var inside = within.Value;
            panelPlaced = true;
            if (
                inside.X == current.x
                && inside.Y == current.y
                && inside.Width == current.width
                && inside.Height == current.height
            )
                return;
            WindowGeometry.Place((RectTransform)window.transform, WindowGeometry.FromArea(inside));
            SaveBounds(window.NativeWindow);
            return;
        }
        WindowGeometry.Place((RectTransform)window.transform, DefaultBounds());
        panelPlaced = true;
        SaveBounds(window.NativeWindow);
    }

    void SaveBounds(global::UI.Windows.Window shown)
    {
        try
        {
            access.Positioned(shown);
        }
        catch { }
    }

    Rect DefaultBounds()
    {
        var native = MapEditorBounds();
        var width = Mathf.Min(Mathf.Max(DefaultWidth * scale, native.width), Screen.width);
        chrome.Clear();
        CollectVisibleUi(chrome, false);
        var edge = PanelPlacement.OccupiedBelow(
            Screen.width - width,
            Screen.width,
            chrome.Select(WindowGeometry.ToArea),
            Screen.height * 0.25f
        );
        var area = PanelPlacement.Default(
            Screen.width,
            Screen.height,
            scale,
            native.xMin,
            native.width,
            native.yMax,
            edge,
            DefaultWidth,
            DefaultHeight,
            MinimumHeight
        );
        return WindowGeometry.FromArea(area);
    }

    static global::UI.Windows.Window? ShownMapEditor()
    {
        var mapEditor = UnityEngine.Object.FindAnyObjectByType<MapEditorWindow>();
        var native = mapEditor == null ? null : mapEditor.GetComponent<global::UI.Windows.Window>();
        return native != null && native.IsShown ? native : null;
    }

    static PanelPlacement.Area? MapEditorTitleBar()
    {
        try
        {
            var native = ShownMapEditor();
            if (native == null)
                return null;
            var whole = WindowGeometry.Bounds((RectTransform)native.transform);
            var titleBar = native
                .GetComponentsInChildren<RectTransform>(true)
                .FirstOrDefault(r => r.name == "Title Bar");
            Rect bar;
            if (titleBar != null)
                bar = WindowGeometry.Bounds(titleBar);
            else
            {
                var units = ((RectTransform)native.transform).rect.size;
                var frame = WindowGeometry.WindowFrame(native).y;
                bar = new Rect(
                    whole.x,
                    whole.y,
                    whole.width,
                    whole.height * Mathf.Clamp01(frame / Mathf.Max(1, units.y))
                );
            }
            return WindowGeometry.ToArea(bar);
        }
        catch
        {
            return null;
        }
    }

    static Rect MapEditorBounds()
    {
        try
        {
            var native = ShownMapEditor();
            return native == null ? Rect.zero : WindowGeometry.Bounds((RectTransform)native.transform);
        }
        catch
        {
            return Rect.zero;
        }
    }

    bool Safe(Rect rect, float margin) =>
        rect.width > 0
        && rect.height > 0
        && rect.xMin >= margin
        && rect.yMin >= margin
        && rect.xMax <= Screen.width - margin
        && rect.yMax <= Screen.height - margin
        && !chrome.Any(r => r.Overlaps(rect));

    public void Dispose()
    {
        if (disposed)
            return;
        if (Compact)
        {
            try
            {
                compact.Exit();
                CompactSwitched?.Invoke(compact.State() + "; reason=window removed (Map Editor left or reloaded)");
            }
            catch { }
        }
        try
        {
            var group = access.TooltipCallout(global::UI.Tooltips.UITooltipController.Shared);
            if (group != null)
                group.alpha = 0;
        }
        catch { }
        access.ReleaseClicks(Owns);
        ClearFocus();
        disposed = true;
        entryPanel?.Dispose();
        if (entry != null)
        {
            entry.SetActive(false);
            UnityEngine.Object.Destroy(entry);
        }
        foreach (
            var asset in new UnityEngine.Object?[]
            {
                entrySprite,
                entryTexture,
                resetSprite,
                resetTexture,
                detailsSprite,
                detailsTexture,
            }
        )
            if (asset != null)
                UnityEngine.Object.Destroy(asset);
        compact.Dispose();
        if (window != null)
        {
            window.Build = null;
            window.NativeWindow.DelegateRequestClose = null;
            window.NativeWindow.OnShownDidChange -= ShownChanged;
            window.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(window.gameObject);
        }
        if (details != null)
        {
            details.Build = null;
            details.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(details.gameObject);
            details = null;
        }
        if (help != null)
        {
            DestroyHelp(help);
            help = null;
        }
        HelpRegion = null;
    }
}
