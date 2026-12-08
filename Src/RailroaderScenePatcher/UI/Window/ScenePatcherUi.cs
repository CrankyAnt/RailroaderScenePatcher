// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using TMPro;
using Track;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Keeps a problem button's label as long as the button's width allows, also after the window is resized.
    internal sealed class ProblemButtonText : MonoBehaviour {
        RectTransform frame;
        TMP_Text text;
        string label;
        float lastWidth;

        internal void Set(RectTransform button, TMP_Text caption, string fullLabel) {
            frame = button;
            text = caption;
            label = fullLabel;
        }

        void LateUpdate() {
            var width = frame.rect.width;
            if (width <= 0 || width == lastWidth) return;
            lastWidth = width;
            text.text = CommandBand.ProblemButtonLabel(label, width, value => text.GetPreferredValues(value).x);
        }
    }

    // One action button.
    internal struct UiAct {
        internal string Label;
        internal string Tip;
        // Why the action can't run now; null when it can. The button is then inactive and its tooltip gives the reason.
        internal string Reason;
        // The tooltip's title; the label when null.
        internal string Title;
        // A second label the button can get later, so that it is wide enough for both.
        internal string Other;
        internal Action Run;
        // Gives the reason again whenever the user types in a field; null for an action that no field affects.
        internal Func<string> Live;
    }

    // The four actions on a track location: set the entered values, detach, clear this mod's value and take a world pick.
    internal struct TrackLocationRow {
        internal UiAct Set;
        internal UiAct Detach;
        internal UiAct Clear;
        internal UiAct Pick;

        internal TrackLocationRow(UiAct set, UiAct detach, UiAct clear, UiAct pick) {
            Set = set;
            Detach = detach;
            Clear = clear;
            Pick = pick;
        }
    }

    // What the patcher's windows are built from, on top of the game's own UI builder: text markup, labels and lines,
    // rows, buttons that explain why they are inactive, value rows with input fields, and the readouts of a marker's
    // track binding that several tabs and panels share.
    internal sealed class ScenePatcherUi {
        internal const string ObjectTab = "object";
        internal const string PlacementTab = "placement";
        internal const string ConnectionsTab = "connections";
        internal const string ChangesTab = "changes";
        // The circuit editor replaces the Connections tab's body and has help of its own.
        internal const string CircuitEditorHelp = "circuit-editor";
        internal static readonly string[] TabHelpRegions = { ObjectTab, PlacementTab, ConnectionsTab, ChangesTab, CircuitEditorHelp };

        internal const float InspectorMinimumWidth = 350;
        internal const float TabBodyMinimumHeight = 100;
        internal const float RowHeight = 24;
        internal const float LineHeight = 20;
        internal const float TabStripHeight = 30;
        internal const float InspectorMessageHeight = 124;
        internal const float FilePanelMessageHeight = 84;
        // How far a status lamp's dot sits above the middle of its row.
        internal const float LampRaise = 4;
        // A footer message area grows with its content up to this multiple of its minimum height, then scrolls.
        internal const float MessageAreaMaximumScale = 2f;
        // A full-label row wraps after this many buttons. Three labels fit the action row budget at full font size.
        internal const int FullLabelRowLimit = 3;

        internal const string Red = "#FF8080";
        internal const string Amber = "#E8A33D";
        internal const string Green = "#7FB86B";
        internal const string Blue = "#4DCCFF";

        internal static readonly UiAct Empty = new UiAct();

        const float BlockedValueHeight = 30;
        const float IdRowHeight = 30;
        const float IdFieldWidth = 132;
        const int LampSize = 32;

        // A file path in running text: something with a slash or backslash in it, outside a markup tag.
        static readonly Regex PathToken = new Regex(@"(?<!<)[^\s<>""']*[\\/][^\s<>""']+");
        static readonly string[] FailureWords = { " refused", " failed", "unavailable", "could not", " stopped", " blocked by" };
        static readonly string[] SuccessWords = { " completed", " complete.", " copied", "requested again", "Terrain updated" };
        static readonly string[] WaitingWords = { "outstanding", "Terrain pending", "taking longer than", "the column stops" };
        static Sprite lampSprite;

        readonly PatcherBehaviour host;
        // The updates to run whenever the user types in a field of the built view.
        readonly List<Action> typed = new List<Action>();

        internal ScenePatcherUi(PatcherBehaviour host) {
            this.host = host;
        }

        internal NativePresentation Presentation => host.Window.Presentation;

        bool InventoryStale => host.Scan.Inventory?.IsStale == true;

        // --- Updates while the user types ---

        internal void ClearTyped() => typed.Clear();

        internal void AddTyped(Action update) => typed.Add(update);

        internal void FieldsChanged() {
            foreach (var update in typed.ToArray()) {
                try {
                    update();
                } catch { }
            }
        }

        // --- Actions ---

        internal static UiAct Slot(string label, string tip, string reason, Action run, string title = null, string other = null) =>
            new UiAct { Label = label, Tip = tip, Reason = reason, Run = run, Title = title, Other = other };

        // An action whose reason follows the fields as the user types.
        internal static UiAct Typed(UiAct act, Func<string> live) {
            act.Live = live;
            act.Reason = live();
            return act;
        }

        // --- Text markup ---

        // Text shown as it is: nothing in it reads as a markup tag.
        internal static string Literal(string value) => (value ?? "").Replace("<", "<noparse><</noparse>");

        internal static string Tint(string color, string value) => $"<color={color}>{Literal(value)}</color>";

        // Lets a long path wrap after each slash.
        internal static string Breakable(string path) => (path ?? "").Replace("/", "/​");

        // Lets every file path in the markup wrap after a separator, and nowhere inside a folder or file name.
        internal static string PathBreaks(string markup) => PathToken.Replace(markup ?? "", BreakAtSeparators);

        static string BreakAtSeparators(Match path) {
            var result = new System.Text.StringBuilder();
            foreach (var part in Regex.Split(path.Value, @"([\\/])")) {
                var separator = part == "\\" || part == "/";
                if (separator) result.Append(part).Append('​');
                else if (part.Length != 0) result.Append("<nobr>").Append(part).Append("</nobr>");
            }
            return result.ToString();
        }

        // The colour for a report, by what its text says; null for a plain report.
        internal static string ToneOf(string text) {
            var preview = text.StartsWith("Preview needs ", StringComparison.Ordinal)
                || text.StartsWith("Preview ready with ", StringComparison.Ordinal);
            if (preview) return Amber;
            if (Mentions(text, FailureWords)) return Red;
            if (Mentions(text, SuccessWords)) return Green;
            if (Mentions(text, WaitingWords)) return Amber;
            return null;
        }

        static bool Mentions(string text, string[] words) =>
            words.Any(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

        // --- Input fields ---

        // Takes any character, where the game's input field would filter them.
        internal static void FreeText(TMP_InputField field) {
            field.contentType = TMP_InputField.ContentType.Standard;
            field.characterValidation = TMP_InputField.CharacterValidation.None;
            field.inputValidator = null;
            field.onValidateInput = null;
        }

        internal static void AlignNumeric(RectTransform input) {
            var text = input.GetComponent<TMP_InputField>()?.textComponent;
            if (text != null) text.alignment = TextAlignmentOptions.Right;
        }

        // --- Labels and lines ---

        internal void PlainLabel(UIPanelBuilder builder, string value) => builder.AddLabel(value, text => text.richText = false);

        internal RectTransform FieldLabel(UIPanelBuilder builder, string label) => builder.AddLabel(FieldLabelMarkup(label));

        internal RectTransform Field(UIPanelBuilder builder, string label, string value) => FieldMarkup(builder, label, Literal(value));

        internal RectTransform FieldMarkup(UIPanelBuilder builder, string label, string markup) {
            FieldLabel(builder, label);
            return builder.AddLabel(markup);
        }

        internal RectTransform Section(UIPanelBuilder builder, string title, bool divider = true) {
            if (divider) builder.AddHRule();
            return builder.AddLabel($"<b>{Literal(title)}</b>");
        }

        // A heading that shortens with an ellipsis unless it wraps. A line gets a tooltip only when there is text for it.
        internal RectTransform Heading(UIPanelBuilder builder, string markup, string title, string full, bool wrap = false) {
            var overflow = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
            var wrapping = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            var line = builder.AddLabel($"<style=H3>{markup}</style>").TextWrap(overflow, wrapping);
            if (!String.IsNullOrEmpty(full)) line.Tooltip(title, full);
            return line;
        }

        // One line that shortens with an ellipsis.
        internal RectTransform Line(UIPanelBuilder builder, string markup, string title, string full, float height = LineHeight) {
            var line = builder.AddLabel(markup).TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.NoWrap).Height(height);
            if (!String.IsNullOrEmpty(full)) line.Tooltip(title, full);
            return line;
        }

        // A one-line label exactly as wide as its text, so that a row never shortens or wraps it.
        internal RectTransform FittedLine(UIPanelBuilder builder, string markup, string title, string full, float height = LineHeight) {
            var line = builder.AddLabel(markup).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap).Height(height);
            if (!String.IsNullOrEmpty(full)) line.Tooltip(title, full);
            var text = line.GetComponent<TMP_Text>() ?? line.GetComponentInChildren<TMP_Text>(true);
            if (text == null) return line;
            var fitter = line.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            var width = Mathf.Ceil(text.GetPreferredValues(markup).x) + 1f;
            var layout = line.Ensure<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = 0;
            return line;
        }

        internal static RectTransform WrappedLine(UIPanelBuilder builder, string markup) =>
            builder.AddLabel(markup).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);

        // A report in a message area: the place it comes from in bold, then its text. An older report is dimmed.
        internal RectTransform MessageSlot(UIPanelBuilder builder, string source, string markup, bool older) {
            var dim = older ? "<alpha=#80>" : "";
            var from = String.IsNullOrEmpty(source) ? "" : $"<b>{Literal(source)}</b> ";
            var label = builder.AddLabel($"{dim}{from}{markup}").TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
            foreach (var text in label.GetComponentsInChildren<TMP_Text>(true)) {
                text.margin = new Vector4(0, 0, 4, 0);
            }
            return label;
        }

        static string FieldLabelMarkup(string label) => $"<style=FieldLabel>{Literal(label)}</style>";

        // --- Rows, switches and scroll views ---

        internal RectTransform HRow(
            UIPanelBuilder builder, Action<UIPanelBuilder> build, float height = RowHeight, float spacing = 4f, bool spacer = false) {
            var rect = builder.HStack(row => {
                row.ConfigureLayout(spacing);
                build(row);
                if (spacer) row.Spacer();
            });
            rect.ChildrenKeepHeight().Height(height);
            return rect;
        }

        // A tip of null leaves that segment without a tooltip.
        internal void TwoSegmentSwitch(
            UIPanelBuilder builder,
            string firstLabel, bool firstActive, Action firstClick, string firstTip,
            string secondLabel, bool secondActive, Action secondClick, string secondTip,
            bool compact = false) {
            builder.AddSegmentedControlCompact(segments => {
                var first = segments.AddSegment(firstLabel, firstActive, Presentation.Action(firstClick));
                if (firstTip != null) first.Tooltip(firstLabel, firstTip);
                var second = segments.AddSegment(secondLabel, secondActive, Presentation.Action(secondClick));
                if (secondTip != null) second.Tooltip(secondLabel, secondTip);
            }, compact);
        }

        // A scroll view that takes the height its column has left, down to minHeight.
        internal RectTransform ScrollBody(
            UIPanelBuilder builder, float minHeight, Action<UIPanelBuilder> body, float? preferredHeight = null,
            float flexibleHeight = 10000, bool addMask = true, bool reserveScrollbar = false, bool keepPosition = true) {
            var view = Presentation.Scroll(builder, minHeight, content => {
                content.ConfigureLayout(4f);
                body(content);
            }, keepPosition);
            var fill = view.GetComponent<LayoutElement>();
            if (fill != null) {
                fill.minHeight = minHeight;
                fill.preferredHeight = preferredHeight ?? minHeight;
                fill.flexibleHeight = flexibleHeight;
            }
            var scrollRect = view.GetComponent<ScrollRect>();
            if (reserveScrollbar) ReserveScrollbarWidth(scrollRect);
            if (addMask) EnsureViewportMask(scrollRect.viewport);
            return view;
        }

        internal static void EnsureViewportMask(RectTransform viewport) {
            if (viewport == null) return;
            var masked = viewport.GetComponent<RectMask2D>() != null || viewport.GetComponent<Mask>() != null;
            if (!masked) viewport.gameObject.AddComponent<RectMask2D>();
        }

        // Keeps room for the vertical scrollbar at all times, so the content doesn't change width when the bar appears.
        internal static void ReserveScrollbarWidth(ScrollRect scroll) {
            if (scroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport) {
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            }
            if (scroll.horizontalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport) {
                scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            }
            var viewport = scroll.viewport;
            var scrollbar = scroll.verticalScrollbar == null ? null : scroll.verticalScrollbar.transform as RectTransform;
            var rightInset = scrollbar == null ? 0 : -Mathf.Max(0, scrollbar.rect.width + scroll.verticalScrollbarSpacing);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = new Vector2(rightInset, 0);
        }

        // A section title with the triangle that shows more or less of the section.
        internal void DisclosureSection(UIPanelBuilder builder, string title, bool longForm, Action toggle, bool divider = true) {
            if (divider) builder.AddHRule();
            builder.HStack(row => {
                var heading = row.AddLabel($"<b>{Literal(title)}</b>");
                heading.Ensure<LayoutElement>().flexibleWidth = 0;
                foreach (var text in heading.GetComponentsInChildren<TMP_Text>(true)) {
                    text.textWrappingMode = TextWrappingModes.NoWrap;
                }
                var headingText = heading.GetComponentInChildren<TMP_Text>(true);
                var color = headingText != null ? headingText.color : Color.white;
                var tooltip = new TooltipInfo(title, CommandBand.DisclosureTip(longForm));
                Disclosure.AddTriangle(heading.parent, longForm, color, Presentation.Action(toggle), heading, tooltip);
                row.Spacer();
            }).Height(Disclosure.HitSize);
        }

        // --- Buttons ---

        // The control stays usable while a locked scene patch file switches off the rest of the window.
        internal static void AllowDuringRepair(RectTransform rect) {
            rect.Ensure<CanvasGroup>().ignoreParentGroups = true;
        }

        // A button whose label shows as it is, and whose click asks for a rebuild of the window.
        internal IConfigurableElement Button(UIPanelBuilder builder, string label, Action action) {
            var button = builder.AddButtonCompact(label, Presentation.Action(action));
            foreach (var text in button.RectTransform.GetComponentsInChildren<TMP_Text>(true)) {
                text.richText = false;
            }
            return button;
        }

        // Every action button takes the width of its label (or its other label), so no label is clipped.
        // The blocked reason overrules the action's own.
        internal IConfigurableElement ActButton(UIPanelBuilder row, UiAct act, string blocked = null) {
            var reason = blocked ?? act.Reason;
            var button = Button(row, act.Label, act.Run);
            FitButton(button, act.Label, act.Other);
            var title = act.Title ?? act.Label;
            button.Inactive(reason != null);
            if (act.Live == null) {
                button.Tooltip(title, CommandBand.Tooltip(act.Tip, reason));
                return button;
            }
            var live = act.Live;
            var tip = act.Tip;
            button.RectTransform.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo =
                () => new TooltipInfo(title, CommandBand.Tooltip(tip, blocked ?? live()));
            typed.Add(() => {
                if (button.RectTransform != null) button.Inactive((blocked ?? live()) != null);
            });
            return button;
        }

        // Gives the button the width of its widest label and returns that width; 0 when the labels can't be measured.
        internal float FitButton(IConfigurableElement button, params string[] labels) {
            var text = button.RectTransform.GetComponentInChildren<TMP_Text>(true);
            if (text == null) return 0;
            var widths = labels
                .Where(label => !String.IsNullOrEmpty(label))
                .Select(label => text.GetPreferredValues(label).x)
                .ToArray();
            if (widths.Length == 0 || widths.Any(width => !(width > 0))) return 0;
            var fit = CommandBand.ButtonWidth(widths);
            var fitter = button.RectTransform.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            var layout = button.RectTransform.Ensure<LayoutElement>();
            layout.minWidth = fit;
            layout.preferredWidth = fit;
            layout.flexibleWidth = 0;
            return fit;
        }

        // A button that may get narrower than its label; the label then shortens to fit.
        internal IConfigurableElement ProblemButton(UIPanelBuilder builder, string label, Action action) {
            var button = Button(builder, label, action);
            var frame = button.RectTransform;
            var text = frame.GetComponentInChildren<TMP_Text>(true);
            FitButton(button, label);
            button.Height(RowHeight);
            frame.GetComponent<LayoutElement>().minWidth = 0;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            frame.gameObject.AddComponent<ProblemButtonText>().Set(frame, text, label);
            return button;
        }

        // The ? that opens or closes the help of one region; the scope names that region in the tooltip.
        internal RectTransform HelpButton(UIPanelBuilder row, string region, string scope) {
            var open = Presentation.Help.Region == region;
            var button = Button(row, "?", () => Presentation.Help.Toggle(region));
            if (FitButton(button, "?") == 0) button.Width(28);
            var subject = scope.ToLowerInvariant();
            button.Tooltip($"{scope} help", open ? $"Close the {subject} help." : $"Explain the {subject}.");
            return button.RectTransform;
        }

        // --- Action rows ---

        // The row of action buttons under a tab or in a footer. Acts without a label are left out.
        internal RectTransform ActionRow(
            UIPanelBuilder builder, UiAct[] acts, string blocked, bool allowDuringRepair = false, bool fitFullLabels = false) {
            var shown = acts.Where(act => act.Label != null).ToArray();
            var wrap = fitFullLabels && shown.Length > FullLabelRowLimit;
            var actionRow = wrap ? WrappedActionRows(builder, shown, blocked) : ActionLine(builder, shown, blocked);
            if (allowDuringRepair) AllowDuringRepair(actionRow);
            return actionRow;
        }

        RectTransform WrappedActionRows(UIPanelBuilder builder, UiAct[] shown, string blocked) =>
            builder.VStack(column => {
                column.ConfigureLayout(CommandBand.ActionRowSpacing);
                for (var first = 0; first < shown.Length; first += FullLabelRowLimit) {
                    var line = shown.Skip(first).Take(FullLabelRowLimit).ToArray();
                    ActionLine(column, line, blocked);
                }
            });

        // One line of buttons. When their full labels don't fit the row together, every button gets its short label.
        RectTransform ActionLine(UIPanelBuilder builder, UiAct[] shown, string blocked) {
            var line = builder.HStack(row => {
                row.ConfigureLayout(CommandBand.ActionRowSpacing);
                var buttons = new List<IConfigurableElement>();
                var widths = new List<float>();
                foreach (var act in shown) {
                    var button = ActButton(row, act, blocked);
                    buttons.Add(button);
                    widths.Add(FitButton(button, act.Label, act.Other));
                }
                var measured = widths.Count != 0 && widths.All(width => width > 0);
                if (measured && !CommandBand.RowFits(widths)) {
                    for (var i = 0; i < shown.Length; i++) {
                        ShortenLabel(buttons[i], shown[i].Label);
                    }
                }
                row.Spacer();
            });
            line.ChildrenKeepHeight().Height(RowHeight);
            return line;
        }

        void ShortenLabel(IConfigurableElement button, string label) {
            var shorter = CommandBand.ShortLabel(label);
            if (shorter == label) return;
            foreach (var text in button.RectTransform.GetComponentsInChildren<TMP_Text>(true)) {
                text.text = shorter;
            }
            FitButton(button, shorter);
        }

        // --- Value rows ---

        // A captioned row of values out of one of the host's field arrays: labels.Length values, starting at first.
        // Without a block the values are input fields. With one they are a single read-only line, which is returned.
        // The accessory sits at the end of the caption's row. The value actions sit at the end of the value row,
        // after the fields or the read-only values, sized to their labels.
        internal TMP_Text ValueRow(
            UIPanelBuilder builder, string caption, string unit, string[] labels, string[] values, int first, string block, string tip,
            Func<int, bool> numeric, Action<UIPanelBuilder> accessory = null, float fieldWidth = 0, UiAct[] valueActions = null) {
            DrawValueCaption(builder, CommandBand.GroupCaption(caption, unit, block == null), accessory);
            if (block != null) {
                var shown = values.Skip(first).Take(labels.Length).ToArray();
                var running = Literal(CommandBand.RunningLine(labels, shown, unit));
                return DrawBlockedValues(builder, running, caption, CommandBand.BlockedValueTip(block), valueActions);
            }
            var boxLabels = CommandBand.HasBoxLabels(labels);
            void AddField(UIPanelBuilder row, int column) {
                var index = first + column;
                var label = labels[column];
                if (boxLabels) {
                    row.AddLabel(FieldLabelMarkup(label), text => text.verticalAlignment = VerticalAlignmentOptions.Middle).MinWidth(0f);
                }
                var input = row.AddInputField(values[index], value => values[index] = value);
                WireValueField(input.GetComponent<TMP_InputField>(), values, index);
                if (numeric(column)) AlignNumeric(input);
                input.Tooltip(boxLabels ? $"{caption} {label}" : caption, tip);
                var layout = input.Ensure<LayoutElement>();
                layout.minWidth = 0;
                layout.preferredWidth = fieldWidth;
                layout.flexibleWidth = fieldWidth == 0 ? CommandBand.FieldWeight(label) : 0;
                layout.layoutPriority = 2;
            }
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                for (var column = 0; column < labels.Length; column++) {
                    AddField(row, column);
                }
                if (fieldWidth > 0) row.Spacer();
                if (valueActions != null) DrawValueActions(row, valueActions);
            });
            return null;
        }

        void DrawValueCaption(UIPanelBuilder builder, string caption, Action<UIPanelBuilder> accessory) {
            if (accessory == null) {
                FieldLabel(builder, caption);
                return;
            }
            builder.HStack(row => {
                row.AddLabel(FieldLabelMarkup(caption), text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
                row.Spacer();
                accessory(row);
            }).Height(RowHeight);
        }

        TMP_Text DrawBlockedValues(UIPanelBuilder builder, string running, string caption, string tip, UiAct[] valueActions) {
            if (valueActions == null) {
                return Line(builder, running, caption, tip, BlockedValueHeight).GetComponentInChildren<TMP_Text>(true);
            }
            RectTransform shown = null;
            HRow(builder, row => {
                shown = Line(row, running, caption, tip, BlockedValueHeight);
                shown.EqualFlexibleWidth(0);
                DrawValueActions(row, valueActions);
            }, BlockedValueHeight);
            return shown.GetComponentInChildren<TMP_Text>(true);
        }

        void DrawValueActions(UIPanelBuilder row, UiAct[] valueActions) {
            foreach (var act in valueActions) {
                FitButton(ActButton(row, act), act.Label, act.Other);
            }
        }

        // Typing goes into the field array at once. The binding fields also move the pad's gizmo, and a placement
        // field that gets the focus starts a numeric edit in the world.
        void WireValueField(TMP_InputField field, string[] values, int index) {
            field.onValueChanged.AddListener(value => {
                values[index] = value;
                if (ReferenceEquals(values, host.Fields.Binding)) host.PadBinding.UseFields();
                FieldsChanged();
            });
            if (ReferenceEquals(values, host.Fields.Placement)) field.onSelect.AddListener(_ => host.WorldEdit.BeginNumeric(field));
            if (ReferenceEquals(values, host.Fields.Binding)) host.PadBinding.BindInput(index, field);
        }

        // An ID field with a button that proposes a new ID. A block makes the row read-only.
        internal void IdRow(
            UIPanelBuilder builder, string caption, string value, Action<string> change, string block, string tip,
            string generatorTitle, string generatorTip, Func<string> propose, bool expand = false) {
            value = value ?? "";
            void Update(string next) {
                if (next == value) return;
                value = next;
                change(next);
                FieldsChanged();
            }
            FieldLabel(builder, caption);
            HRow(builder, row => {
                TMP_InputField field = null;
                RectTransform input;
                if (block != null) {
                    input = Line(row, Literal(value), caption, CommandBand.BlockedValueTip(block), IdRowHeight);
                } else {
                    input = row.AddInputField(value, Update).Height(IdRowHeight).Tooltip(caption, tip);
                    field = input.GetComponent<TMP_InputField>();
                    FreeText(field);
                    field.onValueChanged.AddListener(Update);
                }
                if (expand) input.EqualFlexibleWidth(IdFieldWidth);
                else input.Width(IdFieldWidth);
                var generate = Button(row, CommandBand.GenerateId, () => {
                    var proposal = propose();
                    if (proposal != null) field.text = proposal;
                });
                generate.Inactive(block != null).Tooltip(generatorTitle, CommandBand.Tooltip(generatorTip, block));
            }, IdRowHeight, spacer: !expand);
        }

        // --- Status lamps ---

        internal static RectTransform AddLampDot(RectTransform lamp, string color) {
            var sprite = LampSprite();
            var ui = LayerMask.NameToLayer("UI");
            var dot = new GameObject("Lamp dot", typeof(RectTransform), typeof(Image)) { layer = ui >= 0 ? ui : lamp.gameObject.layer };
            dot.transform.SetParent(lamp, false);
            dot.transform.SetAsFirstSibling();
            var image = dot.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = true;
            image.color = ColorUtility.TryParseHtmlString(color, out var parsed) ? parsed : Color.white;
            var layout = dot.AddComponent<LayoutElement>();
            layout.minWidth = CommandBand.Dot;
            layout.preferredWidth = CommandBand.Dot;
            layout.minHeight = CommandBand.Dot + LampRaise;
            layout.preferredHeight = CommandBand.Dot + LampRaise;
            layout.flexibleWidth = 0;
            layout.flexibleHeight = 0;
            return (RectTransform)dot.transform;
        }

        // A white disc with a soft edge at the top of a taller, transparent sprite: the empty part below raises the dot.
        static Sprite LampSprite() {
            if (lampSprite != null) return lampSprite;
            const string name = "CrankyAnt Scene Patcher lamp";
            const float radius = LampSize * 0.5f;
            var height = Mathf.RoundToInt(LampSize * (CommandBand.Dot + LampRaise) / CommandBand.Dot);
            var texture = new Texture2D(LampSize, height, TextureFormat.RGBA32, false) {
                name = name,
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[LampSize * height];
            for (var y = 0; y < height; y++) {
                for (var x = 0; x < LampSize; x++) {
                    var dx = x + 0.5f - radius;
                    var dy = y + 0.5f - (height - radius);
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = (byte)(255 * Mathf.Clamp01(radius - 0.5f - distance));
                    pixels[y * LampSize + x] = new Color32(255, 255, 255, alpha);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            lampSprite = Sprite.Create(texture, new Rect(0, 0, LampSize, height), new Vector2(0.5f, 0.5f), 100f);
            lampSprite.name = name;
            lampSprite.hideFlags = HideFlags.DontSave;
            return lampSprite;
        }

        // --- A marker's track binding ---

        // One observed binding line as a field: the values the inventory can split out, else the text after the colon.
        internal void BindingFields(UIPanelBuilder builder, string line) {
            var values = InventoryPresentationState.BindingValues(line);
            if (values != null) {
                foreach (var pair in values.Value.Values) {
                    var label = $"{values.Value.Group} {pair.Key}".Trim();
                    Field(builder, label, Breakable(CommandBand.Shown(pair.Key, pair.Value)));
                }
                return;
            }
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0) Field(builder, line.Substring(0, colon), Breakable(line.Substring(colon + 2)));
            else PlainLabel(builder, Breakable(line));
        }

        internal void ReferenceField(UIPanelBuilder builder, ObservedReference reference) =>
            Field(builder, reference.Caption, Breakable(reference.Display(InventoryStale)));

        // The section stays away when there is nothing to show, unless showNoneIfEmpty asks for "None observed".
        internal void ObservedBindings(
            UIPanelBuilder builder, IEnumerable<ObservedReference> references, IEnumerable<string> lines,
            bool showNoneIfEmpty = false, Action beforeReferences = null) {
            var refs = references.ToArray();
            var items = lines.ToArray();
            var nothing = refs.Length == 0 && items.Length == 0 && beforeReferences == null;
            if (nothing && !showNoneIfEmpty) return;
            Section(builder, "Observed bindings");
            if (nothing) Line(builder, "None observed", null, null);
            beforeReferences?.Invoke();
            foreach (var reference in refs) {
                ReferenceField(builder, reference);
            }
            foreach (var line in items) {
                BindingFields(builder, line);
            }
        }

        // The track location the inspected object's marker is registered at, as the inventory read it.
        internal string StoredBindingReadout() {
            var at = host.Inspected.Row?.MarkerLocation;
            if (at == null) return "Unknown";
            if (String.IsNullOrWhiteSpace(at.Segment)) return "Detached";
            return ReferenceReadout.Location(at, ReferenceReadout.Current(host.Inspected.Row.MarkerLocationStatus, InventoryStale));
        }

        internal ReferenceStatus MarkerIdReadoutStatus() => ReferenceReadout.Current(host.Inspected.Row.MarkerIdStatus, InventoryStale);

        // A null caption shows the value alone, for a section whose header already names the binding.
        internal void CurrentMarkerBinding(UIPanelBuilder builder, string caption) {
            var selected = host.Inspected.Row;
            var binding = Breakable(StoredBindingReadout());
            if (caption == null) builder.AddLabel(Literal(binding));
            else Field(builder, caption, binding);
            var markerId = ReferenceReadout.Id(ReferenceKind.Marker, selected.MarkerId, MarkerIdReadoutStatus(), captionNamesKind: true);
            Field(builder, "Marker ID", Breakable(markerId));
            if (selected.MarkerType != null) Field(builder, "Marker type", selected.MarkerType);
            var notes = selected.Bindings.Where(line => line.StartsWith("Marker binding note:", StringComparison.Ordinal));
            foreach (var note in notes) {
                BindingFields(builder, note);
            }
        }

        // For a marker whose stored track location no longer exists: the track locations near the marker, each with
        // a button that fills the fields.
        internal void DrawBindingProposal(UIPanelBuilder builder, string[] fields, string block) {
            var selected = host.Inspected.Row;
            var marker = selected?.MarkerLocation;
            if (String.IsNullOrWhiteSpace(marker?.Segment) || !(selected.Handle is GameObject source) || source == null) return;
            var graph = Graph.Shared;
            if (graph != null) {
                var segment = graph.GetSegment(marker.Segment);
                var onSegment = segment != null && marker.Distance <= segment.GetLength() + 0.001;
                if (onSegment) return;
            } else if (selected.MarkerLocationStatus != ReferenceStatus.Missing) {
                return;
            }

            Section(builder, "Track location proposal");
            if (graph == null) {
                PlainLabel(builder, "The track graph is unavailable. You can enter the track location manually.");
                return;
            }
            var point = NativeInventory.MapPosition(source.transform);
            BindingProposal proposal;
            try {
                proposal = BindingProposal.Find(ProjectBinding(graph, point));
            } catch (Exception e) {
                PatcherLog.Debug($"Couldn't look up a track binding proposal: {PatcherLog.Reason(e, useBaseException: true)}");
                PlainLabel(builder, "The patcher couldn't check the track near this marker. You can enter the track location manually.");
                return;
            }
            if (proposal.Candidates.Count == 0) {
                PlainLabel(
                    builder,
                    "No enabled track is within 25 m of this marker. Enter the track location manually or select a segment in the world.");
                return;
            }
            PlainLabel(builder, proposal.Candidates.Count == 1
                ? "Use this location to fill the fields."
                : "Select one of the proposed track locations to fill the fields.");
            foreach (var at in proposal.Candidates) {
                PlainLabel(builder, Breakable(ReferenceReadout.Location(at, ReferenceStatus.Observed)));
                ActButton(builder, Slot("Use location", "Fill the fields with this track location.", block, () => {
                    fields[0] = at.Segment;
                    fields[1] = at.End;
                    fields[2] = CommandBand.Number(at.Distance);
                    Presentation?.RequestRefresh();
                }));
            }
        }

        // The point on every enabled segment within the lookup radius, with its distance to the marker.
        static IEnumerable<(TrackLocation Location, double Offset)> ProjectBinding(Graph graph, Vector3 point) {
            foreach (var segment in graph.EnabledSegments) {
                if (!graph.TryGetLocationFromPoint(segment, point, BindingProposal.LookupRadius, out var location)) continue;
                var offset = Vector3.Distance(graph.GetPosition(location), point);
                yield return (new TrackLocation(segment.id, "a", Math.Round(location.distance, 3)), offset);
            }
        }
    }
}
