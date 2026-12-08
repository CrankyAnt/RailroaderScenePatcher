// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using TMPro;
using UI.Builder;
using UI.Tooltips;
using UI.Windows;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The buttons the patcher adds to the main window's title bar, in a row to the left of the native Close button.
    internal sealed class TitleBar {
        const float GlyphSize = 13;
        const float HelpFontSize = 18;
        const float ButtonGap = 2;
        const string ResetTip = "Restore the default window position and outliner width. " +
            "Return to the full window and move the help and session details windows back beside it.";
        const string OpenDetailsTip = "Open Session details to see the edited mod's scene patch file, " +
            "supplied definitions, diagnostics, and world choice candidates.";
        static readonly Color GlyphColour = new Color32(0xC0, 0xAE, 0x89, 0xFF);
        static readonly Color OpenGlyphColour = new Color32(0xFF, 0xF2, 0xD6, 0xFF);

        readonly NativePresentation presentation;
        readonly WindowManager manager;
        readonly List<UnityEngine.Object> glyphAssets = new List<UnityEngine.Object>();
        readonly Vector3[] closeCorners = new Vector3[4];
        RectTransform close;
        RectTransform help;
        RectTransform reset;
        RectTransform details;
        Image detailsGlyph;

        internal Action ResetRequested;

        internal TitleBar(NativePresentation presentation, WindowManager manager) {
            this.presentation = presentation;
            this.manager = manager;
        }

        internal string HelpProblem { get; private set; }
        internal string IconProblem { get; private set; }
        internal bool HasHelp => help != null;
        internal bool HasReset => reset != null;
        internal bool HasDetails => details != null;

        internal void Add() {
            if (!TryAddHelp()) return;
            reset = TryAddIcon(ResetIcon(), out _);
            details = TryAddIcon(DetailsIcon(), out detailsGlyph);
            var mode = TryAddIcon(presentation.Rail.ModeIcon(), out var modeGlyph);
            presentation.Rail.ModeIconAdded(mode, modeGlyph);
            Place();
            ApplyAvailability();
        }

        // Adds one icon button; a failure is recorded in IconProblem and leaves the title bar without that icon.
        RectTransform TryAddIcon(TitleBarIcon icon, out Image glyph) {
            try {
                return AddIcon(icon, out glyph);
            } catch (Exception e) {
                glyph = null;
                var problem = $"{icon.ProblemLabel}: {PatcherLog.Reason(e, useBaseException: true)}";
                IconProblem = IconProblem == null ? problem : $"{IconProblem}; {problem}";
                return null;
            }
        }

        // Lines the buttons up against the Close button, which the game can move and resize.
        internal void Place() {
            if (help == null || close == null) return;
            var bar = help.parent as RectTransform;
            if (bar == null) return;
            close.GetWorldCorners(closeCorners);
            var lowerLeft = bar.InverseTransformPoint(closeCorners[0]);
            var upperLeft = bar.InverseTransformPoint(closeCorners[1]);
            var upperRight = bar.InverseTransformPoint(closeCorners[2]);
            var height = upperLeft.y - lowerLeft.y;
            var width = upperRight.x - upperLeft.x;
            if (height <= 0 || width <= 0) return;
            var middle = (lowerLeft.y + upperLeft.y) * 0.5f;
            var right = lowerLeft.x - ButtonGap;
            foreach (var button in new[] { help, reset, details, presentation.Rail.TitleIcon }) {
                if (button == null) continue;
                button.sizeDelta = new Vector2(width, height);
                button.localPosition = new Vector3(right, middle, 0);
                right -= width + ButtonGap;
            }
            ShowDetailsState();
        }

        // A locked file leaves only help and details; a pending or running edit switches every button off.
        internal void ApplyAvailability() {
            var idle = !presentation.Busy.Active;
            SetInteractable(idle && !presentation.RepairMode, reset, close, presentation.Rail.TitleIcon);
            SetInteractable(idle, help, details);
            if (close == null) return;
            var tooltip = close.Ensure<UITooltipProvider>();
            tooltip.DynamicTooltipInfo = () => new TooltipInfo("Close", CommandBand.Tooltip(null, presentation.LockReason));
            tooltip.enabled = presentation.RepairMode;
        }

        internal void Dispose() {
            foreach (var asset in glyphAssets) {
                if (asset != null) UnityEngine.Object.Destroy(asset);
            }
        }

        bool TryAddHelp() {
            try {
                var closeButton = FindCloseButton();
                if (closeButton == null) {
                    HelpProblem = "the patcher couldn't find the window's Close button";
                    return false;
                }
                close = (RectTransform)closeButton.transform;
                help = AddBareButton("CrankyAnt Scene Patcher window help", ToggleWindowHelp, out var label);
                if (label != null) StyleHelpLabel(label);
                help.Ensure<UITooltipProvider>().DynamicTooltipInfo = HelpTooltip;
                help.SetAsLastSibling();
                return true;
            } catch (Exception e) {
                if (help != null) UnityEngine.Object.Destroy(help.gameObject);
                help = null;
                HelpProblem = PatcherLog.Reason(e, useBaseException: true);
                return false;
            }
        }

        // The Close button is the window's first button outside its content.
        Button FindCloseButton() {
            var native = presentation.MainWindow.NativeWindow;
            var content = native.contentRectTransform;
            return native
                .GetComponentsInChildren<Button>(true)
                .FirstOrDefault(button => content == null || !button.transform.IsChildOf(content));
        }

        void ToggleWindowHelp() {
            presentation.Help.Toggle(HelpWindowController.WindowRegion);
        }

        TooltipInfo HelpTooltip() {
            var open = presentation.Help.Region == HelpWindowController.WindowRegion;
            var description = open ? "Close Scene Patcher help." : "Open Scene Patcher help.";
            return new TooltipInfo("Window help", CommandBand.Tooltip(description, null));
        }

        void StyleHelpLabel(TMP_Text label) {
            label.richText = false;
            label.text = "?";
            label.color = GlyphColour;
            label.fontStyle = FontStyles.Normal;
            label.enableAutoSizing = false;
            label.fontSize = HelpFontSize;
            label.alignment = TextAlignmentOptions.CenterGeoAligned;
            label.margin = Vector4.zero;
            var area = label.rectTransform;
            if (area.parent != help) return;
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = Vector2.zero;
            area.offsetMax = Vector2.zero;
        }

        TitleBarIcon ResetIcon() {
            var sprite = TitleGlyphs.Reset(out var texture);
            glyphAssets.Add(sprite);
            glyphAssets.Add(texture);
            return new TitleBarIcon {
                Name = "CrankyAnt Scene Patcher reset layout",
                ProblemLabel = "Reset layout",
                Sprite = sprite,
                Click = () => ResetRequested?.Invoke(),
                Tooltip = () => new TooltipInfo("Reset layout", CommandBand.Tooltip(ResetTip, presentation.LockReason)),
            };
        }

        TitleBarIcon DetailsIcon() {
            var sprite = TitleGlyphs.Details(out var texture);
            glyphAssets.Add(sprite);
            glyphAssets.Add(texture);
            return new TitleBarIcon {
                Name = "CrankyAnt Scene Patcher session details",
                ProblemLabel = "Session details",
                Sprite = sprite,
                Click = presentation.Details.Toggle,
                Tooltip = () => new TooltipInfo(
                    "Session details", presentation.Details.Open ? "Close the session details." : OpenDetailsTip),
            };
        }

        RectTransform AddIcon(TitleBarIcon icon, out Image glyphImage) {
            var button = AddBareButton(icon.Name, icon.Click, out var caption);
            if (caption != null) caption.text = "";
            var glyph = new GameObject("Glyph", typeof(RectTransform), typeof(Image)) { layer = button.gameObject.layer };
            var glyphRect = (RectTransform)glyph.transform;
            glyphRect.SetParent(button, false);
            var centre = new Vector2(0.5f, 0.5f);
            glyphRect.anchorMin = centre;
            glyphRect.anchorMax = centre;
            glyphRect.pivot = centre;
            glyphRect.sizeDelta = new Vector2(GlyphSize, GlyphSize);
            glyphImage = glyph.GetComponent<Image>();
            glyphImage.sprite = icon.Sprite;
            glyphImage.color = GlyphColour;
            glyphImage.raycastTarget = false;
            glyphImage.preserveAspect = true;
            glyph.Ensure<LayoutElement>().ignoreLayout = true;
            button.Ensure<UITooltipProvider>().DynamicTooltipInfo = icon.Tooltip;
            button.SetAsLastSibling();
            return button;
        }

        // A native compact button without its face: it keeps the native click handling and sits outside the title bar's layout.
        RectTransform AddBareButton(string name, Action click, out TMP_Text text) {
            var created = manager.builderAssets.CreateButton(UIBuilderAssets.ButtonStyle.Compact, close.parent, () => Run(click));
            var rect = created.Item1;
            text = created.Item2;
            rect.name = name;
            rect.Ensure<LayoutElement>().ignoreLayout = true;
            var fitter = rect.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(1, 0.5f);
            foreach (var face in rect.GetComponentsInChildren<Image>(true)) {
                face.enabled = false;
                face.raycastTarget = false;
            }
            var hit = rect.Ensure<Image>();
            hit.sprite = null;
            hit.color = Color.clear;
            hit.raycastTarget = true;
            hit.enabled = true;
            var button = rect.GetComponent<Button>();
            if (button == null) return rect;
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hit;
            return rect;
        }

        void Run(Action click) {
            if (presentation.Disposed) return;
            click?.Invoke();
            presentation.RequestRefresh();
        }

        void ShowDetailsState() {
            if (detailsGlyph == null) return;
            var colour = presentation.Details.Open ? OpenGlyphColour : GlyphColour;
            if (detailsGlyph.color != colour) detailsGlyph.color = colour;
        }

        static void SetInteractable(bool interactable, params RectTransform[] buttons) {
            foreach (var rect in buttons) {
                var button = rect == null ? null : rect.GetComponent<Button>();
                if (button != null) button.interactable = interactable;
            }
        }
    }

    // What the title bar needs to add one icon button.
    internal sealed class TitleBarIcon {
        // The object name of the button.
        internal string Name;
        // Names the icon when adding it fails.
        internal string ProblemLabel;
        internal Sprite Sprite;
        internal Action Click;
        internal Func<TooltipInfo> Tooltip;
    }
}
