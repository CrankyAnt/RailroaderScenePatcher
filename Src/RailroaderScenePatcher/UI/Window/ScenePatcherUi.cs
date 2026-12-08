// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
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
    internal sealed class ProblemButtonText : MonoBehaviour {
        RectTransform frame;
        TMP_Text text;
        string label;
        float lastWidth;

        internal void Set(RectTransform button, TMP_Text caption, string fullLabel) {
            frame = button; text = caption; label = fullLabel;
        }

        void LateUpdate() {
            var width = frame.rect.width;
            if (width <= 0 || width == lastWidth) return;
            lastWidth = width;
            text.text = ScenePatcherUi.ProblemButtonLabel(label, width, value => text.GetPreferredValues(value).x);
        }
    }

    internal struct UiAct {
        internal string Label, Tip, Reason, Title, Other;
        internal Action Run;
        internal Func<string> Live;
    }

    internal struct TrackLocationRow {
        internal UiAct Set, Detach, Clear, Pick;
        internal TrackLocationRow(UiAct set, UiAct detach, UiAct clear, UiAct pick) { Set = set; Detach = detach; Clear = clear; Pick = pick; }
    }

    // Shared declarative UI-builder primitives, typography/markup helpers, live-validated controls, and scroll/row helpers.
    internal sealed class ScenePatcherUi {
        internal const string ObjectTab = "object", PlacementTab = "placement", ConnectionsTab = "connections", ChangesTab = "changes";
        // The circuit editor replaces the Connections tab's body and has help of its own.
        internal const string CircuitEditorHelp = "circuit-editor";
        internal static readonly string[] TabHelpRegions = { ObjectTab, PlacementTab, ConnectionsTab, ChangesTab, CircuitEditorHelp };
        internal const float InspectorMinimumWidth = 350, TabBodyMinimumHeight = 100, RowHeight = 24, LineHeight = 20, TabStripHeight = 30,
            InspectorMessageHeight = 124, FilePanelMessageHeight = 84, LampRaise = 4;
        // A footer message area grows with its content up to this multiple of its minimum height, then scrolls.
        internal const float MessageAreaMaximumScale = 2f;
        internal const string Red = "#FF8080", Amber = "#E8A33D", Green = "#7FB86B", Blue = "#4DCCFF";
        internal const float ButtonPadding = 6, ActionRowBudget = 340, ActionRowSpacing = 4;
        internal static string ProblemButtonLabel(string label, float buttonWidth, Func<string, float> measure) {
            var width = buttonWidth - 2 * ButtonPadding;
            if (measure(label) <= width) return label;
            var starts = StringInfo.ParseCombiningCharacters(label);
            for (var i = starts.Length - 1; i >= 0; i--) {
                var candidate = label.Substring(0, starts[i]).TrimEnd() + "…";
                if (measure(candidate) <= width) return candidate;
            }
            return String.Empty;
        }
        internal static float ButtonWidth(params float[]? labelWidths) {
            float widest = 0;
            foreach (var width in labelWidths ?? Array.Empty<float>()) if (width > widest) widest = width;
            return (float)Math.Ceiling(widest + 2 * ButtonPadding);
        }
        internal static bool RowFits(IEnumerable<float> buttonWidths) {
            float total = 0; var count = 0;
            foreach (var width in buttonWidths) { total += width; count++; }
            return total + Math.Max(0, count - 1) * ActionRowSpacing <= ActionRowBudget;
        }
        internal static string ShortLabel(string label) => label == InspectorActions.RemoveModification ? "Remove" : label == FilePanelState.Copy ? "Copy" : label;
        internal static string DisclosureTip(bool longForm) => longForm ? "Show short relative paths." : "Show full scene paths.";

        static readonly Regex PathToken = new Regex(@"(?<!<)[^\s<>""']*[\\/][^\s<>""']+");
        static Sprite lampSprite;

        readonly PatcherBehaviour host;
        readonly List<Action> typed = new List<Action>();

        internal ScenePatcherUi(PatcherBehaviour host) { this.host = host; }
        internal NativePresentation Presentation => host.Presentation;

        internal void ClearTyped() => typed.Clear();
        internal void AddTyped(Action update) => typed.Add(update);
        internal void FieldsChanged() { foreach (var update in typed.ToArray()) { try { update(); } catch { } } }

        internal static UiAct Slot(string label, string tip, string reason, Action run, string title = null, string other = null) =>
            new UiAct { Label = label, Tip = tip, Reason = reason, Run = run, Title = title, Other = other };
        internal static UiAct Typed(UiAct act, Func<string> live) { act.Live = live; act.Reason = live(); return act; }
        internal static readonly UiAct Empty = new UiAct();

        internal static string Literal(string value) => (value ?? "").Replace("<", "<noparse><</noparse>");
        internal static string Tint(string color, string value) => "<color=" + color + ">" + Literal(value) + "</color>";
        internal static string Breakable(string path) => (path ?? "").Replace("/", "/\u200B");
        internal static string PathBreaks(string markup) => PathToken.Replace(markup ?? "", match => {
            var parts = Regex.Split(match.Value, @"([\\/])");
            var result = new System.Text.StringBuilder();
            foreach (var part in parts) {
                if (part == "\\" || part == "/") result.Append(part).Append('\u200B');
                else if (part.Length != 0) result.Append("<nobr>").Append(part).Append("</nobr>");
            }
            return result.ToString();
        });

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

        internal static void AllowDuringRepair(RectTransform rect) { rect.Ensure<CanvasGroup>().ignoreParentGroups = true; }

        internal IConfigurableElement Button(UIPanelBuilder builder, string label, Action action) {
            var button = builder.AddButtonCompact(label, Presentation.Action(action));
            foreach (var text in button.RectTransform.GetComponentsInChildren<TMP_Text>(true)) text.richText = false;
            return button;
        }
        internal void PlainLabel(UIPanelBuilder builder, string value) => builder.AddLabel(value, text => text.richText = false);
        internal RectTransform FieldLabel(UIPanelBuilder builder, string label) => builder.AddLabel("<style=FieldLabel>" + Literal(label) + "</style>");
        internal RectTransform Field(UIPanelBuilder builder, string label, string value) => FieldMarkup(builder, label, Literal(value));
        internal RectTransform FieldMarkup(UIPanelBuilder builder, string label, string markup) { FieldLabel(builder, label); return builder.AddLabel(markup); }
        internal RectTransform Section(UIPanelBuilder builder, string title, bool divider = true) {
            if (divider) builder.AddHRule();
            return builder.AddLabel("<b>" + Literal(title) + "</b>");
        }
        internal RectTransform Heading(UIPanelBuilder builder, string markup, string title, string full, bool wrap = false) {
            var line = builder.AddLabel("<style=H3>" + markup + "</style>").TextWrap(wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis, wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap);
            if (!String.IsNullOrEmpty(full)) line.Tooltip(title, full);
            return line;
        }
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

        internal RectTransform HRow(UIPanelBuilder builder, Action<UIPanelBuilder> build, float height = RowHeight, float spacing = 4f, bool spacer = false) {
            var rect = builder.HStack(row => {
                row.ConfigureLayout(spacing);
                build(row);
                if (spacer) row.Spacer();
            });
            rect.ChildrenKeepHeight().Height(height);
            return rect;
        }

        internal void TwoSegmentSwitch(UIPanelBuilder builder, string firstLabel, bool firstActive, Action firstClick, string firstTip,
            string secondLabel, bool secondActive, Action secondClick, string secondTip, bool compact = false) {
            builder.AddSegmentedControlCompact(segments => {
                var a = segments.AddSegment(firstLabel, firstActive, Presentation.Action(firstClick));
                if (firstTip != null) a.Tooltip(firstLabel, firstTip);
                var b = segments.AddSegment(secondLabel, secondActive, Presentation.Action(secondClick));
                if (secondTip != null) b.Tooltip(secondLabel, secondTip);
            }, compact);
        }

        internal RectTransform ScrollBody(UIPanelBuilder builder, float minHeight, Action<UIPanelBuilder> body,
            float? preferredHeight = null, float flexibleHeight = 10000, bool addMask = true, bool reserveScrollbar = false, bool keepPosition = true) {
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
            if (viewport != null && viewport.GetComponent<RectMask2D>() == null && viewport.GetComponent<Mask>() == null)
                viewport.gameObject.AddComponent<RectMask2D>();
        }

        internal static void ReserveScrollbarWidth(ScrollRect scroll) {
            if (scroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport)
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            if (scroll.horizontalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport)
                scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            var viewport = scroll.viewport;
            var scrollbar = scroll.verticalScrollbar == null ? null : scroll.verticalScrollbar.transform as RectTransform;
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = new Vector2(scrollbar == null ? 0 : -Mathf.Max(0, scrollbar.rect.width + scroll.verticalScrollbarSpacing), 0);
        }

        internal void DisclosureSection(UIPanelBuilder builder, string title, bool longForm, Action toggle, bool divider = true) {
            if (divider) builder.AddHRule();
            builder.HStack(row => {
                var heading = row.AddLabel("<b>" + Literal(title) + "</b>");
                heading.Ensure<LayoutElement>().flexibleWidth = 0;
                foreach (var text in heading.GetComponentsInChildren<TMP_Text>(true)) text.textWrappingMode = TextWrappingModes.NoWrap;
                var headingText = heading.GetComponentInChildren<TMP_Text>(true);
                Presentation.DisclosureTriangle(heading.parent, longForm, headingText != null ? headingText.color : Color.white, toggle, heading, new TooltipInfo(title, DisclosureTip(longForm)));
                row.Spacer();
            }).Height(NativePresentation.DisclosureHitSize);
        }

        internal void BindingFields(UIPanelBuilder builder, string line) {
            var values = InventoryPresentationState.BindingValues(line);
            if (values == null) {
                var colon = line.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0) Field(builder, line.Substring(0, colon), Breakable(line.Substring(colon + 2))); else PlainLabel(builder, Breakable(line));
                return;
            }
            foreach (var pair in values.Value.Values) Field(builder, (values.Value.Group + " " + pair.Key).Trim(), Breakable(EnteredEditValues.Shown(pair.Key, pair.Value)));
        }

        internal void ReferenceField(UIPanelBuilder builder, ObservedReference reference) =>
            Field(builder, reference.Caption, Breakable(reference.Display(host.Inventory?.IsStale == true)));

        internal void ObservedBindings(UIPanelBuilder builder, IEnumerable<ObservedReference> references, IEnumerable<string> lines, bool showNoneIfEmpty = false, Action beforeReferences = null,
            InteractiveBindings? interactive = null) {
            var refs = references.ToArray();
            var items = lines.ToArray();
            var fields = (interactive ?? InteractiveBindings.None).Fields.ToArray();
            var empty = refs.Length == 0 && items.Length == 0 && fields.Length == 0 && beforeReferences == null;
            if (!showNoneIfEmpty && empty) return;
            Section(builder, "Observed bindings");
            if (showNoneIfEmpty && empty) Line(builder, "None observed", null, null);
            beforeReferences?.Invoke();
            foreach (var reference in refs) ReferenceField(builder, reference);
            foreach (var line in items) BindingFields(builder, line);
            foreach (var field in fields) Field(builder, field.Key, Breakable(field.Value));
        }

        internal string StoredBindingReadout() {
            var at = host.Selected?.MarkerLocation;
            if (at == null) return "Unknown";
            if (String.IsNullOrWhiteSpace(at.Segment)) return "Detached";
            return ReferenceReadout.Location(at, ReferenceReadout.Current(host.Selected.MarkerLocationStatus, host.Inventory?.IsStale == true));
        }

        internal ReferenceStatus MarkerIdReadoutStatus() => ReferenceReadout.Current(host.Selected.MarkerIdStatus, host.Inventory?.IsStale == true);

        // A null caption shows the value alone, for a section whose header already names the binding.
        internal void CurrentMarkerBinding(UIPanelBuilder builder, string caption) {
            var binding = Breakable(StoredBindingReadout());
            if (caption == null) builder.AddLabel(Literal(binding));
            else Field(builder, caption, binding);
            Field(builder, "Marker ID", Breakable(ReferenceReadout.Id(ReferenceKind.Marker, host.Selected.MarkerId, MarkerIdReadoutStatus(), captionNamesKind: true)));
            if (host.Selected.MarkerType != null) Field(builder, "Marker type", host.Selected.MarkerType);
            foreach (var line in host.Selected.Bindings.Where(line => line.StartsWith("Marker binding note:", StringComparison.Ordinal))) BindingFields(builder, line);
        }

        // valueActions sit at the end of the value row, after the fields or the read-only values, sized to their labels.
        internal TMP_Text ValueRow(UIPanelBuilder builder, string caption, string unit, string[] labels, string[] values, int first, string block, string tip, Func<int, bool> numeric,
            Action<UIPanelBuilder> accessory = null, float fieldWidth = 0, UiAct[] valueActions = null) {
            if (accessory == null) FieldLabel(builder, EnteredEditValues.GroupCaption(caption, unit, block == null));
            else builder.HStack(row => {
                row.AddLabel("<style=FieldLabel>" + Literal(EnteredEditValues.GroupCaption(caption, unit, block == null)) + "</style>", text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
                row.Spacer();
                accessory(row);
            }).Height(RowHeight);
            if (block != null) {
                var running = Literal(EnteredEditValues.RunningLine(labels, values.Skip(first).Take(labels.Length).ToArray(), unit));
                if (valueActions == null) return Line(builder, running, caption, EditReasons.BlockedValueTip(block), 30).GetComponentInChildren<TMP_Text>(true);
                RectTransform shown = null;
                HRow(builder, row => {
                    shown = Line(row, running, caption, EditReasons.BlockedValueTip(block), 30);
                    shown.EqualFlexibleWidth(0);
                    foreach (var act in valueActions) FitButton(ActButton(row, act), act.Label, act.Other);
                }, 30);
                return shown.GetComponentInChildren<TMP_Text>(true);
            }
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                for (var column = 0; column < labels.Length; column++) {
                    var index = first + column; var label = labels[column];
                    if (EnteredEditValues.HasBoxLabels(labels)) row.AddLabel("<style=FieldLabel>" + Literal(label) + "</style>", text => text.verticalAlignment = VerticalAlignmentOptions.Middle).MinWidth(0f);
                    var input = row.AddInputField(values[index], value => values[index] = value);
                    var field = input.GetComponent<TMP_InputField>();
                    field.onValueChanged.AddListener(value => {
                        values[index] = value;
                        if (ReferenceEquals(values, host.BindingFields)) host.PadBinding.UseFields();
                        FieldsChanged();
                    });
                    if (ReferenceEquals(values, host.PlacementFields)) field.onSelect.AddListener(_ => host.BeginNumericWorldEdit(field));
                    if (ReferenceEquals(values, host.BindingFields)) host.PadBinding.BindInput(index, field);
                    if (numeric(column)) AlignNumeric(input);
                    input.Tooltip(EnteredEditValues.HasBoxLabels(labels) ? caption + " " + label : caption, tip);
                    var layout = input.Ensure<LayoutElement>();
                    layout.minWidth = 0; layout.preferredWidth = fieldWidth; layout.flexibleWidth = fieldWidth == 0 ? EnteredEditValues.FieldWeight(label) : 0; layout.layoutPriority = 2;
                }
                if (fieldWidth > 0) row.Spacer();
                if (valueActions != null) foreach (var act in valueActions) FitButton(ActButton(row, act), act.Label, act.Other);
            });
            return null;
        }

        internal void IdRow(UIPanelBuilder builder, string caption, string value, Action<string> change, string block, string tip,
            string generatorTitle, string generatorTip, Func<string> propose, bool expand = false) {
            const float width = 132, height = 30;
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
                if (block != null) input = Line(row, Literal(value), caption, EditReasons.BlockedValueTip(block), height);
                else {
                    input = row.AddInputField(value, Update).Height(height).Tooltip(caption, tip);
                    field = input.GetComponent<TMP_InputField>();
                    FreeText(field);
                    field.onValueChanged.AddListener(Update);
                }
                if (expand) input.EqualFlexibleWidth(width); else input.Width(width);
                Button(row, ReplacementMarkerIdState.GenerateId, () => {
                    var proposal = propose();
                    if (proposal != null) field.text = proposal;
                }).Inactive(block != null).Tooltip(generatorTitle, EditReasons.Tooltip(generatorTip, block));
            }, height, spacer: !expand);
        }

        // Every action button takes the width of its label (or its other label), so no label is clipped.
        internal IConfigurableElement ActButton(UIPanelBuilder row, UiAct act, string blocked = null) {
            var reason = blocked ?? act.Reason;
            var button = Button(row, act.Label, act.Run);
            FitButton(button, act.Label, act.Other);
            var title = act.Title ?? act.Label;
            if (act.Live == null) {
                button.Inactive(reason != null).Tooltip(title, EditReasons.Tooltip(act.Tip, reason));
            } else {
                var live = act.Live; var tip = act.Tip;
                button.Inactive(reason != null);
                button.RectTransform.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo =
                    () => new TooltipInfo(title, EditReasons.Tooltip(tip, blocked ?? live()));
                typed.Add(() => { if (button.RectTransform != null) button.Inactive((blocked ?? live()) != null); });
            }
            return button;
        }

        internal float FitButton(IConfigurableElement button, params string[] labels) {
            var text = button.RectTransform.GetComponentInChildren<TMP_Text>(true);
            if (text == null) return 0;
            var widths = labels.Where(label => !String.IsNullOrEmpty(label)).Select(label => text.GetPreferredValues(label).x).ToArray();
            if (widths.Length == 0 || widths.Any(width => !(width > 0))) return 0;
            var fit = ButtonWidth(widths);
            var fitter = button.RectTransform.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            var layout = button.RectTransform.Ensure<LayoutElement>();
            layout.minWidth = layout.preferredWidth = fit; layout.flexibleWidth = 0;
            return fit;
        }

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

        internal RectTransform HelpButton(UIPanelBuilder row, string region, string scope) {
            var open = Presentation.HelpRegion == region;
            var button = Button(row, "?", () => Presentation.ToggleHelp(region));
            if (FitButton(button, "?") == 0) button.Width(28);
            button.Tooltip(scope + " help", open ? "Close the " + scope.ToLowerInvariant() + " help." : "Explain the " + scope.ToLowerInvariant() + ".");
            return button.RectTransform;
        }

        // A full-label row wraps after this many buttons. Three labels fit the action row budget at full font size.
        internal const int FullLabelRowLimit = 3;

        internal RectTransform ActionRow(UIPanelBuilder builder, UiAct[] acts, string blocked, bool allowDuringRepair = false, bool fitFullLabels = false) {
            var shown = acts.Where(act => act.Label != null).ToArray();
            var wrap = fitFullLabels && shown.Length > FullLabelRowLimit;
            var actionRow = wrap ? WrappedActionRows(builder, shown, blocked) : ActionLine(builder, shown, blocked);
            if (allowDuringRepair) AllowDuringRepair(actionRow);
            return actionRow;
        }

        RectTransform WrappedActionRows(UIPanelBuilder builder, UiAct[] shown, string blocked) =>
            builder.VStack(column => {
                column.ConfigureLayout(ActionRowSpacing);
                for (var first = 0; first < shown.Length; first += FullLabelRowLimit) {
                    var line = shown.Skip(first).Take(FullLabelRowLimit).ToArray();
                    ActionLine(column, line, blocked);
                }
            });

        RectTransform ActionLine(UIPanelBuilder builder, UiAct[] shown, string blocked) {
            var line = builder.HStack(row => {
                row.ConfigureLayout(ActionRowSpacing);
                var buttons = new List<IConfigurableElement>();
                var widths = new List<float>();
                foreach (var act in shown) {
                    var button = ActButton(row, act, blocked);
                    buttons.Add(button);
                    widths.Add(FitButton(button, act.Label, act.Other));
                }
                if (widths.Count != 0 && widths.All(width => width > 0) && !RowFits(widths))
                    for (var i = 0; i < shown.Length; i++) {
                        var shorter = ShortLabel(shown[i].Label);
                        if (shorter == shown[i].Label) continue;
                        foreach (var text in buttons[i].RectTransform.GetComponentsInChildren<TMP_Text>(true)) text.text = shorter;
                        FitButton(buttons[i], shorter);
                    }
                row.Spacer();
            });
            line.ChildrenKeepHeight().Height(RowHeight);
            return line;
        }

        internal RectTransform MessageSlot(UIPanelBuilder builder, string source, string markup, bool older) {
            var label = builder.AddLabel((older ? "<alpha=#80>" : "") + (String.IsNullOrEmpty(source) ? "" : "<b>" + Literal(source) + "</b> ") + markup)
                .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
            foreach (var text in label.GetComponentsInChildren<TMP_Text>(true)) text.margin = new Vector4(0, 0, 4, 0);
            return label;
        }

        internal static string ToneOf(string text) {
            if (text.StartsWith("Preview needs ", StringComparison.Ordinal) || text.StartsWith("Preview ready with ", StringComparison.Ordinal)) return Amber;
            foreach (var word in new[] { " refused", " failed", "unavailable", "could not", " stopped", " blocked by" }) if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return Red;
            foreach (var word in new[] { " completed", " complete.", " copied", "requested again", "Terrain updated" }) if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return Green;
            if (text.IndexOf("outstanding", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Terrain pending", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("taking longer than", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("the column stops", StringComparison.OrdinalIgnoreCase) >= 0) return Amber;
            return null;
        }

        internal static RectTransform AddLampDot(RectTransform lamp, string color) {
            if (lampSprite == null) {
                const int size = 32;
                var height = Mathf.RoundToInt(size * (StatusLamps.Dot + LampRaise) / StatusLamps.Dot);
                var texture = new Texture2D(size, height, TextureFormat.RGBA32, false) { name = "CrankyAnt Scene Patcher lamp", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[size * height];
                for (var y = 0; y < height; y++)
                    for (var x = 0; x < size; x++) {
                        var distance = Mathf.Sqrt((x + 0.5f - size * 0.5f) * (x + 0.5f - size * 0.5f) + (y + 0.5f - (height - size * 0.5f)) * (y + 0.5f - (height - size * 0.5f)));
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(size * 0.5f - 0.5f - distance)));
                    }
                texture.SetPixels32(pixels); texture.Apply();
                lampSprite = Sprite.Create(texture, new Rect(0, 0, size, height), new Vector2(0.5f, 0.5f), 100f);
                lampSprite.name = texture.name; lampSprite.hideFlags = HideFlags.DontSave;
            }
            var ui = LayerMask.NameToLayer("UI");
            var dot = new GameObject("Lamp dot", typeof(RectTransform), typeof(Image)) { layer = ui >= 0 ? ui : lamp.gameObject.layer };
            dot.transform.SetParent(lamp, false);
            dot.transform.SetAsFirstSibling();
            var image = dot.GetComponent<Image>();
            image.sprite = lampSprite; image.preserveAspect = true; image.raycastTarget = true;
            image.color = ColorUtility.TryParseHtmlString(color, out var parsed) ? parsed : Color.white;
            var layout = dot.AddComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = StatusLamps.Dot; layout.minHeight = layout.preferredHeight = StatusLamps.Dot + LampRaise; layout.flexibleWidth = 0; layout.flexibleHeight = 0;
            return (RectTransform)dot.transform;
        }

        internal void DrawBindingProposal(UIPanelBuilder builder, string[] fields, string block) {
            var selected = host.Selected;
            var marker = selected?.MarkerLocation;
            if (String.IsNullOrWhiteSpace(marker?.Segment) || !(selected.Handle is GameObject source) || source == null) return;
            var graph = Graph.Shared;
            if (graph != null) {
                var segment = graph.GetSegment(marker.Segment);
                if (segment != null && marker.Distance <= segment.GetLength() + 0.001) return;
            } else if (selected.MarkerLocationStatus != ReferenceStatus.Missing) return;

            Section(builder, "Track location proposal");
            if (graph == null) {
                PlainLabel(builder, "The track graph is unavailable. You can enter the track location manually.");
                return;
            }
            var point = NativeInventory.MapPosition(source.transform);
            BindingProposal proposal;
            try { proposal = BindingProposal.Find(ProjectBinding(graph, point)); }
            catch (Exception e) {
                PatcherLog.Debug("Couldn't look up a track binding proposal: " + PatcherLog.Reason(e, useBaseException: true));
                PlainLabel(builder, "The patcher couldn't check the track near this marker. You can enter the track location manually.");
                return;
            }
            if (proposal.Candidates.Count == 0) {
                PlainLabel(builder, "No enabled track is within 25 m of this marker. Enter the track location manually or select a segment in the world.");
                return;
            }
            PlainLabel(builder, proposal.Candidates.Count == 1
                ? "Use this location to fill the fields."
                : "Select one of the proposed track locations to fill the fields.");
            foreach (var at in proposal.Candidates) {
                PlainLabel(builder, Breakable(ReferenceReadout.Location(at, ReferenceStatus.Observed)));
                ActButton(builder, Slot("Use location", "Fill the fields with this track location.", block, () => {
                    fields[0] = at.Segment; fields[1] = at.End; fields[2] = ShownNumber.Text(at.Distance);
                    Presentation?.RequestRefresh();
                }));
            }
        }

        static IEnumerable<(TrackLocation Location, double Offset)> ProjectBinding(Graph graph, Vector3 point) {
            foreach (var segment in graph.EnabledSegments) {
                if (!graph.TryGetLocationFromPoint(segment, point, BindingProposal.LookupRadius, out var location)) continue;
                var offset = Vector3.Distance(graph.GetPosition(location), point);
                yield return (new TrackLocation(segment.id, "a", Math.Round(location.distance, 3)), offset);
            }
        }
    }
}
